//! Motion JPEG decoder ship: one still frame from an AVI clip, as a 24-bit BMP.
//! Agreement: docs/HARBOUR-NATIVE-AGREEMENT.md, version 1. No OS, no imports, no
//! writable globals; all state lives in the scratch grant Mother gives it.
//!
//! Input (streamed in any chunk sizes): the 16-byte request "TRIOREQ1" + u64 at_ms
//! little-endian, then the clip bytes (RIFF AVI, stream 0 = MJPEG, `00dc`/`00db`).
//! The ship walks the RIFF structure, copies the frame shown at `at_ms` into scratch,
//! then asks for output room and writes one canonical bottom-up 24-bit BMP.
//! Held JPEG: baseline/extended Huffman (SOF0/SOF1), 8-bit, 1 or 3 components,
//! interleaved single scan, sampling factors 1..2, restart intervals. Refused with a
//! module error: progressive, arithmetic, 12-bit, non-interleaved scans.
//! No panic path may exist in the built payload: a panic inside a ship would hang
//! its host, so every access is checked and build_ship.py --no-panic verifies it.
#![no_std]
#![no_main]

use core::panic::PanicInfo;

#[panic_handler]
fn panic(_: &PanicInfo) -> ! {
    loop {}
}

#[repr(C)]
pub struct Call {
    abi: u32,
    bytes: u32,
    op: u32,
    flags: u32,
    input: u64,
    input_len: u64,
    output: u64,
    output_capacity: u64,
    scratch: u64,
    scratch_capacity: u64,
    consumed: u64,
    written: u64,
    state_used: u64,
    work_budget: u64,
    work_done: u64,
    reserved0: u64,
    reserved1: u64,
}

const MAGIC: u32 = 0x3147_504D; // "MPG1"
const ERR_ABI: u32 = 0x8000_0001;
const ERR_SCRATCH: u32 = 0x8000_0002;
const ERR_NOT_STARTED: u32 = 0x8000_0003;
const ERR_FINISHED: u32 = 0x8000_0004;
const ERR_OPERATION: u32 = 0x8000_0005;
const ERR_REQUEST: u32 = 0x8000_0010; // input does not begin with TRIOREQ1
const ERR_CONTAINER: u32 = 0x8000_0011; // not a RIFF AVI, or it ends mid-structure
const ERR_NO_RATE: u32 = 0x8000_0012; // a frame arrived before the AVI main header
const ERR_BEYOND: u32 = 0x8000_0013; // the requested time is beyond the clip
const ERR_FRAME_ROOM: u32 = 0x8000_0014; // the frame is larger than working memory
const ERR_JPEG: u32 = 0x8000_0015; // malformed JPEG
const ERR_UNSUPPORTED: u32 = 0x8000_0016; // a JPEG feature this ship does not hold
const ERR_PIXELS: u32 = 0x8000_0017; // the frame exceeds the 320x240 frame budget

const MAX_PIXELS: usize = 320 * 240;

const P_REQ: u32 = 0;
const P_RIFF: u32 = 1;
const P_CHUNK: u32 = 2;
const P_LIST: u32 = 3;
const P_AVIH: u32 = 4;
const P_SKIP: u32 = 5;
const P_COPY: u32 = 6;
const P_READY: u32 = 7;
const P_DONE: u32 = 8;

#[repr(C)]
struct State {
    magic: u32,
    phase: u32,
    head: [u8; 16],
    have: u32,
    want: u32,
    skip: u64,
    at_ms: u64,
    us_per_frame: u32,
    frame_index: u32,
    target: u32,
    jpeg_len: u32,
    jpeg_want: u32,
    out_needed: u32,
    after_avih: u64,
}
const STATE_ROOM: usize = 128;
const _: () = assert!(core::mem::size_of::<State>() <= STATE_ROOM);

