//! The hands: the only code that touches the machine. Every `unsafe` in trio-metal is in
//! this file, and there are exactly thirteen kinds of it:
//!   ports 0x70/0x71  — the clock chip (tick, calendar)
//!   rdtsc            — the processor's cycle count, timed once against the clock chip (tick)
//!   cpuid / rdrand   — hardware cryptographic entropy for TLS 1.3 (entropy)
//!   ports 0x60/0x64  — the PS/2 keyboard & mouse controller (keys, pointer)
//!   ports 0x3D4/0x3D5 — the VGA text cursor (paint)
//!   port  0x3F8..    — the serial line (witness; for us, not for the field)
//!   memory 0xB8000   — the screen's text cells (paint), and the BIOS's note of the screen mode at 0x449
//!   ports 0xCF8/0xCFC — PCI configuration space (bus): find the Intel e1000 or AC'97 and let it reach memory
//!   e1000 BAR0 + rings — the network card's registers and the fixed rings it reads and writes (wire)
//!   AC'97 BAR0/BAR1 + BDL — the sound card's mixer/bus-master I/O ports and static BDL/PCM DMA read (sound)
//!   stamp_pixels     — the one byte make-image.py set in the image: does the field ask for the canvas
//!   memory 0x70000..0x71204 + the framebuffer — the BIOS's letters and pixel mode, kept there
//!                      by wake.s, and the screen's own pixels (pixels)
//!   ports 0x1F0..0x1F7, 0x3F6 — primary IDE master ATA PIO (disk)
//! Everything else in trio-metal is ordinary code with no hardware in it.

use core::arch::asm;

// ---- the confession: in and out on a port ----

#[inline]
fn outb(port: u16, value: u8) {
    // SAFETY: only the clock chip, PS/2 controller, VGA CRT controller, and COM1 ports are passed here.
    unsafe { asm!("out dx, al", in("dx") port, in("al") value, options(nomem, nostack, preserves_flags)) }
}

#[inline]
fn inb(port: u16) -> u8 {
    let value: u8;
    // SAFETY: as above.
    unsafe { asm!("in al, dx", out("al") value, in("dx") port, options(nomem, nostack, preserves_flags)) }
    value
}

#[inline]
fn outw(port: u16, value: u16) {
    // SAFETY: only the primary IDE data port (0x1F0) is passed here.
    unsafe { asm!("out dx, ax", in("dx") port, in("ax") value, options(nomem, nostack, preserves_flags)) }
}

#[inline]
fn inw(port: u16) -> u16 {
    let value: u16;
    // SAFETY: only the primary IDE data port (0x1F0) is passed here.
    unsafe { asm!("in ax, dx", out("ax") value, in("dx") port, options(nomem, nostack, preserves_flags)) }
    value
}

// ---- tick: the clock chip ----

#[derive(Clone, Copy, PartialEq, Eq)]
pub struct Time {
    pub h: u8,
    pub m: u8,
    pub s: u8,
}

impl Time {
    pub fn seconds_of_day(self) -> u32 {
        self.h as u32 * 3600 + self.m as u32 * 60 + self.s as u32
    }
}

fn cmos(register: u8) -> u8 {
    outb(0x70, 0x80 | register); // the high bit keeps the non-maskable interrupt off
    inb(0x71)
}

fn updating() -> bool {
    cmos(0x0A) & 0x80 != 0
}

/// Waits out an update in progress; false if the chip never settles (no chip answers).
fn settled() -> bool {
    for _ in 0..5_000_000u32 {
        if !updating() {
            return true;
        }
        core::hint::spin_loop();
    }
    false
}

/// The time of day as the clock chip keeps it, or None when no sensible clock answers.
/// Read twice until both readings agree, so a reading is never half old, half new.
pub fn clock() -> Option<Time> {
    for _ in 0..16 {
        if !settled() {
            return None;
        }
        let a = (cmos(0x00), cmos(0x02), cmos(0x04), cmos(0x0B));
        if !settled() {
            return None;
        }
        let b = (cmos(0x00), cmos(0x02), cmos(0x04), cmos(0x0B));
        if a == b {
            return decode(a);
        }
    }
    None
}

fn decode((s, m, h, status): (u8, u8, u8, u8)) -> Option<Time> {
    let bcd = status & 0x04 == 0;
    let h24 = status & 0x02 != 0;
    let pm = h & 0x80 != 0;
    let h = h & 0x7F;
    let (s, m, mut h) = if bcd { (from_bcd(s)?, from_bcd(m)?, from_bcd(h)?) } else { (s, m, h) };
    if !h24 {
        if h == 0 || h > 12 {
            return None;
        }
        h = h % 12 + if pm { 12 } else { 0 };
    }
    if s > 59 || m > 59 || h > 23 {
        return None;
    }
    Some(Time { h, m, s })
}

fn from_bcd(v: u8) -> Option<u8> {
    if v & 0x0F > 9 || v >> 4 > 9 {
        None
    } else {
        Some((v >> 4) * 10 + (v & 0x0F))
    }
}

/// Converts a UTC civil date + time (year >= 1970) to seconds since 1970-01-01T00:00:00Z.
/// Strictly validates the calendar date (month length and leap years) before converting.
pub fn civil_to_unix(year: i32, month: u8, day: u8, h: u8, m: u8, s: u8) -> Option<u64> {
    if year < 1970 || h > 23 || m > 59 || s > 59 {
        return None;
    }
    let d = crate::days::Date::new(year, month, day)?;
    let days = d.to_days();
    if days < 0 {
        return None;
    }
    Some((days as u64) * 86_400 + (h as u64) * 3600 + (m as u64) * 60 + (s as u64))
}

/// Reads the UTC civil date and time together from the CMOS RTC.
/// Read twice until both readings agree; returns None if the chip never settles or reports
/// an impossible calendar date (never normalizes an invalid date).
fn read_rtc_parts() -> Option<(crate::days::Date, Time)> {
    for _ in 0..16 {
        if !settled() {
            return None;
        }
        let a = (
            cmos(0x00),
            cmos(0x02),
            cmos(0x04),
            cmos(0x07),
            cmos(0x08),
            cmos(0x09),
            cmos(0x32),
            cmos(0x0B),
        );
        if !settled() {
            return None;
        }
        let b = (
            cmos(0x00),
            cmos(0x02),
            cmos(0x04),
            cmos(0x07),
            cmos(0x08),
            cmos(0x09),
            cmos(0x32),
            cmos(0x0B),
        );
        if a == b {
            let (s, m, h, day, month, year, cent, status) = a;
            let t = decode((s, m, h, status))?;
            let bcd = status & 0x04 == 0;
            let (day, month, year) = if bcd {
                (from_bcd(day)?, from_bcd(month)?, from_bcd(year)?)
            } else {
                (day, month, year)
            };
            let century = if bcd {
                from_bcd(cent).filter(|&c| (19..=21).contains(&c)).unwrap_or(20)
            } else if (19..=21).contains(&cent) {
                cent
            } else {
                20
            };
            let full_year = (century as i32) * 100 + (year as i32);
            let date = crate::days::Date::new(full_year, month, day)?;
            return Some((date, t));
        }
    }
    None
}

