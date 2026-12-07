//! trio-metal — trio's substrate on a machine with no operating system.
//!
//! It holds one kind of field: the clock and the timer (tests/metal/), the same nouns the
//! Windows substrate holds in substrate/Metal.cs, and the same honesty strip. The hands are
//! listed in docs/METAL-HANDS.md: wake (wake.s), tick, paint and the witness (hands.rs),
//! read (field.rs), say (face.rs). All the machine is touched through is in hands.rs.

#![no_std]
#![no_main]

mod face;
mod field;
mod hands;

use core::fmt::{self, Write};
use field::{Noun, Place};

core::arch::global_asm!(include_str!("wake.s"), options(att_syntax));

/// The field, built into the image: there is no disk to read it from.
static FIELD: &str = include_str!(env!("TRIO_FIELD_PATH"));

const BRIGHT: u8 = 0x0F;
const GREY: u8 = 0x07;
const DIM: u8 = 0x08;

#[no_mangle]
pub extern "C" fn kmain() -> ! {
    let witness = hands::serial();
    let pixels = hands::pixels();
    let first = hands::clock();
    let f = field::read(FIELD, pixels, first.is_some());

    let mut said = Text::new();
    let _ = field::strip(&f, pixels, first.is_some(), witness, &mut said);
    if witness {
        hands::send("\r\ntrio-metal: ");
        hands::send(if f.name.is_empty() { "a field with no name" } else { f.name });
        hands::send(": ");
        hands::send(said.as_str());
        hands::send("\r\n");
    }

    let face = f.holds(|n| matches!(n, Noun::Face { .. }));
    let seconds = matches!(face, Some(Noun::Face { seconds: true }));
    let timer = f.holds(|n| n == Noun::Timer).is_some();
    // Where they stand: the face at the middle; the timer under it, or at the middle alone.
    let timer_under_face = timer && face.is_some() && matches!(f.place_of(|n| n == Noun::Timer), Place::Under(_));

    if pixels {
        hands::clear(GREY);
        face::strip(said.as_str(), if f.held() == f.count && f.count > 0 { GREY } else { DIM });
    }

    let mut last = first;
    let mut awake: u32 = 0;
    if let Some(t) = first {
        show(t, awake, face.is_some(), seconds, timer, timer_under_face, pixels, witness);
    }
    loop {
        match hands::clock() {
            Some(t) if Some(t) != last => {
                if let Some(l) = last {
                    // Seconds since the last reading, across midnight too: never invented, never lost.
                    awake += (t.seconds_of_day() + 86_400 - l.seconds_of_day()) % 86_400;
                }
                last = Some(t);
                show(t, awake, face.is_some(), seconds, timer, timer_under_face, pixels, witness);
            }
            _ => core::hint::spin_loop(),
        }
    }
}

fn show(t: hands::Time, awake: u32, face: bool, seconds: bool, timer: bool, under: bool, pixels: bool, witness: bool) {
    let mut clock = Text::new();
    let _ = if seconds { write!(clock, "{:02}:{:02}:{:02}", t.h, t.m, t.s) } else { write!(clock, "{:02}:{:02}", t.h, t.m) };
    let mut up = Text::new();
    let (h, m, s) = (awake / 3600, awake / 60 % 60, awake % 60);
    let _ = if h > 0 { write!(up, "{}:{:02}:{:02}", h, m, s) } else { write!(up, "{}:{:02}", m, s) };

    if pixels {
        for row in 4..16 {
            hands::clear_row(row, GREY);
        }
        if face {
            face::big(clock.as_str(), if timer && under { 5 } else { 8 }, BRIGHT);
        }
        if timer {
            if face && under {
                let mut line = Text::new();
                let _ = write!(line, "{}  awake", up.as_str());
                face::line(line.as_str(), 12, GREY);
            } else if !face {
                face::big(up.as_str(), 8, BRIGHT);
            }
        }
    }
    if witness {
        if face {
            hands::send(clock.as_str());
        }
        if timer {
            hands::send(if face { "  " } else { "" });
            hands::send(up.as_str());
            hands::send(" awake");
        }
        if face || timer {
            hands::send("\r\n");
        }
    }
}

/// A fixed line of text: no heap on this machine, so every sentence has a size.
struct Text {
    bytes: [u8; 1024],
    len: usize,
}

impl Text {
    fn new() -> Self {
        Text { bytes: [0; 1024], len: 0 }
    }
    fn as_str(&self) -> &str {
        match core::str::from_utf8(&self.bytes[..self.len]) {
            Ok(s) => s,
            Err(e) => core::str::from_utf8(&self.bytes[..e.valid_up_to()]).unwrap_or(""),
        }
    }
}

impl Write for Text {
    fn write_str(&mut self, s: &str) -> fmt::Result {
        for &b in s.as_bytes() {
            if self.len < self.bytes.len() {
                self.bytes[self.len] = b;
                self.len += 1;
            }
        }
        Ok(())
    }
}

#[panic_handler]
fn panic(_: &core::panic::PanicInfo) -> ! {
    hands::send("\r\ntrio-metal: stopped — the substrate itself failed (a panic)\r\n");
    loop {
        core::hint::spin_loop();
    }
}