#[no_mangle]
#[link_section = ".text.entry"]
pub unsafe extern "win64" fn trio_entry(call: *mut Call) -> u32 {
    let c = &mut *call;
    if c.abi != 1 || c.bytes != 120 {
        return ERR_ABI;
    }
    if c.scratch == 0 || (c.scratch_capacity as usize) < STATE_ROOM + 64 {
        return ERR_SCRATCH;
    }
    let scratch = core::slice::from_raw_parts_mut(c.scratch as *mut u8, c.scratch_capacity as usize);
    let (state_bytes, jpeg_room) = scratch.split_at_mut(STATE_ROOM);
    let s = &mut *(state_bytes.as_mut_ptr() as *mut State);
    match c.op {
        1 => {
            for b in state_bytes.iter_mut() {
                *b = 0;
            }
            s.magic = MAGIC;
            s.phase = P_REQ;
            s.want = 16;
            c.state_used = STATE_ROOM as u64;
            0
        }
        3 => {
            for b in scratch.iter_mut() {
                *b = 0;
            }
            c.state_used = 0;
            0
        }
        2 => {
            if s.magic != MAGIC {
                return ERR_NOT_STARTED;
            }
            if s.phase == P_DONE {
                return ERR_FINISHED;
            }
            let input: &[u8] = if c.input_len == 0 { &[] } else { core::slice::from_raw_parts(c.input as *const u8, c.input_len as usize) };
            let output: &mut [u8] = if c.output_capacity == 0 { &mut [] } else { core::slice::from_raw_parts_mut(c.output as *mut u8, c.output_capacity as usize) };
            let (status, consumed, written, work) = step(s, jpeg_room, input, c.flags & 1 != 0, output, c.work_budget);
            c.consumed = consumed;
            c.written = written;
            c.work_done = work;
            c.state_used = (STATE_ROOM + s.jpeg_len as usize) as u64;
            status
        }
        _ => ERR_OPERATION,
    }
}

fn le32(b: &[u8], at: usize) -> u32 {
    match b.get(at..at + 4) {
        Some(x) => u32::from_le_bytes([x[0], x[1], x[2], x[3]]),
        None => 0,
    }
}

/// One Step: returns (status, consumed, written, work_done).
fn step(s: &mut State, jpeg: &mut [u8], input: &[u8], last: bool, output: &mut [u8], budget: u64) -> (u32, u64, u64, u64) {
    let mut i = 0usize;
    let mut work = 0u64;
    while s.phase < P_READY && i < input.len() && work < budget {
        match s.phase {
            P_SKIP => {
                let n = (s.skip.min((input.len() - i) as u64)).min(budget - work);
                i += n as usize;
                work += n;
                s.skip -= n;
                if s.skip == 0 {
                    s.phase = P_CHUNK;
                    s.want = 8;
                    s.have = 0;
                }
            }
            P_COPY => {
                let n = ((s.jpeg_want - s.jpeg_len) as usize).min(input.len() - i).min((budget - work) as usize);
                let at = s.jpeg_len as usize;
                match (jpeg.get_mut(at..at + n), input.get(i..i + n)) {
                    (Some(d), Some(src)) => d.copy_from_slice(src),
                    _ => return (ERR_FRAME_ROOM, i as u64, 0, work),
                }
                i += n;
                work += n as u64;
                s.jpeg_len += n as u32;
                if s.jpeg_len == s.jpeg_want {
                    let frame = match jpeg.get(..s.jpeg_len as usize) {
                        Some(f) => f,
                        None => return (ERR_FRAME_ROOM, i as u64, 0, work),
                    };
                    match bmp_size(frame) {
                        Ok(n) => s.out_needed = n as u32,
                        Err(e) => return (e, i as u64, 0, work),
                    }
                    s.phase = P_READY;
                }
            }
            _ => {
                let at = s.have as usize;
                if let (Some(d), Some(b)) = (s.head.get_mut(at), input.get(i)) {
                    *d = *b;
                }
                s.have += 1;
                i += 1;
                work += 1;
                if s.have == s.want {
                    if let Err(e) = header(s, jpeg.len()) {
                        return (e, i as u64, 0, work);
                    }
                }
            }
        }
    }
    let consumed = i as u64;
    if s.phase == P_READY {
        if work >= budget {
            return (1, consumed, 0, work);
        }
        let needed = s.out_needed as usize;
        if output.len() < needed {
            return (3, consumed, 0, work);
        }
        let frame = match jpeg.get(..s.jpeg_len as usize) {
            Some(f) => f,
            None => return (ERR_FRAME_ROOM, consumed, 0, work),
        };
        let out = match output.get_mut(..needed) {
            Some(o) => o,
            None => return (3, consumed, 0, work),
        };
        if let Err(e) = decode(frame, out) {
            return (e, consumed, 0, work);
        }
        s.phase = P_DONE;
        return (0, consumed, needed as u64, work + 1);
    }
    if i < input.len() {
        return (1, consumed, 0, work); // work allowance spent: yield with progress
    }
    if last {
        let e = if s.us_per_frame != 0 && s.phase == P_CHUNK && s.have == 0 && s.frame_index > 0 { ERR_BEYOND } else { ERR_CONTAINER };
        return (e, consumed, 0, work);
    }
    (2, consumed, 0, work)
}