/// The UTC civil date from the CMOS RTC, strictly validated against Gregorian month lengths
/// and leap years. Returns None when no sensible clock answers or the date is impossible.
pub fn date() -> Option<crate::days::Date> {
    read_rtc_parts().map(|(d, _)| d)
}

/// The UTC wall clock in Unix seconds from the CMOS RTC (for X.509 certificate validity),
/// or None when no sensible clock answers. Read twice until both readings agree.
pub fn unix_time() -> Option<u64> {
    let (d, t) = read_rtc_parts()?;
    civil_to_unix(d.year, d.month, d.day, t.h, t.m, t.s)
}

// ---- keys & pointer: the PS/2 i8042 controller (polled, no IRQ, unified demux) ----

const PS2_DATA: u16 = 0x60;
const PS2_STATUS: u16 = 0x64;

struct Ring32 {
    buf: [u8; 32],
    head: usize,
    tail: usize,
}

impl Ring32 {
    const fn new() -> Self {
        Ring32 { buf: [0; 32], head: 0, tail: 0 }
    }
    fn clear(&mut self) {
        self.head = 0;
        self.tail = 0;
    }
    fn push(&mut self, b: u8) {
        let next = (self.head + 1) & 31;
        if next != self.tail {
            self.buf[self.head] = b;
            self.head = next;
        }
    }
    fn pop(&mut self) -> Option<u8> {
        if self.tail == self.head {
            None
        } else {
            let b = self.buf[self.tail];
            self.tail = (self.tail + 1) & 31;
            Some(b)
        }
    }
}

static mut KEY_Q: Ring32 = Ring32::new();
static mut AUX_Q: Ring32 = Ring32::new();

fn ps2_wait_in_clear() -> bool {
    for _ in 0..100_000 {
        if (inb(PS2_STATUS) & 0x02) == 0 {
            return true;
        }
        core::hint::spin_loop();
    }
    false
}

fn ps2_wait_out_full() -> Option<u8> {
    for _ in 0..100_000 {
        let st = inb(PS2_STATUS);
        if st != 0xFF && (st & 0x01) != 0 {
            return Some(st);
        }
        core::hint::spin_loop();
    }
    None
}

/// Drains all waiting bytes from the shared i8042 output buffer into the keyboard and AUX rings
/// according to status bit 5 (0 = keyboard, 1 = mouse AUX), so neither device stalls the other.
fn drain_i8042() {
    for _ in 0..32 {
        let status = inb(PS2_STATUS);
        if status == 0xFF || (status & 0x01) == 0 {
            break;
        }
        let b = inb(PS2_DATA);
        // SAFETY: single-core bare-metal kernel with interrupts disabled; no concurrent access.
        unsafe {
            if (status & 0x20) != 0 {
                (*core::ptr::addr_of_mut!(AUX_Q)).push(b);
            } else {
                (*core::ptr::addr_of_mut!(KEY_Q)).push(b);
            }
        }
    }
}

/// True when a PS/2 keyboard controller answers on 0x64; flushes any stale boot bytes.
pub fn keys() -> bool {
    if inb(PS2_STATUS) == 0xFF {
        return false;
    }
    for _ in 0..64 {
        if inb(PS2_STATUS) & 0x01 == 0 {
            break;
        }
        let _ = inb(PS2_DATA);
    }
    // SAFETY: single-core bare-metal kernel with interrupts disabled.
    unsafe {
        (*core::ptr::addr_of_mut!(KEY_Q)).clear();
        (*core::ptr::addr_of_mut!(AUX_Q)).clear();
    }
    true
}

fn ps2_aux_cmd(cmd: u8) -> bool {
    if !ps2_wait_in_clear() {
        return false;
    }
    outb(PS2_STATUS, 0xD4);
    if !ps2_wait_in_clear() {
        return false;
    }
    outb(PS2_DATA, cmd);
    for _ in 0..16 {
        let Some(st) = ps2_wait_out_full() else {
            return false;
        };
        let b = inb(PS2_DATA);
        if (st & 0x20) != 0 {
            return b == 0xFA;
        }
    }
    false
}

/// Enables the PS/2 auxiliary mouse port in polled mode (no IRQs). Returns true only when
/// an AUX mouse actually acknowledges Set Defaults (0xF6) and Enable Reporting (0xF4).
pub fn mouse() -> bool {
    if inb(PS2_STATUS) == 0xFF {
        return false;
    }
    // Flush any stale bytes first.
    for _ in 0..32 {
        if (inb(PS2_STATUS) & 0x01) == 0 {
            break;
        }
        let _ = inb(PS2_DATA);
    }
    // 1. Enable auxiliary device on the i8042 controller.
    if !ps2_wait_in_clear() {
        return false;
    }
    outb(PS2_STATUS, 0xA8);

    // 2. Read controller config byte, enable AUX clock (clear bit 5), keep IRQs off (clear bits 0..1).
    if !ps2_wait_in_clear() {
        return false;
    }
    outb(PS2_STATUS, 0x20);
    if ps2_wait_out_full().is_none() {
        return false;
    }
    let mut cfg = inb(PS2_DATA);
    cfg &= !0x23;
    if !ps2_wait_in_clear() {
        return false;
    }
    outb(PS2_STATUS, 0x60);
    if !ps2_wait_in_clear() {
        return false;
    }
    outb(PS2_DATA, cfg);

    // 3. Set Defaults (0xF6) and Enable Data Reporting (0xF4) — both must ACK 0xFA.
    if !ps2_aux_cmd(0xF6) {
        return false;
    }
    if !ps2_aux_cmd(0xF4) {
        return false;
    }
    // SAFETY: single-core bare-metal kernel with interrupts disabled.
    unsafe {
        (*core::ptr::addr_of_mut!(AUX_Q)).clear();
    }
    true
}

/// Reads one pending PS/2 keyboard scancode if available.
pub fn poll_scancode() -> Option<u8> {
    drain_i8042();
    // SAFETY: single-core bare-metal kernel with interrupts disabled.
    unsafe { (*core::ptr::addr_of_mut!(KEY_Q)).pop() }
}

/// Reads one pending PS/2 auxiliary mouse byte if available.
pub fn poll_mouse_byte() -> Option<u8> {
    drain_i8042();
    // SAFETY: single-core bare-metal kernel with interrupts disabled.
    unsafe { (*core::ptr::addr_of_mut!(AUX_Q)).pop() }
}

// ---- tick: milliseconds, from the cycle count timed against one clock-chip second ----

static mut TSC_PER_MS: u64 = 0;

#[inline]
fn rdtsc() -> u64 {
    let (lo, hi): (u32, u32);
    // SAFETY: rdtsc only reads the processor's cycle counter.
    unsafe { asm!("rdtsc", out("eax") lo, out("edx") hi, options(nomem, nostack, preserves_flags)) }
    (hi as u64) << 32 | lo as u64
}

