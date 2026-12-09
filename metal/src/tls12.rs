//! tls12 — zero-heap TLS 1.2 client for servers that do not offer TLS 1.3 (Stage 3c).
//! Pure safe `no_std` Rust: zero `unsafe`, zero heap, zero hardware references.
//!
//! Holds modern forward-secret AEAD suites only:
//!   - TLS_ECDHE_ECDSA_WITH_AES_128_GCM_SHA256 (0xC02B)
//!   - TLS_ECDHE_RSA_WITH_AES_128_GCM_SHA256   (0xC02F)
//!   - TLS_ECDHE_ECDSA_WITH_AES_256_GCM_SHA384 (0xC02C)
//!   - TLS_ECDHE_RSA_WITH_AES_256_GCM_SHA384   (0xC030)
//!
//! Uses secp256r1 (P-256) ECDHE, RFC 7627 Extended Master Secret when echoed, RFC 5746
//! renegotiation_info, and RFC 8446 §4.1.3 downgrade sentinel rejection (refuses any
//! server that advertises TLS 1.3 capability via `DOWNGRD\x01` in ServerHello.random).
//! Certificate chain and ServerKeyExchange signature verification are delegated through
//! `Tls12Verifier` so TLS 1.2 shares the exact same X.509 parser and root table as TLS 1.3.

use aes_gcm::aead::{AeadInPlace, Nonce};
use aes_gcm::{Aes128Gcm, Aes256Gcm, KeyInit};
use embedded_io::{ErrorType, Read, Write};
use hmac::{Hmac, Mac};
use p256::ecdh::EphemeralSecret;
use p256::{EncodedPoint, PublicKey};
use rand_core::{CryptoRng, RngCore};
use sha2::{Digest, Sha256, Sha384};

const REC_CCS: u8 = 20;
const REC_ALERT: u8 = 21;
const REC_HANDSHAKE: u8 = 22;
const REC_APPDATA: u8 = 23;

const HS_CLIENT_HELLO: u8 = 1;
const HS_SERVER_HELLO: u8 = 2;
const HS_CERTIFICATE: u8 = 11;
const HS_SERVER_KEY_EXCHANGE: u8 = 12;
const HS_SERVER_HELLO_DONE: u8 = 14;
const HS_CLIENT_KEY_EXCHANGE: u8 = 16;
const HS_FINISHED: u8 = 20;

const CS_ECDHE_ECDSA_AES128_GCM_SHA256: u16 = 0xC02B;
const CS_ECDHE_RSA_AES128_GCM_SHA256: u16 = 0xC02F;
const CS_ECDHE_ECDSA_AES256_GCM_SHA384: u16 = 0xC02C;
const CS_ECDHE_RSA_AES256_GCM_SHA384: u16 = 0xC030;

const EXT_SERVER_NAME: u16 = 0x0000;
const EXT_SUPPORTED_GROUPS: u16 = 0x000A;
const EXT_EC_POINT_FORMATS: u16 = 0x000B;
const EXT_SIGNATURE_ALGORITHMS: u16 = 0x000D;
const EXT_ALPN: u16 = 0x0010;
const EXT_EXTENDED_MASTER_SECRET: u16 = 0x0017;
const EXT_RENEGOTIATION_INFO: u16 = 0xFF01;

const GROUP_SECP256R1: u16 = 0x0017;

/// RFC 8446 §4.1.3 downgrade sentinels embedded in ServerHello.random[24..32].
pub const DOWNGRADE_TLS13: [u8; 8] = *b"DOWNGRD\x01";
pub const DOWNGRADE_TLS12: [u8; 8] = *b"DOWNGRD\x00";

const MAX_PLAINTEXT: usize = 16_384;
const GCM_EXPLICIT_NONCE: usize = 8;
const GCM_TAG: usize = 16;
const GCM_OVERHEAD: usize = GCM_EXPLICIT_NONCE + GCM_TAG;

/// Authentication family required by the negotiated cipher suite.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum AuthKind {
    Ecdsa,
    Rsa,
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
enum Suite {
    EcdheEcdsaAes128Sha256,
    EcdheRsaAes128Sha256,
    EcdheEcdsaAes256Sha384,
    EcdheRsaAes256Sha384,
}

impl Suite {
    fn from_id(id: u16) -> Option<Self> {
        match id {
            CS_ECDHE_ECDSA_AES128_GCM_SHA256 => Some(Suite::EcdheEcdsaAes128Sha256),
            CS_ECDHE_RSA_AES128_GCM_SHA256 => Some(Suite::EcdheRsaAes128Sha256),
            CS_ECDHE_ECDSA_AES256_GCM_SHA384 => Some(Suite::EcdheEcdsaAes256Sha384),
            CS_ECDHE_RSA_AES256_GCM_SHA384 => Some(Suite::EcdheRsaAes256Sha384),
            _ => None,
        }
    }

    fn auth(self) -> AuthKind {
        match self {
            Suite::EcdheEcdsaAes128Sha256 | Suite::EcdheEcdsaAes256Sha384 => AuthKind::Ecdsa,
            Suite::EcdheRsaAes128Sha256 | Suite::EcdheRsaAes256Sha384 => AuthKind::Rsa,
        }
    }

    fn is_sha384(self) -> bool {
        matches!(self, Suite::EcdheEcdsaAes256Sha384 | Suite::EcdheRsaAes256Sha384)
    }

