//! sound — pure, hardware-free AC'97 WAV validation, BDL planning, and DMA completion logic.
//!
//! Zero `unsafe` code lives here; all port I/O and DMA memory ownership stay in `hands.rs`.
//! Matches the approved specification in `docs/METAL-SOUND-HANDS.md`.

pub const EXPECTED_RATE: u32 = 48_000;
pub const EXPECTED_CHANNELS: u16 = 2;
pub const EXPECTED_BITS: u16 = 16;
pub const EXPECTED_BLOCK_ALIGN: u16 = 4;
pub const EXPECTED_BYTE_RATE: u32 = EXPECTED_RATE * (EXPECTED_BLOCK_ALIGN as u32);

pub const MAX_BDL_ENTRIES: usize = 32;
/// AC'97 BDL entry length is a u16 count of 16-bit samples; max even stereo-frame-aligned count.
pub const MAX_ENTRY_SAMPLES: u16 = 65_534;
/// Preferred chunk size (48,000 samples = 0.5 s stereo) so a 1 s tone exercises multi-entry CIV advancement.
pub const PREFERRED_ENTRY_SAMPLES: u16 = 48_000;

/// Intel 82801AA AC'97 PCI IDs and register constants.
pub const AC97_PCI_ID: u32 = 0x2415_8086;

// Mixer (NAMBAR / BAR0) offsets
pub const NAM_RESET: u16 = 0x00;
pub const NAM_MASTER_VOL: u16 = 0x02;
pub const NAM_PCM_OUT_VOL: u16 = 0x18;
pub const NAM_MUTE_BIT: u16 = 0x8000;

// Bus Master (NABMBAR / BAR1) offsets for PCM-Out (channel base 0x10)
pub const NABM_PO_BDBAR: u16 = 0x10; // u32 physical BDL address
pub const NABM_PO_CIV: u16 = 0x14;   // u8 current index value
pub const NABM_PO_LVI: u16 = 0x15;   // u8 last valid index
pub const NABM_PO_SR: u16 = 0x16;    // u16 status register
pub const NABM_PO_PICB: u16 = 0x18;  // u16 position in current buffer (16-bit samples remaining)
pub const NABM_PO_CR: u16 = 0x1B;    // u8 control register
pub const NABM_GLOB_CNT: u16 = 0x2C; // u32 global control
pub const NABM_GLOB_STA: u16 = 0x30; // u32 global status

// PO_SR bits
pub const PO_SR_DCH: u16 = 0x0001;   // DMA Controller Halted
pub const PO_SR_CELV: u16 = 0x0002;  // Current Equals Last Valid
pub const PO_SR_LVBCI: u16 = 0x0004; // Last Valid Buffer Completion Interrupt (W1C)
pub const PO_SR_BCIS: u16 = 0x0008;  // Buffer Completion Interrupt Status (W1C)
pub const PO_SR_FIFOE: u16 = 0x0010; // FIFO Error (W1C)
pub const PO_SR_W1C_MASK: u16 = PO_SR_LVBCI | PO_SR_BCIS | PO_SR_FIFOE;

// PO_CR bits
pub const PO_CR_RPBM: u8 = 0x01; // Run/Pause Bus Master
pub const PO_CR_RR: u8 = 0x02;   // Reset Registers (self-clearing)

// GLOB_CNT / GLOB_STA bits
pub const GLOB_CNT_COLD_RESET: u32 = 0x0000_0002;
pub const GLOB_STA_PCR: u32 = 0x0000_0100; // Primary Codec Ready

// Polling deadlines
pub const CODEC_WAKE_DEADLINE_MS: u64 = 500;
pub const CHANNEL_RESET_DEADLINE_MS: u64 = 200;
pub const STALL_DEADLINE_MS: u64 = 500;
pub const TOTAL_MARGIN_MS: u64 = 3_000;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Wav<'a> {
    pub pcm: &'a [u8],
    pub sample_count: u32, // 16-bit samples (L and R counted: 2 per stereo frame)
    pub frame_count: u32,  // stereo frames
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum WavErr {
    Empty,
    NotRiffWave,
    TruncatedChunk,
    MissingFmt,
    MissingData,
    ShortFmt,
    NotPcm,
    WrongFormat,
    BadBlockOrByteRate,
    InvalidDataLength,
}

