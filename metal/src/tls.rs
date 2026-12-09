//! tls — bare-metal TLS 1.3 with hardware entropy and X.509 chain verification.
//! Pure safe `no_std` Rust: zero `unsafe`, zero heap. Uses blocking `embedded-tls`
//! (`TLS_AES_128_GCM_SHA256`) over a smoltcp TCP adapter, backed by CPU `RDRAND`
//! (from `hands.rs`), CMOS RTC Unix seconds (for certificate validity), and our
//! compact static Root CA table (`roots.rs`: ECDSA P-256/P-384 and RSA up to 4096 bits,
//! RSA arithmetic in `rsa.rs`).


use embedded_io::{ErrorType, Read, Write};
use embedded_tls::blocking::{
    Aes128GcmSha256, CertificateEntryRef, CertificateRef, CertificateVerifyRef, CryptoProvider,
    TlsConfig, TlsConnection, TlsContext, TlsError, TlsVerifier,
};
use embedded_tls::SignatureScheme;
use p256::ecdsa::signature::hazmat::PrehashVerifier as _;
use rand_core::{CryptoRng, CryptoRngCore, Error as RandError, RngCore};
use sha2::{Digest, Sha256, Sha384};

use crate::hands;
use crate::roots::{self, ROOTS};
use crate::rsa;
use crate::tls12::{self, AuthKind, Tls12Error, Tls12Verifier};

pub const TLS_RX: usize = 16_640;
pub const TLS_TX: usize = 4_096;

/// Why a TLS crossing could not complete, in honest terms.
#[derive(Clone, Copy, PartialEq, Eq)]
pub enum TlsFault {
    NoEntropy,
    NoClock,
    CertExpired,
    CertName,
    CertRsa,
    CertUntrusted,
    BadSignature,
    Downgrade,
    Handshake,
    Io,
}

impl TlsFault {
    pub fn tag(self) -> &'static str {
        match self {
            TlsFault::NoEntropy => "tls-no-entropy",
            TlsFault::NoClock => "tls-no-clock",
            TlsFault::CertExpired => "tls-cert-expired",
            TlsFault::CertName => "tls-cert-name",
            TlsFault::CertRsa => "tls-rsa-unheld",
            TlsFault::CertUntrusted => "tls-untrusted",
            TlsFault::BadSignature => "tls-bad-signature",
            TlsFault::Downgrade => "tls-downgrade",
            TlsFault::Handshake => "tls-handshake",
            TlsFault::Io => "tls-io",
        }
    }
    pub fn why(self) -> &'static str {
        match self {
            TlsFault::NoEntropy => "this processor offers no RDRAND, and TLS is never keyed from guessable numbers",
            TlsFault::NoClock => "the machine clock gave no sensible date, so certificate dates cannot be checked",
            TlsFault::CertExpired => "the certificate is outside its valid dates by this machine's clock",
            TlsFault::CertName => "the certificate is not for this host",
            TlsFault::CertRsa => "the chain uses an RSA form this substrate does not hold (over 4096 bits, or a PSS-signed certificate)",
            TlsFault::CertUntrusted => "the chain does not reach a root this substrate trusts",
            TlsFault::BadSignature => "the server could not prove it holds the certificate's key",
            TlsFault::Downgrade => "the server signalled a TLS 1.3 downgrade on a TLS 1.2 handshake",
            TlsFault::Handshake => "the TLS handshake did not complete",
            TlsFault::Io => "the connection broke inside the TLS crossing",
        }
    }
}

/// Hardware RNG backed strictly by CPU RDRAND. Never falls back to RDTSC or a software PRNG.
struct RdrandRng {
    failed: bool,
}

impl RdrandRng {
    fn new() -> Self {
        RdrandRng { failed: false }
    }
}

impl RngCore for RdrandRng {
    fn next_u32(&mut self) -> u32 {
        self.next_u64() as u32
    }

    fn next_u64(&mut self) -> u64 {
        match hands::rdrand_u64() {
            Some(v) => v,
            None => {
                self.failed = true;
                0
            }
        }
    }

    fn fill_bytes(&mut self, dest: &mut [u8]) {
        let mut i = 0;
        while i < dest.len() {
            let v = self.next_u64().to_le_bytes();
            let take = (dest.len() - i).min(8);
            dest[i..i + take].copy_from_slice(&v[..take]);
            i += take;
        }
    }

    fn try_fill_bytes(&mut self, dest: &mut [u8]) -> Result<(), RandError> {
        self.fill_bytes(dest);
        if self.failed {
            Err(RandError::from(core::num::NonZeroU32::new(1).unwrap()))
        } else {
            Ok(())
        }
    }
}

