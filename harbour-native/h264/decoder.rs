// H.264 key-frame decoder core, shared by the ship (h264.rs) and the test tool (host.rs).
// Held: MP4 with the index (moov) before the media, one H.264 video track, CAVLC,
// I slices (I4x4, I16x16, I_PCM), 4:2:0 8-bit frames, any number of slices, in-loop
// deblocking. Refused by name: CABAC, frames that depend on other frames (P/B),
// interlace, 8x8 transform, scaling matrices, slice groups.
// Every access is checked: no panic path may exist in the built ship.

pub const ERR_REQUEST: u32 = 0x8000_0020; // input does not begin with TRIOREQ1
pub const ERR_CONTAINER: u32 = 0x8000_0021; // not an MP4, or it ends mid-structure
pub const ERR_ORDER: u32 = 0x8000_0022; // the media comes before the index (moov after mdat)
pub const ERR_ROOM: u32 = 0x8000_0023; // the index or the frame is larger than working memory
pub const ERR_BEYOND: u32 = 0x8000_0024; // the requested time is beyond the clip
pub const ERR_CODEC: u32 = 0x8000_0025; // no H.264 video track
pub const ERR_UNSUPPORTED: u32 = 0x8000_0026; // an H.264 feature this ship does not hold
pub const ERR_NEEDS_FRAMES: u32 = 0x8000_0027; // the frame depends on other frames (P or B)
pub const ERR_STREAM: u32 = 0x8000_0028; // malformed H.264
pub const ERR_PIXELS: u32 = 0x8000_0029; // the frame exceeds the 320x240 frame budget
pub const ERR_CABAC: u32 = 0x8000_002A; // CABAC entropy coding is not held yet

pub const MAX_MBS: usize = 300; // 320x240

include!("tables.rs");

const ZZ: [u8; 16] = [0, 1, 4, 8, 5, 2, 3, 6, 9, 12, 13, 10, 7, 11, 14, 15];
const QV: [u8; 18] = [10, 16, 13, 11, 18, 14, 13, 20, 16, 14, 23, 18, 16, 25, 20, 18, 29, 23];
const QPC: [u8; 52] = [
    0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 29, 30, 31, 32, 32, 33,
    34, 34, 35, 35, 36, 36, 37, 37, 37, 38, 38, 38, 39, 39, 39, 39,
];
const CBP_INTRA: [u8; 48] = [
    47, 31, 15, 0, 23, 27, 29, 30, 7, 11, 13, 14, 39, 43, 45, 46, 16, 3, 5, 10, 12, 19, 21, 26, 28, 35, 37, 42, 44, 1, 2, 4, 8, 17, 18, 20,
    24, 6, 9, 22, 25, 32, 33, 34, 36, 40, 38, 41,
];
const ALPHA: [u8; 52] = [
    0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 4, 4, 5, 6, 7, 8, 9, 10, 12, 13, 15, 17, 20, 22, 25, 28, 32, 36, 40, 45, 50, 56, 63,
    71, 80, 90, 101, 113, 127, 144, 162, 182, 203, 226, 255, 255,
];
const BETA: [u8; 52] = [
    0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13,
    14, 14, 15, 15, 16, 16, 17, 17, 18, 18,
];
// tc0 for boundary strength 3, the only strength below 4 an all-intra picture uses.
const TC0_3: [u8; 52] = [
    0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 4, 4, 4, 5, 6, 6, 7, 8, 9, 10,
    11, 13, 14, 16, 18, 20, 23, 25,
];

#[inline(always)]
fn rd(s: &[u8], i: usize) -> i32 {
    match s.get(i) {
        Some(v) => *v as i32,
        None => 0,
    }
}
#[inline(always)]
fn wr(s: &mut [u8], i: usize, v: i32) {
    if let Some(x) = s.get_mut(i) {
        *x = v as u8;
    }
}
#[inline(always)]
fn clip8(v: i32) -> i32 {
    if v < 0 {
        0
    } else if v > 255 {
        255
    } else {
        v
    }
}
#[inline(always)]
fn clip3(lo: i32, hi: i32, v: i32) -> i32 {
    if v < lo {
        lo
    } else if v > hi {
        hi
    } else {
        v
    }
}
fn be16(b: &[u8], at: usize) -> usize {
    ((rd(b, at) as usize) << 8) | rd(b, at.wrapping_add(1)) as usize
}
pub fn be32(b: &[u8], at: usize) -> u32 {
    ((be16(b, at) as u32) << 16) | be16(b, at.wrapping_add(2)) as u32
}
pub fn be64(b: &[u8], at: usize) -> u64 {
    ((be32(b, at) as u64) << 32) | be32(b, at.wrapping_add(4)) as u64
}

#[derive(Clone, Copy)]
#[repr(C)]
pub struct Sps {
    pub id: u32,
    pub mb_w: u32,
    pub mb_h: u32,
    pub crop_l: u32,
    pub crop_r: u32,
    pub crop_t: u32,
    pub crop_b: u32,
    pub log2_frame_num: u32,
    pub poc_type: u32,
    pub log2_poc_lsb: u32,
    pub delta_zero: u32,
}
#[derive(Clone, Copy)]
#[repr(C)]
pub struct Pps {
    pub id: u32,
    pub sps_id: u32,
    pub bottom_poc: u32,
    pub init_qp: i32,
    pub cb_off: i32,
    pub cr_off: i32,
    pub deblock_ctl: u32,
    pub redundant: u32,
}
#[derive(Clone, Copy)]
#[repr(C)]
pub struct Index {
    pub sample_off: u64,
    pub sample_size: u32,
    pub length_size: u32,
    pub sps: Sps,
    pub pps: Pps,
}

impl Sps {
    pub fn width(&self) -> usize {
        (self.mb_w as usize * 16).saturating_sub(2 * (self.crop_l + self.crop_r) as usize)
    }
    pub fn height(&self) -> usize {
        (self.mb_h as usize * 16).saturating_sub(2 * (self.crop_t + self.crop_b) as usize)
    }
}

// ---------------------------------------------------------------- bits

pub struct Br<'a> {
    d: &'a [u8],
    pos: usize,
    end: usize,
    bad: bool,
}

