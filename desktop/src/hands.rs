//! The desktop's hands: what metal's hands.rs offers Mother, made from an operating system.
//! Pixels are a window (minifb); keys arrive as the PS/2 set-1 scancodes Mother already
//! decodes; the pointer arrives as standard 3-byte PS/2 packets; the clock is the local wall
//! clock; the disk is a store file of 512-byte sectors; witness lines go to stdout.

use std::collections::VecDeque;
use std::fs::{File, OpenOptions};
use std::io::{Read, Seek, SeekFrom, Write as IoWrite};
use std::path::{Path, PathBuf};
use std::sync::Mutex;
use std::time::{Duration, Instant};

use minifb::{Key as MKey, KeyRepeat, MouseButton, MouseMode, Window, WindowOptions};

const END: &str = "\r\n";
pub const COLS: usize = 80;
pub const ROWS: usize = 25;
pub const WIDTH: usize = 800;
pub const HEIGHT: usize = 600;

static FONT: &[u8; 4096] = include_bytes!("font16.bin");

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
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

pub struct Screen {
    pub width: usize,
    pub height: usize,
    pub base: u32,
    pitch: usize,
    /// Where red, green and blue sit inside one 32-bit pixel (0RGB, as the window takes it).
    pub shift: (u32, u32, u32),
}

struct Hands {
    window: Option<Window>,
    keys: VecDeque<u8>,
    mouse: VecDeque<u8>,
    chars: std::sync::Arc<Mutex<Vec<u32>>>,
    /// Where Mother believes the pointer is (she starts it at the middle and adds deltas).
    sent: (i32, i32),
    buttons: u8,
    pumped: Instant,
    /// A scripted hand for proofs (TRIO_SCRIPT): lines of `wait ms`, `type text`, `key name`,
    /// `move x y`, `click x y`, `dump path.ppm`, `quit`. It feeds the same queues the window does.
    script: VecDeque<String>,
    script_at: Option<Instant>,
    last: Option<(*const u32, usize, usize)>,
}

static START: Mutex<Option<Instant>> = Mutex::new(None);
static WITNESS: Mutex<(bool, Option<File>)> = Mutex::new((true, None));

thread_local! {
    static HANDS: std::cell::RefCell<Option<Hands>> = const { std::cell::RefCell::new(None) };
}

fn with<R>(f: impl FnOnce(&mut Hands) -> R) -> Option<R> {
    HANDS.with(|h| h.borrow_mut().as_mut().map(f))
}

pub fn set_witness(on: bool) {
    *WITNESS.lock().unwrap() = (on, std::env::var_os("TRIO_WITNESS_FILE").and_then(|p| File::create(p).ok()));
    let mut s = START.lock().unwrap();
    if s.is_none() {
        *s = Some(Instant::now());
    }
    drop(s);
    HANDS.with(|h| {
        *h.borrow_mut() = Some(Hands {
            window: None,
            keys: VecDeque::new(),
            mouse: VecDeque::new(),
            chars: std::sync::Arc::new(Mutex::new(Vec::new())),
            sent: ((WIDTH / 2) as i32, (HEIGHT / 2) as i32),
            buttons: 0,
            pumped: Instant::now(),
            script: std::env::var_os("TRIO_SCRIPT")
                .and_then(|p| std::fs::read_to_string(p).ok())
                .map(|t| t.lines().map(|l| l.trim().to_string()).filter(|l| !l.is_empty() && !l.starts_with('#')).collect())
                .unwrap_or_default(),
            script_at: None,
            last: None,
        })
    });
}

struct CharSink(std::sync::Arc<Mutex<Vec<u32>>>);
impl minifb::InputCallback for CharSink {
    fn add_char(&mut self, uni_char: u32) {
        if let Ok(mut v) = self.0.lock() {
            v.push(uni_char);
        }
    }
}