    fn key_len(self) -> usize {
        if self.is_sha384() { 32 } else { 16 }
    }
}

/// Errors from the pure TLS 1.2 state machine.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Tls12Error<E> {
    Rng,
    Downgrade,
    Verifier(E),
    BadSignature,
    Handshake,
    Io,
}

/// Callback implemented by `tls.rs` to verify certificates and ServerKeyExchange signatures
/// using the exact same X.509 parser, clock, root CA table, and RSA/ECDSA verifiers as TLS 1.3.
pub trait Tls12Verifier {
    type Error;

    /// Verifies the DER certificate chain (leaf first) for the target host and records the leaf key.
    fn verify_cert_chain(&mut self, certs: &[&[u8]]) -> Result<(), Self::Error>;

    /// Verifies the ServerKeyExchange signature over `signed_params` using the saved leaf key,
    /// ensuring the leaf key and `sig_scheme` match `auth`.
    fn verify_ske(
        &mut self,
        auth: AuthKind,
        sig_scheme: u16,
        signed_params: &[u8],
        sig: &[u8],
    ) -> Result<(), Self::Error>;
}

/// Returns true if `server_random` carries the RFC 8446 §4.1.3 downgrade sentinel.
pub fn has_downgrade_sentinel(server_random: &[u8; 32]) -> bool {
    let tail = &server_random[24..32];
    tail == DOWNGRADE_TLS13 || tail == DOWNGRADE_TLS12
}

/// TLS 1.2 PRF (RFC 5246 §5) using HMAC-SHA256.
pub fn prf_sha256(secret: &[u8], label: &[u8], seed1: &[u8], seed2: &[u8], out: &mut [u8]) {
    type H256 = Hmac<Sha256>;
    let mut a = [0u8; 32];
    let mut mac = <H256 as Mac>::new_from_slice(secret).expect("hmac key");
    mac.update(label);
    mac.update(seed1);
    mac.update(seed2);
    a.copy_from_slice(&mac.finalize().into_bytes());

    let mut pos = 0usize;
    while pos < out.len() {
        let mut mac = <H256 as Mac>::new_from_slice(secret).expect("hmac key");
        mac.update(&a);
        mac.update(label);
        mac.update(seed1);
        mac.update(seed2);
        let block = mac.finalize().into_bytes();
        let take = (out.len() - pos).min(block.len());
        out[pos..pos + take].copy_from_slice(&block[..take]);
        pos += take;

        if pos < out.len() {
            let mut next_a = <H256 as Mac>::new_from_slice(secret).expect("hmac key");
            next_a.update(&a);
            a.copy_from_slice(&next_a.finalize().into_bytes());
        }
    }
}

/// TLS 1.2 PRF (RFC 5246 §5) using HMAC-SHA384.
pub fn prf_sha384(secret: &[u8], label: &[u8], seed1: &[u8], seed2: &[u8], out: &mut [u8]) {
    type H384 = Hmac<Sha384>;
    let mut a = [0u8; 48];
    let mut mac = <H384 as Mac>::new_from_slice(secret).expect("hmac key");
    mac.update(label);
    mac.update(seed1);
    mac.update(seed2);
    a.copy_from_slice(&mac.finalize().into_bytes());

    let mut pos = 0usize;
    while pos < out.len() {
        let mut mac = <H384 as Mac>::new_from_slice(secret).expect("hmac key");
        mac.update(&a);
        mac.update(label);
        mac.update(seed1);
        mac.update(seed2);
        let block = mac.finalize().into_bytes();
        let take = (out.len() - pos).min(block.len());
        out[pos..pos + take].copy_from_slice(&block[..take]);
        pos += take;

        if pos < out.len() {
            let mut next_a = <H384 as Mac>::new_from_slice(secret).expect("hmac key");
            next_a.update(&a);
            a.copy_from_slice(&next_a.finalize().into_bytes());
        }
    }
}

fn prf(sha384: bool, secret: &[u8], label: &[u8], seed1: &[u8], seed2: &[u8], out: &mut [u8]) {
    if sha384 {
        prf_sha384(secret, label, seed1, seed2, out);
    } else {
        prf_sha256(secret, label, seed1, seed2, out);
    }
}

/// Tracks both SHA-256 and SHA-384 handshake transcripts until ServerHello chooses the cipher.
struct Transcript {
    s256: Sha256,
    s384: Sha384,
}

impl Transcript {
    fn new() -> Self {
        Transcript { s256: Sha256::new(), s384: Sha384::new() }
    }

    fn update(&mut self, data: &[u8]) {
        self.s256.update(data);
        self.s384.update(data);
    }

    fn digest(&self, sha384: bool, out: &mut [u8; 48]) -> usize {
        if sha384 {
            let d = self.s384.clone().finalize();
            out[..48].copy_from_slice(&d);
            48
        } else {
            let d = self.s256.clone().finalize();
            out[..32].copy_from_slice(&d);
            32
        }
    }
}

/// Active AES-GCM record cipher (128-bit or 256-bit) + 4-byte implicit salt IV.
pub enum AeadState {
    Aes128 { cipher: Aes128Gcm, iv: [u8; 4] },
    Aes256 { cipher: Aes256Gcm, iv: [u8; 4] },
}