/// Times the cycle counter against one whole second of the clock chip (waits up to two
/// seconds). False when no clock answers: then there are no milliseconds, and none invented.
pub fn calibrate() -> bool {
    fn edge(from: Time) -> Option<(u64, Time)> {
        for _ in 0..50_000_000u64 {
            match clock() {
                Some(t) if t != from => return Some((rdtsc(), t)),
                Some(_) => core::hint::spin_loop(),
                None => return None,
            }
        }
        None
    }
    let start = match clock() { Some(t) => t, None => return false };
    let (a, at) = match edge(start) { Some(x) => x, None => return false };
    let (b, _) = match edge(at) { Some(x) => x, None => return false };
    let per_ms = b.wrapping_sub(a) / 1000;
    if per_ms == 0 {
        return false;
    }
    // SAFETY: written once here, before anything reads it; one processor runs.
    unsafe { *core::ptr::addr_of_mut!(TSC_PER_MS) = per_ms };
    true
}

/// Milliseconds since an arbitrary start, or 0 when the tick was never timed.
pub fn millis() -> u64 {
    // SAFETY: a plain read of a value written once by calibrate().
    let per = unsafe { *core::ptr::addr_of!(TSC_PER_MS) };
    if per == 0 { 0 } else { rdtsc() / per }
}

/// A seed for the network stack's choices (ports, transaction ids): the cycle count.
pub fn seed() -> u64 {
    rdtsc()
}

// ---- entropy: CPUID + RDRAND (cryptographic randomness for TLS 1.3) ----

/// True when the processor advertises hardware RDRAND (CPUID leaf 1, ECX bit 30).
pub fn has_entropy() -> bool {
    let ecx: u32;
    // SAFETY: CPUID leaf 1 only queries processor feature bits; rbx is preserved manually
    // because LLVM reserves rbx on x86_64.
    unsafe {
        asm!(
            "mov {tmp}, rbx",
            "cpuid",
            "mov rbx, {tmp}",
            tmp = out(reg) _,
            inout("eax") 1u32 => _,
            out("ecx") ecx,
            out("edx") _,
            options(nomem, nostack, preserves_flags),
        );
    }
    (ecx & (1 << 30)) != 0
}

/// Reads one 64-bit hardware random word from RDRAND (up to 10 retries per Intel SDM).
/// Returns None if the CPU does not offer RDRAND or if hardware entropy fails to settle.
pub fn rdrand_u64() -> Option<u64> {
    if !has_entropy() {
        return None;
    }
    for _ in 0..10 {
        let mut val: u64;
        let ok: u8;
        // SAFETY: guarded by CPUID leaf 1 ECX bit 30 check above.
        unsafe {
            asm!(
                "rdrand {val}",
                "setc {ok}",
                val = out(reg) val,
                ok = out(reg_byte) ok,
                options(nomem, nostack),
            );
        }
        if ok != 0 {
            return Some(val);
        }
        core::hint::spin_loop();
    }
    None
}

// ---- bus: PCI configuration space ----

fn outl(port: u16, value: u32) {
    // SAFETY: only the PCI configuration ports 0xCF8/0xCFC are passed here.
    unsafe { asm!("out dx, eax", in("dx") port, in("eax") value, options(nomem, nostack, preserves_flags)) }
}

fn inl(port: u16) -> u32 {
    let value: u32;
    // SAFETY: as above.
    unsafe { asm!("in eax, dx", out("eax") value, in("dx") port, options(nomem, nostack, preserves_flags)) }
    value
}

fn pci_at(bus: u8, dev: u8, func: u8, offset: u8) -> u32 {
    0x8000_0000 | (bus as u32) << 16 | (dev as u32) << 11 | (func as u32) << 8 | (offset as u32 & 0xFC)
}

fn pci_read(bus: u8, dev: u8, func: u8, offset: u8) -> u32 {
    outl(0xCF8, pci_at(bus, dev, func, offset));
    inl(0xCFC)
}

fn pci_write(bus: u8, dev: u8, func: u8, offset: u8, value: u32) {
    outl(0xCF8, pci_at(bus, dev, func, offset));
    outl(0xCFC, value);
}

/// Finds the first Intel 82540EM (e1000, 8086:100E) on any PCI bus, opens its memory
/// window, lets it reach memory (bus master), and gives back its register base.
fn find_e1000() -> Result<u64, &'static str> {
    for bus in 0..=255u8 {
        for dev in 0..32u8 {
            for func in 0..8u8 {
                let id = pci_read(bus, dev, func, 0x00);
                if id & 0xFFFF == 0xFFFF {
                    if func == 0 { break; }
                    continue;
                }
                if id == 0x100E_8086 {
                    let bar0 = pci_read(bus, dev, func, 0x10);
                    if bar0 & 1 != 0 {
                        return Err("the e1000 offers only I/O ports, not a memory window");
                    }
                    let mut base = (bar0 & 0xFFFF_FFF0) as u64;
                    if (bar0 >> 1) & 3 == 2 {
                        base |= (pci_read(bus, dev, func, 0x14) as u64) << 32;
                    }
                    if base == 0 || base >= 0x1_0000_0000 {
                        return Err("the e1000's registers lie outside the four mapped gigabytes");
                    }
                    let cmd = pci_read(bus, dev, func, 0x04) & 0xFFFF;
                    pci_write(bus, dev, func, 0x04, cmd | 0x0006); // memory space + bus master
                    return Ok(base);
                }
                if func == 0 && (pci_read(bus, dev, 0, 0x0C) >> 16) & 0x80 == 0 {
                    break; // not a multi-function device
                }
            }
        }
    }
    Err("no Intel e1000 network card is on the PCI bus")
}

// ---- wire: the Intel e1000, polled, with fixed rings (no interrupts) ----

pub const FRAME: usize = 2048;
const RX_N: usize = 32;
const TX_N: usize = 16;

#[repr(C)]
#[derive(Clone, Copy)]
struct RxDesc { addr: u64, len: u16, csum: u16, status: u8, errors: u8, special: u16 }

#[repr(C)]
#[derive(Clone, Copy)]
struct TxDesc { addr: u64, len: u16, cso: u8, cmd: u8, status: u8, css: u8, special: u16 }

#[repr(C, align(128))]
struct Rings {
    rx: [RxDesc; RX_N],
    tx: [TxDesc; TX_N],
    rx_buf: [[u8; FRAME]; RX_N],
    tx_buf: [[u8; FRAME]; TX_N],
}

// The card reads and writes these by physical address; here physical is virtual (wake.s).
static mut RINGS: Rings = Rings {
    rx: [RxDesc { addr: 0, len: 0, csum: 0, status: 0, errors: 0, special: 0 }; RX_N],
    tx: [TxDesc { addr: 0, len: 0, cso: 0, cmd: 0, status: 0, css: 0, special: 0 }; TX_N],
    rx_buf: [[0; FRAME]; RX_N],
    tx_buf: [[0; FRAME]; TX_N],
};

const CTRL: u32 = 0x0000;
const STATUS: u32 = 0x0008;
const EERD: u32 = 0x0014;
const ICR: u32 = 0x00C0;
const IMC: u32 = 0x00D8;
const RCTL: u32 = 0x0100;
const TCTL: u32 = 0x0400;
const TIPG: u32 = 0x0410;
const RDBAL: u32 = 0x2800;
const RDBAH: u32 = 0x2804;
const RDLEN: u32 = 0x2808;
const RDH: u32 = 0x2810;
const RDT: u32 = 0x2818;
const TDBAL: u32 = 0x3800;
const TDBAH: u32 = 0x3804;
const TDLEN: u32 = 0x3808;
const TDH: u32 = 0x3810;
const TDT: u32 = 0x3818;
const MTA: u32 = 0x5200;
const RAL0: u32 = 0x5400;
const RAH0: u32 = 0x5404;