/// Opens the window Mother paints into: 800 x 600, her own pointer drawn, the system's hidden.
pub fn open_window() -> Screen {
    let mut w = Window::new("trio", WIDTH, HEIGHT, WindowOptions::default()).unwrap_or_else(|e| {
        eprintln!("trio-desktop: no window: {}", e);
        std::process::exit(3);
    });
    w.set_cursor_visibility(false);
    with(|h| {
        w.set_input_callback(Box::new(CharSink(h.chars.clone())));
        h.window = Some(w);
    });
    Screen { width: WIDTH, height: HEIGHT, base: 0, pitch: WIDTH * 4, shift: (16, 8, 0) }
}

pub fn font(_proof: &Screen) -> &'static [u8; 4096] {
    FONT
}

/// The back buffer, where the picture is made before the window sees it. Given out once.
pub fn back() -> Option<&'static mut [u32]> {
    static TAKEN: Mutex<bool> = Mutex::new(false);
    let mut t = TAKEN.lock().unwrap();
    if *t {
        return None;
    }
    *t = true;
    Some(Box::leak(vec![0u32; WIDTH * HEIGHT].into_boxed_slice()))
}

/// Shows a finished picture in the window, and takes in what the hand did meanwhile.
pub fn present(s: &Screen, back: &[u32]) {
    with(|h| {
        if let Some(w) = h.window.as_mut() {
            let _ = w.update_with_buffer(back, s.width, s.height);
        }
        h.last = Some((back.as_ptr(), s.width, s.height));
        h.pumped = Instant::now();
        gather(h);
    });
}

/// Lets the window take in events when Mother has not painted for a while.
fn pump() {
    with(|h| {
        if h.pumped.elapsed() >= Duration::from_millis(8) {
            if let Some(w) = h.window.as_mut() {
                w.update();
            }
            h.pumped = Instant::now();
            gather(h);
        }
    });
}

fn gather(h: &mut Hands) {
    scripted(h);
    if !h.script.is_empty() || h.script_at.is_some() {
        return; // while a script drives, the real hand is not read
    }
    let Some(w) = h.window.as_ref() else { return };
    if !w.is_open() {
        send("trio-desktop: the window closed\r\n");
        std::process::exit(0);
    }
    let ctrl = w.is_key_down(MKey::LeftCtrl) || w.is_key_down(MKey::RightCtrl);
    // Keys that type no letter: their own scancodes. Letters come through the text callback,
    // so the user's keyboard layout decides what is typed; Ctrl+letter goes as scancodes.
    for k in w.get_keys_pressed(KeyRepeat::Yes) {
        if let Some((code, ext)) = special(k) {
            if ext {
                h.keys.push_back(0xE0);
            }
            h.keys.push_back(code);
            if ext {
                h.keys.push_back(0xE0);
            }
            h.keys.push_back(code | 0x80);
        } else if ctrl {
            if let Some((code, _)) = letter_code(k) {
                h.keys.extend([0x1D, code, code | 0x80, 0x9D]);
            }
        }
    }
    let typed: Vec<u32> = h.chars.lock().map(|mut v| std::mem::take(&mut *v)).unwrap_or_default();
    if !ctrl {
        for c in typed {
            if let Some((code, shift)) = char::from_u32(c).and_then(us_scancode) {
                if shift {
                    h.keys.push_back(0x2A);
                }
                h.keys.push_back(code);
                h.keys.push_back(code | 0x80);
                if shift {
                    h.keys.push_back(0xAA);
                }
            }
        }
    }
    // The pointer: deltas from where Mother believes it is, as PS/2 packets.
    let buttons = (w.get_mouse_down(MouseButton::Left) as u8) | ((w.get_mouse_down(MouseButton::Right) as u8) << 1) | ((w.get_mouse_down(MouseButton::Middle) as u8) << 2);
    if let Some((x, y)) = w.get_mouse_pos(MouseMode::Clamp) {
        let (tx, ty) = (x.round() as i32, y.round() as i32);
        let (mut dx, mut dy) = (tx - h.sent.0, ty - h.sent.1);
        loop {
            let sx = dx.clamp(-255, 255);
            let sy = dy.clamp(-255, 255);
            if sx == 0 && sy == 0 && buttons == h.buttons {
                break;
            }
            let up = -sy; // PS/2 Y is positive upward
            let mut b0 = 0x08 | buttons;
            if sx < 0 {
                b0 |= 0x10;
            }
            if up < 0 {
                b0 |= 0x20;
            }
            h.mouse.extend([b0, (sx & 0xFF) as u8, (up & 0xFF) as u8]);
            h.sent.0 += sx;
            h.sent.1 += sy;
            h.buttons = buttons;
            dx -= sx;
            dy -= sy;
        }
    }
}

