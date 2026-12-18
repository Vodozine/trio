//! native — the reviewed hand that enters version-1 native ships on metal
//! (docs/HARBOUR-NATIVE-AGREEMENT.md). Every `unsafe` operation for native modules lives
//! here: the arena, copying code into it, and the one call into module code.
//!
//! Honest boundary: this is a TRUSTED, COOPERATIVE proof. Metal runs privileged with
//! identity-mapped memory and no NX bit, so the module's code grant is writable and its
//! data grants executable at the hardware level. The module runs on Mother's own stack
//! (the stack grant is checked, not separately mapped). A module that overwrites memory
//! or never returns may require restarting Mother.

use crate::ship::{self, Call, Grant, Returned, Status};
use core::ptr::{addr_of_mut, read_volatile, write_volatile};

/// Separately accounted, disjoint grants inside one arena that lives in Mother's own
/// image (.bss). link.ld asserts the image ends below the stack, so this is real RAM
/// that overlaps nothing else of hers.
const CODE: (usize, usize) = (0, 64 * 1024);
pub const CODE_BYTES: usize = CODE.1;
const _: () = assert!(CODE.0 == 0 && CODE_BYTES % 4096 == 0);
// Working memory up to 256 KB: the H.264 ship holds a clip's index, one coded frame
// and the decoded picture's planes there.
const SCRATCH: (usize, usize) = (64 * 1024, 256 * 1024);
const RECORD: (usize, usize) = (320 * 1024, 4096);
const INPUT: (usize, usize) = (324 * 1024, 256 * 1024);
// Output room for one still frame (a canonical 320x240 24-bit BMP, frame::MAX_BYTES).
const OUTPUT: (usize, usize) = (580 * 1024, 232 * 1024);
const _: () = assert!(OUTPUT.1 >= crate::frame::MAX_BYTES);
const _: () = assert!(OUTPUT.0 + OUTPUT.1 <= ARENA_BYTES);

pub const ARENA_BYTES: usize = 812 * 1024;
static mut HELD: u64 = 0;

/// The arena is the host's: metal keeps it in Mother's own image (arena.rs); the desktop
/// asks its operating system for executable memory (desktop/src/arena.rs).
fn base(region: (usize, usize)) -> *mut u8 {
    // SAFETY: only forms a pointer into the host's arena of ARENA_BYTES bytes; region
    // constants lie inside it.
    unsafe { crate::arena::base().add(region.0) }
}
pub fn held() -> u64 {
    // SAFETY: single-threaded kernel; plain read of a counter only this module writes.
    unsafe { read_volatile(addr_of_mut!(HELD)) }
}
fn hold(delta: i64) {
    // SAFETY: as above.
    unsafe { write_volatile(addr_of_mut!(HELD), (held() as i64 + delta) as u64) }
}

pub struct Instance {
    code_len: usize,
    scratch_len: usize,
    entry: usize,
    started: bool,
    stopped: bool,
    released: bool,
}

