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
use core::fmt::Write;
use core::ptr::{addr_of_mut, read_volatile, write_volatile};

/// Separately accounted, disjoint grants inside one arena that lives in Mother's own
/// image (.bss). link.ld asserts the image ends below the stack, so this is real RAM
/// that overlaps nothing else of hers.
const CODE: (usize, usize) = (0, 64 * 1024);
const SCRATCH: (usize, usize) = (64 * 1024, 128 * 1024);
const RECORD: (usize, usize) = (192 * 1024, 4096);
const INPUT: (usize, usize) = (196 * 1024, 256 * 1024);
const OUTPUT: (usize, usize) = (452 * 1024, 4096);
const ARENA_BYTES: usize = 512 * 1024;
const _: () = assert!(OUTPUT.0 + OUTPUT.1 <= ARENA_BYTES);

#[repr(C, align(4096))]
struct Arena([u8; ARENA_BYTES]);
static mut ARENA: Arena = Arena([0; ARENA_BYTES]);
static mut HELD: u64 = 0;

fn base(region: (usize, usize)) -> *mut u8 {
    // SAFETY: only forms a pointer into the static arena; region constants lie inside it.
    unsafe { (addr_of_mut!(ARENA) as *mut u8).add(region.0) }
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
        for (i, b) in payload.iter().enumerate() {
            // SAFETY: i < code_len <= CODE.1, inside the code grant.
            unsafe { write_volatile(base(CODE).add(i), *b) }
        }
        for i in 0..scratch_len {
            // SAFETY: i < scratch_len <= SCRATCH.1.
            unsafe { write_volatile(base(SCRATCH).add(i), 0) }
        }
        hold((code_len + scratch_len + ship::CALL) as i64);
        Ok(Instance { code_len, scratch_len, entry: h.entry as usize, started: false, stopped: false, released: false })
    }

    pub fn code_at(&self) -> usize {
        base(CODE) as usize
    }
    pub fn scratch_at(&self) -> usize {
        base(SCRATCH) as usize
    }
    pub fn scratch_word(&self, i: usize) -> u32 {
        let mut b = [0u8; 4];
        for k in 0..4 {
            // SAFETY: proof-only read inside the scratch grant (callers pass i*4+3 < 16).
            b[k] = unsafe { read_volatile(base(SCRATCH).add(i * 4 + k)) };
        }
        u32::from_le_bytes(b)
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

    /// Stops, clears every grant and reads it back. Returns bytes verified clear.
    pub fn release(mut self) -> Result<usize, &'static str> {
        let _ = self.stop();
        self.released = true;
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
    pub value: [u8; 4],
    pub written: usize,
    pub calls: u32,
    pub yields: u32,
}

/// Mother's scheduler between calls: stages chunks, grants output on request, refuses
/// zero progress. Same rules as NativeRun on Windows.
pub fn run(package: &[u8], kept: &[u8; 32], grant: Grant, size: u32, chunk: usize, budget: u64, byte: impl Fn(u32) -> u8) -> Result<Outcome, &'static str> {
    let mut inst = Instance::new(package, kept, grant)?;
    let result = drive(&mut inst, size, chunk, budget, &byte);
    let released = inst.release();
    let o = result?;
    released?;
    Ok(o)
}

fn drive(inst: &mut Instance, size: u32, chunk: usize, budget: u64, byte: &impl Fn(u32) -> u8) -> Result<Outcome, &'static str> {
    inst.start()?;
    let total = size as usize;
    let mut at = 0usize;
    let mut out_grant = 0usize;
    let mut o = Outcome { value: [0; 4], written: 0, calls: 0, yields: 0 };
    loop {
        let len = chunk.min(total - at);
        let last = at + len == total;
        let from = at as u32;
        inst.stage(len, |i| byte(from + i as u32))?;
        let r = inst.step(len, last, out_grant, budget)?;
        o.calls += 1;
        for i in 0..(r.written as usize).min(4) {
            o.value[o.written.min(3)] = inst.output(i);
            o.written += 1;
        }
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
                if out_grant >= 4 {
                    return Err("output room exhausted");
                }
                out_grant = 4;
            }
        }
        if o.calls > 1_000_000 {
            return Err("scheduler call budget exceeded");
        }
    }
    inst.stop()?;
    Ok(o)
}

// ---------------------------------------------------------------- the proof (N1)

/// Packages are read from the disk after boot into this buffer; Mother's image holds none.
const PACKAGE_ROOM: usize = 64 * 1024;
static mut PACKAGE: [u8; PACKAGE_ROOM] = [0; PACKAGE_ROOM];
static mut WORK: [u8; PACKAGE_ROOM] = [0; PACKAGE_ROOM];