impl<'a> Br<'a> {
    fn new(d: &'a [u8]) -> Br<'a> {
        Br { d, pos: 0, end: d.len() * 8, bad: false }
    }
    #[inline(always)]
    fn peek(&self, n: u32) -> u32 {
        // 1..=25 bits
        let b = self.pos >> 3;
        let v = ((rd(self.d, b) as u32) << 24) | ((rd(self.d, b + 1) as u32) << 16) | ((rd(self.d, b + 2) as u32) << 8) | rd(self.d, b + 3) as u32;
        (v << (self.pos & 7) as u32) >> (32 - n)
    }
    #[inline(always)]
    fn skip(&mut self, n: u32) {
        self.pos += n as usize;
        if self.pos > self.end {
            self.bad = true;
        }
    }
    fn bits(&mut self, n: u32) -> u32 {
        if n == 0 {
            0
        } else if n <= 25 {
            let v = self.peek(n);
            self.skip(n);
            v
        } else if n <= 32 {
            let hi = self.bits(n - 16);
            (hi << 16) | self.bits(16)
        } else {
            self.bad = true;
            0
        }
    }
    fn ue(&mut self) -> u32 {
        let mut z = 0u32;
        while z < 32 && self.bits(1) == 0 {
            z += 1;
        }
        if z >= 32 {
            self.bad = true;
            return 0;
        }
        if z == 0 {
            0
        } else {
            ((1u32 << z) - 1).wrapping_add(self.bits(z))
        }
    }
    fn se(&mut self) -> i32 {
        let k = self.ue();
        if k & 1 == 1 {
            ((k >> 1) + 1) as i32
        } else {
            -((k >> 1) as i32)
        }
    }
    fn align(&mut self) {
        self.pos = (self.pos + 7) & !7;
    }
}

/// Bit position of the stop bit that ends an RBSP.
fn stop_bit(d: &[u8]) -> usize {
    let mut i = d.len();
    while i > 0 {
        let v = rd(d, i - 1) as u32;
        if v != 0 {
            return (i - 1) * 8 + (7 - v.trailing_zeros() as usize);
        }
        i -= 1;
    }
    0
}

/// Remove emulation prevention bytes in place; returns the new length.
fn unescape(b: &mut [u8], start: usize, len: usize) -> usize {
    let mut w = start;
    let mut zeros = 0;
    let mut r = start;
    let end = start.saturating_add(len).min(b.len());
    while r < end {
        let v = rd(b, r);
        r += 1;
        if zeros >= 2 && v == 3 {
            zeros = 0;
            continue;
        }
        if v == 0 {
            zeros += 1;
        } else {
            zeros = 0;
        }
        wr(b, w, v);
        w += 1;
    }
    w - start
}

// ---------------------------------------------------------------- MP4

fn find(b: &[u8], mut at: usize, end: usize, kind: &[u8; 4]) -> Option<(usize, usize)> {
    let end = end.min(b.len());
    let mut guard = 0;
    while at.checked_add(8)? <= end && guard < 65536 {
        let s32 = be32(b, at) as usize;
        let (hdr, size) = if s32 == 1 {
            (16usize, be64(b, at + 8) as usize)
        } else if s32 == 0 {
            (8, end - at)
        } else {
            (8, s32)
        };
        if size < hdr || size > end - at {
            return None;
        }
        if b.get(at + 4..at + 8) == Some(&kind[..]) {
            return Some((at + hdr, at + size));
        }
        at += size;
        guard += 1;
    }
    None
}

/// Read the index: where the frame shown at `at_ms` lies, and how to decode it.
/// `b` is the payload of the moov box.
pub fn parse_moov(b: &mut [u8], at_ms: u64) -> Result<Index, u32> {
    let end = b.len();
    let mut at = 0usize;
    loop {
        let (ts, te) = find(b, at, end, b"trak").ok_or(ERR_CODEC)?;
        at = te;
        let (ms, me) = match find(b, ts, te, b"mdia") {
            Some(x) => x,
            None => continue,
        };
        let hs = match find(b, ms, me, b"hdlr") {
            Some(x) => x.0,
            None => continue,
        };
        if b.get(hs + 8..hs + 12) != Some(&b"vide"[..]) {
            continue;
        }
        let ds = find(b, ms, me, b"mdhd").ok_or(ERR_CONTAINER)?.0;
        let timescale = if rd(b, ds) == 1 { be32(b, ds + 20) } else { be32(b, ds + 12) } as u64;
        if timescale == 0 {
            return Err(ERR_CONTAINER);
        }
        let (ns, ne) = find(b, ms, me, b"minf").ok_or(ERR_CONTAINER)?;
        let (bs, be) = find(b, ns, ne, b"stbl").ok_or(ERR_CONTAINER)?;

        // Which sample is shown at at_ms.
        if at_ms > (1u64 << 40) {
            return Err(ERR_BEYOND);
        }
        let t = ((at_ms + 1) * timescale - 1) / 1000;
        let (tts, tte) = find(b, bs, be, b"stts").ok_or(ERR_CONTAINER)?;
        let n = be32(b, tts + 4) as usize;
        if n > (tte - tts).saturating_sub(8) / 8 {
            return Err(ERR_CONTAINER);
        }
        let mut acc = 0u64;
        let mut base = 0u64;
        let mut sample = u64::MAX;
        for i in 0..n {
            let count = be32(b, tts + 8 + 8 * i) as u64;
            let delta = be32(b, tts + 12 + 8 * i) as u64;
            let span = count * delta;
            if t < acc + span {
                sample = base + (t - acc).checked_div(delta).unwrap_or(0);
                break;
            }
            acc += span;
            base += count;
        }
        if sample == u64::MAX {
            return Err(ERR_BEYOND);
        }

        // Sample sizes.
        let (zs, ze) = find(b, bs, be, b"stsz").ok_or(ERR_CONTAINER)?;
        let uniform = be32(b, zs + 4) as u64;
        let nsamples = be32(b, zs + 8) as u64;
        if uniform == 0 && nsamples as usize > (ze - zs).saturating_sub(12) / 4 {
            return Err(ERR_CONTAINER);
        }
        if sample >= nsamples {
            return Err(ERR_BEYOND);
        }
        let size_of = |b: &[u8], i: u64| -> u64 {
            if uniform != 0 {
                uniform
            } else {
                be32(b, zs + 12 + 4 * i as usize) as u64
            }
        };

        // Chunk offsets.
        let (wide, os, oe) = match find(b, bs, be, b"stco") {
            Some((s, e)) => (false, s, e),
            None => {
                let (s, e) = find(b, bs, be, b"co64").ok_or(ERR_CONTAINER)?;
                (true, s, e)
            }
        };
        let nchunks = be32(b, os + 4) as u64;
        if nchunks as usize > (oe - os).saturating_sub(8) / if wide { 8 } else { 4 } {
            return Err(ERR_CONTAINER);
        }
        let (cs, ce) = find(b, bs, be, b"stsc").ok_or(ERR_CONTAINER)?;
        let nruns = be32(b, cs + 4) as usize;
        if nruns > (ce - cs).saturating_sub(8) / 12 {
            return Err(ERR_CONTAINER);
        }
        let mut first_sample = 0u64;
        let mut found: Option<(u64, u32)> = None;
        for i in 0..nruns {
            let fc = be32(b, cs + 8 + 12 * i) as u64;
            let spc = be32(b, cs + 12 + 12 * i) as u64;
            let next = if i + 1 < nruns { be32(b, cs + 8 + 12 * (i + 1)) as u64 } else { nchunks + 1 };
            if fc == 0 || next < fc {
                return Err(ERR_CONTAINER);
            }
            let run = (next - fc) * spc;
            if sample < first_sample + run {
                let within = sample - first_sample;
                let ci = within.checked_div(spc).unwrap_or(0);
                let k = within - ci * spc;
                let chunk = fc - 1 + ci;
                if chunk >= nchunks {
                    return Err(ERR_CONTAINER);
                }
                let mut off = if wide { be64(b, os + 8 + 8 * chunk as usize) } else { be32(b, os + 8 + 4 * chunk as usize) as u64 };
                if uniform != 0 {
                    off += k * uniform;
                } else {
                    let mut j = sample - k;
                    while j < sample {
                        off += size_of(b, j);
                        j += 1;
                    }
                }
                found = Some((off, size_of(b, sample) as u32));
                break;
            }
            first_sample += run;
        }
        let (sample_off, sample_size) = found.ok_or(ERR_CONTAINER)?;

        // The decoder configuration.
        let (ss, se) = find(b, bs, be, b"stsd").ok_or(ERR_CONTAINER)?;
        let entry = ss + 8;
        let esize = be32(b, entry) as usize;
        let fmt = b.get(entry + 4..entry + 8).ok_or(ERR_CONTAINER)?;
        if fmt != &b"avc1"[..] && fmt != &b"avc3"[..] {
            return Err(ERR_CODEC);
        }
        let (c, cend) = find(b, entry + 86, (entry + esize).min(se), b"avcC").ok_or(ERR_CODEC)?;
        let length_size = (rd(b, c + 4) as u32 & 3) + 1;
        if length_size == 3 {
            return Err(ERR_CONTAINER);
        }
        let nsps = rd(b, c + 5) & 31;
        if nsps < 1 {
            return Err(ERR_CODEC);
        }
        let mut p = c + 6;
        let sps_at = p + 2;
        let sps_len = be16(b, p);
        for _ in 0..nsps {
            p += 2 + be16(b, p);
        }
        if p >= cend || rd(b, p) < 1 {
            return Err(ERR_CODEC);
        }
        let pps_at = p + 3;
        let pps_len = be16(b, p + 1);
        if sps_at + sps_len > cend || pps_at + pps_len > cend || sps_len < 2 || pps_len < 2 {
            return Err(ERR_CONTAINER);
        }
        let m = unescape(b, sps_at + 1, sps_len - 1);
        let sps = parse_sps(b.get(sps_at + 1..sps_at + 1 + m).ok_or(ERR_CONTAINER)?)?;
        let m = unescape(b, pps_at + 1, pps_len - 1);
        let pps = parse_pps(b.get(pps_at + 1..pps_at + 1 + m).ok_or(ERR_CONTAINER)?)?;
        if pps.sps_id != sps.id {
            return Err(ERR_UNSUPPORTED);
        }
        return Ok(Index { sample_off, sample_size, length_size, sps, pps });
    }
}

// ---------------------------------------------------------------- parameter sets

fn parse_sps(d: &[u8]) -> Result<Sps, u32> {
    let mut r = Br::new(d);
    let profile = r.bits(8);
    r.bits(16);
    let id = r.ue();
    if matches!(profile, 100 | 110 | 122 | 244 | 44 | 83 | 86 | 118 | 128 | 138 | 139 | 134 | 135) {
        let chroma = r.ue();
        if chroma != 1 {
            return Err(ERR_UNSUPPORTED);
        }
        if r.ue() != 0 || r.ue() != 0 {
            return Err(ERR_UNSUPPORTED); // more than 8 bits
        }
        r.bits(1);
        if r.bits(1) != 0 {
            return Err(ERR_UNSUPPORTED); // scaling matrices
        }
    }
    let log2_frame_num = r.ue() + 4;
    let poc_type = r.ue();
    let mut log2_poc_lsb = 0;
    let mut delta_zero = 0;
    if poc_type == 0 {
        log2_poc_lsb = r.ue() + 4;
    } else if poc_type == 1 {
        delta_zero = r.bits(1);
        r.se();
        r.se();
        let n = r.ue();
        if n > 255 {
            return Err(ERR_STREAM);
        }
        for _ in 0..n {
            r.se();
        }
    }
    r.ue();
    r.bits(1);
    let mb_w = r.ue().wrapping_add(1);
    let mb_h = r.ue().wrapping_add(1);
    if r.bits(1) != 1 {
        return Err(ERR_UNSUPPORTED); // interlace
    }
    r.bits(1);
    let (mut crop_l, mut crop_r, mut crop_t, mut crop_b) = (0, 0, 0, 0);
    if r.bits(1) == 1 {
        crop_l = r.ue();
        crop_r = r.ue();
        crop_t = r.ue();
        crop_b = r.ue();
    }
    if r.bad || log2_frame_num > 16 || log2_poc_lsb > 16 || poc_type > 2 {
        return Err(ERR_STREAM);
    }
    if mb_w == 0 || mb_h == 0 || mb_w > 20 || mb_h > 15 {
        return Err(ERR_PIXELS);
    }
    if crop_l + crop_r >= mb_w * 8 || crop_t + crop_b >= mb_h * 8 {
        return Err(ERR_STREAM);
    }
    Ok(Sps { id, mb_w, mb_h, crop_l, crop_r, crop_t, crop_b, log2_frame_num, poc_type, log2_poc_lsb, delta_zero })
}

fn parse_pps(d: &[u8]) -> Result<Pps, u32> {
    let mut r = Br::new(d);
    let stop = stop_bit(d);
    let id = r.ue();
    let sps_id = r.ue();
    if r.bits(1) == 1 {
        return Err(ERR_CABAC);
    }
    let bottom_poc = r.bits(1);
    if r.ue() != 0 {
        return Err(ERR_UNSUPPORTED); // slice groups
    }
    r.ue();
    r.ue();
    r.bits(3);
    let init_qp = r.se();
    r.se();
    let cb_off = r.se();
    let deblock_ctl = r.bits(1);
    r.bits(1);
    let redundant = r.bits(1);
    let mut cr_off = cb_off;
    if r.pos < stop {
        if r.bits(1) == 1 {
            return Err(ERR_UNSUPPORTED); // 8x8 transform
        }
        if r.bits(1) == 1 {
            return Err(ERR_UNSUPPORTED); // scaling matrices
        }
        cr_off = r.se();
    }
    if r.bad || init_qp < -26 || init_qp > 25 || cb_off < -12 || cb_off > 12 || cr_off < -12 || cr_off > 12 {
        return Err(ERR_STREAM);
    }
    Ok(Pps { id, sps_id, bottom_poc, init_qp, cb_off, cr_off, deblock_ctl, redundant })
}

// ---------------------------------------------------------------- picture

/// Working rooms for one picture. Planes hold the coded size (whole macroblocks).
pub struct Pic<'a> {
    pub y: &'a mut [u8],     // 256 per macroblock
    pub cb: &'a mut [u8],    // 64 per macroblock
    pub cr: &'a mut [u8],    // 64 per macroblock
    pub tc: &'a mut [u8],    // 24 per macroblock: coefficient counts (16 luma raster, 4 Cb, 4 Cr)
    pub modes: &'a mut [u8], // 16 per macroblock: intra 4x4 modes, raster
    pub info: &'a mut [u8],  // 8 per macroblock: qp, flags, slice lo, slice hi, deblock idc, alpha, beta, spare
    pub mb_w: usize,
    pub mb_h: usize,
}