impl WavErr {
    pub fn message(self) -> &'static str {
        match self {
            WavErr::Empty => "no built-in tone WAV in image",
            WavErr::NotRiffWave => "not a RIFF/WAVE file — never converted",
            WavErr::TruncatedChunk => "truncated WAV chunk — never converted",
            WavErr::MissingFmt => "WAV missing fmt chunk — never converted",
            WavErr::MissingData => "WAV missing data chunk — never converted",
            WavErr::ShortFmt => "WAV fmt chunk shorter than 16 bytes — never converted",
            WavErr::NotPcm => "WAV is not PCM (format 1) — never converted",
            WavErr::WrongFormat => "only 48 kHz, 16-bit, stereo PCM is held — never converted",
            WavErr::BadBlockOrByteRate => "WAV blockAlign/byteRate mismatch — never converted",
            WavErr::InvalidDataLength => "WAV data is empty or not whole stereo 16-bit frames",
        }
    }
}

fn u16_le(b: &[u8], off: usize) -> u16 {
    u16::from_le_bytes([b[off], b[off + 1]])
}

fn u32_le(b: &[u8], off: usize) -> u32 {
    u32::from_le_bytes([b[off], b[off + 1], b[off + 2], b[off + 3]])
}

/// Strictly validates a canonical 48 kHz, 16-bit, stereo PCM WAV. Never converts or resamples.
pub fn parse_wav(data: &[u8]) -> Result<Wav<'_>, WavErr> {
    if data.is_empty() {
        return Err(WavErr::Empty);
    }
    if data.len() < 12 || &data[0..4] != b"RIFF" || &data[8..12] != b"WAVE" {
        return Err(WavErr::NotRiffWave);
    }

    let mut fmt: Option<(u16, u16, u32, u32, u16, u16)> = None;
    let mut pcm: Option<&[u8]> = None;

    let mut off: usize = 12;
    while off + 8 <= data.len() {
        let id = &data[off..off + 4];
        let size = u32_le(data, off + 4) as usize;
        let body_start = off + 8;
        let body_end = match body_start.checked_add(size) {
            Some(end) if end <= data.len() => end,
            _ => return Err(WavErr::TruncatedChunk),
        };
        if id == b"fmt " {
            if size < 16 {
                return Err(WavErr::ShortFmt);
            }
            fmt = Some((
                u16_le(data, body_start),
                u16_le(data, body_start + 2),
                u32_le(data, body_start + 4),
                u32_le(data, body_start + 8),
                u16_le(data, body_start + 12),
                u16_le(data, body_start + 14),
            ));
        } else if id == b"data" {
            pcm = Some(&data[body_start..body_end]);
        }
        off = body_end.saturating_add(size & 1);
    }

    let (audio_fmt, channels, sample_rate, byte_rate, block_align, bits) =
        fmt.ok_or(WavErr::MissingFmt)?;
    let pcm = pcm.ok_or(WavErr::MissingData)?;

    if audio_fmt != 1 {
        return Err(WavErr::NotPcm);
    }
    if sample_rate != EXPECTED_RATE || bits != EXPECTED_BITS || channels != EXPECTED_CHANNELS {
        return Err(WavErr::WrongFormat);
    }
    if block_align != EXPECTED_BLOCK_ALIGN || byte_rate != EXPECTED_BYTE_RATE {
        return Err(WavErr::BadBlockOrByteRate);
    }
    if pcm.is_empty() || (pcm.len() % 4) != 0 {
        return Err(WavErr::InvalidDataLength);
    }
    let sample_count = (pcm.len() / 2) as u32;
    let frame_count = (pcm.len() / 4) as u32;
    Ok(Wav { pcm, sample_count, frame_count })
}

/// Validates an AC'97 PCI BAR as a non-zero I/O-space base port with `span` bytes inside 16-bit I/O space.
pub fn validate_io_bar(bar: u32, span: u16) -> Result<u16, &'static str> {
    if (bar & 1) == 0 {
        return Err("sound out BARs invalid");
    }
    let port = bar & 0xFFFC;
    if port == 0 || port > 0xFFFF || port + (span as u32) > 0x1_0000 {
        return Err("sound out BARs invalid");
    }
    Ok(port as u16)
}

#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct BdlEntry {
    pub phys_addr: u32,
    pub sample_count: u16,
    pub flags: u16,
}