/// One step of the scripted hand, when its time has come.
fn scripted(h: &mut Hands) {
    if let Some(t) = h.script_at {
        if Instant::now() < t {
            return;
        }
        h.script_at = None;
    }
    while let Some(line) = h.script.pop_front() {
        let (cmd, rest) = line.split_once(' ').unwrap_or((line.as_str(), ""));
        match cmd {
            "wait" => {
                h.script_at = Some(Instant::now() + Duration::from_millis(rest.trim().parse().unwrap_or(0)));
                return;
            }
            "type" => {
                for c in rest.chars() {
                    if let Some((code, shift)) = us_scancode(c) {
                        if shift {
                            h.keys.push_back(0x2A);
                        }
                        h.keys.extend([code, code | 0x80]);
                        if shift {
                            h.keys.push_back(0xAA);
                        }
                    }
                }
            }
            "key" => {
                let k = match rest.trim() {
                    "enter" => Some(MKey::Enter), "esc" => Some(MKey::Escape), "backspace" => Some(MKey::Backspace),
                    "tab" => Some(MKey::Tab), "up" => Some(MKey::Up), "down" => Some(MKey::Down), "left" => Some(MKey::Left),
                    "right" => Some(MKey::Right), "f1" => Some(MKey::F1), "f2" => Some(MKey::F2), "f3" => Some(MKey::F3),
                    "f4" => Some(MKey::F4), "f5" => Some(MKey::F5), "f6" => Some(MKey::F6), "f7" => Some(MKey::F7), "f8" => Some(MKey::F8), "f9" => Some(MKey::F9), "delete" => Some(MKey::Delete), "space" => Some(MKey::Space), _ => None,
                };
                // Space types a letter on a real keyboard (the text callback); a script names it.
                if let Some((code, ext)) = k.and_then(|k| if k == MKey::Space { Some((0x39, false)) } else { special(k) }) {
                    if ext {
                        h.keys.push_back(0xE0);
                    }
                    h.keys.push_back(code);
                    if ext {
                        h.keys.push_back(0xE0);
                    }
                    h.keys.push_back(code | 0x80);
                }
            }
            "move" | "click" => {
                let mut it = rest.split_whitespace().filter_map(|v| v.parse::<i32>().ok());
                let (x, y) = (it.next().unwrap_or(0), it.next().unwrap_or(0));
                move_to(h, x, y, 0);
                if cmd == "click" {
                    move_to(h, x, y, 1);
                    move_to(h, x, y, 0);
                }
            }
            "dump" => {
                if let Some((p, w, hgt)) = h.last {
                    // SAFETY: the back buffer is leaked for the program's life; w*hgt u32s.
                    let px = unsafe { std::slice::from_raw_parts(p, w * hgt) };
                    let mut out = format!("P6 {} {} 255 ", w, hgt).into_bytes();
                    for &v in px {
                        out.extend([(v >> 16) as u8, (v >> 8) as u8, v as u8]);
                    }
                    let _ = std::fs::write(rest.trim(), out);
                    send(&format!("desktop: dumped the window to {}{}", rest.trim(), END));
                }
            }
            "quit" => {
                send(&format!("desktop: the script ends{}", END));
                std::process::exit(0);
            }
            _ => {}
        }
    }
}