/// A fixed-size header has arrived in `s.head`; act on it.
fn header(s: &mut State, jpeg_room: usize) -> Result<(), u32> {
    let h = s.head;
    s.have = 0;
    match s.phase {
        P_REQ => {
            if &h[..8] != b"TRIOREQ1" {
                return Err(ERR_REQUEST);
            }
            s.at_ms = u64::from_le_bytes([h[8], h[9], h[10], h[11], h[12], h[13], h[14], h[15]]);
            s.phase = P_RIFF;
            s.want = 12;
        }
        P_RIFF => {
            if &h[..4] != b"RIFF" || &h[8..12] != b"AVI " {
                return Err(ERR_CONTAINER);
            }
            s.phase = P_CHUNK;
            s.want = 8;
        }
        P_LIST => {
            s.phase = P_CHUNK;
            s.want = 8;
        }
        P_AVIH => {
            s.us_per_frame = le32(&h, 0);
            if s.us_per_frame == 0 {
                return Err(ERR_NO_RATE);
            }
            let t = s.at_ms.saturating_mul(1000) / s.us_per_frame as u64;
            s.target = if t > u32::MAX as u64 { u32::MAX } else { t as u32 };
            s.skip = s.after_avih;
            if s.skip == 0 {
                s.phase = P_CHUNK;
                s.want = 8;
            } else {
                s.phase = P_SKIP;
            }
        }
        _ => {
            // P_CHUNK: fourcc + size
            let size = le32(&h, 4) as u64;
            let padded = size + (size & 1);
            let fcc = [h[0], h[1], h[2], h[3]];
            if &fcc == b"LIST" || &fcc == b"RIFF" {
                s.phase = P_LIST;
                s.want = 4;
            } else if &fcc == b"avih" {
                if size < 4 {
                    return Err(ERR_CONTAINER);
                }
                s.after_avih = padded - 4;
                s.phase = P_AVIH;
                s.want = 4;
            } else if fcc[0] == b'0' && fcc[1] == b'0' && fcc[2] == b'd' && (fcc[3] == b'c' || fcc[3] == b'b') {
                if s.us_per_frame == 0 {
                    return Err(ERR_NO_RATE);
                }
                if s.frame_index == s.target {
                    if size as usize > jpeg_room || size == 0 {
                        return Err(if size == 0 { ERR_JPEG } else { ERR_FRAME_ROOM });
                    }
                    s.jpeg_want = size as u32;
                    s.jpeg_len = 0;
                    s.phase = P_COPY;
                } else {
                    s.frame_index += 1;
                    s.skip = padded;
                    s.phase = if padded == 0 { P_CHUNK } else { P_SKIP };
                    s.want = 8;
                }
            } else {
                s.skip = padded;
                s.phase = if padded == 0 { P_CHUNK } else { P_SKIP };
                s.want = 8;
            }
        }
    }
    Ok(())
}

