//! store — the bare-metal Trio disk table (`TRIOSTOR`). Pure `no_std` Rust with zero
//! `unsafe`, zero heap, and zero static buffers: it speaks only to a `BlockDevice`.
//!
//! Layout on raw 512-byte sectors:
//!   LBA 0        Superblock (magic "TRIOSTOR", version 1, entry count, next free LBA,
//!                total sectors, generation, CRC32 over bytes 0..508).
//!   LBAs 1..9    Directory (8 sectors = 4096 bytes = 64 fixed 64-byte entries).
//!   LBAs 16..    Sector-aligned entry payloads.
//!
//! Safety: before any write, LBA 0 and LBA 1 are inspected. Only an all-zero blank disk
//! or a valid `TRIOSTOR` disk is ever written to; any MBR, GPT, or foreign bytes are
//! refused honestly with zero bytes modified.

use crate::png::{crc32, Crc32, Sink};

pub const SECTOR: usize = 512;
pub const MAGIC: &[u8; 8] = b"TRIOSTOR";
pub const VERSION: u32 = 1;
pub const DIR_START_LBA: u64 = 1;
pub const DIR_SECTORS: u64 = 8;
pub const MAX_ENTRIES: usize = 64; // 8 sectors * 512 / 64 bytes per entry
pub const DATA_START_LBA: u64 = 16;
pub const MIN_DISK_SECTORS: u64 = 2048; // 1 MB minimum

pub const FLAG_OCCUPIED: u32 = 1;
pub const FLAG_PNG: u32 = 2;
pub const FLAG_FIELD: u32 = 4;
pub const FLAG_CONFIG: u32 = 8;