impl BdlEntry {
    pub const ZERO: BdlEntry = BdlEntry { phys_addr: 0, sample_count: 0, flags: 0 };
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct BdlPlan {
    pub entries: [BdlEntry; MAX_BDL_ENTRIES],
    pub count: usize,
    pub lvi: u8,
    pub total_samples: u32,
}

/// Validates DMA physical addresses and plans the AC'97 Buffer Descriptor List.
///
/// Guarantees:
/// - `bdl_phys` is non-zero, 8-byte aligned, and the full 32-entry table sits below 4 GiB.
/// - `pcm_phys` is non-zero, non-empty, stereo-frame-aligned, and `pcm_phys + pcm_bytes <= 4 GiB`.
/// - Entry count is `1..=32`, each entry has non-zero even `sample_count <= 65534` and `flags == 0`.
/// - Uses `PREFERRED_ENTRY_SAMPLES` (48,000) when that fits in `<= 32` entries, exercising
///   multi-descriptor advancement on a 1 s (96,000-sample) tone.
pub fn plan_bdl(pcm_phys: u64, pcm_bytes: usize, bdl_phys: u64) -> Result<BdlPlan, &'static str> {
    let bdl_size = (MAX_BDL_ENTRIES * core::mem::size_of::<BdlEntry>()) as u64;
    if bdl_phys == 0 || (bdl_phys & 7) != 0 {
        return Err("sound out DMA layout invalid");
    }
    match bdl_phys.checked_add(bdl_size) {
        Some(end) if end <= 0x1_0000_0000 => {}
        _ => return Err("sound out DMA layout invalid"),
    }

    if pcm_phys == 0 || (pcm_phys & 3) != 0 || pcm_bytes == 0 || (pcm_bytes % 4) != 0 {
        return Err("sound out DMA layout invalid");
    }
    match pcm_phys.checked_add(pcm_bytes as u64) {
        Some(end) if end <= 0x1_0000_0000 => {}
        _ => return Err("sound out DMA layout invalid"),
    }

    let total_samples_u64 = (pcm_bytes / 2) as u64;
    let max_total = (MAX_BDL_ENTRIES as u64) * (MAX_ENTRY_SAMPLES as u64);
    if total_samples_u64 > max_total {
        return Err("sound out DMA layout invalid");
    }

    let chunk_cap: u64 = if total_samples_u64 <= (MAX_BDL_ENTRIES as u64) * (PREFERRED_ENTRY_SAMPLES as u64) {
        PREFERRED_ENTRY_SAMPLES as u64
    } else {
        MAX_ENTRY_SAMPLES as u64
    };

    let mut entries = [BdlEntry::ZERO; MAX_BDL_ENTRIES];
    let mut count = 0usize;
    let mut rem_samples = total_samples_u64;
    let mut cur_phys = pcm_phys;

    while rem_samples > 0 {
        if count >= MAX_BDL_ENTRIES {
            return Err("sound out DMA layout invalid");
        }
        let take = if rem_samples > chunk_cap { chunk_cap } else { rem_samples } as u16;
        if take == 0 || (take & 1) != 0 || take > MAX_ENTRY_SAMPLES {
            return Err("sound out DMA layout invalid");
        }
        entries[count] = BdlEntry {
            phys_addr: cur_phys as u32,
            sample_count: take,
            flags: 0,
        };
        count += 1;
        cur_phys += (take as u64) * 2;
        rem_samples -= take as u64;
    }

    if count == 0 {
        return Err("sound out DMA layout invalid");
    }

    Ok(BdlPlan {
        entries,
        count,
        lvi: (count - 1) as u8,
        total_samples: total_samples_u64 as u32,
    })
}

/// Exact DMA completion rule: `DCH` alone is NEVER sufficient.
/// Requires DCH=1, CELV=1, CIV==LVI, PICB==0, and FIFOE==0 simultaneously.
pub fn is_complete(sr: u16, civ: u8, lvi: u8, picb: u16) -> bool {
    (sr & PO_SR_DCH) != 0
        && (sr & PO_SR_CELV) != 0
        && civ == lvi
        && picb == 0
        && (sr & PO_SR_FIFOE) == 0
}

/// Returns true iff controller position strictly advanced (`civ` increased, or `picb` decreased in same descriptor).
pub fn made_progress(prev_civ: u8, prev_picb: u16, civ: u8, picb: u16) -> bool {
    civ > prev_civ || (civ == prev_civ && picb < prev_picb)
}

/// Computes exact samples consumed by the AC'97 controller from BDL progress. Never rounds up.
pub fn consumed_samples(plan: &BdlPlan, civ: u8, picb: u16, complete: bool) -> u32 {
    if complete {
        return plan.total_samples;
    }
    let idx = civ as usize;
    let mut done: u32 = 0;
    let completed_descs = if idx < plan.count { idx } else { plan.count };
    for i in 0..completed_descs {
        done = done.saturating_add(plan.entries[i].sample_count as u32);
    }
    if idx < plan.count {
        let len = plan.entries[idx].sample_count;
        let in_cur = len.saturating_sub(picb) as u32;
        done = done.saturating_add(in_cur);
    }
    if done > plan.total_samples {
        plan.total_samples
    } else {
        done
    }
}

/// Expected playback duration in milliseconds (rounded up) for a 48 kHz frame count.
pub fn expected_duration_ms(frame_count: u32) -> u64 {
    ((frame_count as u64) * 1000).div_ceil(EXPECTED_RATE as u64)
}
