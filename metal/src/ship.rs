//! ship — version-1 native ship rules (docs/HARBOUR-NATIVE-AGREEMENT.md).
//! Pure `no_std` Rust: zero `unsafe`, zero heap, zero hardware. It validates a package
//! against its kept hash, admits it to a grant, builds the 120-byte call record and checks
//! what a module returned. Refusal names match substrate/Native.cs word for word.
//! Entering native code is not here: that is the reviewed hand in native.rs.

use sha2::{Digest, Sha256};

pub const HEADER: usize = 64;
pub const CALL: usize = 120;
pub const START: u32 = 1;
pub const STEP: u32 = 2;
pub const STOP: u32 = 3;

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct Header {
    pub payload_len: u64,
    pub entry: u64,
    pub scratch: u64,
    pub stack: u64,
}

/// What an environment grants one instance.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct Grant {
    pub scratch: u64,
    pub stack: u64,
    pub code: u64,
}

pub fn sha256(bytes: &[u8]) -> [u8; 32] {
    let mut h = Sha256::new();
    h.update(bytes);
    h.finalize().into()
}

/// Reads 64 lowercase/uppercase hex digits.
pub fn hex32(text: &str) -> Option<[u8; 32]> {
    let t = text.trim().as_bytes();
    if t.len() != 64 {
        return None;
    }
    let mut out = [0u8; 32];
    for i in 0..32 {
        let hi = (t[2 * i] as char).to_digit(16)?;
        let lo = (t[2 * i + 1] as char).to_digit(16)?;
        out[i] = (hi * 16 + lo) as u8;
    }
    Some(out)
}

fn u16_at(b: &[u8], at: usize) -> u16 {
    u16::from_le_bytes([b[at], b[at + 1]])
}
fn u32_at(b: &[u8], at: usize) -> u32 {
    u32::from_le_bytes([b[at], b[at + 1], b[at + 2], b[at + 3]])
}
fn u64_at(b: &[u8], at: usize) -> u64 {
    let mut x = [0u8; 8];
    x.copy_from_slice(&b[at..at + 8]);
    u64::from_le_bytes(x)
}

/// Validates the whole package. Any failure refuses; nothing is entered.
pub fn read(package: &[u8], kept: &[u8; 32]) -> Result<Header, &'static str> {
    if package.len() < HEADER {
        return Err("truncated header");
    }
    if &sha256(package) != kept {
        return Err("hash differs from kept cargo");
    }
    if &package[0..8] != b"TRIOSHP1" {
        return Err("not a Trio ship");
    }
    if u32_at(package, 8) != 1 {
        return Err("unsupported interface version");
    }
    if u16_at(package, 12) != 0x8664 {
        return Err("wrong architecture");
    }
    if u16_at(package, 14) != 0 {
        return Err("unsupported flags");
    }
    if package[48..64].iter().any(|&b| b != 0) {
        return Err("reserved header bytes not zero");
    }
    let h = Header {
        payload_len: u64_at(package, 16),
        entry: u64_at(package, 24),
        scratch: u64_at(package, 32),
        stack: u64_at(package, 40),
    };
    let room = (package.len() - HEADER) as u64;
    if h.payload_len == 0 || h.payload_len > room {
        return Err("truncated payload");
    }
    if h.payload_len != room {
        return Err("package length disagrees with header");
    }
    if h.entry >= h.payload_len {
        return Err("entry outside payload");
    }
    Ok(h)
}

/// The grant must cover what the module says it needs. Checked before any entry.
pub fn admit(h: &Header, g: &Grant) -> Result<(), &'static str> {
    if h.scratch > g.scratch {
        return Err("insufficient scratch grant");
    }
    if h.stack > g.stack {
        return Err("insufficient stack grant");
    }
    if h.payload_len > g.code {
        return Err("code exceeds grant");
    }
    Ok(())
}

pub struct Call {
    pub op: u32,
    pub flags: u32,
    pub input: u64,
    pub input_len: u64,
    pub output: u64,
    pub output_cap: u64,
    pub scratch: u64,
    pub scratch_cap: u64,
    pub budget: u64,
}