impl CryptoRng for RdrandRng {}

// ---- minimal safe DER ASN.1 + X.509 parser (zero allocation, unlimited SANs) ----

const OID_EC_PUBKEY: &[u8] = &[0x06, 0x07, 0x2a, 0x86, 0x48, 0xce, 0x3d, 0x02, 0x01];
const OID_P256: &[u8] = &[0x06, 0x08, 0x2a, 0x86, 0x48, 0xce, 0x3d, 0x03, 0x01, 0x07];
const OID_P384: &[u8] = &[0x06, 0x05, 0x2b, 0x81, 0x04, 0x00, 0x22];
const OID_ECDSA_SHA256: &[u8] = &[0x06, 0x08, 0x2a, 0x86, 0x48, 0xce, 0x3d, 0x04, 0x03, 0x02];
const OID_ECDSA_SHA384: &[u8] = &[0x06, 0x08, 0x2a, 0x86, 0x48, 0xce, 0x3d, 0x04, 0x03, 0x03];
const OID_RSA_PREFIX: &[u8] = &[0x06, 0x09, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01];
const OID_RSA_SHA256: &[u8] = &[0x06, 0x09, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01, 0x0b];
const OID_RSA_SHA384: &[u8] = &[0x06, 0x09, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01, 0x0c];
const OID_RSA_SHA512: &[u8] = &[0x06, 0x09, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01, 0x0d];
const OID_RSA_ENCRYPTION: &[u8] = &[0x06, 0x09, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01, 0x01];
const OID_CN: &[u8] = &[0x06, 0x03, 0x55, 0x04, 0x03];
const OID_SAN: &[u8] = &[0x06, 0x03, 0x55, 0x1d, 0x11];
const OID_BASIC_CONSTRAINTS: &[u8] = &[0x06, 0x03, 0x55, 0x1d, 0x13];

/// Reads one DER TLV: returns `(tag, full_tlv_bytes, value_bytes, remaining_bytes)`.
fn read_tlv(buf: &[u8]) -> Option<(u8, &[u8], &[u8], &[u8])> {
    let &tag = buf.first()?;
    let &first = buf.get(1)?;
    let (hdr_len, val_len) = if first < 0x80 {
        (2usize, first as usize)
    } else {
        let count = (first & 0x7f) as usize;
        if count == 0 || count > 4 || buf.len() < 2 + count {
            return None;
        }
        let mut len = 0usize;
        for &b in &buf[2..2 + count] {
            len = (len << 8) | (b as usize);
        }
        (2 + count, len)
    };
    let end = hdr_len.checked_add(val_len)?;
    if end > buf.len() {
        return None;
    }
    Some((tag, &buf[..end], &buf[hdr_len..end], &buf[end..]))
}

fn digits2(b: &[u8]) -> Option<u8> {
    let a = *b.first()?;
    let c = *b.get(1)?;
    if !a.is_ascii_digit() || !c.is_ascii_digit() {
        return None;
    }
    Some((a - b'0') * 10 + (c - b'0'))
}

fn parse_asn1_time(tag: u8, v: &[u8]) -> Option<u64> {
    match tag {
        0x17 => {
            // UTCTime: YYMMDDHHMMSSZ
            if v.len() < 13 || v[12] != b'Z' {
                return None;
            }
            let yy = digits2(&v[0..2])? as i32;
            let year = if yy >= 50 { 1900 + yy } else { 2000 + yy };
            hands::civil_to_unix(
                year,
                digits2(&v[2..4])?,
                digits2(&v[4..6])?,
                digits2(&v[6..8])?,
                digits2(&v[8..10])?,
                digits2(&v[10..12])?,
            )
        }
        0x18 => {
            // GeneralizedTime: YYYYMMDDHHMMSSZ
            if v.len() < 15 || v[14] != b'Z' {
                return None;
            }
            let cc = digits2(&v[0..2])? as i32;
            let yy = digits2(&v[2..4])? as i32;
            hands::civil_to_unix(
                cc * 100 + yy,
                digits2(&v[4..6])?,
                digits2(&v[6..8])?,
                digits2(&v[8..10])?,
                digits2(&v[10..12])?,
                digits2(&v[12..14])?,
            )
        }
        _ => None,
    }
}