impl AeadState {
    pub fn new_128(key: &[u8; 16], iv: [u8; 4]) -> Self {
        AeadState::Aes128 { cipher: Aes128Gcm::new(key.into()), iv }
    }

    pub fn new_256(key: &[u8; 32], iv: [u8; 4]) -> Self {
        AeadState::Aes256 { cipher: Aes256Gcm::new(key.into()), iv }
    }

    fn aad(seq: u64, content_type: u8, plain_len: usize) -> [u8; 13] {
        let mut a = [0u8; 13];
        a[..8].copy_from_slice(&seq.to_be_bytes());
        a[8] = content_type;
        a[9] = 0x03;
        a[10] = 0x03;
        a[11..13].copy_from_slice(&(plain_len as u16).to_be_bytes());
        a
    }

    fn nonce(&self, explicit: &[u8; 8]) -> [u8; 12] {
        let iv = match self {
            AeadState::Aes128 { iv, .. } | AeadState::Aes256 { iv, .. } => iv,
        };
        let mut n = [0u8; 12];
        n[..4].copy_from_slice(iv);
        n[4..12].copy_from_slice(explicit);
        n
    }

    /// Encrypts `plain` into a full TLS 1.2 record written into `out`. Returns total record length.
    pub fn seal_record(
        &self,
        seq: u64,
        content_type: u8,
        plain: &[u8],
        out: &mut [u8],
    ) -> Option<usize> {
        if plain.len() > MAX_PLAINTEXT {
            return None;
        }
        let rec_len = GCM_EXPLICIT_NONCE + plain.len() + GCM_TAG;
        if out.len() < 5 + rec_len {
            return None;
        }
        let explicit = seq.to_be_bytes();
        let nonce_bytes = self.nonce(&explicit);
        let nonce = Nonce::<Aes128Gcm>::from_slice(&nonce_bytes);
        let aad = Self::aad(seq, content_type, plain.len());

        out[0] = content_type;
        out[1] = 0x03;
        out[2] = 0x03;
        out[3..5].copy_from_slice(&(rec_len as u16).to_be_bytes());
        out[5..13].copy_from_slice(&explicit);
        let ct = &mut out[13..13 + plain.len()];
        ct.copy_from_slice(plain);

        let tag = match self {
            AeadState::Aes128 { cipher, .. } => cipher.encrypt_in_place_detached(nonce, &aad, ct).ok()?,
            AeadState::Aes256 { cipher, .. } => cipher.encrypt_in_place_detached(nonce, &aad, ct).ok()?,
        };
        out[13 + plain.len()..13 + plain.len() + GCM_TAG].copy_from_slice(&tag);
        Some(5 + rec_len)
    }

    /// Decrypts a TLS 1.2 AEAD record payload in place (`payload = explicit(8) || ct || tag(16)`).
    /// Returns the plaintext slice (`&payload[8..8 + plain_len]`) on success.
    pub fn open_in_place<'a>(
        &self,
        seq: u64,
        content_type: u8,
        payload: &'a mut [u8],
    ) -> Option<&'a [u8]> {
        if payload.len() < GCM_OVERHEAD {
            return None;
        }
        let plain_len = payload.len() - GCM_OVERHEAD;
        if plain_len > MAX_PLAINTEXT {
            return None;
        }
        let mut explicit = [0u8; 8];
        explicit.copy_from_slice(&payload[..8]);
        let mut tag_bytes = [0u8; 16];
        tag_bytes.copy_from_slice(&payload[8 + plain_len..]);

        let nonce_bytes = self.nonce(&explicit);
        let nonce = Nonce::<Aes128Gcm>::from_slice(&nonce_bytes);
        let aad = Self::aad(seq, content_type, plain_len);
        let ct = &mut payload[8..8 + plain_len];

        let ok = match self {
            AeadState::Aes128 { cipher, .. } => {
                cipher.decrypt_in_place_detached(nonce, &aad, ct, (&tag_bytes).into()).is_ok()
            }
            AeadState::Aes256 { cipher, .. } => {
                cipher.decrypt_in_place_detached(nonce, &aad, ct, (&tag_bytes).into()).is_ok()
            }
        };
        if ok {
            Some(&payload[8..8 + plain_len])
        } else {
            None
        }
    }
}

fn read_exact<S: Read + ErrorType>(stream: &mut S, mut buf: &mut [u8]) -> Result<(), ()> {
    while !buf.is_empty() {
        match stream.read(buf) {
            Ok(0) | Err(_) => return Err(()),
            Ok(n) => buf = &mut buf[n..],
        }
    }
    Ok(())
}

/// Reads one TLS record header + payload into `buf`. Returns `Ok(Some((ctype, len)))` or `Ok(None)`
/// on clean TCP EOF right at a record boundary.
fn read_record<S: Read + ErrorType, E>(
    stream: &mut S,
    buf: &mut [u8],
    eof_ok: bool,
) -> Result<Option<(u8, usize)>, Tls12Error<E>> {
    let mut hdr = [0u8; 5];
    let mut got = 0usize;
    while got < 5 {
        match stream.read(&mut hdr[got..]) {
            Ok(0) => {
                if got == 0 && eof_ok {
                    return Ok(None);
                }
                return Err(Tls12Error::Io);
            }
            Ok(n) => got += n,
            Err(_) => return Err(Tls12Error::Io),
        }
    }
    let ctype = hdr[0];
    // Accept TLS 1.0..1.2 legacy record layer versions (0x0301..0x0303).
    if hdr[1] != 0x03 || hdr[2] < 0x01 || hdr[2] > 0x03 {
        return Err(Tls12Error::Handshake);
    }
    let rlen = u16::from_be_bytes([hdr[3], hdr[4]]) as usize;
    if rlen > buf.len() || rlen > MAX_PLAINTEXT + 256 {
        return Err(Tls12Error::Handshake);
    }
    read_exact(stream, &mut buf[..rlen]).map_err(|_| Tls12Error::Io)?;
    Ok(Some((ctype, rlen)))
}