impl<'a> Pic<'a> {
    fn slice_of(&self, mb: usize) -> u32 {
        (rd(self.info, mb * 8 + 2) | (rd(self.info, mb * 8 + 3) << 8)) as u32
    }
}

struct Slice {
    id: u32,
    idc: u32,
    alpha: i32,
    beta: i32,
}

/// Decode one access unit (length-prefixed NAL units) into the picture rooms.
pub fn decode_frame(sample: &mut [u8], length_size: u32, sps: &Sps, pps: &Pps, pic: &mut Pic) -> Result<(), u32> {
    let total = pic.mb_w * pic.mb_h;
    if pic.mb_w != sps.mb_w as usize || pic.mb_h != sps.mb_h as usize || total == 0 || total > MAX_MBS {
        return Err(ERR_PIXELS);
    }
    if pic.y.len() < total * 256 || pic.cb.len() < total * 64 || pic.cr.len() < total * 64 || pic.tc.len() < total * 24 || pic.modes.len() < total * 16 || pic.info.len() < total * 8 {
        return Err(ERR_ROOM);
    }
    for b in pic.info.iter_mut() {
        *b = 0;
    }
    let ls = length_size as usize;
    let mut at = 0usize;
    let mut slices = 0u32;
    while at + ls <= sample.len() {
        let mut n = 0usize;
        for k in 0..ls {
            n = (n << 8) | rd(sample, at + k) as usize;
        }
        at += ls;
        if n == 0 {
            continue;
        }
        if n > sample.len() - at {
            return Err(ERR_STREAM);
        }
        let hdr = rd(sample, at) as u32;
        let kind = hdr & 31;
        if kind == 1 || kind == 5 {
            let m = unescape(sample, at + 1, n - 1);
            slices += 1;
            if slices > 60000 {
                return Err(ERR_STREAM);
            }
            let d = sample.get(at + 1..at + 1 + m).ok_or(ERR_STREAM)?;
            decode_slice(d, kind, (hdr >> 5) & 3, sps, pps, pic, slices)?;
        } else if kind >= 2 && kind <= 4 {
            return Err(ERR_UNSUPPORTED); // data partitioning
        }
        at += n;
    }
    if slices == 0 {
        return Err(ERR_STREAM);
    }
    for mb in 0..total {
        if rd(pic.info, mb * 8 + 1) & 1 == 0 {
            return Err(ERR_STREAM);
        }
    }
    deblock(pic, pps);
    Ok(())
}