/// One Intel e1000, found, reset, and running. Only this hand touches its registers.
pub struct Wire {
    base: u64,
    mac: [u8; 6],
    rx_next: usize,
    tx_next: usize,
}

impl Wire {
    fn reg(&self, r: u32) -> u32 {
        // SAFETY: base is the card's own BAR0 window (found on the PCI bus, under 4 GB,
        // mapped uncached by wake.s); r is one of the register offsets named above.
        unsafe { ((self.base + r as u64) as *const u32).read_volatile() }
    }

    fn set(&self, r: u32, v: u32) {
        // SAFETY: as above.
        unsafe { ((self.base + r as u64) as *mut u32).write_volatile(v) }
    }

    pub fn mac(&self) -> [u8; 6] {
        self.mac
    }

    /// The card's own word for the link: STATUS.LU.
    pub fn link_up(&self) -> bool {
        self.reg(STATUS) & 0x2 != 0
    }

    fn eeprom(&self, word: u32) -> Option<u16> {
        self.set(EERD, (word << 8) | 1);
        for _ in 0..100_000 {
            let v = self.reg(EERD);
            if v & 0x10 != 0 {
                return Some((v >> 16) as u16);
            }
            core::hint::spin_loop();
        }
        None
    }

    /// Takes one waiting frame off the receive ring into `out`: its length, or None.
    pub fn receive(&mut self, out: &mut [u8; FRAME]) -> Option<usize> {
        let i = self.rx_next;
        let r = core::ptr::addr_of_mut!(RINGS);
        // SAFETY: i < RX_N; a descriptor and its buffer are ours once the card has set DD.
        unsafe {
            let d = core::ptr::addr_of_mut!((*r).rx[i]);
            let status = core::ptr::addr_of!((*d).status).read_volatile();
            if status & 0x1 == 0 {
                return None;
            }
            core::sync::atomic::fence(core::sync::atomic::Ordering::Acquire);
            let len = (core::ptr::addr_of!((*d).len).read_volatile() as usize).min(FRAME);
            let good = status & 0x2 != 0 && core::ptr::addr_of!((*d).errors).read_volatile() == 0;
            if good {
                let buf = core::ptr::addr_of!((*r).rx_buf[i]) as *const u8;
                core::ptr::copy_nonoverlapping(buf, out.as_mut_ptr(), len);
            }
            core::ptr::addr_of_mut!((*d).status).write_volatile(0);
            self.rx_next = (i + 1) % RX_N;
            self.set(RDT, i as u32); // the slot goes back to the card
            if good { Some(len) } else { None }
        }
    }

    /// Whether the next transmit slot is free (the card is done with it).
    pub fn can_send(&self) -> bool {
        let r = core::ptr::addr_of!(RINGS);
        // SAFETY: a read of one descriptor's status byte inside the ring.
        unsafe { core::ptr::addr_of!((*r).tx[self.tx_next].status).read_volatile() & 0x1 != 0 }
    }

    /// Puts one frame, built by `fill` into `len` bytes, on the wire. None when the ring is full.
    pub fn send<R>(&mut self, len: usize, fill: impl FnOnce(&mut [u8]) -> R) -> Option<R> {
        if !self.can_send() || len > FRAME {
            return None;
        }
        let i = self.tx_next;
        let r = core::ptr::addr_of_mut!(RINGS);
        // SAFETY: i < TX_N and the card has released slot i (DD set), so it is ours to write.
        unsafe {
            let buf = core::slice::from_raw_parts_mut(core::ptr::addr_of_mut!((*r).tx_buf[i]) as *mut u8, len);
            let result = fill(buf);
            let d = core::ptr::addr_of_mut!((*r).tx[i]);
            core::ptr::addr_of_mut!((*d).len).write_volatile(len as u16);
            core::ptr::addr_of_mut!((*d).cmd).write_volatile(0x1 | 0x2 | 0x8); // EOP | IFCS | RS
            core::ptr::addr_of_mut!((*d).status).write_volatile(0);
            core::sync::atomic::fence(core::sync::atomic::Ordering::Release);
            self.tx_next = (i + 1) % TX_N;
            self.set(TDT, self.tx_next as u32);
            Some(result)
        }
    }
}

/// The network as this machine offers it: an e1000 found, reset and running, with a link.
/// Err names plainly what is missing.
pub fn wire() -> Result<Wire, &'static str> {
    let base = find_e1000()?;
    let mut w = Wire { base, mac: [0; 6], rx_next: 0, tx_next: 0 };

    w.set(IMC, 0xFFFF_FFFF);
    w.set(CTRL, w.reg(CTRL) | (1 << 26)); // reset
    for _ in 0..1_000_000 {
        core::hint::spin_loop();
        if w.reg(CTRL) & (1 << 26) == 0 {
            break;
        }
    }
    w.set(IMC, 0xFFFF_FFFF); // interrupts stay off: this hand polls
    let _ = w.reg(ICR);
    // link up + auto speed; clear link reset, PHY reset and loss-of-signal inversion
    w.set(CTRL, (w.reg(CTRL) | (1 << 6) | (1 << 5)) & !((1 << 3) | (1 << 31) | (1 << 7)));

    // The card's own address: the receive-address register if valid, else the EEPROM.
    let (ral, rah) = (w.reg(RAL0), w.reg(RAH0));
    if rah & (1 << 31) != 0 && (ral != 0 || rah & 0xFFFF != 0) {
        w.mac = [ral as u8, (ral >> 8) as u8, (ral >> 16) as u8, (ral >> 24) as u8, rah as u8, (rah >> 8) as u8];
    } else {
        for k in 0..3u32 {
            let word = w.eeprom(k).ok_or("the e1000's EEPROM did not give its address")?;
            w.mac[k as usize * 2] = word as u8;
            w.mac[k as usize * 2 + 1] = (word >> 8) as u8;
        }
        let m = w.mac;
        w.set(RAL0, u32::from_le_bytes([m[0], m[1], m[2], m[3]]));
        w.set(RAH0, u32::from_le_bytes([m[4], m[5], 0, 0]) | (1 << 31));
    }
    for k in 0..128u32 {
        w.set(MTA + k * 4, 0);
    }

    let r = core::ptr::addr_of_mut!(RINGS);
    // SAFETY: the card is reset and not yet enabled; the rings are ours to lay out.
    let (rx_at, tx_at) = unsafe {
        for i in 0..RX_N {
            let addr = core::ptr::addr_of!((*r).rx_buf[i]) as u64;
            core::ptr::addr_of_mut!((*r).rx[i]).write_volatile(RxDesc { addr, len: 0, csum: 0, status: 0, errors: 0, special: 0 });
        }
        for i in 0..TX_N {
            let addr = core::ptr::addr_of!((*r).tx_buf[i]) as u64;
            // DD set: every transmit slot starts free.
            core::ptr::addr_of_mut!((*r).tx[i]).write_volatile(TxDesc { addr, len: 0, cso: 0, cmd: 0, status: 1, css: 0, special: 0 });
        }
        (core::ptr::addr_of!((*r).rx) as u64, core::ptr::addr_of!((*r).tx) as u64)
    };

    w.set(RDBAL, rx_at as u32);
    w.set(RDBAH, (rx_at >> 32) as u32);
    w.set(RDLEN, (RX_N * 16) as u32);
    w.set(RDH, 0);
    w.set(RDT, (RX_N - 1) as u32);
    w.set(RCTL, (1 << 1) | (1 << 15) | (1 << 26)); // enable, broadcast, strip CRC, 2048-byte buffers

    w.set(TDBAL, tx_at as u32);
    w.set(TDBAH, (tx_at >> 32) as u32);
    w.set(TDLEN, (TX_N * 16) as u32);
    w.set(TDH, 0);
    w.set(TDT, 0);
    w.set(TIPG, 0x0060_200A);
    w.set(TCTL, (1 << 1) | (1 << 3) | (0x10 << 4) | (0x40 << 12)); // enable, pad, collision settings

    // The link: the card gets up to about two seconds to say it is up.
    for _ in 0..2000 {
        if w.link_up() {
            return Ok(w);
        }
        for _ in 0..200_000 {
            core::hint::spin_loop();
        }
    }
    if w.link_up() { Ok(w) } else { Err("the e1000 is here, but no ethernet link is up") }
}