/// Sliding handshake message reader over `rx_buf`, handling both coalesced messages and
/// multi-record fragmentation with zero heap.
struct HsReader<'a> {
    buf: &'a mut [u8],
    pos: usize,
    end: usize,
}

impl<'a> HsReader<'a> {
    fn new(buf: &'a mut [u8]) -> Self {
        HsReader { buf, pos: 0, end: 0 }
    }

    fn compact(&mut self) {
        if self.pos > 0 {
            self.buf.copy_within(self.pos..self.end, 0);
            self.end -= self.pos;
            self.pos = 0;
        }
    }

    fn read_more<S: Read + ErrorType, E>(&mut self, stream: &mut S) -> Result<(), Tls12Error<E>> {
        self.compact();
        let mut hdr = [0u8; 5];
        read_exact(stream, &mut hdr).map_err(|_| Tls12Error::Io)?;
        let ctype = hdr[0];
        if hdr[1] != 0x03 || hdr[2] < 0x01 || hdr[2] > 0x03 {
            return Err(Tls12Error::Handshake);
        }
        let rlen = u16::from_be_bytes([hdr[3], hdr[4]]) as usize;
        if ctype == REC_ALERT {
            let mut drain = [0u8; 8];
            let take = rlen.min(drain.len());
            let _ = read_exact(stream, &mut drain[..take]);
            return Err(Tls12Error::Handshake);
        }
        if ctype != REC_HANDSHAKE || rlen == 0 || rlen > MAX_PLAINTEXT || self.end + rlen > self.buf.len() {
            return Err(Tls12Error::Handshake);
        }
        read_exact(stream, &mut self.buf[self.end..self.end + rlen]).map_err(|_| Tls12Error::Io)?;
        self.end += rlen;
        Ok(())
    }

    /// Reads the next complete handshake message, feeds it into `transcript`, and returns `(htype, body)`.
    fn next_msg<S: Read + ErrorType, E>(
        &mut self,
        stream: &mut S,
        transcript: &mut Transcript,
    ) -> Result<(u8, &[u8]), Tls12Error<E>> {
        while self.end - self.pos < 4 {
            self.read_more(stream)?;
        }
        let htype = self.buf[self.pos];
        let hlen = ((self.buf[self.pos + 1] as usize) << 16)
            | ((self.buf[self.pos + 2] as usize) << 8)
            | (self.buf[self.pos + 3] as usize);
        let total = 4usize.checked_add(hlen).ok_or(Tls12Error::Handshake)?;
        if total > self.buf.len() {
            return Err(Tls12Error::Handshake);
        }
        while self.end - self.pos < total {
            self.read_more(stream)?;
        }
        let start = self.pos;
        self.pos += total;
        let full = &self.buf[start..start + total];
        transcript.update(full);
        Ok((htype, &full[4..]))
    }

    fn is_empty(&self) -> bool {
        self.pos == self.end
    }
}

fn is_ipv4_literal(host: &str) -> bool {
    let mut parts = 0u8;
    for seg in host.split('.') {
        if seg.is_empty() || seg.len() > 3 || !seg.bytes().all(|b| b.is_ascii_digit()) {
            return false;
        }
        if seg.parse::<u8>().is_err() {
            return false;
        }
        parts = parts.saturating_add(1);
    }
    parts == 4
}

fn push_u16(buf: &mut [u8], pos: &mut usize, v: u16) -> Option<()> {
    if *pos + 2 > buf.len() {
        return None;
    }
    buf[*pos..*pos + 2].copy_from_slice(&v.to_be_bytes());
    *pos += 2;
    Some(())
}

fn push_bytes(buf: &mut [u8], pos: &mut usize, s: &[u8]) -> Option<()> {
    if *pos + s.len() > buf.len() {
        return None;
    }
    buf[*pos..*pos + s.len()].copy_from_slice(s);
    *pos += s.len();
    Some(())
}

