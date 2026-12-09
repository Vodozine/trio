//! H.264 key-frame decoder ship: one still frame from an MP4 clip, as a 24-bit BMP.
//! Agreement: docs/HARBOUR-NATIVE-AGREEMENT.md, version 1. No OS, no imports, no
//! writable globals; all state lives in the scratch grant Mother gives it.
//!
//! Input (streamed in any chunk sizes): the 16-byte request "TRIOREQ1" + u64 at_ms
//! little-endian, then the clip bytes (MP4 with its index, `moov`, before the media).
//! The ship walks the top-level boxes, keeps `moov`, finds the sample shown at
//! `at_ms` in the video track, skips forward to it, copies it into scratch, then asks
//! for output room and writes one canonical bottom-up 24-bit BMP.
//! Held H.264: CAVLC, I slices (I4x4, I16x16, I_PCM), 4:2:0 8-bit progressive frames,
//! any number of slices, deblocking. Refused with a named module error: CABAC, frames
//! that depend on other frames (P/B), interlace, 8x8 transform, scaling matrices.
//! The core lives in decoder.rs, shared with the test tool host.rs.
//! No panic path may exist in the built payload: build_ship.py --no-panic verifies it.
#![no_std]
#![no_main]
#![allow(dead_code)]

use core::panic::PanicInfo;

#[panic_handler]
fn panic(_: &PanicInfo) -> ! {
    loop {}
}

include!("decoder.rs");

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

const MAGIC: u32 = 0x3134_3248; // "H241"
const ERR_ABI: u32 = 0x8000_0001;
const ERR_SCRATCH: u32 = 0x8000_0002;
const ERR_NOT_STARTED: u32 = 0x8000_0003;
const ERR_FINISHED: u32 = 0x8000_0004;
const ERR_OPERATION: u32 = 0x8000_0005;

const P_REQ: u32 = 0;
const P_BOX: u32 = 1;
const P_BIG: u32 = 2;
const P_SKIP: u32 = 3;
const P_MOOV: u32 = 4;
const P_SEEK: u32 = 5;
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
    pos: u64,
    kind: [u8; 4],
    buf_len: u32,
    buf_want: u32,
    out_needed: u32,
    index: Index,
}

// Scratch layout: state | buffer (moov, then the sample) | Y | Cb | Cr | counts | modes | info.
const STATE_ROOM: usize = 1024;
const BUF_ROOM: usize = 131072;
const Y_ROOM: usize = MAX_MBS * 256;
const C_ROOM: usize = MAX_MBS * 64;
const TC_ROOM: usize = MAX_MBS * 24;
const MODE_ROOM: usize = MAX_MBS * 16;
const INFO_ROOM: usize = MAX_MBS * 8;
const SCRATCH_NEED: usize = STATE_ROOM + BUF_ROOM + Y_ROOM + 2 * C_ROOM + TC_ROOM + MODE_ROOM + INFO_ROOM;
const _: () = assert!(core::mem::size_of::<State>() <= STATE_ROOM);
const _: () = assert!(SCRATCH_NEED <= 262144);

#[no_mangle]
#[link_section = ".text.entry"]
pub unsafe extern "win64" fn trio_entry(call: *mut Call) -> u32 {
    let c = &mut *call;
    if c.abi != 1 || c.bytes != 120 {
        return ERR_ABI;
    }
    if c.scratch == 0 || (c.scratch_capacity as usize) < SCRATCH_NEED || c.scratch & 7 != 0 {
        return ERR_SCRATCH;
    }
    let scratch = core::slice::from_raw_parts_mut(c.scratch as *mut u8, c.scratch_capacity as usize);
    let (state_bytes, rest) = scratch.split_at_mut(STATE_ROOM);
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
            let (status, consumed, written, work) = step(s, rest, input, c.flags & 1 != 0, output, c.work_budget);
            c.consumed = consumed;
            c.written = written;
            c.work_done = work;
            c.state_used = if s.phase >= P_READY { SCRATCH_NEED as u64 } else { (STATE_ROOM + s.buf_len as usize) as u64 };
            status
        }
        _ => ERR_OPERATION,
    }
}