// ---- paint: the screen's text cells ----

pub const COLS: usize = 80;
pub const ROWS: usize = 25;

/// Pixels, as far as this hand knows them: the BIOS left the screen in 80-column colour
/// text (mode 2 or 3), whose cells are at 0xB8000.
pub fn pixels() -> bool {
    // SAFETY: 0x449 and 0x44A are the BIOS's own notes of the screen mode, always mapped.
    let (mode, cols) = unsafe { ((0x449 as *const u8).read_volatile(), (0x44A as *const u16).read_volatile()) };
    (mode == 2 || mode == 3) && cols == 80
}

pub fn put(col: usize, row: usize, glyph: u8, colour: u8) {
    if col < COLS && row < ROWS {
        // SAFETY: inside the 80 x 25 cells at 0xB8000, checked just above.
        unsafe { (0xB8000 as *mut u16).add(row * COLS + col).write_volatile((colour as u16) << 8 | glyph as u16) }
    }
}

pub fn clear(colour: u8) {
    for row in 0..ROWS {
        clear_row(row, colour);
    }
}

pub fn clear_row(row: usize, colour: u8) {
    for col in 0..COLS {
        put(col, row, b' ', colour);
    }
}

pub fn set_cursor(col: usize, row: usize) {
    let pos = (row.min(ROWS - 1) * COLS + col.min(COLS - 1)) as u16;
    outb(0x3D4, 0x0A);
    outb(0x3D5, 0x0D); // visible underline cursor (scanlines 13..15)
    outb(0x3D4, 0x0B);
    outb(0x3D5, 0x0F);
    outb(0x3D4, 0x0F);
    outb(0x3D5, (pos & 0xFF) as u8);
    outb(0x3D4, 0x0E);
    outb(0x3D5, (pos >> 8) as u8);
}

pub fn hide_cursor() {
    outb(0x3D4, 0x0A);
    outb(0x3D5, 0x20); // bit 5 disables the hardware cursor
}

// ---- pixels: the linear framebuffer wake asked the BIOS for ----

extern "C" {
    static stamp_pixels: u8;
}

/// Whether the image was built for a field that stands on the canvas.
pub fn canvas_asked() -> bool {
    // SAFETY: a byte inside the loaded image, written only by make-image.py before boot.
    unsafe { core::ptr::addr_of!(stamp_pixels).read_volatile() != 0 }
}

/// The widest and tallest screen the back buffer can hold.
pub const MAX_W: usize = 1024;
pub const MAX_H: usize = 768;

/// The pixel mode the BIOS really switched on, read from the answer wake kept at 0x71000.
pub struct Screen {
    pub width: usize,
    pub height: usize,
    pub base: u32,
    pitch: usize,
    /// Where red, green and blue sit inside one 32-bit pixel.
    pub shift: (u32, u32, u32),
}

const PIXL: u32 = 0x4C58_4950;

pub fn screen() -> Result<Screen, &'static str> {
    // SAFETY: 0x71000..0x71204 is low memory wake owns: it clears the mark at 0x71200 on
    // every start and writes it only after the BIOS has switched the mode at 0x71000 on.
    let (mark, pitch, w, h, bpp, r, g, b, base) = unsafe {
        let at = |o: usize| (0x71000 + o) as *const u8;
        (
            (at(0x200) as *const u32).read_volatile(),
            (at(16) as *const u16).read_volatile(),
            (at(18) as *const u16).read_volatile(),
            (at(20) as *const u16).read_volatile(),
            at(25).read_volatile(),
            at(32).read_volatile(),
            at(34).read_volatile(),
            at(36).read_volatile(),
            (at(40) as *const u32).read_volatile(),
        )
    };
    if mark != PIXL {
        return Err("the BIOS switched on no pixel mode (no VBE 2.0, or none of 800x600, 1024x768, 640x480 at 32 bits)");
    }
    let (w, h, pitch) = (w as usize, h as usize, pitch as usize);
    if bpp != 32 || w == 0 || h == 0 || w > MAX_W || h > MAX_H || pitch < w * 4 || base == 0 {
        return Err("the BIOS's pixel mode is not one this substrate can paint");
    }
    if r > 24 || g > 24 || b > 24 {
        return Err("the BIOS's pixel mode puts its colours where this substrate cannot reach");
    }
    Ok(Screen { width: w, height: h, base, pitch, shift: (r as u32, g as u32, b as u32) })
}

/// The BIOS's own 8 x 16 letters, 256 of them, copied by wake.s. Only kept when a pixel
/// mode is on, so asked for only after `screen()` said yes.
pub fn font(_proof: &Screen) -> &'static [u8; 4096] {
    // SAFETY: wake.s copied 4096 bytes to 0x70000 before it set the mode a Screen proves.
    unsafe { &*(0x70000 as *const [u8; 4096]) }
}

static mut BACK: [u32; MAX_W * MAX_H] = [0; MAX_W * MAX_H];
static mut BACK_TAKEN: bool = false;

/// The back buffer, where the picture is made before the screen sees it. Given out once.
pub fn back() -> Option<&'static mut [u32]> {
    // SAFETY: one processor, no interrupts: the flag makes this the only &mut ever made.
    unsafe {
        if *core::ptr::addr_of!(BACK_TAKEN) {
            return None;
        }
        *core::ptr::addr_of_mut!(BACK_TAKEN) = true;
        Some(&mut *core::ptr::addr_of_mut!(BACK))
    }
}