/// Builds a TLS 1.2 ClientHello record into `tx_buf`. Returns `(record_len, hs_start)` where
/// `&tx_buf[hs_start..record_len]` is the handshake message to hash into the transcript.
fn build_client_hello(
    host: &str,
    client_random: &[u8; 32],
    tx_buf: &mut [u8],
) -> Option<(usize, usize)> {
    let mut p = 0usize;
    // Record header (filled at end): type 22, legacy version 0x0301 for compatibility
    push_bytes(tx_buf, &mut p, &[REC_HANDSHAKE, 0x03, 0x01, 0, 0])?;
    let hs_start = p;
    // Handshake header (filled at end): ClientHello (1)
    push_bytes(tx_buf, &mut p, &[HS_CLIENT_HELLO, 0, 0, 0])?;
    // client_version = TLS 1.2 (0x0303)
    push_bytes(tx_buf, &mut p, &[0x03, 0x03])?;
    // random (32 bytes)
    push_bytes(tx_buf, &mut p, client_random)?;
    // session_id length = 0
    push_bytes(tx_buf, &mut p, &[0])?;
    // cipher_suites (4 suites = 8 bytes)
    push_u16(tx_buf, &mut p, 8)?;
    push_u16(tx_buf, &mut p, CS_ECDHE_ECDSA_AES128_GCM_SHA256)?;
    push_u16(tx_buf, &mut p, CS_ECDHE_RSA_AES128_GCM_SHA256)?;
    push_u16(tx_buf, &mut p, CS_ECDHE_ECDSA_AES256_GCM_SHA384)?;
    push_u16(tx_buf, &mut p, CS_ECDHE_RSA_AES256_GCM_SHA384)?;
    // compression_methods: 1 byte, null (0)
    push_bytes(tx_buf, &mut p, &[1, 0])?;

    // extensions length placeholder
    let exts_len_pos = p;
    push_u16(tx_buf, &mut p, 0)?;
    let exts_start = p;

    // 1. SNI (skip for bare IPv4 literals per RFC 6066 §3)
    let hb = host.as_bytes();
    if !hb.is_empty() && hb.len() <= 253 && !is_ipv4_literal(host) {
        push_u16(tx_buf, &mut p, EXT_SERVER_NAME)?;
        push_u16(tx_buf, &mut p, (hb.len() + 5) as u16)?;
        push_u16(tx_buf, &mut p, (hb.len() + 3) as u16)?;
        push_bytes(tx_buf, &mut p, &[0])?; // host_name
        push_u16(tx_buf, &mut p, hb.len() as u16)?;
        push_bytes(tx_buf, &mut p, hb)?;
    }
    // 2. supported_groups: secp256r1 (0x0017)
    push_u16(tx_buf, &mut p, EXT_SUPPORTED_GROUPS)?;
    push_u16(tx_buf, &mut p, 4)?;
    push_u16(tx_buf, &mut p, 2)?;
    push_u16(tx_buf, &mut p, GROUP_SECP256R1)?;
    // 3. ec_point_formats: uncompressed (0)
    push_u16(tx_buf, &mut p, EXT_EC_POINT_FORMATS)?;
    push_u16(tx_buf, &mut p, 2)?;
    push_bytes(tx_buf, &mut p, &[1, 0])?;
    // 4. signature_algorithms: ECDSA P-256/P-384, RSA-PSS, RSA-PKCS1 (SHA-256/384/512)
    const SIGS: &[u16] = &[
        0x0403, // ecdsa_secp256r1_sha256
        0x0503, // ecdsa_secp384r1_sha384
        0x0804, // rsa_pss_rsae_sha256
        0x0805, // rsa_pss_rsae_sha384
        0x0806, // rsa_pss_rsae_sha512
        0x0401, // rsa_pkcs1_sha256
        0x0501, // rsa_pkcs1_sha384
        0x0601, // rsa_pkcs1_sha512
    ];
    push_u16(tx_buf, &mut p, EXT_SIGNATURE_ALGORITHMS)?;
    push_u16(tx_buf, &mut p, (2 + SIGS.len() * 2) as u16)?;
    push_u16(tx_buf, &mut p, (SIGS.len() * 2) as u16)?;
    for &s in SIGS {
        push_u16(tx_buf, &mut p, s)?;
    }
    // 5. extended_master_secret (RFC 7627)
    push_u16(tx_buf, &mut p, EXT_EXTENDED_MASTER_SECRET)?;
    push_u16(tx_buf, &mut p, 0)?;
    // 6. renegotiation_info (RFC 5746): empty renegotiated_connection
    push_u16(tx_buf, &mut p, EXT_RENEGOTIATION_INFO)?;
    push_u16(tx_buf, &mut p, 1)?;
    push_bytes(tx_buf, &mut p, &[0])?;
    // 7. ALPN: http/1.1
    push_u16(tx_buf, &mut p, EXT_ALPN)?;
    push_u16(tx_buf, &mut p, 11)?;
    push_u16(tx_buf, &mut p, 9)?;
    push_bytes(tx_buf, &mut p, &[8])?;
    push_bytes(tx_buf, &mut p, b"http/1.1")?;

    let exts_len = p - exts_start;
    tx_buf[exts_len_pos..exts_len_pos + 2].copy_from_slice(&(exts_len as u16).to_be_bytes());
    let hs_body_len = p - (hs_start + 4);
    tx_buf[hs_start + 1] = ((hs_body_len >> 16) & 0xFF) as u8;
    tx_buf[hs_start + 2] = ((hs_body_len >> 8) & 0xFF) as u8;
    tx_buf[hs_start + 3] = (hs_body_len & 0xFF) as u8;
    let rec_len = p - hs_start;
    tx_buf[3..5].copy_from_slice(&(rec_len as u16).to_be_bytes());
    Some((p, hs_start))
}

struct ServerHelloInfo {
    suite: Suite,
    server_random: [u8; 32],
    ems: bool,
}