/// Pointer packets that walk Mother's pointer to (x, y) with the given buttons.
fn move_to(h: &mut Hands, x: i32, y: i32, buttons: u8) {
    let (mut dx, mut dy) = (x - h.sent.0, y - h.sent.1);
    loop {
        let sx = dx.clamp(-255, 255);
        let sy = dy.clamp(-255, 255);
        if sx == 0 && sy == 0 && buttons == h.buttons {
            break;
        }
        let up = -sy;
        let mut b0 = 0x08 | buttons;
        if sx < 0 {
            b0 |= 0x10;
        }
        if up < 0 {
            b0 |= 0x20;
        }
        h.mouse.extend([b0, (sx & 0xFF) as u8, (up & 0xFF) as u8]);
        h.sent.0 += sx;
        h.sent.1 += sy;
        h.buttons = buttons;
        dx -= sx;
        dy -= sy;
    }
}

pub fn poll_scancode() -> Option<u8> {
    pump();
    with(|h| h.keys.pop_front()).flatten()
}

pub fn poll_mouse_byte() -> Option<u8> {
    with(|h| h.mouse.pop_front()).flatten()
}

pub fn millis() -> u64 {
    START.lock().unwrap().get_or_insert_with(Instant::now).elapsed().as_millis() as u64
}

/// The local time of day. Mother calls this once per turn of her loop, so it also lets the
/// window breathe and keeps the loop from spinning a whole core.
pub fn clock() -> Option<Time> {
    pump();
    std::thread::sleep(Duration::from_millis(1));
    use chrono::Timelike;
    let now = chrono::Local::now();
    Some(Time { h: now.hour() as u8, m: now.minute() as u8, s: now.second() as u8 })
}

pub fn date() -> Option<crate::days::Date> {
    use chrono::Datelike;
    let now = chrono::Local::now();
    crate::days::Date::new(now.year(), now.month() as u8, now.day() as u8)
}

pub fn unix_time() -> Option<u64> {
    std::time::SystemTime::now().duration_since(std::time::UNIX_EPOCH).ok().map(|d| d.as_secs())
}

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

/// A witness line: to stdout (and TRIO_WITNESS_FILE when set), as metal sends to its serial line.
pub fn send(text: &str) {
    let mut w = WITNESS.lock().unwrap();
    if let Some(f) = w.1.as_mut() {
        let _ = f.write_all(text.as_bytes());
        let _ = f.flush();
    }
    if w.0 {
        print!("{}", text.replace("\r\n", "\n"));
        let _ = std::io::stdout().flush();
    }
}

// Text mode does not exist in a window; the text-mode face's calls land nowhere.
pub fn put(_col: usize, _row: usize, _glyph: u8, _colour: u8) {}
pub fn clear(_colour: u8) {}
pub fn clear_row(_row: usize, _colour: u8) {}
pub fn set_cursor(_col: usize, _row: usize) {}
pub fn hide_cursor() {}

// ---- the disk: a store file of 512-byte sectors ----

pub struct Disk {
    pub sectors: u64,
    pub lba48: bool,
    file: File,
}

impl Disk {
    pub fn model(&self) -> &str {
        "store file"
    }
}

/// A new store file is 64 MB of zeros; Mother names an unformatted store and keeps into it.
pub fn open_disk(path: &Path) -> Result<Disk, &'static str> {
    let fresh = !path.exists();
    let file = OpenOptions::new().read(true).write(true).create(true).open(path).map_err(|_| "the store file cannot be opened")?;
    if fresh {
        file.set_len(64 * 1024 * 1024).map_err(|_| "the store file cannot be made")?;
    }
    let len = file.metadata().map_err(|_| "the store file cannot be read")?.len();
    if len < 512 * 64 {
        return Err("the store file is too small");
    }
    Ok(Disk { sectors: len / 512, lba48: true, file })
}