// ---------------------------------------------------------------- JPEG

const ZIGZAG: [u8; 64] = [
    0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28, 35, 42, 49, 56, 57,
    50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
];

#[derive(Clone, Copy)]
struct Huff {
    present: bool,
    maxcode: [i32; 18],
    valptr: [i32; 17],
    mincode: [i32; 17],
    vals: [u8; 256],
}
const NO_HUFF: Huff = Huff { present: false, maxcode: [-1; 18], valptr: [0; 17], mincode: [0; 17], vals: [0; 256] };

#[derive(Clone, Copy)]
struct Comp {
    id: u8,
    h: usize,
    v: usize,
    tq: usize,
    td: usize,
    ta: usize,
    pred: i32,
}
const NO_COMP: Comp = Comp { id: 0, h: 1, v: 1, tq: 0, td: 0, ta: 0, pred: 0 };

struct Frame {
    width: usize,
    height: usize,
    ncomp: usize,
    comps: [Comp; 3],
}

fn be16(b: &[u8], at: usize) -> Result<usize, u32> {
    match b.get(at..at + 2) {
        Some(x) => Ok(((x[0] as usize) << 8) | x[1] as usize),
        None => Err(ERR_JPEG),
    }
}

/// Reads the frame header only: the BMP byte count the ship will need.
fn bmp_size(j: &[u8]) -> Result<usize, u32> {
    let f = frame_header(j)?;
    Ok(54 + ((f.width * 3 + 3) & !3) * f.height)
}

fn frame_header(j: &[u8]) -> Result<Frame, u32> {
    if j.get(..2) != Some(&[0xFF, 0xD8]) {
        return Err(ERR_JPEG);
    }
    let mut at = 2;
    loop {
        let (m, seg, next) = segment(j, at)?;
        match m {
            0xC0 | 0xC1 => return sof(seg),
            0xC2 | 0xC3 | 0xC5..=0xC7 | 0xC9..=0xCB | 0xCD..=0xCF => return Err(ERR_UNSUPPORTED),
            0xDA | 0xD9 => return Err(ERR_JPEG),
            _ => {}
        }
        at = next;
    }
}

/// The marker at `at` (after fill bytes), its payload and the offset after it.
fn segment(j: &[u8], mut at: usize) -> Result<(u8, &[u8], usize), u32> {
    if j.get(at) != Some(&0xFF) {
        return Err(ERR_JPEG);
    }
    while j.get(at) == Some(&0xFF) {
        at += 1;
    }
    let m = *j.get(at).ok_or(ERR_JPEG)?;
    at += 1;
    if m == 0xD9 || (0xD0..=0xD7).contains(&m) || m == 0x01 {
        return Ok((m, &[], at));
    }
    let len = be16(j, at)?;
    if len < 2 {
        return Err(ERR_JPEG);
    }
    let seg = j.get(at + 2..at + len).ok_or(ERR_JPEG)?;
    Ok((m, seg, at + len))
}

fn sof(seg: &[u8]) -> Result<Frame, u32> {
    if *seg.first().ok_or(ERR_JPEG)? != 8 {
        return Err(ERR_UNSUPPORTED);
    }
    let height = be16(seg, 1)?;
    let width = be16(seg, 3)?;
    let ncomp = *seg.get(5).ok_or(ERR_JPEG)? as usize;
    if width == 0 || height == 0 {
        return Err(ERR_UNSUPPORTED); // DNL-defined height is not held
    }
    if width > MAX_PIXELS || height > MAX_PIXELS || width * height > MAX_PIXELS {
        return Err(ERR_PIXELS);
    }
    if ncomp != 1 && ncomp != 3 {
        return Err(ERR_UNSUPPORTED);
    }
    let mut comps = [NO_COMP; 3];
    for (k, c) in comps.iter_mut().enumerate().take(ncomp) {
        let p = seg.get(6 + 3 * k..9 + 3 * k).ok_or(ERR_JPEG)?;
        let (h, v) = ((p[1] >> 4) as usize, (p[1] & 15) as usize);
        if !(1..=2).contains(&h) || !(1..=2).contains(&v) || p[2] > 3 {
            return Err(ERR_UNSUPPORTED);
        }
        *c = Comp { id: p[0], h, v, tq: p[2] as usize, td: 0, ta: 0, pred: 0 };
    }
    Ok(Frame { width, height, ncomp, comps })
}