struct Line(crate::Text<200>);
fn say(args: core::fmt::Arguments) {
    let mut l = Line(crate::Text::new());
    let _ = l.0.write_fmt(args);
    let _ = l.0.write_str("\r\n");
    crate::hands::send(l.0.as_str());
}

struct Tally {
    pass: u32,
    fail: u32,
}
impl Tally {
    fn check(&mut self, ok: bool, name: &str) {
        if ok {
            self.pass += 1;
        } else {
            self.fail += 1;
        }
        say(format_args!("native: {} {}", if ok { "PASS" } else { "FAIL" }, name));
    }
}

fn load<D: crate::store::BlockDevice>(d: &mut D, name: &str, into: &mut [u8]) -> Result<usize, &'static str> {
    let entry = match crate::store::find_entry(d, name) {
        Ok(Some((_, e))) => e,
        Ok(None) => return Err("entry missing on disk"),
        Err(e) => return Err(e.reason()),
    };
    crate::store::read_bytes(d, &entry, into).map_err(|e| e.reason())
}

/// Reads the kept hash for `name` from the separate keep.ships record ("name sha256" lines).
fn kept_hash(keep: &str, name: &str) -> Option<[u8; 32]> {
    keep.lines().find_map(|l| {
        let mut w = l.split_whitespace();
        if w.next()? == name { ship::hex32(w.next()?) } else { None }
    })
}