impl crate::store::BlockDevice for Disk {
    fn sectors(&self) -> u64 {
        self.sectors
    }
    fn read_sector(&mut self, lba: u64, buf: &mut [u8; 512]) -> Result<(), &'static str> {
        if lba >= self.sectors {
            return Err("sector beyond the store file");
        }
        self.file.seek(SeekFrom::Start(lba * 512)).map_err(|_| "store file seek failed")?;
        self.file.read_exact(buf).map_err(|_| "store file read failed")
    }
    fn write_sector(&mut self, lba: u64, buf: &[u8; 512]) -> Result<(), &'static str> {
        if lba >= self.sectors {
            return Err("sector beyond the store file");
        }
        self.file.seek(SeekFrom::Start(lba * 512)).map_err(|_| "store file seek failed")?;
        self.file.write_all(buf).map_err(|_| "store file write failed")
    }
    fn flush(&mut self) -> Result<(), &'static str> {
        self.file.sync_data().map_err(|_| "store file flush failed")
    }
}

// ---- keys: set-1 scancodes ----

/// Keys that type no letter: (scancode, extended).
fn special(k: MKey) -> Option<(u8, bool)> {
    Some(match k {
        MKey::Escape => (0x01, false),
        MKey::Backspace => (0x0E, false),
        MKey::Tab => (0x0F, false),
        MKey::Enter => (0x1C, false),
        MKey::NumPadEnter => (0x1C, true),
        MKey::F1 => (0x3B, false),
        MKey::F2 => (0x3C, false),
        MKey::F3 => (0x3D, false),
        MKey::F4 => (0x3E, false),
        MKey::F5 => (0x3F, false),
        MKey::F6 => (0x40, false),
        MKey::F7 => (0x41, false),
        MKey::F8 => (0x42, false),
        MKey::F9 => (0x43, false),
        MKey::F10 => (0x44, false),
        MKey::Up => (0x48, true),
        MKey::Down => (0x50, true),
        MKey::Left => (0x4B, true),
        MKey::Right => (0x4D, true),
        MKey::PageUp => (0x49, true),
        MKey::PageDown => (0x51, true),
        MKey::Home => (0x47, true),
        MKey::End => (0x4F, true),
        MKey::Delete => (0x53, true),
        _ => return None,
    })
}

fn letter_code(k: MKey) -> Option<(u8, bool)> {
    let c = match k {
        MKey::A => 'a', MKey::B => 'b', MKey::C => 'c', MKey::D => 'd', MKey::E => 'e', MKey::F => 'f', MKey::G => 'g',
        MKey::H => 'h', MKey::I => 'i', MKey::J => 'j', MKey::K => 'k', MKey::L => 'l', MKey::M => 'm', MKey::N => 'n',
        MKey::O => 'o', MKey::P => 'p', MKey::Q => 'q', MKey::R => 'r', MKey::S => 's', MKey::T => 't', MKey::U => 'u',
        MKey::V => 'v', MKey::W => 'w', MKey::X => 'x', MKey::Y => 'y', MKey::Z => 'z',
        _ => return None,
    };
    us_scancode(c)
}

/// The US-layout set-1 scancode that types `c`, and whether Shift is held for it.
fn us_scancode(c: char) -> Option<(u8, bool)> {
    const ROW: [(&str, &str, u8); 4] = [("1234567890-=", "!@#$%^&*()_+", 0x02), ("qwertyuiop[]", "QWERTYUIOP{}", 0x10), ("asdfghjkl;'`", "ASDFGHJKL:\"~", 0x1E), ("\\zxcvbnm,./", "|ZXCVBNM<>?", 0x2B)];
    if c == ' ' {
        return Some((0x39, false));
    }
    for (plain, shifted, first) in ROW {
        if let Some(i) = plain.chars().position(|x| x == c) {
            return Some((first + i as u8, false));
        }
        if let Some(i) = shifted.chars().position(|x| x == c) {
            return Some((first + i as u8, true));
        }
    }
    None
}

