//! trio-metal — trio's substrate on a machine with no operating system.
//!
//! It holds clock-and-timer fields (tests/metal/) and the Stage 1 browser shell
//! (fields/browser.trio), using the same honesty strip as the Windows substrate.
//! All hardware access stays confined to hands.rs (and wake.s).

#![no_std]
#![no_main]

mod browser;
mod bindings;
mod chat;
mod codex;
mod days;
mod face;
mod field;
mod hands;
mod html;
mod http;
mod mother;
mod net;
mod pixels;
mod png;
mod pointer;
mod roots;
mod rsa;
mod sound;
mod store;
mod tls;
mod tls12;
mod web;
mod window;
mod frame;
mod ship;
mod arena;
mod native;
mod harbour;
mod transport;
mod film;
mod door;

use core::fmt::{self, Write};
use field::{Machine, Noun, Place};

core::arch::global_asm!(include_str!("wake.s"), options(att_syntax));

/// The loader's proof (L1): empty unless TRIO_LOADER_PAD asked for a pattern to be built in.
static PAD: &[u8] = include_bytes!(concat!(env!("OUT_DIR"), "/pad.bin"));

/// Reads the pad back byte by byte (volatile, so nothing is assumed) and says on the witness
/// whether the far end of the image arrived intact above 1 MB.
fn loader_witness() {
    if PAD.is_empty() {
        return;
    }
    let mut broken = None;
    for i in 0..PAD.len() {
        // SAFETY: i < PAD.len(); a plain read of our own constant, forced to really happen.
        let b = unsafe { core::ptr::read_volatile(PAD.as_ptr().add(i)) };
        if b != (i.wrapping_mul(31).wrapping_add(7) & 0xFF) as u8 {
            broken = Some(i);
            break;
        }
    }
    let mut line = Text::<128>::new();
    let end = PAD.as_ptr() as usize + PAD.len();
    let _ = match broken {
        None => write!(line, "loader: pad {} bytes intact, image reaches {:#x}
", PAD.len(), end),
        Some(i) => write!(line, "loader: pad broken at byte {} of {}
", i, PAD.len()),
    };
    hands::send(line.as_str());
}

/// The field, built into the image: there is no disk to read it from.
static FIELD: &str = include_str!(env!("TRIO_FIELD_PATH"));

#[repr(C, align(8))]
struct AlignedWav<const N: usize>([u8; N]);

/// Built-in tone WAV when the field asks for one; empty for all other fields.
/// 8-byte aligned so canonical 44-byte WAV headers leave PCM data 4-byte aligned for AC'97 DMA.
static TONE_WAV_ALIGNED: AlignedWav<{ include_bytes!(concat!(env!("OUT_DIR"), "/tone.wav")).len() }> =
    AlignedWav(*include_bytes!(concat!(env!("OUT_DIR"), "/tone.wav")));
static TONE_WAV: &[u8] = &TONE_WAV_ALIGNED.0;

const BRIGHT: u8 = 0x0F;
const GREY: u8 = 0x07;
const DIM: u8 = 0x08;

#[no_mangle]
pub extern "C" fn kmain() -> ! {
    let witness = hands::serial();
    if witness {
        loader_witness();
    }
    // The canvas only when the image was built for a field that stands on it: then wake has
    // already asked the BIOS for a pixel mode, and this is what it answered.
    let screen = if hands::canvas_asked() { Some(hands::screen()) } else { None };
    let canvas_ok = matches!(&screen, Some(Ok(_)));
    let pixels = if canvas_ok { true } else { hands::pixels() };
    let first = hands::clock();
    let keys = hands::keys();
    let mut machine = Machine {
        pixels,
        canvas: canvas_ok,
        clock: first.is_some(),
        keys,
        pointer: false,
        network: false,
        disk: false,
        sound: false,
    };
    // The wire, disk, and sound card are only asked for when the field asks for them.
    let probe_f = field::read(FIELD, machine);
    let mut wire = Err("this field asks for no network");
    if probe_f.has_browser() || probe_f.has_mother() || probe_f.intentions().iter().any(|i| matches!(i.noun,Some(Noun::Frame {..}))) {
        wire = if hands::calibrate() { hands::wire() } else { Err("no clock to time the wire by") };
        machine.network = wire.is_ok();
    }
    let mut disk = Err("this field asks for no disk");
    if probe_f.asks_store() || probe_f.has_mother() {
        disk = hands::disk();
        machine.disk = disk.is_ok();
    }
    if probe_f.has_mother() {
        machine.pointer = hands::mouse();
    }
    if probe_f.has_sound() {
        let cal = hands::calibrate();
        let mut sound_dev = if cal {
            hands::sound()
        } else {
            Err(hands::SoundErr::Failed("no clock to time sound out by"))
        };
        machine.sound = !matches!(&sound_dev, Err(hands::SoundErr::NotFound));
        let mut f = field::read(FIELD, machine);
        if let Err(hands::SoundErr::Failed(why)) = &sound_dev {
            f.refuse_heard(why);
            machine.sound = false;
        }

        let mut consumed: u32 = 0;
        let mut total: u32 = 0;
        let mut diag: Option<(u16, u8, u8, u16, u64)> = None;

        match sound::parse_wav(TONE_WAV) {
            Err(wav_err) => {
                f.refuse_tone(wav_err.message());
            }
            Ok(wav) => {
                total = wav.sample_count;
                if f.holds_sound() {
                    if let Ok(ref mut dev) = sound_dev {
                        let outcome = dev.play(&wav);
                        consumed = outcome.consumed;
                        total = outcome.total;
                        diag = Some((outcome.sr, outcome.civ, outcome.lvi, outcome.picb, outcome.elapsed_ms));
                        if !outcome.ok {
                            f.refuse_heard(outcome.reason.unwrap_or("sound out failed"));
                        }
                    }
                }
            }
        }

        let mut said = Text::<2048>::new();
        let _ = field::strip(&f, machine, witness, &mut said);
        if pixels {
            hands::clear(GREY);
            face::strip(said.as_str(), if f.held() == f.holdable() && f.holdable() > 0 { GREY } else { DIM });
        }
        if witness {
            hands::send("\r\ntrio-metal: ");
            hands::send(if f.name.is_empty() { "a field with no name" } else { f.name });
            hands::send(": ");
            hands::send(said.as_str());
            hands::send("\r\n");
            let mut wline = Text::<160>::new();
            let _ = write!(wline, "consumed: {} samples of {}\r\n", consumed, total);
            if let Some((sr, civ, lvi, picb, ms)) = diag {
                let _ = write!(
                    wline,
                    "ac97: sr={:#06x} civ={} lvi={} picb={} elapsed={}ms\r\n",
                    sr, civ, lvi, picb, ms
                );
            }
            hands::send(wline.as_str());
        }
        loop {
            core::hint::spin_loop();
        }
    }
    let mut f = field::read(FIELD, machine);

    let frame_boot=f.intentions().iter().any(|i| matches!(i.noun,Some(Noun::Frame {..})));
    if let (Some(default_ai), Some(Ok(s))) = (f.holds_mother().or(if frame_boot {Some("10.0.2.2:8787")} else {None}), &screen) {
        let mut store = net::Store::new();
        let mut doc = html::Doc::new();
        let mut web_reply = [0u8; 2 * 1024 * 1024]; // the ship's cargo and a clip it reads share this room
        let mut ship_frame = [0u8; frame::MAX_BYTES];
        let net = wire.ok().map(|w| net::Net::new(w, &mut store));
        if witness {
            let mut line = Text::<256>::new();
            let _ = match &net {
                Some(n) => write!(line, "wire: Intel e1000 {} link up\r\n", net::Mac(n.mac())),
                None => write!(line, "wire: no Intel e1000 network card\r\n"),
            };
            hands::send(line.as_str());
            hands::send(if machine.pointer {
                "mouse: PS/2 AUX enabled\r\n"
            } else {
                "mouse: no PS/2 AUX pointer\r\n"
            });
        }
        mother::run(&f, machine, s, default_ai, net, disk.ok(), &mut doc, &mut web_reply, &mut ship_frame, witness,if frame_boot {Some(FIELD)} else {None});
    }

    if let Some(Ok(s)) = screen {
        canvas(&mut f, machine, &s, disk, witness);
    }

    let mut said = Text::<2048>::new();
    let _ = field::strip(&f, machine, witness, &mut said);
    if witness {
        hands::send("\r\ntrio-metal: ");
        hands::send(if f.name.is_empty() { "a field with no name" } else { f.name });
        hands::send(": ");
        hands::send(said.as_str());
        hands::send("\r\n");
    }

    if let Some(Err(why)) = screen {
        if witness {
            hands::send("screen: no pixels: ");
            hands::send(why);
            hands::send("; the strip stays in text\r\n");
        }
    }

    if f.holds_browser() {
        // No heap: what the network and the page keep lives here, on kmain's stack, for good.
        let mut store = net::Store::new();
        let mut doc = html::Doc::new();
        let mut reply = [0u8; 512 * 1024];
        let net = wire.map(|w| net::Net::new(w, &mut store));
        if witness {
            let mut line = Text::<1024>::new();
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

/// The field on pixels: if the field asks to keep a picture in the store and an ATA disk
/// answered on ide0, renders 256 x 256 into the back buffer, streams a real 24-bit RGB PNG
/// to TRIOSTOR, flushes and verifies CRC32 on read-back BEFORE speaking the final honesty
/// strip, then paints the centered 500 x 500 cat and strip onto the linear framebuffer.
fn canvas(
    f: &mut field::Field,
    machine: Machine,
    s: &hands::Screen,
    disk: Result<hands::Disk, &'static str>,
    witness: bool,
) -> ! {
    let mut back = hands::back();

    if f.holds(|n| n == Noun::Store).is_some() {
        if f.held() < f.holdable() {
            f.refuse_store("picture incomplete — keeping withheld");
        } else if let Ok(mut d) = disk {
            if witness {
                let mut line = Text::<256>::new();
                let mib = d.sectors / 2048;
                let _ = write!(
                    line,
                    "\r\ndisk: ide0 {} ({} sectors, {} MiB, {})\r\n",
                    d.model(),
                    d.sectors,
                    mib,
                    if d.lba48 { "LBA48" } else { "LBA28" }
                );
                hands::send(line.as_str());
            }
            let mut name_buf = Text::<32>::new();
            let base = if f.name.is_empty() { "picture" } else { f.name };
            for b in base.bytes().take(28) {
                let c = if b.is_ascii_alphanumeric() || b == b'-' || b == b'_' { b as char } else { '_' };
                let _ = name_buf.write_char(c);
            }
            let _ = name_buf.write_str(".png");
            let entry_name = name_buf.as_str();

            match store::probe(&mut d) {
                Ok(store::OpenState::Blank) => {
                    if witness {
                        hands::send("store: blank disk on ide0 — initializing TRIOSTOR\r\n");
                    }
                    keep_png(f, &mut d, &mut back, s, entry_name, witness);
                }
                Ok(store::OpenState::Existing(sb)) => {
                    if witness {
                        let mut line = Text::<256>::new();
                        let _ = write!(
                            line,
                            "store: found TRIOSTOR gen {} ({} entries)\r\n",
                            sb.generation, sb.entry_count
                        );
                        hands::send(line.as_str());
                        if let Ok(Some((_, existing))) = store::find_entry(&mut d, entry_name) {
                            let ok = store::verify_entry(&mut d, &existing).unwrap_or(false);
                            let mut eline = Text::<256>::new();
                            let _ = write!(
                                eline,
                                "store: existing {} ({} bytes at LBA {}, CRC32 {:#010X}, {})\r\n",
                                entry_name,
                                existing.byte_len,
                                existing.start_lba,
                                existing.crc32,
                                if ok { "verified" } else { "CRC mismatch" }
                            );
                            hands::send(eline.as_str());
                        }
                    }
                    keep_png(f, &mut d, &mut back, s, entry_name, witness);
                }
                Err(e) => {
                    f.refuse_store(e.reason());
                    if witness {
                        let mut line = Text::<256>::new();
                        let _ = write!(line, "store: refused ({})\r\n", e.reason());
                        hands::send(line.as_str());
                    }
                }
            }
        } else {
            f.refuse_store("the machine does not offer a disk");
        }
    } else if f.asks_store() && witness {
        if let Err(why) = disk {
            let mut line = Text::<256>::new();
            let _ = write!(line, "\r\ndisk: none ({})\r\n", why);
            hands::send(line.as_str());
        }
    }

    let mut said = Text::<2048>::new();
    let _ = field::strip(f, machine, witness, &mut said);
    if witness {
        hands::send("\r\ntrio-metal: ");
        hands::send(if f.name.is_empty() { "a field with no name" } else { f.name });
        hands::send(": ");
        hands::send(said.as_str());
        hands::send("\r\n");
        let mut line = Text::<256>::new();
        let _ = write!(
            line,
            "screen: {} x {}, 32 bits, at {:#010X}, switched on by the BIOS (VBE)\r\n",
            s.width, s.height, s.base
        );
        hands::send(line.as_str());
    }

    let all_held = f.held() == f.count && f.count > 0;
    let font = hands::font(s);
    match back.and_then(|b| pixels::Surface::new(b, s.width, s.height, s.shift)) {
        Some(mut surface) => {
            let ground = surface.rgb(0, 0, 0);
            let ink = if all_held { surface.rgb(0xAA, 0xAA, 0xAA) } else { surface.rgb(0x80, 0x80, 0x80) };
            surface.fill(ground);
            let strip_top = surface.strip(said.as_str(), ink, ground, 8, font);
            let (ox, oy, side) = pixels::canvas_box(s.width, strip_top);
            surface.paint_field(f, ox, oy, side);
            window::paint(&mut surface, f, (0, 0, s.width, strip_top), font);
            hands::present(s, surface.pixels());
            if witness {
                let shapes = f.intentions().iter().filter(|i| i.held() && matches!(i.noun, Some(Noun::Shape(_)))).count();
                let mut line = Text::<256>::new();
                let _ = write!(line, "screen: painted {} shapes into {}x{} at ({}, {})\r\n", shapes, side, side, ox, oy);
                hands::send(line.as_str());
            }
        }
        None => {
            if witness {
                hands::send("screen: no room to make a picture\r\n");
            }
        }
    }
    loop {
        core::hint::spin_loop();
    }
}

fn keep_png(
    f: &mut field::Field,
    d: &mut hands::Disk,
    back: &mut Option<&'static mut [u32]>,
    s: &hands::Screen,
    entry_name: &str,
    witness: bool,
) {
    const KEEP_SIDE: usize = 256;
    let Some(buf) = back.as_deref_mut() else {
        f.refuse_store("no buffer to render kept picture");
        return;
    };
    let Some(mut surf) = pixels::Surface::new(buf, KEEP_SIDE, KEEP_SIDE, s.shift) else {
        f.refuse_store("buffer too small for kept picture");
        return;
    };
    let ground = surf.rgb(0, 0, 0);
    surf.fill(ground);
    surf.paint_field(f, 0, 0, KEEP_SIDE);
    let expected = png::rgb24_len(KEEP_SIDE, KEEP_SIDE) as u64;
    let pixels_slice = surf.pixels();
    match store::put_stream(d, entry_name, expected, store::FLAG_PNG, |sink| {
        png::encode_rgb24(KEEP_SIDE, KEEP_SIDE, pixels_slice, s.shift, sink)
    }) {
        Ok(kept) => {
            if witness {
                let mut line = Text::<256>::new();
                let _ = write!(
                    line,
                    "store: kept {} ({} bytes at LBA {}, CRC32 {:#010X}, gen {}, verified)\r\n",
                    entry_name, kept.byte_len, kept.start_lba, kept.crc32, kept.generation
                );
                hands::send(line.as_str());
            }
        }
        Err(e) => {
            f.refuse_store(e.reason());
            if witness {
                let mut line = Text::<256>::new();
                let _ = write!(line, "store: failed ({})\r\n", e.reason());
                hands::send(line.as_str());
            }
        }
    }
}

fn show(t: hands::Time, awake: u32, face: bool, seconds: bool, timer: bool, under: bool, pixels: bool, witness: bool) {
    let mut clock = Text::<1024>::new();
    let _ = if seconds { write!(clock, "{:02}:{:02}:{:02}", t.h, t.m, t.s) } else { write!(clock, "{:02}:{:02}", t.h, t.m) };
    let mut up = Text::<1024>::new();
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
                let mut line = Text::<1024>::new();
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
struct Text<const N: usize = 1024> {
    bytes: [u8; N],
    len: usize,
}

impl<const N: usize> Text<N> {
    fn new() -> Self {
        Text { bytes: [0; N], len: 0 }
    }
    fn as_str(&self) -> &str {
        match core::str::from_utf8(&self.bytes[..self.len]) {
            Ok(s) => s,
            Err(e) => core::str::from_utf8(&self.bytes[..e.valid_up_to()]).unwrap_or(""),
        }
    }
}

impl<const N: usize> Write for Text<N> {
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

impl<const N: usize> field::Room for Text<N> {
    fn room(&self) -> usize {
        N - self.len
    }
}

#[panic_handler]
fn panic(_: &core::panic::PanicInfo) -> ! {
    hands::send("\r\ntrio-metal: stopped — the substrate itself failed (a panic)\r\n");
    loop {
        core::hint::spin_loop();
    }
}