/// RFC 6125 DNS name match (case-insensitive ASCII; single-label leftmost wildcard `*.example.com`).
fn dns_match(pattern: &str, host: &str) -> bool {
    let pattern = pattern.trim_end_matches('.');
    let host = host.trim_end_matches('.');
    if pattern.is_empty() || host.is_empty() {
        return false;
    }
    if pattern.eq_ignore_ascii_case(host) {
        return true;
    }
    if let Some(suffix) = pattern.strip_prefix("*.") {
        // Must have at least one dot in suffix (refuse `*` or `*.com`)
        if !suffix.contains('.') {
            return false;
        }
        if let Some(dot) = host.find('.') {
            let label = &host[..dot];
            let rest = &host[dot + 1..];
            return !label.is_empty() && rest.eq_ignore_ascii_case(suffix);
        }
    }
    false
}

#[derive(Clone, Copy, PartialEq, Eq)]
enum SigAlg {
    EcdsaSha256,
    EcdsaSha384,
    RsaPkcs1(rsa::Hash),
    /// RSA in a form not held (RSASSA-PSS certificate signatures, SHA-1, ...).
    RsaUnheld,
    Other,
}

#[derive(Clone, Copy, PartialEq, Eq)]
enum KeyKind<'a> {
    P256(&'a [u8]),
    P384(&'a [u8]),
    Rsa(rsa::Key<'a>),
    /// An RSA key this substrate does not hold (over 4096 bits, even modulus, huge exponent).
    RsaUnheld,
    Other,
}

struct ParsedCert<'a> {
    tbs: &'a [u8],
    sig_alg: SigAlg,
    sig: &'a [u8],
    issuer: &'a [u8],
    subject: &'a [u8],
    not_before: u64,
    not_after: u64,
    key: KeyKind<'a>,
    is_ca: bool,
    san_present: bool,
    san_matched: bool,
    cn_matched: bool,
}

fn parse_sig_alg(seq_val: &[u8]) -> SigAlg {
    let Some((0x06, oid_tlv, _, _)) = read_tlv(seq_val) else {
        return SigAlg::Other;
    };
    if oid_tlv == OID_ECDSA_SHA256 {
        SigAlg::EcdsaSha256
    } else if oid_tlv == OID_ECDSA_SHA384 {
        SigAlg::EcdsaSha384
    } else if oid_tlv == OID_RSA_SHA256 {
        SigAlg::RsaPkcs1(rsa::Hash::Sha256)
    } else if oid_tlv == OID_RSA_SHA384 {
        SigAlg::RsaPkcs1(rsa::Hash::Sha384)
    } else if oid_tlv == OID_RSA_SHA512 {
        SigAlg::RsaPkcs1(rsa::Hash::Sha512)
    } else if oid_tlv.starts_with(OID_RSA_PREFIX) {
        SigAlg::RsaUnheld
    } else {
        SigAlg::Other
    }
}

fn parse_spki(spki_val: &[u8]) -> Option<KeyKind<'_>> {
    let (0x30, _, alg_val, rest) = read_tlv(spki_val)? else {
        return None;
    };
    let (0x03, _, bits, _) = read_tlv(rest)? else {
        return None;
    };
    if bits.len() < 2 || bits[0] != 0 {
        return None;
    }
    let key_bytes = &bits[1..];
    let (0x06, alg_oid, _, alg_rest) = read_tlv(alg_val)? else {
        return Some(KeyKind::Other);
    };
    if alg_oid == OID_EC_PUBKEY {
        let (_, curve_tlv, _, _) = read_tlv(alg_rest)?;
        if curve_tlv == OID_P256 && key_bytes.len() == 65 && key_bytes[0] == 0x04 {
            return Some(KeyKind::P256(key_bytes));
        }
        if curve_tlv == OID_P384 && key_bytes.len() == 97 && key_bytes[0] == 0x04 {
            return Some(KeyKind::P384(key_bytes));
        }
        return Some(KeyKind::Other);
    }
    if alg_oid == OID_RSA_ENCRYPTION {
        // RSAPublicKey ::= SEQUENCE { modulus INTEGER, publicExponent INTEGER }
        let Some((0x30, _, seq, _)) = read_tlv(key_bytes) else {
            return Some(KeyKind::RsaUnheld);
        };
        let Some((0x02, _, n, erest)) = read_tlv(seq) else {
            return Some(KeyKind::RsaUnheld);
        };
        let Some((0x02, _, e, _)) = read_tlv(erest) else {
            return Some(KeyKind::RsaUnheld);
        };
        let key = rsa::Key { n, e };
        return Some(if key.size().is_some() { KeyKind::Rsa(key) } else { KeyKind::RsaUnheld });
    }
    if alg_oid.starts_with(OID_RSA_PREFIX) {
        return Some(KeyKind::RsaUnheld);
    }
    Some(KeyKind::Other)
}