fn dqt(seg: &[u8], q: &mut [[u16; 64]; 4]) -> Result<(), u32> {
    let mut at = 0;
    while at < seg.len() {
        let pq = seg[at] >> 4;
        let tq = (seg[at] & 15) as usize;
        at += 1;
        let table = q.get_mut(tq).ok_or(ERR_JPEG)?;
        for k in 0..64 {
            let v = if pq == 0 {
                *seg.get(at + k).ok_or(ERR_JPEG)? as u16
            } else {
                be16(seg, at + 2 * k)? as u16
            };
            let z = ZIGZAG[k & 63] as usize;
            table[z & 63] = v;
        }
        at += if pq == 0 { 64 } else { 128 };
    }
    Ok(())
}

fn dht(seg: &[u8], dc: &mut [Huff; 4], ac: &mut [Huff; 4]) -> Result<(), u32> {
    let mut at = 0;
    while at < seg.len() {
        let tc = seg[at] >> 4;
        let th = (seg[at] & 15) as usize;
        let counts = seg.get(at + 1..at + 17).ok_or(ERR_JPEG)?;
        let total: usize = counts.iter().map(|&c| c as usize).sum();
        if total > 256 {
            return Err(ERR_JPEG);
        }
        let vals = seg.get(at + 17..at + 17 + total).ok_or(ERR_JPEG)?;
        let t = match tc {
            0 => dc.get_mut(th),
            1 => ac.get_mut(th),
            _ => None,
        }
        .ok_or(ERR_JPEG)?;
        *t = NO_HUFF;
        t.present = true;
        for (d, s) in t.vals.iter_mut().zip(vals.iter()) {
            *d = *s;
        }
        let mut code = 0i32;
        let mut k = 0i32;
        for len in 1..=16usize {
            let n = counts[(len - 1) & 15] as i32;
            if n > 0 {
                t.valptr[len] = k;
                t.mincode[len] = code;
                code += n;
                k += n;
                t.maxcode[len] = code - 1;
            } else {
                t.maxcode[len] = -1;
            }
            code <<= 1;
        }
        t.maxcode[17] = i32::MAX;
        at += 17 + total;
    }
    Ok(())
}

struct Bits<'a> {
    data: &'a [u8],
    at: usize,
    acc: u32,
    n: u32,
    marker: bool,
}

impl<'a> Bits<'a> {
    fn bit(&mut self) -> Result<u32, u32> {
        if self.n == 0 {
            let mut b = 0u8;
            if !self.marker {
                b = *self.data.get(self.at).ok_or(ERR_JPEG)?;
                if b == 0xFF {
                    let next = *self.data.get(self.at + 1).ok_or(ERR_JPEG)?;
                    if next == 0 {
                        self.at += 2;
                    } else {
                        self.marker = true; // a marker: feed zeros, as decoders do
                        b = 0;
                    }
                } else {
                    self.at += 1;
                }
            }
            self.acc = b as u32;
            self.n = 8;
        }
        self.n -= 1;
        Ok((self.acc >> self.n) & 1)
    }
    fn bits(&mut self, count: u32) -> Result<i32, u32> {
        let mut v = 0i32;
        for _ in 0..count {
            v = (v << 1) | self.bit()? as i32;
        }
        Ok(v)
    }
    fn decode(&mut self, t: &Huff) -> Result<u8, u32> {
        let mut code = 0i32;
        for len in 1..=16usize {
            code = (code << 1) | self.bit()? as i32;
            if code <= t.maxcode[len] {
                let k = t.valptr[len] + code - t.mincode[len];
                return t.vals.get(k as usize).copied().ok_or(ERR_JPEG);
            }
        }
        Err(ERR_JPEG)
    }
    /// After a restart interval: skip to the byte boundary and past RSTn.
    fn restart(&mut self) -> Result<(), u32> {
        self.n = 0;
        self.marker = false;
        if self.data.get(self.at) == Some(&0xFF) {
            let mut k = self.at + 1;
            while self.data.get(k) == Some(&0xFF) {
                k += 1;
            }
            match self.data.get(k) {
                Some(m) if (0xD0..=0xD7).contains(m) => {
                    self.at = k + 1;
                    Ok(())
                }
                _ => Err(ERR_JPEG),
            }
        } else {
            Err(ERR_JPEG)
        }
    }
}