/// The 120-byte record Mother hands the module; returned fields start at zero.
pub fn record(c: &Call) -> [u8; CALL] {
    let mut r = [0u8; CALL];
    r[0..4].copy_from_slice(&1u32.to_le_bytes());
    r[4..8].copy_from_slice(&(CALL as u32).to_le_bytes());
    r[8..12].copy_from_slice(&c.op.to_le_bytes());
    r[12..16].copy_from_slice(&c.flags.to_le_bytes());
    r[16..24].copy_from_slice(&c.input.to_le_bytes());
    r[24..32].copy_from_slice(&c.input_len.to_le_bytes());
    r[32..40].copy_from_slice(&c.output.to_le_bytes());
    r[40..48].copy_from_slice(&c.output_cap.to_le_bytes());
    r[48..56].copy_from_slice(&c.scratch.to_le_bytes());
    r[56..64].copy_from_slice(&c.scratch_cap.to_le_bytes());
    r[88..96].copy_from_slice(&c.budget.to_le_bytes());
    r
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Status {
    Done,
    Yield,
    NeedInput,
    NeedOutput,
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct Returned {
    pub status: Status,
    pub consumed: u64,
    pub written: u64,
    pub state: u64,
    pub work: u64,
}

/// Checks a returned record: only the four returned fields may change, every count must
/// fit its grant, and Start/Stop may only succeed without input or output.
pub fn check(before: &[u8; CALL], after: &[u8; CALL], status: u32) -> Result<Returned, &'static str> {
    for i in 0..CALL {
        let returned = (64..88).contains(&i) || (96..104).contains(&i);
        if !returned && after[i] != before[i] {
            return Err("module changed a supplied call field");
        }
    }
    let r = Returned {
        status: Status::Done,
        consumed: u64_at(after, 64),
        written: u64_at(after, 72),
        state: u64_at(after, 80),
        work: u64_at(after, 96),
    };
    if status & 0x8000_0000 != 0 {
        return Err("module reported error");
    }
    if r.consumed > u64_at(before, 24) {
        return Err("invalid returned count: consumed");
    }
    if r.written > u64_at(before, 40) {
        return Err("invalid returned count: written");
    }
    if r.state > u64_at(before, 56) {
        return Err("invalid returned count: state");
    }
    if r.work > u64_at(before, 88) {
        return Err("invalid returned count: work");
    }
    let op = u32_at(before, 8);
    if op != STEP && (status != 0 || r.consumed != 0 || r.written != 0) {
        return Err("start/stop must return success without input or output");
    }
    let status = match status {
        0 => Status::Done,
        1 => Status::Yield,
        2 => Status::NeedInput,
        3 => Status::NeedOutput,
        _ => return Err("unsupported status"),
    };
    Ok(Returned { status, ..r })
}

/// The proof's deterministic input byte: random-access so chunks can be staged anywhere.
/// metal/prove-native.py computes the same bytes on the host.
pub fn proof_byte(size: u32, i: u32) -> u8 {
    (i.wrapping_mul(2_654_435_761).wrapping_add(size.wrapping_mul(40_503)) >> 13) as u8
}

#[cfg(test)]
mod tests {
    use super::*;

    fn package() -> std::vec::Vec<u8> {
        let mut p = std::vec::Vec::new();
        p.extend_from_slice(b"TRIOSHP1");
        p.extend_from_slice(&1u32.to_le_bytes());
        p.extend_from_slice(&0x8664u16.to_le_bytes());
        p.extend_from_slice(&0u16.to_le_bytes());
        p.extend_from_slice(&8u64.to_le_bytes());
        p.extend_from_slice(&0u64.to_le_bytes());
        p.extend_from_slice(&16u64.to_le_bytes());
        p.extend_from_slice(&4096u64.to_le_bytes());
        p.extend_from_slice(&[0u8; 16]);
        p.extend_from_slice(&[0xC3; 8]);
        p
    }

    #[test]
    fn reads_and_refuses_by_name() {
        let p = package();
        let h = read(&p, &sha256(&p)).unwrap();
        assert_eq!((h.payload_len, h.entry, h.scratch), (8, 0, 16));
        let mut bad = p.clone();
        bad[12] = 0x4C;
        assert_eq!(read(&bad, &sha256(&bad)), Err("wrong architecture"));
        assert_eq!(read(&bad, &sha256(&p)), Err("hash differs from kept cargo"));
        let short = &p[..p.len() - 3];
        assert_eq!(read(short, &sha256(short)), Err("truncated payload"));
        assert_eq!(read(&p[..40], &sha256(&p[..40])), Err("truncated header"));
        let mut e = p.clone();
        e[24] = 8;
        assert_eq!(read(&e, &sha256(&e)), Err("entry outside payload"));
        assert_eq!(admit(&h, &Grant { scratch: 8, stack: 4096, code: 64 }), Err("insufficient scratch grant"));
    }

    #[test]
    fn checks_returned_counts() {
        let before = record(&Call { op: STEP, flags: 1, input: 0x1000, input_len: 9, output: 0x2000, output_cap: 4, scratch: 0x3000, scratch_cap: 16, budget: 100 });
        let mut after = before;
        after[64] = 9;
        after[72] = 4;
        after[96] = 9;
        assert_eq!(check(&before, &after, 0).unwrap().written, 4);
        after[64] = 10;
        assert_eq!(check(&before, &after, 0), Err("invalid returned count: consumed"));
        let mut moved = before;
        moved[17] = 0;
        assert_eq!(check(&before, &moved, 0), Err("module changed a supplied call field"));
        assert_eq!(hex32("00".repeat(32).as_str()), Some([0u8; 32]));
    }
}