/// Copies a finished picture to the screen, row by row.
pub fn present(s: &Screen, back: &[u32]) {
    for y in 0..s.height {
        let row = &back[y * s.width..(y + 1) * s.width];
        // SAFETY: inside the framebuffer the BIOS named: height rows of pitch bytes, each
        // holding width 32-bit pixels, in the identity-mapped first four gigabytes.
        let dst = (s.base as usize + y * s.pitch) as *mut u32;
        for (x, &p) in row.iter().enumerate() {
            unsafe { dst.add(x).write_volatile(p) }
        }
    }
}

// ---- disk: primary IDE master (ide0) via ATA PIO ----

const ATA_DATA: u16 = 0x1F0;
const ATA_SECCNT: u16 = 0x1F2;
const ATA_LBA0: u16 = 0x1F3;
const ATA_LBA1: u16 = 0x1F4;
const ATA_LBA2: u16 = 0x1F5;
const ATA_DEV: u16 = 0x1F6;
const ATA_CMD: u16 = 0x1F7;
const ATA_STAT: u16 = 0x1F7;
const ATA_CTRL: u16 = 0x3F6;
const ATA_ALTSTAT: u16 = 0x3F6;

const ATA_BSY: u8 = 0x80;
const ATA_DF: u8 = 0x20;
const ATA_DRQ: u8 = 0x08;
const ATA_ERR: u8 = 0x01;

pub struct Disk {
    pub sectors: u64,
    pub lba48: bool,
    model: [u8; 40],
    model_len: usize,
}

impl Disk {
    pub fn model(&self) -> &str {
        core::str::from_utf8(&self.model[..self.model_len]).unwrap_or("ATA disk")
    }
}

fn ata_delay() {
    for _ in 0..4 {
        let _ = inb(ATA_ALTSTAT);
    }
}

fn ata_wait_not_busy() -> Result<u8, &'static str> {
    for _ in 0..2_000_000u32 {
        let st = inb(ATA_ALTSTAT);
        if st & ATA_BSY == 0 {
            return Ok(st);
        }
        core::hint::spin_loop();
    }
    Err("ATA drive timed out")
}

fn ata_wait_drq() -> Result<(), &'static str> {
    for _ in 0..2_000_000u32 {
        let st = inb(ATA_ALTSTAT);
        if st & ATA_BSY != 0 {
            core::hint::spin_loop();
            continue;
        }
        if st & (ATA_ERR | ATA_DF) != 0 {
            return Err("ATA drive reported an error");
        }
        if st & ATA_DRQ != 0 {
            return Ok(());
        }
        core::hint::spin_loop();
    }
    Err("ATA drive timed out waiting for data")
}

/// Probes primary IDE master (ide0) with ATA IDENTIFY. Rejects floating buses, ATAPI
/// drives, and tiny/unready devices without writing anything.
pub fn disk() -> Result<Disk, &'static str> {
    if inb(ATA_STAT) == 0xFF {
        return Err("no primary IDE controller or drive");
    }
    outb(ATA_CTRL, 0x02); // nIEN = 1: polled PIO, no IRQ 14
    ata_delay();
    outb(ATA_DEV, 0xA0); // primary master
    ata_delay();
    outb(ATA_SECCNT, 0);
    outb(ATA_LBA0, 0);
    outb(ATA_LBA1, 0);
    outb(ATA_LBA2, 0);
    outb(ATA_CMD, 0xEC); // IDENTIFY DEVICE
    ata_delay();

    let st = inb(ATA_STAT);
    if st == 0 || st == 0xFF {
        return Err("no drive on primary IDE master (ide0)");
    }
    let st = ata_wait_not_busy()?;
    if inb(ATA_LBA1) != 0 || inb(ATA_LBA2) != 0 {
        return Err("primary IDE master is not an ATA hard disk");
    }
    if st & (ATA_ERR | ATA_DF) != 0 {
        return Err("ATA IDENTIFY failed");
    }
    ata_wait_drq()?;

    let mut id = [0u16; 256];
    for w in &mut id {
        *w = inw(ATA_DATA);
    }
    ata_delay();

    let mut model = [b' '; 40];
    for i in 0..20 {
        let w = id[27 + i];
        let hi = (w >> 8) as u8;
        let lo = (w & 0xFF) as u8;
        model[i * 2] = if (0x20..=0x7E).contains(&hi) { hi } else { b' ' };
        model[i * 2 + 1] = if (0x20..=0x7E).contains(&lo) { lo } else { b' ' };
    }
    let mut model_len = 40;
    while model_len > 0 && model[model_len - 1] == b' ' {
        model_len -= 1;
    }

    let lba48 = (id[83] & (1 << 10)) != 0;
    let sectors = if lba48 {
        (id[100] as u64)
            | ((id[101] as u64) << 16)
            | ((id[102] as u64) << 32)
            | ((id[103] as u64) << 48)
    } else {
        (id[60] as u64) | ((id[61] as u64) << 16)
    };
    if sectors < crate::store::MIN_DISK_SECTORS {
        return Err("ATA disk reports too few sectors");
    }
    Ok(Disk { sectors, lba48, model, model_len })
}

impl crate::store::BlockDevice for Disk {
    fn sectors(&self) -> u64 {
        self.sectors
    }

    fn read_sector(&mut self, lba: u64, buf: &mut [u8; 512]) -> Result<(), &'static str> {
        if lba >= self.sectors {
            return Err("sector out of range");
        }
        ata_wait_not_busy()?;
        if self.lba48 {
            outb(ATA_DEV, 0x40);
            ata_delay();
            outb(ATA_SECCNT, 0);
            outb(ATA_LBA0, (lba >> 24) as u8);
            outb(ATA_LBA1, (lba >> 32) as u8);
            outb(ATA_LBA2, (lba >> 40) as u8);
            outb(ATA_SECCNT, 1);
            outb(ATA_LBA0, lba as u8);
            outb(ATA_LBA1, (lba >> 8) as u8);
            outb(ATA_LBA2, (lba >> 16) as u8);
            outb(ATA_CMD, 0x24); // READ SECTORS EXT
        } else {
            if lba >= (1 << 28) {
                return Err("sector exceeds LBA28");
            }
            outb(ATA_DEV, 0xE0 | ((lba >> 24) as u8 & 0x0F));
            ata_delay();
            outb(ATA_SECCNT, 1);
            outb(ATA_LBA0, lba as u8);
            outb(ATA_LBA1, (lba >> 8) as u8);
            outb(ATA_LBA2, (lba >> 16) as u8);
            outb(ATA_CMD, 0x20); // READ SECTORS
        }
        ata_delay();
        ata_wait_drq()?;
        for i in 0..256 {
            let w = inw(ATA_DATA);
            buf[i * 2] = (w & 0xFF) as u8;
            buf[i * 2 + 1] = (w >> 8) as u8;
        }
        ata_delay();
        Ok(())
    }

    fn write_sector(&mut self, lba: u64, buf: &[u8; 512]) -> Result<(), &'static str> {
        if lba >= self.sectors {
            return Err("sector out of range");
        }
        ata_wait_not_busy()?;
        if self.lba48 {
            outb(ATA_DEV, 0x40);
            ata_delay();
            outb(ATA_SECCNT, 0);
            outb(ATA_LBA0, (lba >> 24) as u8);
            outb(ATA_LBA1, (lba >> 32) as u8);
            outb(ATA_LBA2, (lba >> 40) as u8);
            outb(ATA_SECCNT, 1);
            outb(ATA_LBA0, lba as u8);
            outb(ATA_LBA1, (lba >> 8) as u8);
            outb(ATA_LBA2, (lba >> 16) as u8);
            outb(ATA_CMD, 0x34); // WRITE SECTORS EXT
        } else {
            if lba >= (1 << 28) {
                return Err("sector exceeds LBA28");
            }
            outb(ATA_DEV, 0xE0 | ((lba >> 24) as u8 & 0x0F));
            ata_delay();
            outb(ATA_SECCNT, 1);
            outb(ATA_LBA0, lba as u8);
            outb(ATA_LBA1, (lba >> 8) as u8);
            outb(ATA_LBA2, (lba >> 16) as u8);
            outb(ATA_CMD, 0x30); // WRITE SECTORS
        }
        ata_delay();
        ata_wait_drq()?;
        for i in 0..256 {
            let w = u16::from_le_bytes([buf[i * 2], buf[i * 2 + 1]]);
            outw(ATA_DATA, w);
        }
        ata_delay();
        let st = ata_wait_not_busy()?;
        if st & (ATA_ERR | ATA_DF) != 0 {
            return Err("ATA write failed");
        }
        Ok(())
    }

    fn flush(&mut self) -> Result<(), &'static str> {
        ata_wait_not_busy()?;
        outb(ATA_DEV, 0xE0);
        ata_delay();
        outb(ATA_CMD, if self.lba48 { 0xEA } else { 0xE7 }); // CACHE FLUSH EXT / CACHE FLUSH
        ata_delay();
        let st = ata_wait_not_busy()?;
        if st & (ATA_ERR | ATA_DF) != 0 {
            return Err("ATA cache flush failed");
        }
        Ok(())
    }
}