fn extend(v: i32, s: u32) -> i32 {
    if s == 0 {
        0
    } else if v < (1 << (s - 1)) {
        v - (1 << s) + 1
    } else {
        v
    }
}

/// Decodes one 8x8 block into `out` (stride 8 within a 16-wide plane area).
fn block(b: &mut Bits, dc: &Huff, ac: &Huff, q: &[u16; 64], pred: &mut i32, out: &mut [u8; 256], ox: usize, oy: usize) -> Result<(), u32> {
    let mut coef = [0i32; 64];
    let s = b.decode(dc)? as u32;
    if s > 11 {
        return Err(ERR_JPEG);
    }
    let diff = extend(b.bits(s)?, s);
    *pred = pred.wrapping_add(diff);
    coef[0] = pred.wrapping_mul(q[0] as i32);
    let mut k = 1usize;
    while k < 64 {
        let rs = b.decode(ac)?;
        let (r, s) = ((rs >> 4) as usize, (rs & 15) as u32);
        if s == 0 {
            if r == 15 {
                k += 16;
                continue;
            }
            break; // end of block
        }
        k += r;
        if k > 63 {
            return Err(ERR_JPEG);
        }
        let z = ZIGZAG[k & 63] as usize & 63;
        coef[z] = extend(b.bits(s)?, s).wrapping_mul(q[z] as i32);
        k += 1;
    }
    idct(&coef, out, ox, oy);
    Ok(())
}