fn decode_slice(d: &[u8], kind: u32, ref_idc: u32, sps: &Sps, pps: &Pps, pic: &mut Pic, id: u32) -> Result<(), u32> {
    let stop = stop_bit(d);
    let mut r = Br::new(d);
    let first = r.ue() as usize;
    let st = r.ue();
    let st = if st >= 5 { st - 5 } else { st };
    if st != 2 {
        return Err(if st == 0 || st == 1 || st == 3 { ERR_NEEDS_FRAMES } else { ERR_UNSUPPORTED });
    }
    if r.ue() != pps.id {
        return Err(ERR_UNSUPPORTED);
    }
    r.bits(sps.log2_frame_num);
    if kind == 5 {
        r.ue();
    }
    if sps.poc_type == 0 {
        r.bits(sps.log2_poc_lsb);
        if pps.bottom_poc == 1 {
            r.se();
        }
    } else if sps.poc_type == 1 && sps.delta_zero == 0 {
        r.se();
        if pps.bottom_poc == 1 {
            r.se();
        }
    }
    if pps.redundant == 1 {
        r.ue();
    }
    if ref_idc != 0 {
        if kind == 5 {
            r.bits(2);
        } else if r.bits(1) == 1 {
            let mut guard = 0;
            loop {
                let op = r.ue();
                if op == 0 {
                    break;
                }
                if op == 1 || op == 2 || op == 4 || op == 6 {
                    r.ue();
                } else if op == 3 {
                    r.ue();
                    r.ue();
                }
                guard += 1;
                if guard > 64 || r.bad {
                    return Err(ERR_STREAM);
                }
            }
        }
    }
    let mut qp = 26 + pps.init_qp + r.se();
    let mut sl = Slice { id, idc: 0, alpha: 0, beta: 0 };
    if pps.deblock_ctl == 1 {
        sl.idc = r.ue();
        if sl.idc > 2 {
            return Err(ERR_STREAM);
        }
        if sl.idc != 1 {
            sl.alpha = r.se() * 2;
            sl.beta = r.se() * 2;
        }
    }
    if r.bad || qp < 0 || qp > 51 || sl.alpha < -12 || sl.alpha > 12 || sl.beta < -12 || sl.beta > 12 {
        return Err(ERR_STREAM);
    }
    let total = pic.mb_w * pic.mb_h;
    let mut mb = first;
    loop {
        if mb >= total {
            return Err(ERR_STREAM);
        }
        decode_mb(&mut r, pic, pps, &sl, mb, &mut qp)?;
        if r.bad {
            return Err(ERR_STREAM);
        }
        mb += 1;
        if r.pos >= stop || mb >= total {
            break;
        }
    }
    Ok(())
}

// ---------------------------------------------------------------- residual

fn vlc(r: &mut Br, len: &[u8], bits: &[u8], base: usize, n: usize) -> Result<usize, u32> {
    let p = r.peek(16);
    for i in 0..n {
        let l = rd(len, base + i) as u32;
        if l > 0 && (p >> (16 - l)) == rd(bits, base + i) as u32 {
            r.skip(l);
            return Ok(i);
        }
    }
    Err(ERR_STREAM)
}

/// One CAVLC residual block. Coefficients land in `out` in scan order; returns their count.
fn residual(r: &mut Br, nc: i32, max: usize, out: &mut [i32; 16]) -> Result<usize, u32> {
    *out = [0; 16];
    let token = if nc < 0 {
        vlc(r, &CDC_LEN, &CDC_BITS, 0, 20)?
    } else {
        let tab = if nc < 2 {
            0
        } else if nc < 4 {
            1
        } else if nc < 8 {
            2
        } else {
            3
        };
        vlc(r, &CT_LEN, &CT_BITS, tab * 68, 68)?
    };
    let total = token >> 2;
    let t1 = token & 3;
    if total == 0 {
        return Ok(0);
    }
    if total > max {
        return Err(ERR_STREAM);
    }
    let mut level = [0i32; 16];
    let mut sl: u32 = if total > 10 && t1 < 3 { 1 } else { 0 };
    for i in 0..total {
        if i < t1 {
            level[i & 15] = 1 - 2 * r.bits(1) as i32;
        } else {
            let mut prefix = 0u32;
            while prefix < 32 && r.bits(1) == 0 {
                prefix += 1;
            }
            if prefix > 25 {
                return Err(ERR_STREAM);
            }
            let mut code = (prefix.min(15) << sl) as i32;
            let size = if prefix == 14 && sl == 0 {
                4
            } else if prefix >= 15 {
                prefix - 3
            } else {
                sl
            };
            if size > 0 {
                code += r.bits(size) as i32;
            }
            if prefix >= 15 && sl == 0 {
                code += 15;
            }
            if prefix >= 16 {
                code += (1i32 << (prefix - 3)) - 4096;
            }
            if i == t1 && t1 < 3 {
                code += 2;
            }
            let lv = if code & 1 == 0 { (code + 2) >> 1 } else { (-code - 1) >> 1 };
            level[i & 15] = lv;
            if sl == 0 {
                sl = 1;
            }
            if lv.wrapping_abs() > (3 << (sl - 1)) && sl < 6 {
                sl += 1;
            }
        }
    }
    let mut zeros = 0usize;
    if total < max {
        zeros = if max == 4 { vlc(r, &CTZ_LEN, &CTZ_BITS, (total - 1) * 4, 4)? } else { vlc(r, &TZ_LEN, &TZ_BITS, (total - 1) * 16, 16)? };
        if total + zeros > max {
            return Err(ERR_STREAM);
        }
    }
    let mut pos = total + zeros - 1;
    for i in 0..total {
        out[pos & 15] = level[i & 15];
        if i + 1 < total {
            let run = if zeros > 0 { vlc(r, &RUN_LEN, &RUN_BITS, (zeros.min(7) - 1) * 16, 16)? } else { 0 };
            if run > zeros || pos < 1 + run {
                return Err(ERR_STREAM);
            }
            zeros -= run;
            pos -= 1 + run;
        }
    }
    Ok(total)
}

// ---------------------------------------------------------------- reconstruction

