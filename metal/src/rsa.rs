//! rsa — RSA signature verification for TLS 1.3 certificate chains, with no heap.
//! Pure safe `no_std` Rust (unit-tested on the host). Verify-only: public keys and public
//! signatures, nothing secret, so constant-time arithmetic is not needed here.
//!   `pkcs1_verify`  EMSA-PKCS1-v1_5 (RFC 8017 §8.2.2): what certificates are signed with.
//!   `pss_verify`    EMSA-PSS, MGF1 with the same hash, salt = hash length (RFC 8446 §4.2.3):
//!                   what a TLS 1.3 server signs its CertificateVerify with.
//! Moduli up to 4096 bits; anything larger is refused, not guessed at.

use crypto_bigint::modular::runtime_mod::{DynResidue, DynResidueParams};
use crypto_bigint::{U4096, U64};
use sha2::{Digest, Sha256, Sha384, Sha512};

/// The largest modulus held, in bytes (4096 bits).
pub const MAX_BYTES: usize = 512;

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Hash {
    Sha256,
    Sha384,
    Sha512,
}

impl Hash {
    pub fn len(self) -> usize {
        match self {
            Hash::Sha256 => 32,
            Hash::Sha384 => 48,
            Hash::Sha512 => 64,
        }
    }

    /// Hashes the parts in order into `out`; returns the digest length.
    fn digest_parts(self, parts: &[&[u8]], out: &mut [u8; 64]) -> usize {
        match self {
            Hash::Sha256 => {
                let mut h = Sha256::new();
                for p in parts {
                    h.update(p);
                }
                out[..32].copy_from_slice(&h.finalize());
            }
            Hash::Sha384 => {
                let mut h = Sha384::new();
                for p in parts {
                    h.update(p);
                }
                out[..48].copy_from_slice(&h.finalize());
            }
            Hash::Sha512 => {
                let mut h = Sha512::new();
                for p in parts {
                    h.update(p);
                }
                out[..64].copy_from_slice(&h.finalize());
            }
        }
        self.len()
    }

    /// The DER DigestInfo prefix PKCS#1 v1.5 puts before the digest (RFC 8017 §9.2 note 1).
    fn digest_info_prefix(self) -> &'static [u8] {
        match self {
            Hash::Sha256 => &[0x30, 0x31, 0x30, 0x0d, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x01, 0x05, 0x00, 0x04, 0x20],
            Hash::Sha384 => &[0x30, 0x41, 0x30, 0x0d, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x02, 0x05, 0x00, 0x04, 0x30],
            Hash::Sha512 => &[0x30, 0x51, 0x30, 0x0d, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x03, 0x05, 0x00, 0x04, 0x40],
        }
    }
}

/// An RSA public key, borrowed from a certificate or the root table. Leading zero bytes of
/// both numbers are allowed (DER INTEGERs carry one when the top bit is set).
#[derive(Clone, Copy, PartialEq, Eq)]
pub struct Key<'a> {
    pub n: &'a [u8],
    pub e: &'a [u8],
}

fn strip(b: &[u8]) -> &[u8] {
    let z = b.iter().take_while(|&&x| x == 0).count();
    &b[z..]
}

impl Key<'_> {
    /// The modulus length in bytes (k in RFC 8017), or None when it is not a key we hold.
    pub fn size(&self) -> Option<usize> {
        let n = strip(self.n);
        let e = strip(self.e);
        if n.is_empty() || n.len() > MAX_BYTES || n[n.len() - 1] & 1 == 0 {
            return None;
        }
        if e.is_empty() || e.len() > 8 {
            return None;
        }
        Some(n.len())
    }

    /// The modulus length in bits.
    fn bits(&self) -> usize {
        let n = strip(self.n);
        n.len() * 8 - n[0].leading_zeros() as usize
    }
}

fn to_u4096(b: &[u8]) -> U4096 {
    let mut buf = [0u8; MAX_BYTES];
    buf[MAX_BYTES - b.len()..].copy_from_slice(b);
    U4096::from_be_slice(&buf)
}