// libjpeg's accurate integer inverse DCT (jidctint.c, "islow"), 13-bit constants.
const CB: i32 = 13;
const P1: i32 = 2;
fn descale(x: i32, n: i32) -> i32 {
    x.wrapping_add(1 << (n - 1)) >> n
}
fn idct(c: &[i32; 64], out: &mut [u8; 256], ox: usize, oy: usize) {
    let mut ws = [0i32; 64];
    for col in 0..8 {
        let i = |r: usize| c[(r * 8 + col) & 63];
        if i(1) == 0 && i(2) == 0 && i(3) == 0 && i(4) == 0 && i(5) == 0 && i(6) == 0 && i(7) == 0 {
            let dc = i(0).wrapping_shl(P1 as u32);
            for r in 0..8 {
                ws[(r * 8 + col) & 63] = dc;
            }
            continue;
        }
        let o = odd_even(i(0), i(1), i(2), i(3), i(4), i(5), i(6), i(7));
        for r in 0..8 {
            ws[(r * 8 + col) & 63] = descale(o[r], CB - P1);
        }
    }
    for row in 0..8 {
        let w = |k: usize| ws[(row * 8 + k) & 63];
        let o = odd_even(w(0), w(1), w(2), w(3), w(4), w(5), w(6), w(7));
        for x in 0..8 {
            out[((oy + row) * 16 + ox + x) & 255] = clamp(descale(o[x], CB + P1 + 3).wrapping_add(128));
        }
    }
}
fn odd_even(i0: i32, i1: i32, i2: i32, i3: i32, i4: i32, i5: i32, i6: i32, i7: i32) -> [i32; 8] {
    let m = |a: i32, k: i32| a.wrapping_mul(k);
    let z1 = m(i2.wrapping_add(i6), 4433);
    let t2 = z1.wrapping_add(m(i6, -15137));
    let t3 = z1.wrapping_add(m(i2, 6270));
    let t0 = i0.wrapping_add(i4).wrapping_shl(CB as u32);
    let t1 = i0.wrapping_sub(i4).wrapping_shl(CB as u32);
    let (t10, t13, t11, t12) = (t0.wrapping_add(t3), t0.wrapping_sub(t3), t1.wrapping_add(t2), t1.wrapping_sub(t2));
    let (a0, a1, a2, a3) = (i7, i5, i3, i1);
    let z1 = a0.wrapping_add(a3);
    let z2 = a1.wrapping_add(a2);
    let z3 = a0.wrapping_add(a2);
    let z4 = a1.wrapping_add(a3);
    let z5 = m(z3.wrapping_add(z4), 9633);
    let (b0, b1, b2, b3) = (m(a0, 2446), m(a1, 16819), m(a2, 25172), m(a3, 12299));
    let (z1, z2) = (m(z1, -7373), m(z2, -20995));
    let z3 = m(z3, -16069).wrapping_add(z5);
    let z4 = m(z4, -3196).wrapping_add(z5);
    let b0 = b0.wrapping_add(z1).wrapping_add(z3);
    let b1 = b1.wrapping_add(z2).wrapping_add(z4);
    let b2 = b2.wrapping_add(z2).wrapping_add(z3);
    let b3 = b3.wrapping_add(z1).wrapping_add(z4);
    [
        t10.wrapping_add(b3),
        t11.wrapping_add(b2),
        t12.wrapping_add(b1),
        t13.wrapping_add(b0),
        t13.wrapping_sub(b0),
        t12.wrapping_sub(b1),
        t11.wrapping_sub(b2),
        t10.wrapping_sub(b3),
    ]
}

fn clamp(v: i32) -> u8 {
    if v < 0 {
        0
    } else if v > 255 {
        255
    } else {
        v as u8
    }
}

