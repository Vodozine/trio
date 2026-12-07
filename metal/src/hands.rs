//! The hands: the only code that touches the machine. Every `unsafe` in trio-metal is in
//! this file, and there are exactly three kinds of it:
//!   ports 0x70/0x71  — the clock chip (tick)
//!   port  0x3F8..    — the serial line (witness; for us, not for the field)
//!   memory 0xB8000   — the screen's text cells (paint), and the BIOS's note of the screen mode at 0x449
//! Everything else in trio-metal is ordinary code with no hardware in it.

use core::arch::asm;

// ---- the confession: in and out on a port ----

#[inline]
fn outb(port: u16, value: u8) {
    // SAFETY: only the clock chip's and the serial line's ports are ever passed here.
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