// ---- sound: Intel 82801AA AC'97 (8086:2415), polled, static BDL (no interrupts) ----

#[repr(C, align(8))]
struct BdlStorage([crate::sound::BdlEntry; crate::sound::MAX_BDL_ENTRIES]);

static mut AC97_BDL: BdlStorage = BdlStorage([crate::sound::BdlEntry::ZERO; crate::sound::MAX_BDL_ENTRIES]);

pub enum SoundErr {
    NotFound,
    Failed(&'static str),
}

pub struct SoundOut {
    pub nabmbar: u16,
}

pub struct PlayOutcome {
    pub ok: bool,
    pub consumed: u32,
    pub total: u32,
    pub elapsed_ms: u64,
    pub reason: Option<&'static str>,
    pub sr: u16,
    pub civ: u8,
    pub lvi: u8,
    pub picb: u16,
}

fn find_ac97() -> Result<(u16, u16), SoundErr> {
    for bus in 0..=255u8 {
        for dev in 0..32u8 {
            for func in 0..8u8 {
                let id = pci_read(bus, dev, func, 0x00);
                if id & 0xFFFF == 0xFFFF {
                    if func == 0 {
                        break;
                    }
                    continue;
                }
                if id == crate::sound::AC97_PCI_ID {
                    let bar0 = pci_read(bus, dev, func, 0x10);
                    let bar1 = pci_read(bus, dev, func, 0x14);
                    let nambar = crate::sound::validate_io_bar(bar0, 0x40).map_err(SoundErr::Failed)?;
                    let nabmbar = crate::sound::validate_io_bar(bar1, 0x40).map_err(SoundErr::Failed)?;
                    let cmd = pci_read(bus, dev, func, 0x04) & 0xFFFF;
                    pci_write(bus, dev, func, 0x04, cmd | 0x0005); // I/O space + bus master
                    return Ok((nambar, nabmbar));
                }
                if func == 0 && (pci_read(bus, dev, 0, 0x0C) >> 16) & 0x80 == 0 {
                    break;
                }
            }
        }
    }
    Err(SoundErr::NotFound)
}

fn ac97_reset_po_channel(nabmbar: u16) -> Result<(), &'static str> {
    use crate::sound::{CHANNEL_RESET_DEADLINE_MS, NABM_PO_CR, NABM_PO_SR, PO_CR_RR, PO_SR_W1C_MASK};
    outb(nabmbar + NABM_PO_CR, 0x00);
    outb(nabmbar + NABM_PO_CR, PO_CR_RR);
    let start = millis();
    let mut spins: u32 = 0;
    loop {
        if (inb(nabmbar + NABM_PO_CR) & PO_CR_RR) == 0 {
            outw(nabmbar + NABM_PO_SR, PO_SR_W1C_MASK);
            return Ok(());
        }
        spins = spins.wrapping_add(1);
        if millis().saturating_sub(start) > CHANNEL_RESET_DEADLINE_MS || spins > 50_000_000 {
            return Err("sound out channel reset stuck");
        }
        core::hint::spin_loop();
    }
}

/// Finds and initializes an Intel 82801AA AC'97 sound controller (8086:2415).
pub fn sound() -> Result<SoundOut, SoundErr> {
    use crate::sound::{
        CODEC_WAKE_DEADLINE_MS, GLOB_CNT_COLD_RESET, GLOB_STA_PCR, NABM_GLOB_CNT, NABM_GLOB_STA,
        NAM_MASTER_VOL, NAM_MUTE_BIT, NAM_PCM_OUT_VOL, NAM_RESET,
    };
    let (nambar, nabmbar) = find_ac97()?;

    // 1. Cold reset the codec and wait boundedly for Primary Codec Ready (PCR).
    outl(nabmbar + NABM_GLOB_CNT, GLOB_CNT_COLD_RESET);
    let wake_start = millis();
    let mut wake_ok = false;
    let mut spins: u32 = 0;
    loop {
        if (inl(nabmbar + NABM_GLOB_STA) & GLOB_STA_PCR) != 0 {
            wake_ok = true;
            break;
        }
        spins = spins.wrapping_add(1);
        if millis().saturating_sub(wake_start) > CODEC_WAKE_DEADLINE_MS || spins > 100_000_000 {
            break;
        }
        core::hint::spin_loop();
    }
    if !wake_ok {
        return Err(SoundErr::Failed("sound out codec did not wake"));
    }

    // 2. Mandatory PCM-Out channel reset + W1C status clear (do not trust PCR alone on QEMU).
    ac97_reset_po_channel(nabmbar).map_err(SoundErr::Failed)?;

    // 3. Reset mixer and unmute Master + PCM-Out at 0 dB; read back to confirm unmuted.
    outw(nambar + NAM_RESET, 0x0000);
    outw(nambar + NAM_MASTER_VOL, 0x0000);
    outw(nambar + NAM_PCM_OUT_VOL, 0x0000);
    let master_rb = inw(nambar + NAM_MASTER_VOL);
    let pcm_rb = inw(nambar + NAM_PCM_OUT_VOL);
    if (master_rb & NAM_MUTE_BIT) != 0 || (pcm_rb & NAM_MUTE_BIT) != 0 {
        return Err(SoundErr::Failed("sound out mixer stayed muted"));
    }

    Ok(SoundOut { nabmbar })
}