/// One Step: returns (status, consumed, written, work_done).
fn step(s: &mut State, rest: &mut [u8], input: &[u8], last: bool, output: &mut [u8], budget: u64) -> (u32, u64, u64, u64) {
    let mut i = 0usize;
    let mut work = 0u64;
    while s.phase < P_READY && i < input.len() && work < budget {
        let avail = (input.len() - i) as u64;
        match s.phase {
            P_SKIP | P_SEEK => {
                let n = s.skip.min(avail).min(budget - work);
                i += n as usize;
                work += n;
                s.skip -= n;
                s.pos += n;
                if s.skip == 0 {
                    if s.phase == P_SKIP {
                        s.phase = P_BOX;
                        s.want = 8;
                        s.have = 0;
                    } else {
                        s.phase = P_COPY;
                        s.buf_len = 0;
                    }
                }
            }
            P_MOOV | P_COPY => {
                let n = ((s.buf_want - s.buf_len) as u64).min(avail).min(budget - work) as usize;
                let at = s.buf_len as usize;
                match (rest.get_mut(at..at + n), input.get(i..i + n)) {
                    (Some(d), Some(src)) if at + n <= BUF_ROOM => d.copy_from_slice(src),
                    _ => return (ERR_ROOM, i as u64, 0, work),
                }
                i += n;
                work += n as u64;
                s.pos += n as u64;
                s.buf_len += n as u32;
                if s.buf_len == s.buf_want {
                    let r = if s.phase == P_MOOV { index(s, rest) } else { Ok(()) };
                    if let Err(e) = r {
                        return (e, i as u64, 0, work);
                    }
                    if s.phase == P_COPY {
                        s.phase = P_READY;
                    }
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
                if s.phase != P_REQ {
                    s.pos += 1;
                }
                if s.have == s.want {
                    if let Err(e) = header(s) {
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
        let out = match output.get_mut(..needed) {
            Some(o) => o,
            None => return (3, consumed, 0, work),
        };
        if let Err(e) = picture(s, rest, out) {
            return (e, consumed, 0, work);
        }
        s.phase = P_DONE;
        return (0, consumed, needed as u64, work + 1);
    }
    if i < input.len() {
        return (1, consumed, 0, work);
    }
    if last {
        return (ERR_CONTAINER, consumed, 0, work);
    }
    (2, consumed, 0, work)
}

/// A fixed-size header has arrived in `s.head`; act on it.
fn header(s: &mut State) -> Result<(), u32> {
    let h = s.head;
    s.have = 0;
    match s.phase {
        P_REQ => {
            if &h[..8] != b"TRIOREQ1" {
                return Err(ERR_REQUEST);
            }
            s.at_ms = u64::from_le_bytes([h[8], h[9], h[10], h[11], h[12], h[13], h[14], h[15]]);
            s.phase = P_BOX;
            s.want = 8;
        }
        P_BIG => {
            let size = be64(&h, 0);
            if size < 16 {
                return Err(ERR_CONTAINER);
            }
            enter(s, size - 16)?;
        }
        _ => {
            // P_BOX: size + type
            let size = be32(&h, 0) as u64;
            s.kind = [h[4], h[5], h[6], h[7]];
            if size == 1 {
                s.phase = P_BIG;
                s.want = 8;
            } else if size < 8 {
                return Err(ERR_CONTAINER); // a box running to the end of the file is not walked
            } else {
                enter(s, size - 8)?;
            }
        }
    }
    Ok(())
}

/// A top-level box's payload of `len` bytes begins.
fn enter(s: &mut State, len: u64) -> Result<(), u32> {
    if &s.kind == b"moov" {
        if len as usize > BUF_ROOM || len == 0 {
            return Err(if len == 0 { ERR_CONTAINER } else { ERR_ROOM });
        }
        s.buf_want = len as u32;
        s.buf_len = 0;
        s.phase = P_MOOV;
    } else if &s.kind == b"mdat" {
        return Err(ERR_ORDER);
    } else if len == 0 {
        s.phase = P_BOX;
        s.want = 8;
    } else {
        s.skip = len;
        s.phase = P_SKIP;
    }
    Ok(())
}

/// The whole moov has arrived: find the frame, then skip forward to it.
fn index(s: &mut State, rest: &mut [u8]) -> Result<(), u32> {
    let moov = rest.get_mut(..s.buf_len as usize).ok_or(ERR_ROOM)?;
    let ix = parse_moov(moov, s.at_ms)?;
    s.out_needed = bmp_size(&ix.sps)? as u32;
    if ix.sample_size as usize > BUF_ROOM {
        return Err(ERR_ROOM);
    }
    if ix.sample_size == 0 || ix.sample_off < s.pos {
        return Err(ERR_CONTAINER);
    }
    s.index = ix;
    s.buf_want = ix.sample_size;
    s.buf_len = 0;
    s.skip = ix.sample_off - s.pos;
    if s.skip == 0 {
        s.phase = P_COPY;
    } else {
        s.phase = P_SEEK;
    }
    Ok(())
}

fn picture(s: &mut State, rest: &mut [u8], out: &mut [u8]) -> Result<(), u32> {
    let (buf, r) = rest.split_at_mut(BUF_ROOM.min(rest.len()));
    let sample = buf.get_mut(..s.buf_len as usize).ok_or(ERR_ROOM)?;
    if r.len() < Y_ROOM + 2 * C_ROOM + TC_ROOM + MODE_ROOM + INFO_ROOM {
        return Err(ERR_ROOM);
    }
    let (y, r) = r.split_at_mut(Y_ROOM);
    let (cb, r) = r.split_at_mut(C_ROOM);
    let (cr, r) = r.split_at_mut(C_ROOM);
    let (tc, r) = r.split_at_mut(TC_ROOM);
    let (modes, r) = r.split_at_mut(MODE_ROOM);
    let (info, _) = r.split_at_mut(INFO_ROOM);
    let ix = s.index;
    let mut pic = Pic { y, cb, cr, tc, modes, info, mb_w: ix.sps.mb_w as usize, mb_h: ix.sps.mb_h as usize };
    decode_frame(sample, ix.length_size, &ix.sps, &ix.pps, &mut pic)?;
    write_bmp(&pic, &ix.sps, out)
}