fn lesson_slug(topic: &str) -> String {
    let mut out = String::new();
    let mut dash = false;
    for b in topic.bytes() {
        if out.len() >= 32 {
            break;
        }
        if b.is_ascii_alphanumeric() {
            out.push((b as char).to_ascii_lowercase());
            dash = false;
        } else if !out.is_empty() && !dash {
            out.push('-');
            dash = true;
        }
    }
    while out.ends_with('-') {
        out.pop();
    }
    if out.is_empty() {
        out.push_str("lesson");
    }
    out
}

fn lessons_root() -> PathBuf {
    if let Some(p) = std::env::var_os("TRIO_LESSONS_DIR") {
        return PathBuf::from(p);
    }
    let home = |v: &str| std::env::var_os(v).map(PathBuf::from);
    let base = if cfg!(windows) {
        home("APPDATA").map(|d| d.join("Trio"))
    } else if cfg!(target_os = "macos") {
        home("HOME").map(|d| d.join("Library").join("Application Support").join("Trio"))
    } else {
        home("XDG_DATA_HOME")
            .or_else(|| home("HOME").map(|d| d.join(".local").join("share")))
            .map(|d| d.join("trio"))
    };
    base.unwrap_or_else(|| PathBuf::from(".")).join("lessons")
}

fn percent_encode(s: &str) -> String {
    let mut out = String::with_capacity(s.len() + 32);
    for b in s.bytes() {
        if b.is_ascii_alphanumeric() || matches!(b, b'-' | b'_' | b'.' | b'~') {
            out.push(b as char);
        } else if b == b' ' {
            out.push('+');
        } else {
            use std::fmt::Write;
            let _ = write!(out, "%{:02X}", b);
        }
    }
    out
}

/// Create a self-contained Teach Mother lesson folder on disk for any AI coding agent.
pub fn create_lesson(
    topic: &str,
    prompt_snapshot: &str,
    live_field: &str,
    defs: &str,
    out_path: &mut [u8],
) -> Result<usize, &'static str> {
    let clean_topic = topic.trim();
    if clean_topic.is_empty() {
        return Err("name what to teach Mother (e.g. /teach music player)");
    }
    let slug = lesson_slug(clean_topic);
    let dir = lessons_root().join(&slug);
    std::fs::create_dir_all(&dir).map_err(|_| "cannot create lesson folder")?;

    let field_path = dir.join("lesson.trio");
    if !field_path.exists() {
        let starter = if !live_field.trim().is_empty() {
            live_field.to_string()
        } else {
            format!(
                "field: {}\n\nthere:   the canvas, beneath all\nthat:    a rounded tile of midnight, from 2,2 to 98,98\nresult:  the stage\n",
                slug
            )
        };
        std::fs::write(&field_path, starter).map_err(|_| "cannot write lesson.trio")?;
    }

    let lesson_md = format!(
        "# Teach Mother: {topic}\n\n\
## What the user asked for\n\
{topic}\n\n\
## Two-lane rule (keep Trio clean)\n\
1. **Pure Trio field lesson (start here):** Compose this in `lesson.trio` using what Mother already holds below. No compiler is needed. Test it in Trio, then type `/pr` inside Trio to open a pre-filled GitHub Pull Request proposing `fields/{slug}.trio` to `https://github.com/Vodozine/trio`.\n\
2. **Substrate lesson (only if a genuine machine primitive is missing):** Clone `https://github.com/Vodozine/trio`, add the minimal primitive and proof, keep Trio's three-line grammar (`there:` / `that:` / `result:`, no verbs), verify all proofs pass, and open a Pull Request against `master`.\n\n\
## What Mother currently holds\n\
```text\n{prompt}\n```\n\n\
## Installed Mother definitions\n\
```text\n{defs}\n```\n",
        topic = clean_topic,
        slug = slug,
        prompt = prompt_snapshot.trim(),
        defs = if defs.trim().is_empty() { "(none installed)" } else { defs.trim() },
    );
    std::fs::write(dir.join("LESSON.md"), lesson_md).map_err(|_| "cannot write LESSON.md")?;

    let agent_prompt = format!(
        "Read LESSON.md in this folder. Teach Trio Mother how to hold: {topic}.\n\
Start with a pure Trio field in lesson.trio using what Mother already holds; only propose a Rust substrate change if a real machine primitive is missing.\n\
Follow Trio's three-line grammar (there: / that: / result:, no verbs). When the lesson works, tell the user to run /pr in Trio (or follow submit-pr.md) to propose it to https://github.com/Vodozine/trio.\n",
        topic = clean_topic
    );
    std::fs::write(dir.join("AGENT_PROMPT.txt"), agent_prompt).map_err(|_| "cannot write AGENT_PROMPT.txt")?;

    let pr_base = format!(
        "https://github.com/Vodozine/trio/new/master?filename=fields/{slug}.trio&message={msg}",
        slug = slug,
        msg = percent_encode(&format!("Teach Mother: {}", clean_topic))
    );
    let submit_md = format!(
        "# Submit this lesson to Trio on GitHub\n\n\
## Option 1 — One-click field PR (no Git needed)\n\
Run `/pr` in Trio, or open:\n\
{pr_base}\n\
Paste `lesson.trio` if it was not pre-filled, click **Propose new file**, then **Create pull request**.\n\n\
## Option 2 — Full substrate PR (Git + gh CLI)\n\
```bash\n\
gh pr create --repo Vodozine/trio --base master --title \"Teach Mother: {topic}\" --body \"Adds lesson {slug} from Teach Mother.\"\n\
```\n",
        pr_base = pr_base,
        topic = clean_topic,
        slug = slug
    );
    std::fs::write(dir.join("submit-pr.md"), submit_md).map_err(|_| "cannot write submit-pr.md")?;

    let s = dir.to_string_lossy();
    let bytes = s.as_bytes();
    let n = bytes.len().min(out_path.len());
    out_path[..n].copy_from_slice(&bytes[..n]);
    Ok(n)
}