fn idct_add(pl: &mut [u8], st: usize, x: usize, y: usize, d: &[i32; 16]) {
    let mut t = [0i32; 16];
    for i in 0..4 {
        let (d0, d1, d2, d3) = (d[(4 * i) & 15], d[(4 * i + 1) & 15], d[(4 * i + 2) & 15], d[(4 * i + 3) & 15]);
        let (e0, e1, e2, e3) = (d0 + d2, d0 - d2, (d1 >> 1) - d3, d1 + (d3 >> 1));
        t[(4 * i) & 15] = e0 + e3;
        t[(4 * i + 1) & 15] = e1 + e2;
        t[(4 * i + 2) & 15] = e1 - e2;
        t[(4 * i + 3) & 15] = e0 - e3;
    }
    for j in 0..4 {
        let (d0, d1, d2, d3) = (t[j & 15], t[(4 + j) & 15], t[(8 + j) & 15], t[(12 + j) & 15]);
        let (e0, e1, e2, e3) = (d0 + d2, d0 - d2, (d1 >> 1) - d3, d1 + (d3 >> 1));
        let h = [e0 + e3, e1 + e2, e1 - e2, e0 - e3];
        for (k, v) in h.iter().enumerate() {
            let at = (y + k) * st + x + j;
            let s = rd(pl, at) + ((*v + 32) >> 6);
            wr(pl, at, clip8(s));
        }
    }
}

fn qv(qp: i32, raster: usize) -> i32 {
    let (x, y) = (raster & 1, (raster >> 2) & 1);
    let class = if x == 0 && y == 0 {
        0
    } else if x == 1 && y == 1 {
        1
    } else {
        2
    };
    rd(&QV, (qp % 6) as usize * 3 + class)
}

fn pred4(pl: &mut [u8], st: usize, x: usize, y: usize, mode: u32, al: bool, at: bool, atl: bool, atr: bool) {
    // e: l3 l2 l1 l0 tl t0..t7
    let mut e = [128i32; 16];
    if al {
        for j in 0..4 {
            e[(3 - j) & 15] = rd(pl, (y + j) * st + x - 1);
        }
    }
    if atl {
        e[4] = rd(pl, (y - 1) * st + x - 1);
    }
    if at {
        for i in 0..4 {
            e[(5 + i) & 15] = rd(pl, (y - 1) * st + x + i);
        }
        for i in 4..8 {
            e[(5 + i) & 15] = if atr { rd(pl, (y - 1) * st + x + i) } else { e[8] };
        }
    }
    let t = |i: i32| e[((5 + i) as usize) & 15];
    let l = |j: i32| e[((3 - j) as usize) & 15];
    let dc = if al && at {
        (t(0) + t(1) + t(2) + t(3) + l(0) + l(1) + l(2) + l(3) + 4) >> 3
    } else if al {
        (l(0) + l(1) + l(2) + l(3) + 2) >> 2
    } else if at {
        (t(0) + t(1) + t(2) + t(3) + 2) >> 2
    } else {
        128
    };
    for yy in 0..4i32 {
        for xx in 0..4i32 {
            let v = match mode {
                0 => t(xx),
                1 => l(yy),
                2 => dc,
                3 => {
                    if xx == 3 && yy == 3 {
                        (t(6) + 3 * t(7) + 2) >> 2
                    } else {
                        (t(xx + yy) + 2 * t(xx + yy + 1) + t(xx + yy + 2) + 2) >> 2
                    }
                }
                4 => {
                    let k = xx - yy - 1; // in t() numbering, -1 is the corner, below it the left column
                    (t(k - 1) + 2 * t(k) + t(k + 1) + 2) >> 2
                }
                5 => {
                    let z = 2 * xx - yy;
                    let b = xx - (yy >> 1);
                    if z >= 0 {
                        if z & 1 == 0 {
                            (t(b - 1) + t(b) + 1) >> 1
                        } else {
                            (t(b - 2) + 2 * t(b - 1) + t(b) + 2) >> 2
                        }
                    } else if z == -1 {
                        (l(0) + 2 * t(-1) + t(0) + 2) >> 2
                    } else {
                        (l(yy - 1) + 2 * l(yy - 2) + l(yy - 3) + 2) >> 2
                    }
                }
                6 => {
                    let z = 2 * yy - xx;
                    let b = yy - (xx >> 1);
                    if z >= 0 {
                        if z & 1 == 0 {
                            (l(b - 1) + l(b) + 1) >> 1
                        } else {
                            (l(b - 2) + 2 * l(b - 1) + l(b) + 2) >> 2
                        }
                    } else if z == -1 {
                        (l(0) + 2 * l(-1) + t(0) + 2) >> 2
                    } else {
                        (t(xx - 1) + 2 * t(xx - 2) + t(xx - 3) + 2) >> 2
                    }
                }
                7 => {
                    let b = xx + (yy >> 1);
                    if yy & 1 == 0 {
                        (t(b) + t(b + 1) + 1) >> 1
                    } else {
                        (t(b) + 2 * t(b + 1) + t(b + 2) + 2) >> 2
                    }
                }
                _ => {
                    let z = xx + 2 * yy;
                    let b = yy + (xx >> 1);
                    if z > 5 {
                        l(3)
                    } else if z == 5 {
                        (l(2) + 3 * l(3) + 2) >> 2
                    } else if z & 1 == 0 {
                        (l(b) + l(b + 1) + 1) >> 1
                    } else {
                        (l(b) + 2 * l(b + 1) + l(b + 2) + 2) >> 2
                    }
                }
            };
            wr(pl, (y + yy as usize) * st + x + xx as usize, v);
        }
    }
}

/// Whole-block prediction for a 16x16 luma or 8x8 chroma block.
/// `mode`: 0 vertical, 1 horizontal, 2 DC, 3 plane (chroma callers remap).
fn pred_block(pl: &mut [u8], st: usize, x: usize, y: usize, n: usize, mode: u32, al: bool, at: bool, atl: bool) {
    let mut top = [128i32; 16];
    let mut left = [128i32; 16];
    let mut tl = 128;
    if at {
        for i in 0..n {
            top[i & 15] = rd(pl, (y - 1) * st + x + i);
        }
    }
    if al {
        for j in 0..n {
            left[j & 15] = rd(pl, (y + j) * st + x - 1);
        }
    }
    if at && al && atl {
        tl = rd(pl, (y - 1) * st + x - 1);
    }
    match mode {
        0 => {
            for j in 0..n {
                for i in 0..n {
                    wr(pl, (y + j) * st + x + i, top[i & 15]);
                }
            }
        }
        1 => {
            for j in 0..n {
                for i in 0..n {
                    wr(pl, (y + j) * st + x + i, left[j & 15]);
                }
            }
        }
        2 => {
            if n == 16 {
                let (mut sa, mut sb) = (0, 0);
                for i in 0..16 {
                    sa += top[i];
                    sb += left[i];
                }
                let dc = if al && at {
                    (sa + sb + 16) >> 5
                } else if al {
                    (sb + 8) >> 4
                } else if at {
                    (sa + 8) >> 4
                } else {
                    128
                };
                for j in 0..16 {
                    for i in 0..16 {
                        wr(pl, (y + j) * st + x + i, dc);
                    }
                }
            } else {
                for by in 0..2usize {
                    for bx in 0..2usize {
                        let mut sa = 0;
                        let mut sb = 0;
                        for i in 0..4 {
                            sa += top[(bx * 4 + i) & 15];
                            sb += left[(by * 4 + i) & 15];
                        }
                        let dc = if bx == by {
                            if al && at {
                                (sa + sb + 4) >> 3
                            } else if at {
                                (sa + 2) >> 2
                            } else if al {
                                (sb + 2) >> 2
                            } else {
                                128
                            }
                        } else if bx == 1 {
                            if at {
                                (sa + 2) >> 2
                            } else if al {
                                (sb + 2) >> 2
                            } else {
                                128
                            }
                        } else if al {
                            (sb + 2) >> 2
                        } else if at {
                            (sa + 2) >> 2
                        } else {
                            128
                        };
                        for j in 0..4 {
                            for i in 0..4 {
                                wr(pl, (y + by * 4 + j) * st + x + bx * 4 + i, dc);
                            }
                        }
                    }
                }
            }
        }
        _ => {
            let half = n / 2;
            let (mut h, mut v) = (0i32, 0i32);
            for i in 0..half {
                let lo_t = if i + 1 == half { tl } else { top[(half - 2 - i) & 15] };
                let lo_l = if i + 1 == half { tl } else { left[(half - 2 - i) & 15] };
                h += (i as i32 + 1) * (top[(half + i) & 15] - lo_t);
                v += (i as i32 + 1) * (left[(half + i) & 15] - lo_l);
            }
            let a = 16 * (left[(n - 1) & 15] + top[(n - 1) & 15]);
            let (b, c) = if n == 16 { ((5 * h + 32) >> 6, (5 * v + 32) >> 6) } else { ((34 * h + 32) >> 6, (34 * v + 32) >> 6) };
            let mid = half as i32 - 1;
            for j in 0..n {
                for i in 0..n {
                    let s = (a + b * (i as i32 - mid) + c * (j as i32 - mid) + 16) >> 5;
                    wr(pl, (y + j) * st + x + i, clip8(s));
                }
            }
        }
    }
}