fn subject_cn_matches(subject_val: &[u8], host: &str) -> bool {
    let mut r = subject_val;
    while let Some((0x31, _, rdn, rest)) = read_tlv(r) {
        r = rest;
        let mut a = rdn;
        while let Some((0x30, _, atv, arest)) = read_tlv(a) {
            a = arest;
            if let Some((0x06, oid, _, vrest)) = read_tlv(atv) {
                if oid == OID_CN {
                    if let Some((_, _, vbytes, _)) = read_tlv(vrest) {
                        if let Ok(cn) = core::str::from_utf8(vbytes) {
                            if dns_match(cn, host) {
                                return true;
                            }
                        }
                    }
                }
            }
        }
    }
    false
}

fn parse_cert<'a>(der: &'a [u8], host: Option<&str>) -> Option<ParsedCert<'a>> {
    let (0x30, _, cert_val, _) = read_tlv(der)? else {
        return None;
    };
    let (0x30, tbs_full, mut p, rest) = read_tlv(cert_val)? else {
        return None;
    };
    let (0x30, _, sig_alg_val, rest) = read_tlv(rest)? else {
        return None;
    };
    let (0x03, _, sig_bits, _) = read_tlv(rest)? else {
        return None;
    };
    if sig_bits.len() < 2 || sig_bits[0] != 0 {
        return None;
    }
    let sig_alg = parse_sig_alg(sig_alg_val);
    let sig = &sig_bits[1..];

    // Optional [0] version
    if p.first() == Some(&0xA0) {
        let (_, _, _, next) = read_tlv(p)?;
        p = next;
    }
    // serialNumber
    let (0x02, _, _, next) = read_tlv(p)? else {
        return None;
    };
    p = next;
    // tbs.signature
    let (0x30, _, _, next) = read_tlv(p)? else {
        return None;
    };
    p = next;
    // issuer
    let (0x30, issuer, _, next) = read_tlv(p)? else {
        return None;
    };
    p = next;
    // validity
    let (0x30, _, val_body, next) = read_tlv(p)? else {
        return None;
    };
    p = next;
    let (t1, _, v1, vrest) = read_tlv(val_body)?;
    let (t2, _, v2, _) = read_tlv(vrest)?;
    let not_before = parse_asn1_time(t1, v1)?;
    let not_after = parse_asn1_time(t2, v2)?;
    // subject
    let (0x30, subject, subj_val, next) = read_tlv(p)? else {
        return None;
    };
    p = next;
    let cn_matched = match host {
        Some(h) => subject_cn_matches(subj_val, h),
        None => false,
    };
    // subjectPublicKeyInfo
    let (0x30, _, spki_val, next) = read_tlv(p)? else {
        return None;
    };
    p = next;
    let key = parse_spki(spki_val)?;

    // Walk remaining optional tagged fields looking for [3] extensions
    let mut is_ca = false;
    let mut san_present = false;
    let mut san_matched = false;
    while !p.is_empty() {
        let (tag, _, val, next) = read_tlv(p)?;
        p = next;
        if tag == 0xA3 {
            if let Some((0x30, _, mut exts, _)) = read_tlv(val) {
                while !exts.is_empty() {
                    let Some((0x30, _, ext, erest)) = read_tlv(exts) else {
                        break;
                    };
                    exts = erest;
                    let Some((0x06, oid, _, mut er)) = read_tlv(ext) else {
                        continue;
                    };
                    if er.first() == Some(&0x01) {
                        // optional critical BOOLEAN
                        if let Some((_, _, _, after_crit)) = read_tlv(er) {
                            er = after_crit;
                        }
                    }
                    let Some((0x04, _, octets, _)) = read_tlv(er) else {
                        continue;
                    };
                    if oid == OID_BASIC_CONSTRAINTS {
                        if let Some((0x30, _, bc, _)) = read_tlv(octets) {
                            if let Some((0x01, _, bv, _)) = read_tlv(bc) {
                                if bv.first().copied().unwrap_or(0) != 0 {
                                    is_ca = true;
                                }
                            }
                        }
                    } else if oid == OID_SAN {
                        if let Some((0x30, _, mut names, _)) = read_tlv(octets) {
                            while !names.is_empty() {
                                let Some((ntag, _, nval, nrest)) = read_tlv(names) else {
                                    break;
                                };
                                names = nrest;
                                if ntag == 0x82 {
                                    san_present = true;
                                    if let Some(h) = host {
                                        if let Ok(s) = core::str::from_utf8(nval) {
                                            if dns_match(s, h) {
                                                san_matched = true;
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    Some(ParsedCert {
        tbs: tbs_full,
        sig_alg,
        sig,
        issuer,
        subject,
        not_before,
        not_after,
        key,
        is_ca,
        san_present,
        san_matched,
        cn_matched,
    })
}

/// Verifies one signature over `msg` (hashed here) with any key kind this substrate holds.
fn verify_sig(key: KeyKind<'_>, sig_alg: SigAlg, msg: &[u8], sig: &[u8]) -> bool {
    match (key, sig_alg) {
        (KeyKind::Rsa(k), SigAlg::RsaPkcs1(h)) => rsa::pkcs1_verify(k, h, msg, sig),
        (KeyKind::P256(_) | KeyKind::P384(_), SigAlg::EcdsaSha256 | SigAlg::EcdsaSha384) => {
            verify_ecdsa_der(key, sig_alg, msg, sig)
        }
        _ => false,
    }
}

fn verify_ecdsa_der(key: KeyKind<'_>, sig_alg: SigAlg, msg: &[u8], sig_der: &[u8]) -> bool {
    let hash_256 = || Sha256::digest(msg);
    let hash_384 = || Sha384::digest(msg);
    match (key, sig_alg) {
        (KeyKind::P256(k), SigAlg::EcdsaSha256) => {
            let Ok(vk) = p256::ecdsa::VerifyingKey::from_sec1_bytes(k) else {
                return false;
            };
            let Ok(sig) = p256::ecdsa::Signature::from_der(sig_der) else {
                return false;
            };
            vk.verify_prehash(&hash_256(), &sig).is_ok()
        }
        (KeyKind::P256(k), SigAlg::EcdsaSha384) => {
            let Ok(vk) = p256::ecdsa::VerifyingKey::from_sec1_bytes(k) else {
                return false;
            };
            let Ok(sig) = p256::ecdsa::Signature::from_der(sig_der) else {
                return false;
            };
            vk.verify_prehash(&hash_384()[..32], &sig).is_ok()
        }
        (KeyKind::P384(k), SigAlg::EcdsaSha384) => {
            let Ok(vk) = p384::ecdsa::VerifyingKey::from_sec1_bytes(k) else {
                return false;
            };
            let Ok(sig) = p384::ecdsa::Signature::from_der(sig_der) else {
                return false;
            };
            vk.verify_prehash(&hash_384(), &sig).is_ok()
        }
        (KeyKind::P384(k), SigAlg::EcdsaSha256) => {
            let Ok(vk) = p384::ecdsa::VerifyingKey::from_sec1_bytes(k) else {
                return false;
            };
            let Ok(sig) = p384::ecdsa::Signature::from_der(sig_der) else {
                return false;
            };
            vk.verify_prehash(&hash_256(), &sig).is_ok()
        }
        _ => false,
    }
}

fn root_key(r: &roots::Root) -> KeyKind<'static> {
    match r.kind {
        roots::P384 => KeyKind::P384(r.key),
        roots::RSA => KeyKind::Rsa(rsa::Key { n: r.key, e: r.e }),
        roots::P256 => KeyKind::P256(r.key),
        _ => KeyKind::Other,
    }
}

/// The leaf's public key, kept from Certificate until CertificateVerify.
#[derive(Clone, Copy, PartialEq, Eq)]
enum LeafKind {
    None,
    P256,
    P384,
    Rsa,
}

// ---- TLS 1.3 verifier + provider ----

struct RootsVerifier {
    host: [u8; 128],
    host_len: usize,
    now: u64,
    leaf_key: [u8; rsa::MAX_BYTES + 1],
    leaf_key_len: usize,
    leaf_e: [u8; 8],
    leaf_e_len: usize,
    leaf_kind: LeafKind,
    transcript: Option<Sha256>,
    fault: Option<TlsFault>,
}

impl RootsVerifier {
    fn new(now: u64) -> Self {
        RootsVerifier {
            host: [0; 128],
            host_len: 0,
            now,
            leaf_key: [0; rsa::MAX_BYTES + 1],
            leaf_key_len: 0,
            leaf_e: [0; 8],
            leaf_e_len: 0,
            leaf_kind: LeafKind::None,
            transcript: None,
            fault: None,
        }
    }

    fn host_str(&self) -> &str {
        core::str::from_utf8(&self.host[..self.host_len]).unwrap_or("")
    }

    fn fail(&mut self, f: TlsFault) -> TlsError {
        self.fault = Some(f);
        TlsError::InvalidCertificate
    }

    fn set_host(&mut self, hostname: &str) -> bool {
        let b = hostname.as_bytes();
        if b.len() > self.host.len() {
            return false;
        }
        self.host[..b.len()].copy_from_slice(b);
        self.host_len = b.len();
        true
    }

    /// Shared X.509 chain verification for both TLS 1.3 and TLS 1.2.
    fn verify_der_chain(&mut self, ders: &[&[u8]]) -> Result<(), TlsFault> {
        let mut parsed: [Option<ParsedCert<'_>>; 16] = [const { None }; 16];
        let mut count = 0usize;
        let host = self.host_str();

        for (idx, &der) in ders.iter().enumerate() {
            if idx >= parsed.len() {
                break;
            }
            let p = match parse_cert(der, if idx == 0 { Some(host) } else { None }) {
                Some(p) => p,
                None => return Err(TlsFault::CertUntrusted),
            };
            parsed[count] = Some(p);
            count += 1;
        }
        if count == 0 {
            return Err(TlsFault::CertUntrusted);
        }

        let leaf = parsed[0].as_ref().unwrap();
        // 1. Leaf hostname check (SAN if present, else CN)
        let name_ok = if leaf.san_present { leaf.san_matched } else { leaf.cn_matched };
        if !name_ok {
            return Err(TlsFault::CertName);
        }
        // 2. Save leaf public key for CertificateVerify (TLS 1.3) or ServerKeyExchange (TLS 1.2)
        match leaf.key {
            KeyKind::P256(k) => {
                self.leaf_key[..65].copy_from_slice(k);
                self.leaf_key_len = 65;
                self.leaf_kind = LeafKind::P256;
            }
            KeyKind::P384(k) => {
                self.leaf_key[..97].copy_from_slice(k);
                self.leaf_key_len = 97;
                self.leaf_kind = LeafKind::P384;
            }
            KeyKind::Rsa(k) => {
                let n = strip_zeros(k.n);
                let e = strip_zeros(k.e);
                if n.len() > rsa::MAX_BYTES || e.len() > 8 {
                    return Err(TlsFault::CertRsa);
                }
                self.leaf_key[..n.len()].copy_from_slice(n);
                self.leaf_key_len = n.len();
                self.leaf_e[..e.len()].copy_from_slice(e);
                self.leaf_e_len = e.len();
                self.leaf_kind = LeafKind::Rsa;
            }
            KeyKind::RsaUnheld => return Err(TlsFault::CertRsa),
            KeyKind::Other => return Err(TlsFault::CertUntrusted),
        }

        // 3. Walk leaf -> intermediate -> trusted root (stopping as soon as a root verifies!)
        let mut cur_idx = 0usize;
        let mut saw_rsa = false;
        let mut trusted = false;
        for _depth in 0..8 {
            let cur = parsed[cur_idx].as_ref().unwrap();
            if self.now < cur.not_before || self.now > cur.not_after {
                return Err(TlsFault::CertExpired);
            }
            if cur.sig_alg == SigAlg::RsaUnheld {
                saw_rsa = true;
            }
            for root in ROOTS {
                if root.subject == cur.issuer
                    && verify_sig(root_key(root), cur.sig_alg, cur.tbs, cur.sig)
                {
                    trusted = true;
                    break;
                }
            }
            if trusted {
                break;
            }
            let mut next_idx = None;
            for j in 1..count {
                if j == cur_idx {
                    continue;
                }
                let cand = parsed[j].as_ref().unwrap();
                if cand.is_ca
                    && cand.subject == cur.issuer
                    && verify_sig(cand.key, cur.sig_alg, cur.tbs, cur.sig)
                {
                    next_idx = Some(j);
                    break;
                }
            }
            match next_idx {
                Some(j) => cur_idx = j,
                None => break,
            }
        }

        if !trusted {
            return Err(if saw_rsa { TlsFault::CertRsa } else { TlsFault::CertUntrusted });
        }
        Ok(())
    }
}

impl Tls12Verifier for RootsVerifier {
    type Error = TlsFault;

    fn verify_cert_chain(&mut self, certs: &[&[u8]]) -> Result<(), TlsFault> {
        self.verify_der_chain(certs)
    }

    fn verify_ske(
        &mut self,
        auth: AuthKind,
        sig_scheme: u16,
        signed_params: &[u8],
        sig: &[u8],
    ) -> Result<(), TlsFault> {
        let ok = match (auth, self.leaf_kind, sig_scheme) {
            (AuthKind::Ecdsa, LeafKind::P256 | LeafKind::P384, 0x0403 | 0x0503) => {
                let key = if self.leaf_kind == LeafKind::P384 {
                    KeyKind::P384(&self.leaf_key[..self.leaf_key_len])
                } else {
                    KeyKind::P256(&self.leaf_key[..self.leaf_key_len])
                };
                let sig_alg = if sig_scheme == 0x0503 {
                    SigAlg::EcdsaSha384
                } else {
                    SigAlg::EcdsaSha256
                };
                verify_ecdsa_der(key, sig_alg, signed_params, sig)
            }
            (AuthKind::Rsa, LeafKind::Rsa, 0x0804 | 0x0805 | 0x0806) => {
                let hash = match sig_scheme {
                    0x0804 => rsa::Hash::Sha256,
                    0x0805 => rsa::Hash::Sha384,
                    _ => rsa::Hash::Sha512,
                };
                let key = rsa::Key {
                    n: &self.leaf_key[..self.leaf_key_len],
                    e: &self.leaf_e[..self.leaf_e_len],
                };
                rsa::pss_verify(key, hash, signed_params, sig)
            }
            (AuthKind::Rsa, LeafKind::Rsa, 0x0401 | 0x0501 | 0x0601) => {
                let hash = match sig_scheme {
                    0x0401 => rsa::Hash::Sha256,
                    0x0501 => rsa::Hash::Sha384,
                    _ => rsa::Hash::Sha512,
                };
                let key = rsa::Key {
                    n: &self.leaf_key[..self.leaf_key_len],
                    e: &self.leaf_e[..self.leaf_e_len],
                };
                rsa::pkcs1_verify(key, hash, signed_params, sig)
            }
            _ => false,
        };
        if ok { Ok(()) } else { Err(TlsFault::BadSignature) }
    }
}

impl TlsVerifier<Aes128GcmSha256> for RootsVerifier {
    fn set_hostname_verification(&mut self, hostname: &str) -> Result<(), TlsError> {
        if self.set_host(hostname) {
            Ok(())
        } else {
            Err(TlsError::InsufficientSpace)
        }
    }

    fn verify_certificate(
        &mut self,
        transcript: &Sha256,
        cert: CertificateRef,
    ) -> Result<(), TlsError> {
        let mut ders: [&[u8]; 16] = [&[]; 16];
        let mut count = 0usize;
        for (idx, entry) in cert.entries.iter().enumerate() {
            if idx >= ders.len() {
                break;
            }
            let CertificateEntryRef::X509(der) = entry else {
                return Err(self.fail(TlsFault::CertUntrusted));
            };
            ders[count] = der;
            count += 1;
        }
        if let Err(f) = self.verify_der_chain(&ders[..count]) {
            return Err(self.fail(f));
        }
        self.transcript = Some(transcript.clone());
        Ok(())
    }

    fn verify_signature(&mut self, verify: CertificateVerifyRef) -> Result<(), TlsError> {
        let Some(hash) = self.transcript.take() else {
            return Err(self.fail(TlsFault::BadSignature));
        };
        let digest = hash.finalize();
        // RFC 8446 §4.4.3: 64 * 0x20 || "TLS 1.3, server CertificateVerify\0" || transcript_hash
        const CTX: &[u8] = b"TLS 1.3, server CertificateVerify\x00";
        let mut msg = [0x20u8; 64 + 34 + 32];
        msg[64..64 + CTX.len()].copy_from_slice(CTX);
        msg[64 + CTX.len()..].copy_from_slice(&digest);

        let ok = match (self.leaf_kind, verify.signature_scheme) {
            (LeafKind::P256 | LeafKind::P384, SignatureScheme::EcdsaSecp256r1Sha256 | SignatureScheme::EcdsaSecp384r1Sha384) => {
                let key = if self.leaf_kind == LeafKind::P384 {
                    KeyKind::P384(&self.leaf_key[..self.leaf_key_len])
                } else {
                    KeyKind::P256(&self.leaf_key[..self.leaf_key_len])
                };
                let sig_alg = if verify.signature_scheme == SignatureScheme::EcdsaSecp384r1Sha384 {
                    SigAlg::EcdsaSha384
                } else {
                    SigAlg::EcdsaSha256
                };
                verify_ecdsa_der(key, sig_alg, &msg, verify.signature)
            }
            // TLS 1.3 servers with RSA keys sign CertificateVerify with RSA-PSS (RFC 8446 4.4.3);
            // PKCS#1 v1.5 there is refused as a bad signature.
            (LeafKind::Rsa, SignatureScheme::RsaPssRsaeSha256 | SignatureScheme::RsaPssRsaeSha384 | SignatureScheme::RsaPssRsaeSha512) => {
                let hash = match verify.signature_scheme {
                    SignatureScheme::RsaPssRsaeSha256 => rsa::Hash::Sha256,
                    SignatureScheme::RsaPssRsaeSha384 => rsa::Hash::Sha384,
                    _ => rsa::Hash::Sha512,
                };
                let key = rsa::Key { n: &self.leaf_key[..self.leaf_key_len], e: &self.leaf_e[..self.leaf_e_len] };
                rsa::pss_verify(key, hash, &msg, verify.signature)
            }
            _ => false,
        };
        if !ok {
            return Err(self.fail(TlsFault::BadSignature));
        }
        Ok(())
    }
}

struct MetalProvider {
    rng: RdrandRng,
    verifier: RootsVerifier,
}

impl CryptoProvider for MetalProvider {
    type CipherSuite = Aes128GcmSha256;
    type Signature = p256::ecdsa::DerSignature;

    fn rng(&mut self) -> impl CryptoRngCore {
        &mut self.rng
    }

    fn verifier(&mut self) -> Result<&mut impl TlsVerifier<Self::CipherSuite>, TlsError> {
        Ok(&mut self.verifier)
    }
}

/// Carries one HTTP/1.1 request and response over TLS 1.3 on top of an already-connected
/// blocking `embedded_io::Read + Write` TCP stream. Returns `(bytes_read, cut_short)`.
pub fn exchange<S>(
    stream: S,
    host: &str,
    request: &[u8],
    out: &mut [u8],
    rx_buf: &mut [u8],
    tx_buf: &mut [u8],
) -> Result<(usize, bool), TlsFault>
where
    S: Read + Write + ErrorType,
{
    if !hands::has_entropy() {
        return Err(TlsFault::NoEntropy);
    }
    let now = hands::unix_time().ok_or(TlsFault::NoClock)?;

    let mut provider = MetalProvider {
        rng: RdrandRng::new(),
        verifier: RootsVerifier::new(now),
    };
    let alpn: [&[u8]; 1] = [b"http/1.1"];
    // RSA schemes join the offer (Stage 3b): verified here by rsa.rs, not by embedded-tls.
    let config = TlsConfig::new().enable_rsa_signatures().with_server_name(host).with_alpn(&alpn);

    let mut tls: TlsConnection<'_, S, Aes128GcmSha256> = TlsConnection::new(stream, rx_buf, tx_buf);
    if let Err(e) = tls.open(TlsContext::new(&config, &mut provider)) {
        if provider.rng.failed {
            return Err(TlsFault::NoEntropy);
        }
        if let Some(f) = provider.verifier.fault {
            return Err(f);
        }
        return Err(match e {
            TlsError::Io(_) | TlsError::IoError => TlsFault::Io,
            _ => TlsFault::Handshake,
        });
    }
    if provider.rng.failed {
        return Err(TlsFault::NoEntropy);
    }

    if tls.write_all(request).is_err() || tls.flush().is_err() {
        return Err(TlsFault::Io);
    }

    let mut len = 0usize;
    let mut cut = false;
    while len < out.len() {
        match tls.read(&mut out[len..]) {
            Ok(0) => break,
            Ok(n) => len += n,
            Err(_) => {
                // Some servers close TCP immediately after Connection: close without close_notify.
                if len > 0 {
                    break;
                }
                return Err(TlsFault::Io);
            }
        }
    }
    if len >= out.len() {
        cut = true;
    }
    let _ = tls.close();
    Ok((len, cut))
}

/// Carries one HTTP/1.1 request and response over TLS 1.2 (Stage 3c fallback) on top of a
/// fresh blocking TCP stream. Shares the same RDRAND entropy, RTC clock, and root table as TLS 1.3.
pub fn exchange_tls12<S>(
    stream: S,
    host: &str,
    request: &[u8],
    out: &mut [u8],
    rx_buf: &mut [u8],
    tx_buf: &mut [u8],
) -> Result<(usize, bool), TlsFault>
where
    S: Read + Write + ErrorType,
{
    if !hands::has_entropy() {
        return Err(TlsFault::NoEntropy);
    }
    let now = hands::unix_time().ok_or(TlsFault::NoClock)?;
    let mut rng = RdrandRng::new();
    let mut verifier = RootsVerifier::new(now);
    if !verifier.set_host(host) {
        return Err(TlsFault::Handshake);
    }
    let r = tls12::exchange(stream, &mut rng, &mut verifier, host, request, out, rx_buf, tx_buf);
    if rng.failed {
        return Err(TlsFault::NoEntropy);
    }
    r.map_err(|e| match e {
        Tls12Error::Rng => TlsFault::NoEntropy,
        Tls12Error::Downgrade => TlsFault::Downgrade,
        Tls12Error::Verifier(f) => f,
        Tls12Error::BadSignature => TlsFault::BadSignature,
        Tls12Error::Handshake => TlsFault::Handshake,
        Tls12Error::Io => TlsFault::Io,
    })
}

/// The number without the leading zero bytes DER puts in front of a set top bit.
fn strip_zeros(b: &[u8]) -> &[u8] {
    let z = b.iter().take_while(|&&x| x == 0).count();
    &b[z..]
}