fn parse_server_hello<E>(body: &[u8]) -> Result<ServerHelloInfo, Tls12Error<E>> {
    if body.len() < 38 {
        return Err(Tls12Error::Handshake);
    }
    if body[0] != 0x03 || body[1] != 0x03 {
        return Err(Tls12Error::Handshake);
    }
    let mut server_random = [0u8; 32];
    server_random.copy_from_slice(&body[2..34]);
    if has_downgrade_sentinel(&server_random) {
        return Err(Tls12Error::Downgrade);
    }
    let sid_len = body[34] as usize;
    let off = 35usize.checked_add(sid_len).ok_or(Tls12Error::Handshake)?;
    if body.len() < off + 3 {
        return Err(Tls12Error::Handshake);
    }
    let cs_id = u16::from_be_bytes([body[off], body[off + 1]]);
    let suite = Suite::from_id(cs_id).ok_or(Tls12Error::Handshake)?;
    if body[off + 2] != 0 {
        return Err(Tls12Error::Handshake); // compression must be null
    }
    let mut ems = false;
    let ext_off = off + 3;
    if ext_off < body.len() {
        if ext_off + 2 > body.len() {
            return Err(Tls12Error::Handshake);
        }
        let elen = u16::from_be_bytes([body[ext_off], body[ext_off + 1]]) as usize;
        let mut p = ext_off + 2;
        let end = p.checked_add(elen).ok_or(Tls12Error::Handshake)?;
        if end != body.len() {
            return Err(Tls12Error::Handshake);
        }
        while p < end {
            if p + 4 > end {
                return Err(Tls12Error::Handshake);
            }
            let eid = u16::from_be_bytes([body[p], body[p + 1]]);
            let l = u16::from_be_bytes([body[p + 2], body[p + 3]]) as usize;
            p += 4;
            if p + l > end {
                return Err(Tls12Error::Handshake);
            }
            if eid == EXT_EXTENDED_MASTER_SECRET && l == 0 {
                ems = true;
            }
            p += l;
        }
    }
    Ok(ServerHelloInfo { suite, server_random, ems })
}

fn ct_eq(a: &[u8], b: &[u8]) -> bool {
    if a.len() != b.len() {
        return false;
    }
    let mut diff = 0u8;
    for i in 0..a.len() {
        diff |= a[i] ^ b[i];
    }
    diff == 0
}