pub fn proof() {
    say(format_args!("native: N1 proof begins (no network asked for)"));
    let mut t = Tally { pass: 0, fail: 0 };
    let mut d = match crate::hands::disk() {
        Ok(d) => d,
        Err(why) => {
            say(format_args!("native: FAIL no disk: {}", why));
            say(format_args!("native: done 0 passed, 1 failed"));
            return;
        }
    };
    t.check(matches!(crate::store::probe(&mut d), Ok(crate::store::OpenState::Existing(_))), "TRIOSTOR scratch disk found after boot");

    // SAFETY: single-threaded; these two buffers are only touched by this proof.
    let pkg: &mut [u8; PACKAGE_ROOM] = unsafe { &mut *addr_of_mut!(PACKAGE) };
    let work: &mut [u8; PACKAGE_ROOM] = unsafe { &mut *addr_of_mut!(WORK) };

    let mut keep_buf = [0u8; 1024];
    let keep_len = load(&mut d, "keep.ships", &mut keep_buf).unwrap_or(0);
    let keep = core::str::from_utf8(&keep_buf[..keep_len]).unwrap_or("");
    t.check(keep_len > 0, "separate Keep record read from disk");

    let grant = Grant { scratch: 4096, stack: 65536, code: 64 * 1024 };
    let mut values: [[u8; 4]; 2] = [[0; 4]; 2];
    for (vi, name) in ["crc32-le", "crc32-be"].iter().enumerate() {
        let mut entry = crate::Text::<32>::new();
        let _ = write!(entry, "{}.trioshp", name);
        let n = match load(&mut d, entry.as_str(), pkg) {
            Ok(n) => n,
            Err(why) => {
                t.check(false, why);
                continue;
            }
        };
        let Some(kept) = kept_hash(keep, name) else {
            t.check(false, "ship not named in Keep");
            continue;
        };
        let digest = ship::sha256(&pkg[..n]);
        say(format_args!("native: loaded {} {} bytes from disk, sha256 {}", name, n, Hex(&digest)));
        let nine = b"123456789";
        match run(&pkg[..n], &kept, grant, 9, 9, 1000, |i| nine[i as usize]) {
            Ok(o) => {
                values[vi] = o.value;
                say(format_args!("native: {} check-vector -> {:02x}{:02x}{:02x}{:02x}", name, o.value[0], o.value[1], o.value[2], o.value[3]));
            }
            Err(why) => t.check(false, why),
        }
        if vi == 0 {
            for size in [0u32, 1, 7, 1000, 65537] {
                for chunk in [1usize, 3, 4096] {
                    for budget in [1u64, 13, 100_000] {
                        if size > 20000 && chunk == 1 {
                            continue;
                        }
                        match run(&pkg[..n], &kept, grant, size, chunk, budget, |i| ship::proof_byte(size, i)) {
                            Ok(o) => say(format_args!(
                                "native: crc size={} chunk={} budget={} -> {:08x} yields={} calls={}",
                                size, chunk, budget, u32::from_le_bytes(o.value), o.yields, o.calls
                            )),
                            Err(why) => say(format_args!("native: FAIL size={} chunk={} budget={} {}", size, chunk, budget, why)),
                        }
                    }
                }
            }
        }
    }
    t.check(u32::from_le_bytes(values[0]) == 0xCBF4_3926, "check vector 123456789 = CBF43926 on metal");
    t.check(values[1] == [values[0][3], values[0][2], values[0][1], values[0][0]], "big-endian ship changes the result without rebuilding Mother");

    // Refusals, on copies of the real package read from disk.
    if let (Ok(n), Some(kept)) = (load(&mut d, "crc32-le.trioshp", pkg), kept_hash(keep, "crc32-le")) {
        let mut refuse = |t: &mut Tally, expect: &str, label: &str, len: usize, rehash: bool, edit: &dyn Fn(&mut [u8])| {
            work[..n].copy_from_slice(&pkg[..n]);
            edit(&mut work[..n]);
            let k = if rehash { ship::sha256(&work[..len]) } else { kept };
            let got = Instance::new(&work[..len], &k, grant).err();
            t.check(got == Some(expect), label);
        };
        refuse(&mut t, "wrong architecture", "wrong architecture refused", n, true, &|w| { w[12] = 0x4C; w[13] = 0x01; });
        refuse(&mut t, "unsupported interface version", "wrong version refused", n, true, &|w| w[8] = 2);
        refuse(&mut t, "truncated payload", "truncated payload refused", n - 10, true, &|_| {});
        refuse(&mut t, "truncated header", "truncated header refused", 40, true, &|_| {});
        refuse(&mut t, "hash differs from kept cargo", "changed bytes under old Keep hash refused", n, false, &|w| w[200] ^= 0xFF);
        let last = (n - ship::HEADER) as u64;
        refuse(&mut t, "entry outside payload", "out-of-range entry refused", n, true, &|w| w[24..32].copy_from_slice(&last.to_le_bytes()));
        refuse(&mut t, "reserved header bytes not zero", "non-zero reserved refused", n, true, &|w| w[50] = 1);
        let small = Grant { scratch: 8, ..grant };
        t.check(Instance::new(&pkg[..n], &kept, small).err() == Some("insufficient scratch grant") && held() == 0, "insufficient scratch refused before entry, nothing held");
        t.check(run(&pkg[..n], &kept, grant, 9, 9, 0, |_| 1).err() == Some("zero-progress yield") && held() == 0, "zero work allowance refused as zero progress, grants released");

        // Lifetime: state in scratch, Stop drops it, release clears, a fresh instance reuses the grants.
        match Instance::new(&pkg[..n], &kept, grant) {
            Ok(mut a) => {
                t.check(a.scratch_word(0) == 0 && a.scratch_word(1) == 0, "scratch zeroed before Start");
                let _ = a.start();
                t.check(a.scratch_word(0) == 0x3143_5243, "Start initialised state in scratch");
                let _ = a.stop();
                t.check(a.scratch_word(0) == 0 && a.scratch_word(1) == 0, "Stop dropped logical state");
                t.check(a.step(1, false, 0, 10).err() == Some("step outside Start/Stop"), "no Step after Stop");
                let (c1, s1) = (a.code_at(), a.scratch_at());
                let cleared = a.release();
                say(format_args!("native: release cleared {:?} bytes; held now {}", cleared, held()));
                t.check(cleared.is_ok() && held() == 0, "all grants cleared, read back zero, nothing held");
                let nine = b"123456789";
                let again = run(&pkg[..n], &kept, grant, 9, 4, 3, |i| nine[i as usize]);
                let reused = Instance::new(&pkg[..n], &kept, grant).map(|b| { let at = (b.code_at(), b.scratch_at()); let _ = b.release(); at });
                say(format_args!("native: grants code {:#x} scratch {:#x}; second instance {:?}", c1, s1, reused));
                t.check(matches!(again, Ok(o) if u32::from_le_bytes(o.value) == 0xCBF4_3926) && reused == Ok((c1, s1)) && held() == 0, "fresh instance reuses released grants, same answer");
            }
            Err(why) => t.check(false, why),
        }
    } else {
        t.check(false, "crc32-le or its Keep hash missing");
    }

    // The liar: reports an impossible consumed count.
    if let (Ok(n), Some(kept)) = (load(&mut d, "crc32-liar.trioshp", pkg), kept_hash(keep, "crc32-liar")) {
        t.check(run(&pkg[..n], &kept, grant, 9, 9, 1000, |i| b"123456789"[i as usize]).err() == Some("invalid returned count: consumed") && held() == 0, "invalid returned count refused");
    } else {
        t.check(false, "liar ship missing");
    }
    say(format_args!("native: done {} passed, {} failed", t.pass, t.fail));
}

struct Hex<'a>(&'a [u8]);
impl core::fmt::Display for Hex<'_> {
    fn fmt(&self, f: &mut core::fmt::Formatter) -> core::fmt::Result {
        for b in self.0 {
            write!(f, "{:02x}", b)?;
        }
        Ok(())
    }
}