impl SoundOut {
    /// Plays a validated 48 kHz / 16-bit / stereo PCM WAV once through AC'97 bus-master DMA.
    pub fn play(&mut self, wav: &crate::sound::Wav<'_>) -> PlayOutcome {
        use crate::sound::{
            self, NABM_PO_BDBAR, NABM_PO_CIV, NABM_PO_CR, NABM_PO_LVI, NABM_PO_PICB, NABM_PO_SR,
            PO_CR_RPBM, PO_SR_DCH, PO_SR_FIFOE, PO_SR_W1C_MASK, STALL_DEADLINE_MS, TOTAL_MARGIN_MS,
        };

        let bdl_phys = (&raw const AC97_BDL) as u64;
        let pcm_phys = wav.pcm.as_ptr() as u64;
        let plan = match sound::plan_bdl(pcm_phys, wav.pcm.len(), bdl_phys) {
            Ok(p) => p,
            Err(why) => {
                return PlayOutcome {
                    ok: false,
                    consumed: 0,
                    total: wav.sample_count,
                    elapsed_ms: 0,
                    reason: Some(why),
                    sr: 0,
                    civ: 0,
                    lvi: 0,
                    picb: 0,
                };
            }
        };

        // SAFETY: single-threaded bare-metal kernel; AC'97 DMA is stopped before writing BDL.
        unsafe {
            AC97_BDL.0 = plan.entries;
        }
        core::sync::atomic::fence(core::sync::atomic::Ordering::SeqCst);

        if let Err(why) = ac97_reset_po_channel(self.nabmbar) {
            return PlayOutcome {
                ok: false,
                consumed: 0,
                total: plan.total_samples,
                elapsed_ms: 0,
                reason: Some(why),
                sr: inw(self.nabmbar + NABM_PO_SR),
                civ: inb(self.nabmbar + NABM_PO_CIV),
                lvi: plan.lvi,
                picb: inw(self.nabmbar + NABM_PO_PICB),
            };
        }

        outw(self.nabmbar + NABM_PO_SR, PO_SR_W1C_MASK);
        outl(self.nabmbar + NABM_PO_BDBAR, bdl_phys as u32);
        outb(self.nabmbar + NABM_PO_LVI, plan.lvi);

        let start_ms = millis();
        let mut last_progress_ms = start_ms;
        let total_deadline = sound::expected_duration_ms(wav.frame_count) + TOTAL_MARGIN_MS;

        // Start bus-master DMA (polling, no interrupts).
        outb(self.nabmbar + NABM_PO_CR, PO_CR_RPBM);

        let mut initialized = false;
        let mut prev_civ: u8 = 0;
        let mut prev_picb: u16 = 0;

        loop {
            let sr = inw(self.nabmbar + NABM_PO_SR);
            let civ = inb(self.nabmbar + NABM_PO_CIV);
            let picb = inw(self.nabmbar + NABM_PO_PICB);
            let now = millis();

            if (sr & PO_SR_FIFOE) != 0 {
                let _ = ac97_reset_po_channel(self.nabmbar);
                let consumed = sound::consumed_samples(&plan, civ, picb, false);
                return PlayOutcome {
                    ok: false,
                    consumed,
                    total: plan.total_samples,
                    elapsed_ms: now.saturating_sub(start_ms),
                    reason: Some("sound out FIFO error"),
                    sr,
                    civ,
                    lvi: plan.lvi,
                    picb,
                };
            }

            if (sr & PO_SR_DCH) != 0 {
                if sound::is_complete(sr, civ, plan.lvi, picb) {
                    outb(self.nabmbar + NABM_PO_CR, 0x00);
                    return PlayOutcome {
                        ok: true,
                        consumed: plan.total_samples,
                        total: plan.total_samples,
                        elapsed_ms: now.saturating_sub(start_ms),
                        reason: None,
                        sr,
                        civ,
                        lvi: plan.lvi,
                        picb,
                    };
                }
                let _ = ac97_reset_po_channel(self.nabmbar);
                let consumed = sound::consumed_samples(&plan, civ, picb, false);
                return PlayOutcome {
                    ok: false,
                    consumed,
                    total: plan.total_samples,
                    elapsed_ms: now.saturating_sub(start_ms),
                    reason: Some("sound out halted early"),
                    sr,
                    civ,
                    lvi: plan.lvi,
                    picb,
                };
            }

            if !initialized {
                if picb > 0 || civ > 0 {
                    initialized = true;
                    prev_civ = civ;
                    prev_picb = picb;
                    last_progress_ms = now;
                }
            } else if sound::made_progress(prev_civ, prev_picb, civ, picb) {
                prev_civ = civ;
                prev_picb = picb;
                last_progress_ms = now;
            }

            if now.saturating_sub(last_progress_ms) > STALL_DEADLINE_MS {
                let _ = ac97_reset_po_channel(self.nabmbar);
                let consumed = sound::consumed_samples(&plan, civ, picb, false);
                return PlayOutcome {
                    ok: false,
                    consumed,
                    total: plan.total_samples,
                    elapsed_ms: now.saturating_sub(start_ms),
                    reason: Some("sound out stalled"),
                    sr,
                    civ,
                    lvi: plan.lvi,
                    picb,
                };
            }

            if now.saturating_sub(start_ms) > total_deadline {
                let _ = ac97_reset_po_channel(self.nabmbar);
                let consumed = sound::consumed_samples(&plan, civ, picb, false);
                return PlayOutcome {
                    ok: false,
                    consumed,
                    total: plan.total_samples,
                    elapsed_ms: now.saturating_sub(start_ms),
                    reason: Some("sound out timed out"),
                    sr,
                    civ,
                    lvi: plan.lvi,
                    picb,
                };
            }

            core::hint::spin_loop();
        }
    }
}

// ---- witness: the serial line, COM1 ----

const COM1: u16 = 0x3F8;

/// Sets the line to 115200 baud, 8 bits, no parity; true if a serial port answers.
pub fn serial() -> bool {
    outb(COM1 + 7, 0xAE); // the scratch register: a port that is there gives it back
    if inb(COM1 + 7) != 0xAE {
        return false;
    }
    outb(COM1 + 1, 0x00);
    outb(COM1 + 3, 0x80);
    outb(COM1, 0x01);
    outb(COM1 + 1, 0x00);
    outb(COM1 + 3, 0x03);
    outb(COM1 + 2, 0xC7);
    outb(COM1 + 4, 0x03);
    true
}

pub fn send(text: &str) {
    for byte in text.bytes() {
        for _ in 0..100_000u32 {
            if inb(COM1 + 5) & 0x20 != 0 {
                break;
            }
            core::hint::spin_loop();
        }
        outb(COM1, byte);
    }
}

/// Bare metal has no host filesystem for Teach Mother lesson folders.
pub fn create_lesson(
    _topic: &str,
    _prompt_snapshot: &str,
    _live_field: &str,
    _defs: &str,
    _out_path: &mut [u8],
) -> Result<usize, &'static str> {
    Err("Teach Mother needs a desktop folder")
}

/// Bare metal has no desktop browser for GitHub PR handoff.
pub fn open_lesson_pr(_lesson_dir: &str, _topic: &str, _out_url: &mut [u8]) -> Result<usize, &'static str> {
    Err("GitHub PR handoff needs a desktop browser")
}