impl Instance {
    /// Validates, admits to the grant, copies code, zeroes scratch. Refusals enter nothing.
    pub fn new(package: &[u8], kept: &[u8; 32], grant: Grant) -> Result<Instance, &'static str> {
        let h = ship::read(package, kept)?;
        ship::admit(&h, &grant)?;
        if h.payload_len as usize > CODE.1 {
            return Err("code exceeds this hand's budget");
        }
        if grant.scratch as usize > SCRATCH.1 {
            return Err("scratch grant exceeds this hand's budget");
        }
        if held() != 0 {
            return Err("arena still held by another instance");
        }
        let code_len = h.payload_len as usize;
        let scratch_len = grant.scratch as usize;
        let payload = &package[ship::HEADER..ship::HEADER + code_len];
        crate::arena::protect_code(false)?;
        for (i, b) in payload.iter().enumerate() {
            // SAFETY: i < code_len <= CODE.1, inside the code grant.
            unsafe { write_volatile(base(CODE).add(i), *b) }
        }
        for i in 0..scratch_len {
            // SAFETY: i < scratch_len <= SCRATCH.1.
            unsafe { write_volatile(base(SCRATCH).add(i), 0) }
        }
        crate::arena::protect_code(true)?;
        hold((code_len + scratch_len + ship::CALL) as i64);
        Ok(Instance { code_len, scratch_len, entry: h.entry as usize, started: false, stopped: false, released: false })
    }

    /// Stages input bytes into the input grant (Mother-owned copy).
    pub fn stage(&mut self, len: usize, byte: impl Fn(usize) -> u8) -> Result<(), &'static str> {
        if len > INPUT.1 {
            return Err("input exceeds this hand's budget");
        }
        for i in 0..len {
            // SAFETY: i < len <= INPUT.1.
            unsafe { write_volatile(base(INPUT).add(i), byte(i)) }
        }
        Ok(())
    }
    pub fn output(&self, i: usize) -> u8 {
        // SAFETY: callers read below the checked written count (<= OUTPUT.1).
        unsafe { read_volatile(base(OUTPUT).add(i.min(OUTPUT.1 - 1))) }
    }

    fn enter(&mut self, op: u32, flags: u32, input_len: u64, output_cap: u64, budget: u64) -> Result<Returned, &'static str> {
        if self.released {
            return Err("instance released");
        }
        if output_cap as usize > OUTPUT.1 {
            return Err("output exceeds this hand's budget");
        }
        let call = Call {
            op,
            flags,
            input: if input_len > 0 { base(INPUT) as u64 } else { 0 },
            input_len,
            output: if output_cap > 0 { base(OUTPUT) as u64 } else { 0 },
            output_cap,
            scratch: base(SCRATCH) as u64,
            scratch_cap: self.scratch_len as u64,
            budget,
        };
        let before = ship::record(&call);
        let rec = base(RECORD);
        for i in 0..ship::CALL {
            // SAFETY: inside the record grant.
            unsafe { write_volatile(rec.add(i), before[i]) }
        }
        // SAFETY: the reviewed entry. The package was validated against its kept hash and
        // header, the entry offset lies inside the copied payload, and the agreement fixes
        // the Microsoft x64 convention with one pointer argument and a u32 status.
        let status = unsafe {
            let f: extern "win64" fn(*mut u8) -> u32 = core::mem::transmute(base(CODE).add(self.entry));
            f(rec)
        };
        let mut after = [0u8; ship::CALL];
        for i in 0..ship::CALL {
            // SAFETY: inside the record grant.
            after[i] = unsafe { read_volatile(rec.add(i)) };
        }
        ship::check(&before, &after, status)
    }

    pub fn start(&mut self) -> Result<(), &'static str> {
        if self.started {
            return Err("already started");
        }
        self.enter(ship::START, 0, 0, 0, 0)?;
        self.started = true;
        Ok(())
    }
    pub fn step(&mut self, input_len: usize, last: bool, output_cap: usize, budget: u64) -> Result<Returned, &'static str> {
        if !self.started || self.stopped {
            return Err("step outside Start/Stop");
        }
        self.enter(ship::STEP, if last { 1 } else { 0 }, input_len as u64, output_cap as u64, budget)
    }
    pub fn stop(&mut self) -> Result<(), &'static str> {
        if !self.started || self.stopped {
            return Ok(());
        }
        self.enter(ship::STOP, 0, 0, 0, 0)?;
        self.stopped = true;
        Ok(())
    }

    /// Stops, restores RW on code, clears every grant and reads it back. Returns bytes verified clear.
    pub fn release(mut self) -> Result<usize, &'static str> {
        let _ = self.stop();
        self.released = true;
        crate::arena::protect_code(false)?;
        let mut cleared = 0;
        for (region, len) in [(CODE, self.code_len), (SCRATCH, self.scratch_len), (RECORD, ship::CALL), (INPUT, INPUT.1), (OUTPUT, OUTPUT.1)] {
            for i in 0..len {
                // SAFETY: i < len <= region length.
                unsafe { write_volatile(base(region).add(i), 0) }
            }
            for i in 0..len {
                // SAFETY: as above.
                if unsafe { read_volatile(base(region).add(i)) } != 0 {
                    return Err("grant did not clear");
                }
            }
            cleared += len;
        }
        hold(-((self.code_len + self.scratch_len + ship::CALL) as i64));
        Ok(cleared)
    }
}

pub struct Outcome {
    pub written: usize,
    pub calls: u32,
    pub yields: u32,
}

/// Mother's scheduler between calls: stages chunks, grants up to `output_cap` bytes of
/// output when asked, copies every checked output into `sink`, refuses zero progress.
/// Same rules as NativeRun on Windows.
pub fn run(package: &[u8], kept: &[u8; 32], grant: Grant, size: u32, chunk: usize, budget: u64, output_cap: usize, byte: impl Fn(u32) -> u8, sink: &mut [u8]) -> Result<Outcome, &'static str> {
    let mut inst = Instance::new(package, kept, grant)?;
    let result = drive(&mut inst, size, chunk, budget, output_cap, &byte, sink);
    let released = inst.release();
    let o = result?;
    released?;
    Ok(o)
}

fn drive(inst: &mut Instance, size: u32, chunk: usize, budget: u64, output_cap: usize, byte: &impl Fn(u32) -> u8, sink: &mut [u8]) -> Result<Outcome, &'static str> {
    inst.start()?;
    let total = size as usize;
    let chunk = chunk.clamp(1, INPUT.1);
    let mut at = 0usize;
    let mut out_grant = 0usize;
    let mut o = Outcome { written: 0, calls: 0, yields: 0 };
    loop {
        let len = chunk.min(total - at);
        let last = at + len == total;
        let from = at as u32;
        inst.stage(len, |i| byte(from + i as u32))?;
        let r = inst.step(len, last, out_grant, budget)?;
        o.calls += 1;
        let written = r.written as usize;
        let room = sink.get_mut(o.written..o.written + written).ok_or("output exceeds Mother's receive room")?;
        for (i, d) in room.iter_mut().enumerate() {
            *d = inst.output(i);
        }
        o.written += written;
        at += r.consumed as usize;
        let progress = r.consumed > 0 || r.written > 0;
        match r.status {
            Status::Done => break,
            Status::Yield => {
                o.yields += 1;
                if !progress {
                    return Err("zero-progress yield");
                }
            }
            Status::NeedInput => {
                if last && at == total {
                    return Err("more input requested after final");
                }
            }
            Status::NeedOutput => {
                let cap = output_cap.min(OUTPUT.1).min(sink.len() - o.written);
                if out_grant >= cap {
                    return Err("output room exhausted");
                }
                out_grant = cap;
            }
        }
        if o.calls > 1_000_000 {
            return Err("scheduler call budget exceeded");
        }
    }
    inst.stop()?;
    Ok(o)
}