/// Build a pre-filled GitHub Pull Request handoff URL for the active lesson folder and open it.
pub fn open_lesson_pr(lesson_dir: &str, topic: &str, out_url: &mut [u8]) -> Result<usize, &'static str> {
    let dir = PathBuf::from(lesson_dir.trim());
    let field_path = dir.join("lesson.trio");
    let content = std::fs::read_to_string(&field_path).map_err(|_| "lesson.trio not found in lesson folder")?;
    if content.trim().is_empty() {
        return Err("lesson.trio is empty");
    }
    let slug = dir
        .file_name()
        .and_then(|n| n.to_str())
        .filter(|s| !s.is_empty())
        .map(lesson_slug)
        .unwrap_or_else(|| lesson_slug(topic));
    let msg = percent_encode(&format!("Teach Mother: {}", topic.trim()));
    let mut url = format!(
        "https://github.com/Vodozine/trio/new/master?filename=fields/{}.trio&message={}",
        slug, msg
    );
    let encoded_val = percent_encode(&content);
    if url.len() + encoded_val.len() + 7 <= 3800 {
        url.push_str("&value=");
        url.push_str(&encoded_val);
    }
    let _ = std::fs::write(dir.join("pr-url.txt"), &url);

    // Open in the user's browser during interactive runs; stay headless under TRIO_SCRIPT proofs.
    if std::env::var_os("TRIO_SCRIPT").is_none() {
        #[cfg(windows)]
        {
            let _ = std::process::Command::new("cmd").args(["/C", "start", "", &url]).spawn();
        }
        #[cfg(target_os = "macos")]
        {
            let _ = std::process::Command::new("open").arg(&url).spawn();
        }
        #[cfg(all(unix, not(target_os = "macos")))]
        {
            let _ = std::process::Command::new("xdg-open").arg(&url).spawn();
        }
    }

    let bytes = url.as_bytes();
    let n = bytes.len().min(out_url.len());
    out_url[..n].copy_from_slice(&bytes[..n]);
    Ok(n)
}
