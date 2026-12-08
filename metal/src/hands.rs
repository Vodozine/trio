//! The hands: the only code that touches the machine. Every `unsafe` in trio-metal is in
//! this file, and there are exactly eight kinds of it:
//!   ports 0x70/0x71  — the clock chip (tick)
//!   rdtsc            — the processor's cycle count, timed once against the clock chip (tick)
//!   ports 0x60/0x64  — the PS/2 keyboard controller (keys)
//!   ports 0x3D4/0x3D5 — the VGA text cursor (paint)
//!   port  0x3F8..    — the serial line (witness; for us, not for the field)
//!   memory 0xB8000   — the screen's text cells (paint), and the BIOS's note of the screen mode at 0x449
//!   ports 0xCF8/0xCFC — PCI configuration space (bus): find the Intel e1000 and let it reach memory
//!   e1000 BAR0 + rings — the network card's registers and the fixed rings it reads and writes (wire)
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

// ---- keys: the PS/2 keyboard controller (polled, no IRQ) ----

const PS2_DATA: u16 = 0x60;
const PS2_STATUS: u16 = 0x64;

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
    true
}

/// Reads one pending PS/2 keyboard scancode if available (ignores mouse AUX bytes on bit 5).
pub fn poll_scancode() -> Option<u8> {
    let status = inb(PS2_STATUS);
    if status != 0xFF && (status & 0x21) == 0x01 {
        Some(inb(PS2_DATA))
    } else {
        None
    }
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
