//! trio-metal — trio's substrate on a machine with no operating system.
//!
//! It holds clock-and-timer fields (tests/metal/) and the Stage 1 browser shell
//! (fields/browser.trio), using the same honesty strip as the Windows substrate.
//! All hardware access stays confined to hands.rs (and wake.s).

#![no_std]
#![no_main]

mod browser;
mod face;
mod field;
mod hands;
mod html;
mod http;
mod net;

use core::fmt::{self, Write};
use field::{Machine, Noun, Place};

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
    let keys = hands::keys();
    let mut machine = Machine {
        pixels,
        clock: first.is_some(),
        keys,
        network: false,
    };
    // The wire is only asked for when the field is a browser: a clock field boots as before.
    let mut wire = Err("this field asks for no network");
    if field::read(FIELD, machine).has_browser() {
        wire = if hands::calibrate() { hands::wire() } else { Err("no clock to time the wire by") };
        machine.network = wire.is_ok();
    }
    let f = field::read(FIELD, machine);

    let mut said = Text::new();
    let _ = field::strip(&f, machine, witness, &mut said);
    if witness {
        hands::send("\r\ntrio-metal: ");
        hands::send(if f.name.is_empty() { "a field with no name" } else { f.name });
        hands::send(": ");
        hands::send(said.as_str());
        hands::send("\r\n");
    }

    if f.holds_browser() {
        // No heap: what the network and the page keep lives here, on kmain's stack, for good.
        let mut store = net::Store::new();
        let mut doc = html::Doc::new();
        let mut reply = [0u8; 512 * 1024];
        let net = wire.map(|w| net::Net::new(w, &mut store));
        if witness {
            let mut line = Text::new();
            let _ = match &net {
                Ok(n) => write!(line, "wire: Intel e1000 {} link up\r\n", net::Mac(n.mac())),
                Err(why) => write!(line, "wire: border closed [no-network]: {}\r\n", why),
            };
            hands::send(line.as_str());
        }
        browser::run(&f, said.as_str(), pixels, witness, net, &mut doc, &mut reply);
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