fn decode(j: &[u8], out: &mut [u8]) -> Result<(), u32> {
    let mut q = [[0u16; 64]; 4];
    let mut dc = [NO_HUFF; 4];
    let mut ac = [NO_HUFF; 4];
    let mut frame: Option<Frame> = None;
    let mut ri = 0usize;
    let mut at = 2usize;
    let scan_at;
    loop {
        let (m, seg, next) = segment(j, at)?;
        match m {
            0xDB => dqt(seg, &mut q)?,
            0xC4 => dht(seg, &mut dc, &mut ac)?,
            0xDD => ri = be16(seg, 0)?,
            0xC0 | 0xC1 => frame = Some(sof(seg)?),
            0xC2 | 0xC3 | 0xC5..=0xC7 | 0xC9..=0xCB | 0xCD..=0xCF | 0xCC => return Err(ERR_UNSUPPORTED),
            0xDA => {
                let f = frame.as_mut().ok_or(ERR_JPEG)?;
                let ns = *seg.first().ok_or(ERR_JPEG)? as usize;
                if ns != f.ncomp {
                    return Err(ERR_UNSUPPORTED); // non-interleaved scans are not held
                }
                for k in 0..ns {
                    let p = seg.get(1 + 2 * k..3 + 2 * k).ok_or(ERR_JPEG)?;
                    let c = f.comps.iter_mut().take(f.ncomp).find(|c| c.id == p[0]).ok_or(ERR_JPEG)?;
                    c.td = (p[1] >> 4) as usize & 3;
                    c.ta = (p[1] & 15) as usize & 3;
                }
                scan_at = next;
                break;
            }
            0xD9 => return Err(ERR_JPEG),
            _ => {}
        }
        at = next;
    }
    let mut f = frame.ok_or(ERR_JPEG)?;
    for c in f.comps.iter().take(f.ncomp) {
        if !dc[c.td & 3].present || !ac[c.ta & 3].present {
            return Err(ERR_UNSUPPORTED); // tables omitted (AVI1-style defaults) are not held
        }
    }
    // sof() holds every factor to 1..=2; max(1) states it where the compiler can see it.
    let hmax = f.comps.iter().take(f.ncomp).map(|c| c.h).max().unwrap_or(1).max(1);
    let vmax = f.comps.iter().take(f.ncomp).map(|c| c.v).max().unwrap_or(1).max(1);
    if hmax > 2 || vmax > 2 {
        return Err(ERR_UNSUPPORTED);
    }
    let mw = if hmax == 2 { 16 } else { 8 };
    let mh = if vmax == 2 { 16 } else { 8 };
    let mcux = (f.width + mw - 1) / mw;
    let mcuy = (f.height + mh - 1) / mh;
    let mcux = mcux.max(1);
    let stride = (f.width * 3 + 3) & !3;
    if out.len() != 54 + stride * f.height {
        return Err(ERR_PIXELS);
    }
    // Canonical bottom-up 24-bit BMP header.
    for b in out.iter_mut() {
        *b = 0;
    }
    let file = out.len() as u32;
    let put = |o: &mut [u8], at: usize, v: u32| {
        if let Some(d) = o.get_mut(at..at + 4) {
            d.copy_from_slice(&v.to_le_bytes());
        }
    };
    if let Some(d) = out.get_mut(0..2) {
        d.copy_from_slice(b"BM");
    }
    put(out, 2, file);
    put(out, 10, 54);
    put(out, 14, 40);
    put(out, 18, f.width as u32);
    put(out, 22, f.height as u32);
    if let Some(d) = out.get_mut(26..30) {
        d.copy_from_slice(&[1, 0, 24, 0]);
    }
    put(out, 34, (stride * f.height) as u32);

    let mut bits = Bits { data: j, at: scan_at, acc: 0, n: 0, marker: false };
    let mut planes = [[0u8; 256]; 3];
    let mut m = 0usize;
    let mut since = 0usize;
    for my in 0..mcuy {
    for mx in 0..mcux {
        if ri > 0 && m > 0 && since == ri {
            since = 0;
            bits.restart()?;
            for c in f.comps.iter_mut() {
                c.pred = 0;
            }
        }
        for k in 0..f.ncomp {
            let c = &mut f.comps[k % 3];
            let plane = &mut planes[k % 3];
            for by in 0..c.v {
                for bx in 0..c.h {
                    block(&mut bits, &dc[c.td & 3], &ac[c.ta & 3], &q[c.tq & 3], &mut c.pred, plane, bx * 8, by * 8)?;
                }
            }
        }
        m += 1;
        since += 1;
        let (x0, y0) = (mx * mw, my * mh);
        for py in 0..mh {
            let y = y0 + py;
            if y >= f.height {
                break;
            }
            let row = 54 + (f.height - 1 - y) * stride;
            for px in 0..mw {
                let x = x0 + px;
                if x >= f.width {
                    break;
                }
                let sample = |k: usize| -> i32 {
                    let c = &f.comps[k % 3];
                    let sx = (px * c.h) >> (hmax - 1); // factors are 1 or 2
                    let sy = (py * c.v) >> (vmax - 1);
                    planes[k % 3][(sy * 16 + sx) & 255] as i32
                };
                let (r, g, b) = if f.ncomp == 1 {
                    let yv = clamp(sample(0));
                    (yv, yv, yv)
                } else {
                    let (yv, cb, cr) = (sample(0) << 16, sample(1) - 128, sample(2) - 128);
                    let half = 1 << 15;
                    (
                        clamp((yv + 91881 * cr + half) >> 16),
                        clamp((yv - 22554 * cb - 46802 * cr + half) >> 16),
                        clamp((yv + 116130 * cb + half) >> 16),
                    )
                };
                if let Some(d) = out.get_mut(row + x * 3..row + x * 3 + 3) {
                    d[0] = b;
                    d[1] = g;
                    d[2] = r;
                }
            }
        }
    }
    }
    Ok(())
}