/// Predicted coefficient count for a block, from its left and upper neighbours.
fn predict_count(left: Option<i32>, top: Option<i32>) -> i32 {
    match (left, top) {
        (Some(a), Some(b)) => (a + b + 1) >> 1,
        (Some(a), None) => a,
        (None, Some(b)) => b,
        (None, None) => 0,
    }
}

fn decode_mb(r: &mut Br, pic: &mut Pic, pps: &Pps, sl: &Slice, mb: usize, qp: &mut i32) -> Result<(), u32> {
    let w = pic.mb_w;
    let mbx = mb.checked_rem(w).unwrap_or(0);
    let mby = mb.checked_div(w).unwrap_or(0);
    let av_a = mbx > 0 && pic.slice_of(mb - 1) == sl.id;
    let av_b = mby > 0 && pic.slice_of(mb - w) == sl.id;
    let av_c = mby > 0 && mbx + 1 < w && pic.slice_of(mb + 1 - w) == sl.id;
    let av_d = mbx > 0 && mby > 0 && pic.slice_of(mb - w - 1) == sl.id;
    let (lst, cst) = (w * 16, w * 8);
    let (px, py) = (mbx * 16, mby * 16);
    let (cx, cy) = (mbx * 8, mby * 8);
    let ib = mb * 8;
    wr(pic.info, ib + 2, (sl.id & 255) as i32);
    wr(pic.info, ib + 3, (sl.id >> 8) as i32);
    wr(pic.info, ib + 4, sl.idc as i32);
    wr(pic.info, ib + 5, sl.alpha);
    wr(pic.info, ib + 6, sl.beta);

    let mb_type = r.ue();
    if mb_type > 25 {
        return Err(ERR_STREAM);
    }
    if mb_type == 25 {
        r.align();
        for j in 0..16 {
            for i in 0..16 {
                let v = r.bits(8) as i32;
                wr(pic.y, (py + j) * lst + px + i, v);
            }
        }
        for p in 0..2 {
            for j in 0..8 {
                for i in 0..8 {
                    let v = r.bits(8) as i32;
                    wr(if p == 0 { &mut *pic.cb } else { &mut *pic.cr }, (cy + j) * cst + cx + i, v);
                }
            }
        }
        for k in 0..24 {
            wr(pic.tc, mb * 24 + k, 16);
        }
        for k in 0..16 {
            wr(pic.modes, mb * 16 + k, 2);
        }
        wr(pic.info, ib, 0);
        wr(pic.info, ib + 1, 1);
        return Ok(());
    }

    let i4 = mb_type == 0;
    if i4 {
        for blk in 0..16usize {
            let x4 = (blk & 1) | ((blk >> 1) & 2);
            let y4 = ((blk >> 1) & 1) | ((blk >> 2) & 2);
            let left = if x4 > 0 {
                Some(rd(pic.modes, mb * 16 + y4 * 4 + x4 - 1))
            } else if av_a {
                Some(rd(pic.modes, (mb - 1) * 16 + y4 * 4 + 3))
            } else {
                None
            };
            let top = if y4 > 0 {
                Some(rd(pic.modes, mb * 16 + (y4 - 1) * 4 + x4))
            } else if av_b {
                Some(rd(pic.modes, (mb - w) * 16 + 12 + x4))
            } else {
                None
            };
            let pred = match (left, top) {
                (Some(a), Some(b)) => a.min(b),
                _ => 2,
            };
            let mode = if r.bits(1) == 1 {
                pred
            } else {
                let rem = r.bits(3) as i32;
                if rem < pred {
                    rem
                } else {
                    rem + 1
                }
            };
            wr(pic.modes, mb * 16 + y4 * 4 + x4, mode);
        }
    } else {
        for k in 0..16 {
            wr(pic.modes, mb * 16 + k, 2);
        }
    }
    let chroma_mode = r.ue();
    if chroma_mode > 3 {
        return Err(ERR_STREAM);
    }
    let (cbp_l, cbp_c, mode16) = if i4 {
        let code = r.ue() as usize;
        if code > 47 {
            return Err(ERR_STREAM);
        }
        let cbp = rd(&CBP_INTRA, code) as u32;
        (cbp & 15, cbp >> 4, 0)
    } else {
        let t = mb_type - 1;
        (if t >= 12 { 15 } else { 0 }, (t / 4) % 3, t % 4)
    };
    if cbp_l > 0 || cbp_c > 0 || !i4 {
        let delta = r.se();
        if delta < -26 || delta > 25 {
            return Err(ERR_STREAM);
        }
        *qp = (*qp + delta + 52) % 52;
    }
    let q = *qp;
    wr(pic.info, ib, q);
    wr(pic.info, ib + 1, if i4 { 3 } else { 1 });
    let mut c = [0i32; 16];

    // Luma.
    let mut dc = [0i32; 16];
    if !i4 {
        // 16x16 modes arrive as 0 vertical, 1 horizontal, 2 DC, 3 plane.
        pred_block(pic.y, lst, px, py, 16, mode16, av_a, av_b, av_d);
        let nc = luma_count(pic, mb, 0, 0, av_a, av_b);
        residual(r, nc, 16, &mut c)?;
        let mut m = [0i32; 16];
        for k in 0..16 {
            m[(ZZ[k] as usize) & 15] = c[k];
        }
        let mut t = [0i32; 16];
        for i in 0..4 {
            let (a0, a1, a2, a3) = (m[4 * i], m[4 * i + 1], m[4 * i + 2], m[4 * i + 3]);
            t[4 * i] = a0 + a1 + a2 + a3;
            t[4 * i + 1] = a0 + a1 - a2 - a3;
            t[4 * i + 2] = a0 - a1 - a2 + a3;
            t[4 * i + 3] = a0 - a1 + a2 - a3;
        }
        let ls = 16 * rd(&QV, (q % 6) as usize * 3);
        for j in 0..4 {
            let (a0, a1, a2, a3) = (t[j], t[4 + j], t[8 + j], t[12 + j]);
            let f = [a0 + a1 + a2 + a3, a0 + a1 - a2 - a3, a0 - a1 - a2 + a3, a0 - a1 + a2 - a3];
            for (k, v) in f.iter().enumerate() {
                dc[(4 * k + j) & 15] = if q >= 36 { (*v * ls) << (q / 6 - 6) } else { (*v * ls + (1 << (5 - q / 6))) >> (6 - q / 6) };
            }
        }
    }
    for blk in 0..16usize {
        let x4 = (blk & 1) | ((blk >> 1) & 2);
        let y4 = ((blk >> 1) & 1) | ((blk >> 2) & 2);
        let (bx, by) = (px + x4 * 4, py + y4 * 4);
        let coded = cbp_l & (1 << (blk >> 2)) != 0;
        let mut coef = [0i32; 16];
        let mut n = 0;
        if i4 {
            let al = x4 > 0 || av_a;
            let at = y4 > 0 || av_b;
            let atl = if x4 > 0 && y4 > 0 {
                true
            } else if x4 > 0 {
                av_b
            } else if y4 > 0 {
                av_a
            } else {
                av_d
            };
            let atr = if y4 == 0 {
                if x4 < 3 {
                    av_b
                } else {
                    av_c
                }
            } else {
                !(x4 == 3 || (x4 == 1 && (y4 == 1 || y4 == 3)))
            };
            let mode = rd(pic.modes, mb * 16 + y4 * 4 + x4) as u32;
            pred4(pic.y, lst, bx, by, mode, al, at, atl, atr);
            if coded {
                let nc = luma_count(pic, mb, x4, y4, av_a, av_b);
                n = residual(r, nc, 16, &mut c)?;
                for k in 0..16 {
                    let at = (ZZ[k] as usize) & 15;
                    coef[at] = (c[k] * qv(q, at)) << (q / 6);
                }
            }
        } else {
            if coded {
                let nc = luma_count(pic, mb, x4, y4, av_a, av_b);
                n = residual(r, nc, 15, &mut c)?;
                for k in 0..15 {
                    let at = (ZZ[k + 1] as usize) & 15;
                    coef[at] = (c[k] * qv(q, at)) << (q / 6);
                }
            }
            coef[0] = dc[(y4 * 4 + x4) & 15];
        }
        wr(pic.tc, mb * 24 + y4 * 4 + x4, n as i32);
        if n > 0 || coef[0] != 0 {
            idct_add(pic.y, lst, bx, by, &coef);
        }
    }

    // Chroma. Modes arrive as 0 DC, 1 horizontal, 2 vertical, 3 plane.
    let cmode = match chroma_mode {
        0 => 2,
        1 => 1,
        2 => 0,
        _ => 3,
    };
    pred_block(pic.cb, cst, cx, cy, 8, cmode, av_a, av_b, av_d);
    pred_block(pic.cr, cst, cx, cy, 8, cmode, av_a, av_b, av_d);
    let qpc = [rd(&QPC, clip3(0, 51, q + pps.cb_off) as usize), rd(&QPC, clip3(0, 51, q + pps.cr_off) as usize)];
    let mut cdc = [[0i32; 4]; 2];
    if cbp_c > 0 {
        for p in 0..2 {
            residual(r, -1, 4, &mut c)?;
            let f = [c[0] + c[1] + c[2] + c[3], c[0] - c[1] + c[2] - c[3], c[0] + c[1] - c[2] - c[3], c[0] - c[1] - c[2] + c[3]];
            let ls = 16 * rd(&QV, (qpc[p] % 6) as usize * 3);
            for k in 0..4 {
                cdc[p][k] = ((f[k] * ls) << (qpc[p] / 6)) >> 5;
            }
        }
    }
    for p in 0..2usize {
        for blk in 0..4usize {
            let (x2, y2) = (blk & 1, blk >> 1);
            let mut coef = [0i32; 16];
            let mut n = 0;
            if cbp_c & 2 != 0 {
                let at_tc = |m: usize, xx: usize, yy: usize| m * 24 + 16 + p * 4 + yy * 2 + xx;
                let left = if x2 > 0 {
                    Some(rd(pic.tc, at_tc(mb, 0, y2)))
                } else if av_a {
                    Some(rd(pic.tc, at_tc(mb - 1, 1, y2)))
                } else {
                    None
                };
                let top = if y2 > 0 {
                    Some(rd(pic.tc, at_tc(mb, x2, 0)))
                } else if av_b {
                    Some(rd(pic.tc, at_tc(mb - w, x2, 1)))
                } else {
                    None
                };
                n = residual(r, predict_count(left, top), 15, &mut c)?;
                for k in 0..15 {
                    let at = (ZZ[k + 1] as usize) & 15;
                    coef[at] = (c[k] * qv(qpc[p], at)) << (qpc[p] / 6);
                }
            }
            wr(pic.tc, mb * 24 + 16 + p * 4 + blk, n as i32);
            coef[0] = cdc[p][blk];
            if n > 0 || coef[0] != 0 {
                idct_add(if p == 0 { &mut *pic.cb } else { &mut *pic.cr }, cst, cx + x2 * 4, cy + y2 * 4, &coef);
            }
        }
    }
    Ok(())
}