/// RSAVP1: m = s^e mod n, written big-endian into `out[..k]`. False when the key is not held
/// or the signature is not a number below n of the right length.
pub fn public(key: Key<'_>, sig: &[u8], out: &mut [u8; MAX_BYTES]) -> Option<usize> {
    let k = key.size()?;
    if sig.len() != k {
        return None;
    }
    let n = to_u4096(strip(key.n));
    let s = to_u4096(sig);
    if s >= n {
        return None;
    }
    let e_bytes = strip(key.e);
    let mut e8 = [0u8; 8];
    e8[8 - e_bytes.len()..].copy_from_slice(e_bytes);
    let e = U64::from_be_slice(&e8);
    let e_bits = 64 - u64::from_be_bytes(e8).leading_zeros() as usize;

    let params = DynResidueParams::new(&n);
    let m = DynResidue::new(&s, params).pow_bounded_exp(&e, e_bits).retrieve();

    // Limbs are little-endian u64 words; write the number big-endian.
    let words = m.as_words();
    let mut full = [0u8; MAX_BYTES];
    for (i, w) in words.iter().enumerate() {
        let at = MAX_BYTES - (i + 1) * 8;
        full[at..at + 8].copy_from_slice(&(*w as u64).to_be_bytes());
    }
    out[..k].copy_from_slice(&full[MAX_BYTES - k..]);
    Some(k)
}

/// RSASSA-PKCS1-v1_5 verification of `msg` (the whole signed bytes; hashed here).
pub fn pkcs1_verify(key: Key<'_>, hash: Hash, msg: &[u8], sig: &[u8]) -> bool {
    let mut em = [0u8; MAX_BYTES];
    let Some(k) = public(key, sig, &mut em) else {
        return false;
    };
    let mut d = [0u8; 64];
    let dl = hash.digest_parts(&[msg], &mut d);
    let prefix = hash.digest_info_prefix();
    let t_len = prefix.len() + dl;
    if k < t_len + 11 {
        return false;
    }
    // 0x00 0x01 FF..FF 0x00 DigestInfo
    let ps_end = k - t_len - 1;
    em[0] == 0x00
        && em[1] == 0x01
        && em[2..ps_end].iter().all(|&b| b == 0xFF)
        && em[ps_end] == 0x00
        && &em[ps_end + 1..ps_end + 1 + prefix.len()] == prefix
        && em[k - dl..k] == d[..dl]
}

/// RSASSA-PSS verification of `msg` (hashed here), MGF1 with the same hash, salt length equal
/// to the hash length, as TLS 1.3 requires for rsa_pss_rsae_* signatures.
pub fn pss_verify(key: Key<'_>, hash: Hash, msg: &[u8], sig: &[u8]) -> bool {
    let mut full = [0u8; MAX_BYTES];
    let Some(k) = public(key, sig, &mut full) else {
        return false;
    };
    let h_len = hash.len();
    let s_len = h_len;
    let em_bits = key.bits() - 1;
    let em_len = (em_bits + 7) / 8;
    // EM is the low em_len bytes of the k-byte result; any extra top byte must be zero.
    if k < em_len || full[..k - em_len].iter().any(|&b| b != 0) {
        return false;
    }
    let em = &full[k - em_len..k];
    if em_len < h_len + s_len + 2 || em[em_len - 1] != 0xBC {
        return false;
    }
    let db_len = em_len - h_len - 1;
    let (masked_db, rest) = em.split_at(db_len);
    let h = &rest[..h_len];
    let top_bits = 8 * em_len - em_bits;
    if top_bits > 0 && masked_db[0] & (0xFFu8 << (8 - top_bits)) != 0 {
        return false;
    }

    // DB = maskedDB xor MGF1(H, db_len)
    let mut db = [0u8; MAX_BYTES];
    db[..db_len].copy_from_slice(masked_db);
    let mut counter = 0u32;
    let mut at = 0;
    while at < db_len {
        let mut block = [0u8; 64];
        let c = counter.to_be_bytes();
        hash.digest_parts(&[h, &c], &mut block);
        for (i, b) in block[..h_len].iter().enumerate() {
            if at + i < db_len {
                db[at + i] ^= b;
            }
        }
        at += h_len;
        counter += 1;
    }
    if top_bits > 0 {
        db[0] &= 0xFFu8 >> top_bits;
    }
    // DB = PS (zeros) || 0x01 || salt
    let ps_len = db_len - s_len - 1;
    if db[..ps_len].iter().any(|&b| b != 0) || db[ps_len] != 0x01 {
        return false;
    }
    let salt = &db[db_len - s_len..db_len];

    // H' = Hash(0x00 * 8 || mHash || salt)
    let mut m_hash = [0u8; 64];
    hash.digest_parts(&[msg], &mut m_hash);
    let mut h2 = [0u8; 64];
    hash.digest_parts(&[&[0u8; 8], &m_hash[..h_len], salt], &mut h2);
    h2[..h_len] == *h
}