/// Carries one HTTP/1.1 request and response over TLS 1.2 on top of an already-connected
/// blocking `embedded_io::Read + Write` stream. Returns `(bytes_read, cut_short)`.
pub fn exchange<S, R, V>(
    mut stream: S,
    rng: &mut R,
    verifier: &mut V,
    host: &str,
    request: &[u8],
    out: &mut [u8],
    rx_buf: &mut [u8],
    tx_buf: &mut [u8],
) -> Result<(usize, bool), Tls12Error<V::Error>>
where
    S: Read + Write + ErrorType,
    R: RngCore + CryptoRng,
    V: Tls12Verifier,
{
    if rx_buf.len() < 4096 || tx_buf.len() < 512 {
        return Err(Tls12Error::Handshake);
    }

    let mut client_random = [0u8; 32];
    rng.try_fill_bytes(&mut client_random).map_err(|_| Tls12Error::Rng)?;

    let mut transcript = Transcript::new();

    // 1. Send ClientHello
    let (ch_len, ch_hs_start) =
        build_client_hello(host, &client_random, tx_buf).ok_or(Tls12Error::Handshake)?;
    transcript.update(&tx_buf[ch_hs_start..ch_len]);
    stream.write_all(&tx_buf[..ch_len]).map_err(|_| Tls12Error::Io)?;
    stream.flush().map_err(|_| Tls12Error::Io)?;

    // 2. Read ServerHello, Certificate, ServerKeyExchange, ServerHelloDone
    let (sh, server_pub_point) = {
        let mut hs = HsReader::new(rx_buf);

        // 2a. ServerHello
        let (ht, body) = hs.next_msg(&mut stream, &mut transcript)?;
        if ht != HS_SERVER_HELLO {
            return Err(Tls12Error::Handshake);
        }
        let sh = parse_server_hello(body)?;

        // 2b. Certificate
        let (ht, body) = hs.next_msg(&mut stream, &mut transcript)?;
        if ht != HS_CERTIFICATE || body.len() < 3 {
            return Err(Tls12Error::Handshake);
        }
        let list_len = ((body[0] as usize) << 16) | ((body[1] as usize) << 8) | (body[2] as usize);
        if 3 + list_len != body.len() || list_len == 0 {
            return Err(Tls12Error::Handshake);
        }
        let mut certs: [&[u8]; 16] = [&[]; 16];
        let mut cert_count = 0usize;
        let mut p = 3usize;
        while p < body.len() {
            if p + 3 > body.len() || cert_count >= certs.len() {
                return Err(Tls12Error::Handshake);
            }
            let clen = ((body[p] as usize) << 16) | ((body[p + 1] as usize) << 8) | (body[p + 2] as usize);
            p += 3;
            if p + clen > body.len() || clen == 0 {
                return Err(Tls12Error::Handshake);
            }
            certs[cert_count] = &body[p..p + clen];
            cert_count += 1;
            p += clen;
        }
        verifier.verify_cert_chain(&certs[..cert_count]).map_err(Tls12Error::Verifier)?;

        // 2c. ServerKeyExchange (ECDHE P-256)
        let (ht, body) = hs.next_msg(&mut stream, &mut transcript)?;
        if ht != HS_SERVER_KEY_EXCHANGE || body.len() < 4 {
            return Err(Tls12Error::Handshake);
        }
        let curve_type = body[0];
        let named_curve = u16::from_be_bytes([body[1], body[2]]);
        let point_len = body[3] as usize;
        if curve_type != 3 || named_curve != GROUP_SECP256R1 || point_len != 65 {
            return Err(Tls12Error::Handshake);
        }
        let params_len = 4 + point_len;
        if body.len() < params_len + 4 {
            return Err(Tls12Error::Handshake);
        }
        let params = &body[..params_len];
        let sig_scheme = u16::from_be_bytes([body[params_len], body[params_len + 1]]);
        let sig_len = u16::from_be_bytes([body[params_len + 2], body[params_len + 3]]) as usize;
        if params_len + 4 + sig_len != body.len() {
            return Err(Tls12Error::Handshake);
        }
        let sig = &body[params_len + 4..];

        // Verify signature over client_random || server_random || server_ecdh_params
        let mut signed = [0u8; 32 + 32 + 69];
        signed[..32].copy_from_slice(&client_random);
        signed[32..64].copy_from_slice(&sh.server_random);
        signed[64..].copy_from_slice(params);
        verifier
            .verify_ske(sh.suite.auth(), sig_scheme, &signed, sig)
            .map_err(Tls12Error::Verifier)?;

        let mut pt = [0u8; 65];
        pt.copy_from_slice(&body[4..4 + 65]);

        // 2d. ServerHelloDone
        let (ht, body) = hs.next_msg(&mut stream, &mut transcript)?;
        if ht != HS_SERVER_HELLO_DONE || !body.is_empty() || !hs.is_empty() {
            return Err(Tls12Error::Handshake);
        }
        (sh, pt)
    };

    // 3. Ephemeral P-256 key exchange
    let server_pk = PublicKey::from_sec1_bytes(&server_pub_point).map_err(|_| Tls12Error::Handshake)?;
    let mut eph_seed = [0u8; 32];
    rng.try_fill_bytes(&mut eph_seed).map_err(|_| Tls12Error::Rng)?;
    // Use EphemeralSecret::random with our RDRAND RNG (re-check via rng; try_fill_bytes above
    // verified hardware entropy is healthy; p256 uses fill_bytes internally).
    let _ = eph_seed;
    let client_secret = EphemeralSecret::random(rng);
    let client_pub = EncodedPoint::from(client_secret.public_key());
    let client_pub_bytes = client_pub.as_bytes();
    if client_pub_bytes.len() != 65 || client_pub_bytes[0] != 0x04 {
        return Err(Tls12Error::Handshake);
    }
    let shared = client_secret.diffie_hellman(&server_pk);
    let pms = shared.raw_secret_bytes();

    // 4. Send ClientKeyExchange
    let mut cke = [0u8; 5 + 4 + 1 + 65];
    cke[0] = REC_HANDSHAKE;
    cke[1] = 0x03;
    cke[2] = 0x03;
    cke[3..5].copy_from_slice(&(70u16).to_be_bytes());
    cke[5] = HS_CLIENT_KEY_EXCHANGE;
    cke[6] = 0;
    cke[7] = 0;
    cke[8] = 66;
    cke[9] = 65;
    cke[10..75].copy_from_slice(client_pub_bytes);
    transcript.update(&cke[5..]);

    // 5. Derive master_secret and traffic keys
    let sha384 = sh.suite.is_sha384();
    let mut hs_hash = [0u8; 48];
    let hs_hash_len = transcript.digest(sha384, &mut hs_hash);

    let mut master_secret = [0u8; 48];
    if sh.ems {
        prf(sha384, pms.as_slice(), b"extended master secret", &hs_hash[..hs_hash_len], &[], &mut master_secret);
    } else {
        prf(sha384, pms.as_slice(), b"master secret", &client_random, &sh.server_random, &mut master_secret);
    }

    let klen = sh.suite.key_len();
    let mut key_block = [0u8; 72];
    let kb_len = 2 * klen + 8;
    prf(sha384, &master_secret, b"key expansion", &sh.server_random, &client_random, &mut key_block[..kb_len]);

    let (client_aead, server_aead) = if sha384 {
        let mut ck = [0u8; 32];
        let mut sk = [0u8; 32];
        let mut civ = [0u8; 4];
        let mut siv = [0u8; 4];
        ck.copy_from_slice(&key_block[0..32]);
        sk.copy_from_slice(&key_block[32..64]);
        civ.copy_from_slice(&key_block[64..68]);
        siv.copy_from_slice(&key_block[68..72]);
        (AeadState::new_256(&ck, civ), AeadState::new_256(&sk, siv))
    } else {
        let mut ck = [0u8; 16];
        let mut sk = [0u8; 16];
        let mut civ = [0u8; 4];
        let mut siv = [0u8; 4];
        ck.copy_from_slice(&key_block[0..16]);
        sk.copy_from_slice(&key_block[16..32]);
        civ.copy_from_slice(&key_block[32..36]);
        siv.copy_from_slice(&key_block[36..40]);
        (AeadState::new_128(&ck, civ), AeadState::new_128(&sk, siv))
    };

    // 6. Build Client Finished (and hash it BEFORE reading Server Finished)
    let mut client_verify = [0u8; 12];
    prf(sha384, &master_secret, b"client finished", &hs_hash[..hs_hash_len], &[], &mut client_verify);
    let mut fin_msg = [0u8; 16];
    fin_msg[0] = HS_FINISHED;
    fin_msg[3] = 12;
    fin_msg[4..16].copy_from_slice(&client_verify);
    transcript.update(&fin_msg);

    // Send ClientKeyExchange + ChangeCipherSpec + Encrypted Finished in one flight
    let mut client_seq: u64 = 0;
    let ccs = [REC_CCS, 0x03, 0x03, 0, 1, 1];
    let fin_rec_len = client_aead
        .seal_record(client_seq, REC_HANDSHAKE, &fin_msg, tx_buf)
        .ok_or(Tls12Error::Handshake)?;
    client_seq += 1;

    stream.write_all(&cke).map_err(|_| Tls12Error::Io)?;
    stream.write_all(&ccs).map_err(|_| Tls12Error::Io)?;
    stream.write_all(&tx_buf[..fin_rec_len]).map_err(|_| Tls12Error::Io)?;
    stream.flush().map_err(|_| Tls12Error::Io)?;

    // 7. Read Server ChangeCipherSpec + Server Finished
    let (ctype, rlen) = read_record(&mut stream, rx_buf, false)?.ok_or(Tls12Error::Io)?;
    if ctype != REC_CCS || rlen != 1 || rx_buf[0] != 1 {
        return Err(Tls12Error::Handshake);
    }

    let mut server_seq: u64 = 0;
    let (ctype, rlen) = read_record(&mut stream, rx_buf, false)?.ok_or(Tls12Error::Io)?;
    if ctype != REC_HANDSHAKE {
        return Err(Tls12Error::Handshake);
    }
    let plain = server_aead
        .open_in_place(server_seq, REC_HANDSHAKE, &mut rx_buf[..rlen])
        .ok_or(Tls12Error::BadSignature)?;
    server_seq += 1;

    if plain.len() != 16 || plain[0] != HS_FINISHED || plain[1] != 0 || plain[2] != 0 || plain[3] != 12 {
        return Err(Tls12Error::Handshake);
    }
    let mut srv_hash = [0u8; 48];
    let srv_hash_len = transcript.digest(sha384, &mut srv_hash);
    let mut expected_server_verify = [0u8; 12];
    prf(
        sha384,
        &master_secret,
        b"server finished",
        &srv_hash[..srv_hash_len],
        &[],
        &mut expected_server_verify,
    );
    if !ct_eq(&plain[4..16], &expected_server_verify) {
        return Err(Tls12Error::BadSignature);
    }

    // 8. Send HTTP request as encrypted ApplicationData record(s)
    let max_chunk = (tx_buf.len() - 5 - GCM_OVERHEAD).min(MAX_PLAINTEXT);
    let mut off = 0usize;
    while off < request.len() {
        let take = (request.len() - off).min(max_chunk);
        let rlen = client_aead
            .seal_record(client_seq, REC_APPDATA, &request[off..off + take], tx_buf)
            .ok_or(Tls12Error::Io)?;
        client_seq = client_seq.checked_add(1).ok_or(Tls12Error::Io)?;
        stream.write_all(&tx_buf[..rlen]).map_err(|_| Tls12Error::Io)?;
        off += take;
    }
    stream.flush().map_err(|_| Tls12Error::Io)?;

    // 9. Read encrypted ApplicationData records until close_notify, EOF, or `out` full
    let mut len = 0usize;
    let mut cut = false;
    while len < out.len() {
        let rec = match read_record::<_, V::Error>(&mut stream, rx_buf, true) {
            Ok(Some(r)) => r,
            Ok(None) => break,
            Err(e) => {
                // Some servers drop TCP right after Connection: close without close_notify.
                if len > 0 {
                    break;
                }
                return Err(e);
            }
        };
        let (ctype, rlen) = rec;
        let plain = match server_aead.open_in_place(server_seq, ctype, &mut rx_buf[..rlen]) {
            Some(p) => p,
            None => return Err(Tls12Error::Io),
        };
        server_seq = server_seq.checked_add(1).ok_or(Tls12Error::Io)?;
        match ctype {
            REC_APPDATA => {
                let take = plain.len().min(out.len() - len);
                out[len..len + take].copy_from_slice(&plain[..take]);
                len += take;
                if take < plain.len() {
                    cut = true;
                    break;
                }
            }
            REC_ALERT => {
                // close_notify (1, 0) ends the stream cleanly; fatal alert fails if no body yet.
                if plain.len() == 2 && plain[1] == 0 {
                    break;
                }
                if len > 0 {
                    break;
                }
                return Err(Tls12Error::Io);
            }
            _ => {
                // Refuse post-handshake renegotiation or unexpected record types.
                return Err(Tls12Error::Handshake);
            }
        }
    }
    if len >= out.len() {
        cut = true;
    }

    // Best-effort encrypted close_notify
    if let Some(rlen) = client_aead.seal_record(client_seq, REC_ALERT, &[1, 0], tx_buf) {
        let _ = stream.write_all(&tx_buf[..rlen]);
        let _ = stream.flush();
    }

    Ok((len, cut))
}