fn luma_count(pic: &Pic, mb: usize, x4: usize, y4: usize, av_a: bool, av_b: bool) -> i32 {
    let left = if x4 > 0 {
        Some(rd(pic.tc, mb * 24 + y4 * 4 + x4 - 1))
    } else if av_a {
        Some(rd(pic.tc, (mb - 1) * 24 + y4 * 4 + 3))
    } else {
        None
    };
    let top = if y4 > 0 {
        Some(rd(pic.tc, mb * 24 + (y4 - 1) * 4 + x4))
    } else if av_b {
        Some(rd(pic.tc, (mb - pic.mb_w) * 24 + 12 + x4))
    } else {
        None
    };
    predict_count(left, top)
}

// ---------------------------------------------------------------- deblocking

/// Filter one edge. `q0` is the first sample on the q side; `across` steps over the
/// edge, `along` steps down it. All-intra: strength 4 on macroblock edges, 3 inside.
fn edge(pl: &mut [u8], q0: usize, across: usize, along: usize, lines: usize, qpav: i32, a_off: i32, b_off: i32, strong: bool, luma: bool) {
    let ia = clip3(0, 51, qpav + a_off) as usize;
    let alpha = rd(&ALPHA, ia);
    let beta = rd(&BETA, clip3(0, 51, qpav + b_off) as usize);
    if alpha == 0 || beta == 0 {
        return;
    }
    let tc0 = rd(&TC0_3, ia);
    for i in 0..lines {
        let q = q0 + i * along;
        if q < 4 * across {
            continue;
        }
        let (p0, p1, q0v, q1) = (rd(pl, q - across), rd(pl, q - 2 * across), rd(pl, q), rd(pl, q + across));
        if (p0 - q0v).abs() >= alpha || (p1 - p0).abs() >= beta || (q1 - q0v).abs() >= beta {
            continue;
        }
        if luma {
            let (p2, p3, q2, q3) = (rd(pl, q - 3 * across), rd(pl, q - 4 * across), rd(pl, q + 2 * across), rd(pl, q + 3 * across));
            let ap = (p2 - p0).abs() < beta;
            let aq = (q2 - q0v).abs() < beta;
            if strong {
                let small = (p0 - q0v).abs() < ((alpha >> 2) + 2);
                if ap && small {
                    wr(pl, q - across, (p2 + 2 * p1 + 2 * p0 + 2 * q0v + q1 + 4) >> 3);
                    wr(pl, q - 2 * across, (p2 + p1 + p0 + q0v + 2) >> 2);
                    wr(pl, q - 3 * across, (2 * p3 + 3 * p2 + p1 + p0 + q0v + 4) >> 3);
                } else {
                    wr(pl, q - across, (2 * p1 + p0 + q1 + 2) >> 2);
                }
                if aq && small {
                    wr(pl, q, (p1 + 2 * p0 + 2 * q0v + 2 * q1 + q2 + 4) >> 3);
                    wr(pl, q + across, (p0 + q0v + q1 + q2 + 2) >> 2);
                    wr(pl, q + 2 * across, (2 * q3 + 3 * q2 + q1 + q0v + p0 + 4) >> 3);
                } else {
                    wr(pl, q, (2 * q1 + q0v + p1 + 2) >> 2);
                }
            } else {
                let tc = tc0 + ap as i32 + aq as i32;
                let delta = clip3(-tc, tc, (((q0v - p0) << 2) + (p1 - q1) + 4) >> 3);
                wr(pl, q - across, clip8(p0 + delta));
                wr(pl, q, clip8(q0v - delta));
                if ap {
                    wr(pl, q - 2 * across, p1 + clip3(-tc0, tc0, (p2 + ((p0 + q0v + 1) >> 1) - (p1 << 1)) >> 1));
                }
                if aq {
                    wr(pl, q + across, q1 + clip3(-tc0, tc0, (q2 + ((p0 + q0v + 1) >> 1) - (q1 << 1)) >> 1));
                }
            }
        } else if strong {
            wr(pl, q - across, (2 * p1 + p0 + q1 + 2) >> 2);
            wr(pl, q, (2 * q1 + q0v + p1 + 2) >> 2);
        } else {
            let tc = tc0 + 1;
            let delta = clip3(-tc, tc, (((q0v - p0) << 2) + (p1 - q1) + 4) >> 3);
            wr(pl, q - across, clip8(p0 + delta));
            wr(pl, q, clip8(q0v - delta));
        }
    }
}