pub trait BlockDevice {
    fn sectors(&self) -> u64;
    fn read_sector(&mut self, lba: u64, buf: &mut [u8; 512]) -> Result<(), &'static str>;
    fn write_sector(&mut self, lba: u64, buf: &[u8; 512]) -> Result<(), &'static str>;
    fn flush(&mut self) -> Result<(), &'static str>;
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum StoreErr {
    TooSmall,
    ForeignDisk,
    TableFull,
    NoSpace,
    BadName,
    LengthMismatch,
    VerifyFailed,
    Io(&'static str),
}

impl StoreErr {
    pub fn reason(self) -> &'static str {
        match self {
            StoreErr::TooSmall => "disk is too small for the store",
            StoreErr::ForeignDisk => "disk holds foreign data — refused to overwrite",
            StoreErr::TableFull => "the store directory is full",
            StoreErr::NoSpace => "the disk has no room left",
            StoreErr::BadName => "entry name is empty or too long",
            StoreErr::LengthMismatch => "written size did not match expected size",
            StoreErr::VerifyFailed => "disk write could not be verified on read-back",
            StoreErr::Io(why) => why,
        }
    }
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct Superblock {
    pub entry_count: u32,
    pub next_free_lba: u64,
    pub total_sectors: u64,
    pub generation: u32,
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct Entry {
    pub name: [u8; 32],
    pub start_lba: u64,
    pub byte_len: u64,
    pub crc32: u32,
    pub flags: u32,
}

impl Entry {
    pub const EMPTY: Entry = Entry {
        name: [0; 32],
        start_lba: 0,
        byte_len: 0,
        crc32: 0,
        flags: 0,
    };

    pub fn occupied(&self) -> bool {
        self.flags & FLAG_OCCUPIED != 0
    }

    pub fn name_str(&self) -> &str {
        let len = self.name.iter().position(|&b| b == 0).unwrap_or(self.name.len());
        core::str::from_utf8(&self.name[..len]).unwrap_or("")
    }

    pub fn sectors_used(&self) -> u64 {
        (self.byte_len + SECTOR as u64 - 1) / SECTOR as u64
    }

    fn decode(raw: &[u8]) -> Self {
        let mut name = [0u8; 32];
        name.copy_from_slice(&raw[0..32]);
        Entry {
            name,
            start_lba: u64::from_le_bytes(raw[32..40].try_into().unwrap()),
            byte_len: u64::from_le_bytes(raw[40..48].try_into().unwrap()),
            crc32: u32::from_le_bytes(raw[48..52].try_into().unwrap()),
            flags: u32::from_le_bytes(raw[52..56].try_into().unwrap()),
        }
    }

    fn encode(&self, out: &mut [u8]) {
        out[0..64].fill(0);
        out[0..32].copy_from_slice(&self.name);
        out[32..40].copy_from_slice(&self.start_lba.to_le_bytes());
        out[40..48].copy_from_slice(&self.byte_len.to_le_bytes());
        out[48..52].copy_from_slice(&self.crc32.to_le_bytes());
        out[52..56].copy_from_slice(&self.flags.to_le_bytes());
    }
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum OpenState {
    Blank,
    Existing(Superblock),
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct Kept {
    pub start_lba: u64,
    pub byte_len: u64,
    pub crc32: u32,
    pub generation: u32,
    pub formatted_now: bool,
    pub existed_before: bool,
}

fn encode_superblock(sb: &Superblock) -> [u8; SECTOR] {
    let mut buf = [0u8; SECTOR];
    buf[0..8].copy_from_slice(MAGIC);
    buf[8..12].copy_from_slice(&VERSION.to_le_bytes());
    buf[12..16].copy_from_slice(&sb.entry_count.to_le_bytes());
    buf[16..24].copy_from_slice(&sb.next_free_lba.to_le_bytes());
    buf[24..32].copy_from_slice(&sb.total_sectors.to_le_bytes());
    buf[32..36].copy_from_slice(&sb.generation.to_le_bytes());
    let sum = crc32(&buf[0..508]);
    buf[508..512].copy_from_slice(&sum.to_le_bytes());
    buf
}

fn decode_superblock(buf: &[u8; SECTOR]) -> Option<Superblock> {
    if &buf[0..8] != MAGIC {
        return None;
    }
    let ver = u32::from_le_bytes(buf[8..12].try_into().ok()?);
    if ver != VERSION {
        return None;
    }
    let stored = u32::from_le_bytes(buf[508..512].try_into().ok()?);
    if stored != crc32(&buf[0..508]) {
        return None;
    }
    let entry_count = u32::from_le_bytes(buf[12..16].try_into().ok()?);
    let next_free_lba = u64::from_le_bytes(buf[16..24].try_into().ok()?);
    let total_sectors = u64::from_le_bytes(buf[24..32].try_into().ok()?);
    let generation = u32::from_le_bytes(buf[32..36].try_into().ok()?);
    if entry_count as usize > MAX_ENTRIES || next_free_lba < DATA_START_LBA {
        return None;
    }
    Some(Superblock { entry_count, next_free_lba, total_sectors, generation })
}

/// Inspects LBA 0 (and LBA 1 when LBA 0 is zero) without writing anything.
pub fn probe<D: BlockDevice>(dev: &mut D) -> Result<OpenState, StoreErr> {
    if dev.sectors() < MIN_DISK_SECTORS {
        return Err(StoreErr::TooSmall);
    }
    let mut s0 = [0u8; SECTOR];
    dev.read_sector(0, &mut s0).map_err(StoreErr::Io)?;
    if let Some(sb) = decode_superblock(&s0) {
        return Ok(OpenState::Existing(sb));
    }
    if s0.iter().all(|&b| b == 0) {
        let mut s1 = [0u8; SECTOR];
        dev.read_sector(1, &mut s1).map_err(StoreErr::Io)?;
        if s1.iter().all(|&b| b == 0) {
            return Ok(OpenState::Blank);
        }
    }
    Err(StoreErr::ForeignDisk)
}

/// Looks up an entry by name in an existing TRIOSTOR directory.
pub fn find_entry<D: BlockDevice>(dev: &mut D, name: &str) -> Result<Option<(usize, Entry)>, StoreErr> {
    let mut sec = [0u8; SECTOR];
    for s in 0..DIR_SECTORS {
        dev.read_sector(DIR_START_LBA + s, &mut sec).map_err(StoreErr::Io)?;
        for slot in 0..8 {
            let entry = Entry::decode(&sec[slot * 64..(slot + 1) * 64]);
            if entry.occupied() && entry.name_str() == name {
                return Ok(Some(((s as usize) * 8 + slot, entry)));
            }
        }
    }
    Ok(None)
}

/// Reads back an entry's payload sectors and verifies its stored CRC32.
pub fn verify_entry<D: BlockDevice>(dev: &mut D, entry: &Entry) -> Result<bool, StoreErr> {
    let mut hasher = Crc32::new();
    let mut rem = entry.byte_len;
    let mut lba = entry.start_lba;
    let mut sec = [0u8; SECTOR];
    while rem > 0 {
        dev.read_sector(lba, &mut sec).map_err(StoreErr::Io)?;
        let take = (rem as usize).min(SECTOR);
        hasher.update(&sec[..take]);
        rem -= take as u64;
        lba += 1;
    }
    Ok(hasher.finish() == entry.crc32)
}

/// Lists all occupied entries in an existing TRIOSTOR directory into `out`; returns count.
pub fn list_entries<D: BlockDevice>(
    dev: &mut D,
    out: &mut [Entry; MAX_ENTRIES],
) -> Result<usize, StoreErr> {
    let mut n = 0usize;
    let mut sec = [0u8; SECTOR];
    for s in 0..DIR_SECTORS {
        dev.read_sector(DIR_START_LBA + s, &mut sec).map_err(StoreErr::Io)?;
        for slot in 0..8 {
            let entry = Entry::decode(&sec[slot * 64..(slot + 1) * 64]);
            if entry.occupied() && n < MAX_ENTRIES {
                out[n] = entry;
                n += 1;
            }
        }
    }
    Ok(n)
}

/// Reads an entry's exact payload bytes into `out` and verifies its stored CRC32.
pub fn read_bytes<D: BlockDevice>(
    dev: &mut D,
    entry: &Entry,
    out: &mut [u8],
) -> Result<usize, StoreErr> {
    let len = entry.byte_len as usize;
    if entry.byte_len > out.len() as u64 {
        return Err(StoreErr::NoSpace);
    }
    let mut hasher = Crc32::new();
    let mut pos = 0usize;
    let mut lba = entry.start_lba;
    let mut sec = [0u8; SECTOR];
    while pos < len {
        dev.read_sector(lba, &mut sec).map_err(StoreErr::Io)?;
        let take = (len - pos).min(SECTOR);
        out[pos..pos + take].copy_from_slice(&sec[..take]);
        hasher.update(&sec[..take]);
        pos += take;
        lba += 1;
    }
    if hasher.finish() != entry.crc32 {
        return Err(StoreErr::VerifyFailed);
    }
    Ok(len)
}

/// Removes a named entry from an existing TRIOSTOR directory, flushes, and verifies removal.
pub fn remove_entry<D: BlockDevice>(dev: &mut D, name: &str) -> Result<bool, StoreErr> {
    let mut sb = match probe(dev)? {
        OpenState::Existing(s) => s,
        OpenState::Blank => return Ok(false),
    };
    let Some((slot, _)) = find_entry(dev, name)? else {
        return Ok(false);
    };
    let dir_lba = DIR_START_LBA + (slot as u64 / 8);
    let dir_off = (slot % 8) * 64;
    let mut dir_sec = [0u8; SECTOR];
    dev.read_sector(dir_lba, &mut dir_sec).map_err(StoreErr::Io)?;
    dir_sec[dir_off..dir_off + 64].fill(0);
    dev.write_sector(dir_lba, &dir_sec).map_err(StoreErr::Io)?;

    sb.entry_count = sb.entry_count.saturating_sub(1);
    sb.generation = sb.generation.wrapping_add(1);
    let sb_sec = encode_superblock(&sb);
    dev.write_sector(0, &sb_sec).map_err(StoreErr::Io)?;
    dev.flush().map_err(StoreErr::Io)?;

    match probe(dev)? {
        OpenState::Existing(s) if s.generation == sb.generation => {}
        _ => return Err(StoreErr::VerifyFailed),
    }
    if find_entry(dev, name)?.is_some() {
        return Err(StoreErr::VerifyFailed);
    }
    Ok(true)
}

struct SectorSink<'a, D: BlockDevice> {
    dev: &'a mut D,
    next_lba: u64,
    buf: [u8; SECTOR],
    pos: usize,
    written: u64,
    crc: Crc32,
}

impl<'a, D: BlockDevice> SectorSink<'a, D> {
    fn new(dev: &'a mut D, start_lba: u64) -> Self {
        SectorSink {
            dev,
            next_lba: start_lba,
            buf: [0; SECTOR],
            pos: 0,
            written: 0,
            crc: Crc32::new(),
        }
    }

    fn finish_sector(mut self) -> Result<(u64, u32), StoreErr> {
        if self.pos > 0 {
            self.buf[self.pos..SECTOR].fill(0);
            self.dev.write_sector(self.next_lba, &self.buf).map_err(StoreErr::Io)?;
            self.next_lba += 1;
            self.pos = 0;
        }
        Ok((self.written, self.crc.finish()))
    }
}

impl<'a, D: BlockDevice> Sink for SectorSink<'a, D> {
    type Err = StoreErr;

    fn write(&mut self, mut bytes: &[u8]) -> Result<(), StoreErr> {
        self.crc.update(bytes);
        self.written += bytes.len() as u64;
        while !bytes.is_empty() {
            let take = bytes.len().min(SECTOR - self.pos);
            self.buf[self.pos..self.pos + take].copy_from_slice(&bytes[..take]);
            self.pos += take;
            bytes = &bytes[take..];
            if self.pos == SECTOR {
                self.dev.write_sector(self.next_lba, &self.buf).map_err(StoreErr::Io)?;
                self.next_lba += 1;
                self.pos = 0;
            }
        }
        Ok(())
    }
}

/// Stores a named entry via a streaming writer using two-step commit (payload + flush,
/// then directory + superblock + flush), followed by full read-back CRC32 verification.
pub fn put_stream<D, F>(
    dev: &mut D,
    name: &str,
    expected_len: u64,
    extra_flags: u32,
    write_payload: F,
) -> Result<Kept, StoreErr>
where
    D: BlockDevice,
    F: FnOnce(&mut dyn Sink<Err = StoreErr>) -> Result<(), StoreErr>,
{
    let name_bytes = name.as_bytes();
    if name_bytes.is_empty() || name_bytes.len() > 32 {
        return Err(StoreErr::BadName);
    }

    let state = probe(dev)?;
    let (mut sb, formatted_now) = match state {
        OpenState::Blank => {
            // Zero the directory sectors cleanly before writing any entry.
            let zeros = [0u8; SECTOR];
            for s in 0..DIR_SECTORS {
                dev.write_sector(DIR_START_LBA + s, &zeros).map_err(StoreErr::Io)?;
            }
            (
                Superblock {
                    entry_count: 0,
                    next_free_lba: DATA_START_LBA,
                    total_sectors: dev.sectors(),
                    generation: 0,
                },
                true,
            )
        }
        OpenState::Existing(existing) => (existing, false),
    };

    // Find existing slot by name, or first free slot.
    let mut slot_idx: Option<usize> = None;
    let mut existing_entry: Option<Entry> = None;
    let mut free_slot: Option<usize> = None;
    if !formatted_now {
        let mut sec = [0u8; SECTOR];
        for s in 0..DIR_SECTORS {
            dev.read_sector(DIR_START_LBA + s, &mut sec).map_err(StoreErr::Io)?;
            for i in 0..8 {
                let idx = (s as usize) * 8 + i;
                let e = Entry::decode(&sec[i * 64..(i + 1) * 64]);
                if e.occupied() {
                    if e.name_str() == name {
                        slot_idx = Some(idx);
                        existing_entry = Some(e);
                        break;
                    }
                } else if free_slot.is_none() {
                    free_slot = Some(idx);
                }
            }
            if slot_idx.is_some() {
                break;
            }
        }
    } else {
        free_slot = Some(0);
    }

    let target_slot = match slot_idx.or(free_slot) {
        Some(i) => i,
        None => return Err(StoreErr::TableFull),
    };

    let needed_sectors = (expected_len + SECTOR as u64 - 1) / SECTOR as u64;
    let (start_lba, bump_free) = match existing_entry {
        Some(e) if e.sectors_used() >= needed_sectors => (e.start_lba, false),
        _ => (sb.next_free_lba, true),
    };
    if start_lba.saturating_add(needed_sectors) > dev.sectors() {
        return Err(StoreErr::NoSpace);
    }

    // Step 1: stream payload sectors directly to disk and flush cache.
    let mut sink = SectorSink::new(dev, start_lba);
    write_payload(&mut sink)?;
    let (written, payload_crc) = sink.finish_sector()?;
    if written != expected_len {
        return Err(StoreErr::LengthMismatch);
    }
    dev.flush().map_err(StoreErr::Io)?;

    // Step 2: update directory sector and superblock, then flush cache.
    let mut entry = Entry::EMPTY;
    entry.name[..name_bytes.len()].copy_from_slice(name_bytes);
    entry.start_lba = start_lba;
    entry.byte_len = written;
    entry.crc32 = payload_crc;
    entry.flags = FLAG_OCCUPIED | extra_flags;

    let dir_lba = DIR_START_LBA + (target_slot as u64 / 8);
    let dir_off = (target_slot % 8) * 64;
    let mut dir_sec = [0u8; SECTOR];
    if !formatted_now {
        dev.read_sector(dir_lba, &mut dir_sec).map_err(StoreErr::Io)?;
    }
    entry.encode(&mut dir_sec[dir_off..dir_off + 64]);
    dev.write_sector(dir_lba, &dir_sec).map_err(StoreErr::Io)?;

    if existing_entry.is_none() {
        sb.entry_count += 1;
    }
    if bump_free {
        sb.next_free_lba = start_lba + needed_sectors;
    }
    sb.generation = sb.generation.wrapping_add(1);
    let sb_sec = encode_superblock(&sb);
    dev.write_sector(0, &sb_sec).map_err(StoreErr::Io)?;
    dev.flush().map_err(StoreErr::Io)?;

    // Step 3: read-back verification — never claim kept unless superblock, directory, and
    // payload bytes all read back with matching CRC32.
    let verified_sb = match probe(dev)? {
        OpenState::Existing(s) if s.generation == sb.generation => s,
        _ => return Err(StoreErr::VerifyFailed),
    };
    let (_, read_entry) = match find_entry(dev, name)? {
        Some(pair) => pair,
        None => return Err(StoreErr::VerifyFailed),
    };
    if read_entry.byte_len != written || read_entry.crc32 != payload_crc || !verify_entry(dev, &read_entry)? {
        return Err(StoreErr::VerifyFailed);
    }

    Ok(Kept {
        start_lba: read_entry.start_lba,
        byte_len: read_entry.byte_len,
        crc32: read_entry.crc32,
        generation: verified_sb.generation,
        formatted_now,
        existed_before: existing_entry.is_some(),
    })
}