fn deblock(pic: &mut Pic, pps: &Pps) {
    let w = pic.mb_w;
    let (lst, cst) = (w * 16, w * 8);
    for mby in 0..pic.mb_h {
        for mbx in 0..w {
            let mb = mby * w + mbx;
            let idc = rd(pic.info, mb * 8 + 4);
            if idc == 1 {
                continue;
            }
            let a_off = rd(pic.info, mb * 8 + 5) as u8 as i8 as i32;
            let b_off = rd(pic.info, mb * 8 + 6) as u8 as i8 as i32;
            let qq = rd(pic.info, mb * 8);
            let left = mbx > 0 && (idc == 0 || pic.slice_of(mb - 1) == pic.slice_of(mb));
            let top = mby > 0 && (idc == 0 || pic.slice_of(mb - w) == pic.slice_of(mb));
            let ql = if left { rd(pic.info, (mb - 1) * 8) } else { qq };
            let qt = if top { rd(pic.info, (mb - w) * 8) } else { qq };
            let (px, py) = (mbx * 16, mby * 16);
            for e in 0..4usize {
                if e == 0 && !left {
                    continue;
                }
                let qp = if e == 0 { ql } else { qq };
                edge(pic.y, py * lst + px + e * 4, 1, lst, 16, (qp + qq + 1) >> 1, a_off, b_off, e == 0, true);
            }
            for e in 0..4usize {
                if e == 0 && !top {
                    continue;
                }
                let qp = if e == 0 { qt } else { qq };
                edge(pic.y, (py + e * 4) * lst + px, lst, 1, 16, (qp + qq + 1) >> 1, a_off, b_off, e == 0, true);
            }
            let (cx, cy) = (mbx * 8, mby * 8);
            for p in 0..2 {
                let off = if p == 0 { pps.cb_off } else { pps.cr_off };
                let c = |qp: i32| rd(&QPC, clip3(0, 51, qp + off) as usize);
                let (cq, cl, ct) = (c(qq), c(ql), c(qt));
                let pl: &mut [u8] = if p == 0 { &mut *pic.cb } else { &mut *pic.cr };
                for e in 0..2usize {
                    if e == 0 && !left {
                        continue;
                    }
                    let qp = if e == 0 { cl } else { cq };
                    edge(pl, cy * cst + cx + e * 4, 1, cst, 8, (qp + cq + 1) >> 1, a_off, b_off, e == 0, false);
                }
                for e in 0..2usize {
                    if e == 0 && !top {
                        continue;
                    }
                    let qp = if e == 0 { ct } else { cq };
                    edge(pl, (cy + e * 4) * cst + cx, cst, 1, 8, (qp + cq + 1) >> 1, a_off, b_off, e == 0, false);
                }
            }
        }
    }
}

// ---------------------------------------------------------------- output

pub fn bmp_size(sps: &Sps) -> Result<usize, u32> {
    let (w, h) = (sps.width(), sps.height());
    if w == 0 || h == 0 || w > 320 || h > 240 {
        return Err(ERR_PIXELS);
    }
    Ok(54 + ((w * 3 + 3) & !3) * h)
}

/// Write the picture as a canonical bottom-up 24-bit BMP (BT.601, video range).
pub fn write_bmp(pic: &Pic, sps: &Sps, out: &mut [u8]) -> Result<(), u32> {
    let (w, h) = (sps.width(), sps.height());
    let stride = (w * 3 + 3) & !3;
    if out.len() != bmp_size(sps)? {
        return Err(ERR_PIXELS);
    }
    for b in out.iter_mut() {
        *b = 0;
    }
    let put = |o: &mut [u8], at: usize, v: u32| {
        if let Some(d) = o.get_mut(at..at + 4) {
            d.copy_from_slice(&v.to_le_bytes());
        }
    };
    if let Some(d) = out.get_mut(0..2) {
        d.copy_from_slice(b"BM");
    }
    put(out, 2, out.len() as u32);
    put(out, 10, 54);
    put(out, 14, 40);
    put(out, 18, w as u32);
    put(out, 22, h as u32);
    if let Some(d) = out.get_mut(26..30) {
        d.copy_from_slice(&[1, 0, 24, 0]);
    }
    put(out, 34, (stride * h) as u32);
    let (lst, cst) = (pic.mb_w * 16, pic.mb_w * 8);
    let (ox, oy) = (2 * sps.crop_l as usize, 2 * sps.crop_t as usize);
    for y in 0..h {
        let row = 54 + (h - 1 - y) * stride;
        let sy = y + oy;
        for x in 0..w {
            let sx = x + ox;
            let yv = 298 * (rd(pic.y, sy * lst + sx) - 16) + 128;
            let u = rd(pic.cb, (sy >> 1) * cst + (sx >> 1)) - 128;
            let v = rd(pic.cr, (sy >> 1) * cst + (sx >> 1)) - 128;
            if let Some(d) = out.get_mut(row + x * 3..row + x * 3 + 3) {
                d[0] = clip8((yv + 516 * u) >> 8) as u8;
                d[1] = clip8((yv - 100 * u - 208 * v) >> 8) as u8;
                d[2] = clip8((yv + 409 * v) >> 8) as u8;
            }
        }
    }
    Ok(())
}
