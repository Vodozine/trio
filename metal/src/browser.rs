//! browser — the bare-metal browser in 80x25 VGA text mode.
//! Pure safe `no_std` Rust: zero `unsafe`, zero heap.
//! Holds [trail], [address], [crossing] (plain HTTP/1.1 over the e1000 wire, via net.rs and
//! http.rs), [page] (the document read into 80 columns by html.rs), [follow] and
//! [confession]. HTTPS is refused by name ([no-tls]) until Stage 3 holds TLS.

use core::fmt::Write;

use crate::face;
use crate::field::Field;
use crate::hands::{self, COLS};
use crate::html::{self, Doc, Writer};
use crate::http::{self, Kind, UrlBuf};
use crate::net::{Lease, Mac, Net};

const CHROME_BG: u8 = 0x1F;      // bright white on blue
const CHROME_DIM: u8 = 0x17;     // light grey on blue
const ADDR_FOCUS: u8 = 0x70;     // black on light grey (active input)
const ADDR_IDLE: u8 = 0x1E;      // bright yellow on blue
const RULE_COL: u8 = 0x08;       // dark grey
const HEADING_COL: u8 = 0x0F;    // bright white
const BODY_COL: u8 = 0x07;       // light grey
const LINK_COL: u8 = 0x0B;       // bright cyan
const LINK_FOCUS: u8 = 0x30;     // black on cyan
const CONFESS_COL: u8 = 0x1E;    // yellow on blue
const STRIP_COL: u8 = 0x07;      // grey

const PRE_COL: u8 = 0x0A;        // light green
const DIM_COL: u8 = 0x06;        // brown: what is named but not shown

const MAX_TRAIL: usize = 16;

#[derive(Clone, Copy, PartialEq, Eq)]
enum Focus {
    Address,
    Page,
}

#[derive(Clone, Copy, PartialEq, Eq)]
pub enum Key {
    Char(u8),
    Enter,
    Backspace,
    Tab,
    BackTab,
    Escape,
    Up,
    Down,
    Left,
    Right,
    PageUp,
    PageDown,
    Home,
    End,
    AltLeft,
    AltRight,
    F2,
    F3,
    F4,
    F5,
    Delete,
    CtrlL,
}

/// Polled PS/2 Set 1 scancode translator.
pub struct Keyboard {
    lshift: bool,
    rshift: bool,
    ctrl: bool,
    alt: bool,
    caps: bool,
    extended: bool,
}

impl Keyboard {
    pub const fn new() -> Self {
        Keyboard {
            lshift: false,
            rshift: false,
            ctrl: false,
            alt: false,
            caps: false,
            extended: false,
        }
    }

    pub fn feed(&mut self, sc: u8) -> Option<Key> {
        if sc == 0xE0 {
            self.extended = true;
            return None;
        }
        if sc == 0xE1 {
            return None;
        }
        let ext = self.extended;
        self.extended = false;

        let released = sc & 0x80 != 0;
        let code = sc & 0x7F;

        if released {
            match code {
                0x2A => self.lshift = false,
                0x36 => self.rshift = false,
                0x1D => self.ctrl = false,
                0x38 => self.alt = false,
                _ => {}
            }
            return None;
        }

        match code {
            0x2A => { self.lshift = true; return None; }
            0x36 => { self.rshift = true; return None; }
            0x1D => { self.ctrl = true; return None; }
            0x38 => { self.alt = true; return None; }
            0x3A => { self.caps = !self.caps; return None; }
            _ => {}
        }

        let shift = self.lshift || self.rshift;

        if ext {
            return match code {
                0x48 => Some(Key::Up),
                0x50 => Some(Key::Down),
                0x4B => Some(if self.alt { Key::AltLeft } else { Key::Left }),
                0x4D => Some(if self.alt { Key::AltRight } else { Key::Right }),
                0x49 => Some(Key::PageUp),
                0x51 => Some(Key::PageDown),
                0x47 => Some(Key::Home),
                0x4F => Some(Key::End),
                0x53 => Some(Key::Delete),
                0x1C => Some(Key::Enter),
                0x35 => Some(Key::Char(b'/')),
                _ => None,
            };
        }

        match code {
            0x01 => return Some(Key::Escape),
            0x0E => return Some(Key::Backspace),
            0x0F => return Some(if shift { Key::BackTab } else { Key::Tab }),
            0x1C => return Some(Key::Enter),
            0x3C => return Some(Key::F2),
            0x3D => return Some(Key::F3),
            0x3E => return Some(Key::F4),
            0x3F => return Some(Key::F5),
            0x26 if self.ctrl => return Some(Key::CtrlL),
            0x13 if self.ctrl => return Some(Key::F5),
            _ => {}
        }

        if self.ctrl || self.alt {
            return None;
        }

        let ch = scancode_ascii(code, shift, self.caps)?;
        Some(Key::Char(ch))
    }
}

fn scancode_ascii(code: u8, shift: bool, caps: bool) -> Option<u8> {
    let base: u8 = match code {
        0x02 => if shift { b'!' } else { b'1' },
        0x03 => if shift { b'@' } else { b'2' },
        0x04 => if shift { b'#' } else { b'3' },
        0x05 => if shift { b'$' } else { b'4' },
        0x06 => if shift { b'%' } else { b'5' },
        0x07 => if shift { b'^' } else { b'6' },
        0x08 => if shift { b'&' } else { b'7' },
        0x09 => if shift { b'*' } else { b'8' },
        0x0A => if shift { b'(' } else { b'9' },
        0x0B => if shift { b')' } else { b'0' },
        0x0C => if shift { b'_' } else { b'-' },
        0x0D => if shift { b'+' } else { b'=' },
        0x1A => if shift { b'{' } else { b'[' },
        0x1B => if shift { b'}' } else { b']' },
        0x27 => if shift { b':' } else { b';' },
        0x28 => if shift { b'"' } else { b'\'' },
        0x29 => if shift { b'~' } else { b'`' },
        0x2B => if shift { b'|' } else { b'\\' },
        0x33 => if shift { b'<' } else { b',' },
        0x34 => if shift { b'>' } else { b'.' },
        0x35 => if shift { b'?' } else { b'/' },
        0x39 => b' ',
        _ => {
            let letter = match code {
                0x10 => b'q', 0x11 => b'w', 0x12 => b'e', 0x13 => b'r', 0x14 => b't',
                0x15 => b'y', 0x16 => b'u', 0x17 => b'i', 0x18 => b'o', 0x19 => b'p',
                0x1E => b'a', 0x1F => b's', 0x20 => b'd', 0x21 => b'f', 0x22 => b'g',
                0x23 => b'h', 0x24 => b'j', 0x25 => b'k', 0x26 => b'l',
                0x2C => b'z', 0x2D => b'x', 0x2E => b'c', 0x2F => b'v', 0x30 => b'b',
                0x31 => b'n', 0x32 => b'm',
                _ => return None,
            };
            if shift ^ caps { letter - 32 } else { letter }
        }
    };
    Some(base)
}

struct LineBuf {
    bytes: [u8; 240],
    len: usize,
}

impl LineBuf {
    fn new() -> Self {
        LineBuf { bytes: [0; 240], len: 0 }
    }
    fn as_str(&self) -> &str {
        core::str::from_utf8(&self.bytes[..self.len]).unwrap_or("")
    }
}

impl Write for LineBuf {
    fn write_str(&mut self, s: &str) -> core::fmt::Result {
        for &b in s.as_bytes() {
            if self.len < self.bytes.len() {
                self.bytes[self.len] = b;
                self.len += 1;
            }
        }
        Ok(())
    }
}

/// What the shell knows of the wire: absent (and why), or a card with its lease.
#[derive(Clone, Copy)]
enum Wire {
    Absent(&'static str),
    Up([u8; 6], Lease),
}

impl Wire {
    /// Whether a crossing may be tried now (or must wait for the lease to settle).
    fn settled(&self) -> bool {
        !matches!(self, Wire::Up(_, Lease::Asking))
    }
}

/// What the last crossing carried back, or why the door stayed closed.
#[derive(Clone, Copy)]
enum Outcome {
    Waiting,
    Open {
        status: u16,
        ctype: [u8; 48],
        ctype_len: usize,
        encoding: [u8; 24],
        encoding_len: usize,
        bytes: usize,
        ms: u64,
        cut: bool,
        redirects: u8,
        kind: Kind,
        addr: [u8; 4],
    },
    Closed { tag: &'static str, why: &'static str },
}

struct Shell {
    input: UrlBuf,
    trail: [UrlBuf; MAX_TRAIL],
    trail_len: usize,
    trail_pos: usize,
    focus: Focus,
    selected_link: usize,
    scroll: usize,
    view_h: usize,
    reloads: u32,
    strip_top: usize,
    wire: Wire,
    outcome: Outcome,
    /// A crossing asked for by the hand (its verb), carried out by the run loop.
    pending: Option<&'static str>,
}

impl Shell {
    fn new(initial: &str) -> Self {
        let mut s = Shell {
            input: UrlBuf::empty(),
            trail: [UrlBuf::empty(); MAX_TRAIL],
            trail_len: 0,
            trail_pos: 0,
            focus: Focus::Address,
            selected_link: 0,
            scroll: 0,
            view_h: 18,
            reloads: 0,
            strip_top: 20,
            wire: Wire::Absent("no network hand"),
            outcome: Outcome::Waiting,
            pending: Some("boot"),
        };
        s.input.set(initial);
        s.push_trail(initial);
        s
    }

    fn current_url(&self) -> &str {
        if self.trail_len > 0 {
            self.trail[self.trail_pos].as_str()
        } else {
            self.input.as_str()
        }
    }

    fn push_trail(&mut self, url: &str) {
        if url.is_empty() {
            return;
        }
        if self.trail_len > 0 && self.trail[self.trail_pos].as_str() == url {
            return;
        }
        let next_pos = if self.trail_len == 0 { 0 } else { self.trail_pos + 1 };
        if next_pos < MAX_TRAIL {
            self.trail[next_pos].set(url);
            self.trail_pos = next_pos;
            self.trail_len = next_pos + 1;
        } else {
            for i in 1..MAX_TRAIL {
                self.trail[i - 1] = self.trail[i];
            }
            self.trail[MAX_TRAIL - 1].set(url);
            self.trail_pos = MAX_TRAIL - 1;
            self.trail_len = MAX_TRAIL;
        }
        self.reloads = 0;
    }

    fn can_back(&self) -> bool {
        self.trail_pos > 0
    }

    fn can_forward(&self) -> bool {
        self.trail_len > 0 && self.trail_pos + 1 < self.trail_len
    }

    fn navigate_input(&mut self) {
        if self.input.as_str().trim().is_empty() {
            return;
        }
        let mut target = UrlBuf::empty();
        http::normalize(self.input.as_str(), &mut target);
        self.input = target;
        self.push_trail(target.as_str());
        self.pending = Some("go");
    }

    fn follow_selected(&mut self, doc: &Doc) {
        if self.selected_link >= doc.link_count {
            return;
        }
        let target = UrlBuf::from(doc.link(self.selected_link));
        self.input = target;
        self.push_trail(target.as_str());
        self.pending = Some("follow");
    }

    fn go_back(&mut self) {
        if self.can_back() {
            self.trail_pos -= 1;
            self.input = self.trail[self.trail_pos];
            self.reloads = 0;
            self.pending = Some("back");
        }
    }

    fn go_forward(&mut self) {
        if self.can_forward() {
            self.trail_pos += 1;
            self.input = self.trail[self.trail_pos];
            self.reloads = 0;
            self.pending = Some("forward");
        }
    }

    fn max_scroll(&self, doc: &Doc) -> usize {
        doc.lines.saturating_sub(self.view_h)
    }

    /// Scrolls so the selected link is in view.
    fn reveal(&mut self, doc: &Doc) {
        if self.selected_link < doc.link_count {
            let line = doc.link_line[self.selected_link] as usize;
            if line < self.scroll || line >= self.scroll + self.view_h {
                self.scroll = line.saturating_sub(self.view_h / 3).min(self.max_scroll(doc));
            }
        }
    }

    fn handle(&mut self, key: Key, doc: &Doc) -> bool {
        match key {
            Key::CtrlL => {
                self.focus = Focus::Address;
                true
            }
            Key::Escape => {
                self.focus = Focus::Page;
                true
            }
            Key::F5 => {
                self.reloads = self.reloads.saturating_add(1);
                self.pending = Some("reload");
                true
            }
            Key::AltLeft => {
                self.go_back();
                true
            }
            Key::AltRight => {
                self.go_forward();
                true
            }
            Key::Tab => {
                match self.focus {
                    Focus::Address if doc.link_count > 0 => {
                        self.focus = Focus::Page;
                        self.selected_link = 0;
                    }
                    Focus::Address => self.focus = Focus::Page,
                    Focus::Page => {
                        if self.selected_link + 1 < doc.link_count {
                            self.selected_link += 1;
                        } else {
                            self.focus = Focus::Address;
                        }
                    }
                }
                self.reveal(doc);
                true
            }
            Key::BackTab => {
                match self.focus {
                    Focus::Address => {
                        self.focus = Focus::Page;
                        self.selected_link = doc.link_count.saturating_sub(1);
                    }
                    Focus::Page => {
                        if self.selected_link > 0 {
                            self.selected_link -= 1;
                        } else {
                            self.focus = Focus::Address;
                        }
                    }
                }
                self.reveal(doc);
                true
            }
            Key::Up => {
                self.scroll = self.scroll.saturating_sub(1);
                true
            }
            Key::Down => {
                self.scroll = (self.scroll + 1).min(self.max_scroll(doc));
                true
            }
            Key::PageUp => {
                self.scroll = self.scroll.saturating_sub(self.view_h.saturating_sub(1).max(1));
                true
            }
            Key::PageDown => {
                self.scroll = (self.scroll + self.view_h.saturating_sub(1).max(1)).min(self.max_scroll(doc));
                true
            }
            Key::Home => {
                self.scroll = 0;
                true
            }
            Key::End => {
                self.scroll = self.max_scroll(doc);
                true
            }
            Key::Enter => {
                match self.focus {
                    Focus::Address => self.navigate_input(),
                    Focus::Page => self.follow_selected(doc),
                }
                true
            }
            Key::Backspace => {
                if self.focus == Focus::Address {
                    self.input.pop();
                } else {
                    self.go_back();
                }
                true
            }
            Key::Char(b) => {
                if self.focus == Focus::Address {
                    self.input.push(b);
                    true
                } else if b == b' ' {
                    self.follow_selected(doc);
                    true
                } else {
                    false
                }
            }
            Key::Left | Key::Right | Key::F2 | Key::F3 | Key::F4 | Key::Delete => false,
        }
    }

    fn paint(&mut self, said: &str, doc: &Doc) {
        hands::clear(BODY_COL);
        self.strip_top = face::strip(said, STRIP_COL);
        self.view_h = self.strip_top.saturating_sub(3).max(1);
        self.scroll = self.scroll.min(self.max_scroll(doc));
        self.paint_chrome();
        self.paint_rule(doc);
        self.paint_page(doc);
        self.paint_confession(doc);
    }

    fn paint_chrome(&self) {
        hands::clear_row(0, CHROME_BG);
        put_str(0, 0, " [<] ", if self.can_back() { CHROME_BG } else { CHROME_DIM });
        put_str(5, 0, "[>] ", if self.can_forward() { CHROME_BG } else { CHROME_DIM });
        put_str(9, 0, "[R] ", CHROME_BG);

        let addr_col = 13usize;
        let addr_width = COLS - addr_col - 1;
        let attr = if self.focus == Focus::Address { ADDR_FOCUS } else { ADDR_IDLE };
        for c in addr_col..(addr_col + addr_width) {
            hands::put(c, 0, b' ', attr);
        }

        let text = self.input.as_str();
        let len = text.len();
        let start = if len >= addr_width { len - (addr_width - 1) } else { 0 };
        put_str(addr_col, 0, &text[start..], attr);

        if self.focus == Focus::Address {
            let cursor_x = addr_col + (len - start).min(addr_width - 1);
            hands::set_cursor(cursor_x, 0);
        } else {
            hands::hide_cursor();
        }
    }

    fn paint_rule(&self, doc: &Doc) {
        for c in 0..COLS {
            hands::put(c, 1, 0xC4, RULE_COL);
        }
        let mut status = LineBuf::new();
        let _ = write!(
            status,
            " trail {}/{} | {} | {}/{} ",
            self.trail_pos + 1,
            self.trail_len.max(1),
            if self.focus == Focus::Address { "ADDRESS" } else { "PAGE" },
            (self.scroll + self.view_h).min(doc.lines),
            doc.lines
        );
        let s = status.as_str();
        let col = COLS.saturating_sub(s.len() + 1);
        // the page's title, at the left, as far as it fits
        if doc.title_len > 0 && col > 6 {
            hands::put(1, 1, b' ', HEADING_COL);
            let room = (col - 4).min(doc.title_len);
            for i in 0..room {
                hands::put(2 + i, 1, doc.title[i], HEADING_COL);
            }
            hands::put(2 + room, 1, b' ', HEADING_COL);
        }
        put_str(col, 1, s, BODY_COL);
    }

    fn paint_page(&self, doc: &Doc) {
        let selected = if self.focus == Focus::Page { self.selected_link as u16 + 1 } else { 0 };
        for vr in 0..self.view_h {
            let row = 2 + vr;
            hands::clear_row(row, BODY_COL);
            let line = self.scroll + vr;
            if line >= doc.lines {
                continue;
            }
            for (x, cell) in doc.cells[line].iter().enumerate() {
                let colour = if cell.link != 0 {
                    if cell.link == selected { LINK_FOCUS } else { LINK_COL }
                } else {
                    match cell.style {
                        html::HEAD => HEADING_COL,
                        html::PRE => PRE_COL,
                        html::DIM => DIM_COL,
                        _ => BODY_COL,
                    }
                };
                hands::put(1 + x, row, cell.glyph, colour);
            }
        }
    }

    fn paint_confession(&self, doc: &Doc) {
        let row = self.strip_top.saturating_sub(1);
        hands::clear_row(row, CONFESS_COL);
        let mut msg = LineBuf::new();
        confess(&mut msg, &self.outcome, doc, false);
        put_str(0, row, msg.as_str(), CONFESS_COL);
    }
}

/// The [confession] line (short, for the screen) or the full witness (for the serial line).
fn confess(out: &mut LineBuf, outcome: &Outcome, doc: &Doc, full: bool) {
    let _ = match *outcome {
        Outcome::Waiting => write!(out, " [confession] the border waits for the wire"),
        Outcome::Closed { tag, why } => write!(out, " [confession] border closed [{}]: {}", tag, why),
        Outcome::Open { status, ctype, ctype_len, encoding, encoding_len, bytes, ms, cut, redirects, kind, addr } => {
            let ctype = core::str::from_utf8(&ctype[..ctype_len]).unwrap_or("");
            let short = ctype.split(';').next().unwrap_or("");
            let enc = core::str::from_utf8(&encoding[..encoding_len]).unwrap_or("");
            let _ = write!(out, " [confession] HTTP {}", status);
            // on the screen an ordinary document goes without its type; the witness says it all
            if full || kind != Kind::Html {
                let _ = write!(out, " | {}", if full { ctype } else { short });
            }
            let _ = write!(out, " | {} B | {} ms", bytes, ms);
            if redirects > 0 {
                let _ = write!(out, " | {} redirect{}", redirects, if redirects == 1 { "" } else { "s" });
            }
            if full {
                let _ = write!(out, " | from {}.{}.{}.{} | {} lines, {} links", addr[0], addr[1], addr[2], addr[3], doc.lines, doc.link_count);
            }
            if kind == Kind::Encoded {
                let _ = write!(out, " | compressed ({}): not shown", enc);
            } else if kind == Kind::Other {
                let _ = write!(out, " | not a document: not shown");
            }
            if cut || doc.cut {
                let _ = write!(out, " | cut short");
            }
            let u = doc.unheld;
            if u.any() {
                let _ = write!(out, " | unheld:");
                let mut first = true;
                for (n, one, many) in [
                    (u.scripts, "script", "scripts"),
                    (u.styles, "style", "styles"),
                    (u.images, "image", "images"),
                    (u.forms, "form", "forms"),
                    (u.iframes, "iframe", "iframes"),
                    (u.svgs, "svg", "svgs"),
                    (u.media, "media", "media"),
                ] {
                    if n > 0 {
                        let _ = write!(out, "{} {} {}", if first { "" } else { "," }, n, if n == 1 { one } else { many });
                        first = false;
                    }
                }
            }
            Ok(())
        }
    };
}

/// A page the substrate writes itself: why the door stayed closed, and what can be tried.
fn notice(doc: &mut Doc, heading: &str, lines: &[&str], try_link: Option<&str>) {
    let mut w = Writer::new(doc);
    w.style = html::HEAD;
    w.text(heading);
    w.block(true);
    w.style = html::BODY;
    for l in lines {
        if !l.is_empty() {
            w.text(l);
            w.block(false);
        }
    }
    if let Some(url) = try_link {
        w.block(true);
        w.text("Try the plain-HTTP address instead (Tab to pick it, Enter to follow):");
        w.block(false);
        w.text("  ");
        w.link = w.add_link(url);
        w.text(url);
        w.link = 0;
        w.block(false);
    }
    w.finish();
}

/// Carries out the crossing the hand asked for: DNS, TCP, HTTP/1.1 (redirects followed),
/// and the document read into `doc`. Every way the door can stay closed is named.
fn cross(shell: &mut Shell, net: &mut Result<Net, &'static str>, doc: &mut Doc, reply: &mut [u8], verb: &str, witness: bool) {
    let mut url = UrlBuf::from(shell.current_url());
    let mut redirects = 0u8;
    let mut wire_line = LineBuf::new();
    let mut lease_line = LineBuf::new();
    match shell.wire {
        Wire::Absent(why) => {
            let _ = write!(wire_line, "Wire: none - {}", why);
        }
        Wire::Up(mac, lease) => {
            let _ = write!(wire_line, "Wire: Intel e1000 {}  link up", Mac(mac));
            let _ = write!(lease_line, "Lease: {}", lease);
        }
    }

    let outcome = loop {
        let u = match http::parse(url.as_str()) {
            Ok(u) => u,
            Err(http::UrlFault::Scheme) => {
                notice(doc, "Border closed [unsupported-scheme]", &["Only http:// addresses cross this border.", url.as_str()], None);
                break Outcome::Closed { tag: "unsupported-scheme", why: "only http:// crosses this border" };
            }
            Err(http::UrlFault::Invalid) => {
                notice(doc, "Border closed [invalid-address]", &["This is not an address the border can read:", url.as_str()], None);
                break Outcome::Closed { tag: "invalid-address", why: "not an address the border can read" };
            }
        };
        if u.https {
            let mut twin = UrlBuf::empty();
            let _ = write!(twin, "http://{}", u.host);
            if u.port != 443 {
                let _ = write!(twin, ":{}", u.port);
            }
            let _ = write!(twin, "{}", u.path);
            notice(
                doc,
                "Border closed [no-tls]",
                &["HTTPS is not yet held by this bare substrate (Stage 3: RDRAND + TLS 1.3).", "Nothing was sent: an encrypted address is never quietly crossed in the clear.", wire_line.as_str(), lease_line.as_str()],
                Some(twin.as_str()),
            );
            break Outcome::Closed { tag: "no-tls", why: "HTTPS is not yet held by this bare substrate" };
        }
        let n = match net.as_mut() {
            Ok(n) => n,
            Err(why) => {
                notice(doc, "Border closed [no-network]", &[why, url.as_str()], None);
                break Outcome::Closed { tag: "no-network", why };
            }
        };
        let mut request = [0u8; 512];
        let rlen = http::request(&u, &mut request);
        let got = match n.fetch(u.host, u.port, &request[..rlen], reply) {
            Ok(g) => g,
            Err(c) => {
                notice(doc, "Border closed", &[c.tag(), c.why(), url.as_str(), wire_line.as_str(), lease_line.as_str()], None);
                break Outcome::Closed { tag: c.tag(), why: c.why() };
            }
        };
        let r = match http::read(reply, got.len) {
            Some(r) => r,
            None => {
                notice(doc, "Border closed [bad-reply]", &["The remote did not answer in HTTP.", url.as_str()], None);
                break Outcome::Closed { tag: "bad-reply", why: "the remote did not answer in HTTP" };
            }
        };
        if matches!(r.status, 301 | 302 | 303 | 307 | 308) {
            if let Some((a, b)) = r.location {
                if redirects >= 5 {
                    notice(doc, "Border closed [too-many-redirects]", &["The remote sent this address on more than five times.", url.as_str()], None);
                    break Outcome::Closed { tag: "too-many-redirects", why: "more than five redirects" };
                }
                let loc = core::str::from_utf8(&reply[a..b]).unwrap_or("");
                let mut next = UrlBuf::empty();
                if http::resolve(url.as_str(), loc, &mut next) {
                    url = next;
                    redirects += 1;
                    continue;
                }
            }
        }
        let body = &reply[r.body.0..r.body.1.max(r.body.0)];
        match r.kind {
            Kind::Html => html::read(body, r.latin1, url.as_str(), doc),
            Kind::Text => html::read_text(body, r.latin1, doc),
            Kind::Encoded => {
                let mut l = LineBuf::new();
                let _ = write!(
                    l,
                    "{} bytes of {} arrived compressed ({}) despite Accept-Encoding: identity.",
                    body.len(),
                    if r.ctype_len > 0 { r.ctype() } else { "reply" },
                    r.encoding()
                );
                notice(
                    doc,
                    "Compressed reply [unheld-encoding]",
                    &[l.as_str(), "Decompression is not yet held by this bare substrate; raw compressed bytes are not shown.", url.as_str()],
                    None,
                );
            }
            Kind::Other => {
                let mut l = LineBuf::new();
                let _ = write!(l, "{} bytes of {} crossed; this substrate shows documents and text only.", body.len(), r.ctype());
                notice(doc, "Not a document", &[l.as_str(), url.as_str()], None);
            }
        }
        if url.as_str() != shell.current_url() {
            // the page now stands at the address the remote sent it to
            shell.trail[shell.trail_pos] = url;
            shell.input = url;
        }
        break Outcome::Open {
            status: r.status,
            ctype: r.ctype,
            ctype_len: r.ctype_len,
            encoding: r.encoding,
            encoding_len: r.encoding_len,
            bytes: body.len(),
            ms: got.ms,
            cut: got.cut,
            redirects,
            kind: r.kind,
            addr: got.addr.octets(),
        };
    };

    shell.outcome = outcome;
    shell.selected_link = 0;
    shell.scroll = 0;
    if doc.link_count == 0 && shell.focus == Focus::Page {
        shell.focus = Focus::Address;
    }
    if witness {
        let mut line = LineBuf::new();
        let _ = write!(line, "nav[{} {}/{}]: {} ->", verb, shell.trail_pos + 1, shell.trail_len.max(1), shell.current_url());
        hands::send(line.as_str());
        let mut c = LineBuf::new();
        confess(&mut c, &shell.outcome, doc, true);
        hands::send(c.as_str().trim_start_matches(" [confession]"));
        hands::send("\r\n");
        // the first heading or line of the page, so a test can see what was read
        if doc.lines > 0 {
            let mut first = LineBuf::new();
            let _ = write!(first, "page[1/{}]: ", doc.lines);
            for cell in doc.cells[0].iter() {
                let g = cell.glyph;
                let _ = first.write_char(if (b' '..=b'~').contains(&g) { g as char } else { '?' });
            }
            hands::send(first.as_str().trim_end());
            hands::send("\r\n");
        }
        for i in 0..doc.link_count.min(8) {
            let mut l = LineBuf::new();
            let _ = write!(l, "link[{}]: {}\r\n", i + 1, doc.link(i));
            hands::send(l.as_str());
        }
    }
}

fn put_str(col: usize, row: usize, s: &str, colour: u8) {
    let mut x = col;
    for b in s.bytes() {
        if x >= COLS {
            break;
        }
        let g = if (b' '..=b'~').contains(&b) { b } else { b'?' };
        hands::put(x, row, g, colour);
        x += 1;
    }
}

/// Runs the bare-metal browser forever: keys from the PS/2 controller, crossings over the
/// wire when there is one, and the page read into 80 columns.
pub fn run(f: &Field, said: &str, pixels: bool, witness: bool, mut net: Result<Net, &'static str>, doc: &mut Doc, reply: &mut [u8]) -> ! {
    let mut shell = Shell::new(f.initial_address());
    let mut kbd = Keyboard::new();
    shell.wire = match &net {
        Ok(n) => Wire::Up(n.mac(), n.lease),
        Err(why) => Wire::Absent(why),
    };

    {
        let mut w = LineBuf::new();
        let _ = match shell.wire {
            Wire::Up(..) => write!(w, "Asking the local link for a lease (DHCP) before crossing to {}", shell.current_url()),
            Wire::Absent(why) => write!(w, "No wire: {}", why),
        };
        notice(doc, "The border waits for the wire", &[w.as_str()], None);
    }
    if pixels {
        shell.paint(said, doc);
    }

    loop {
        let mut repaint = false;
        if let Ok(n) = net.as_mut() {
            if let Some(lease) = n.poll() {
                shell.wire = Wire::Up(n.mac(), lease);
                if witness {
                    let mut line = LineBuf::new();
                    let _ = write!(line, "wire: {}\r\n", lease);
                    hands::send(line.as_str());
                }
                repaint = true;
            }
        }
        if let Some(sc) = hands::poll_scancode() {
            if let Some(key) = kbd.feed(sc) {
                repaint |= shell.handle(key, doc);
            }
        }
        if shell.wire.settled() {
            if let Some(verb) = shell.pending.take() {
                if pixels {
                    let row = shell.strip_top.saturating_sub(1);
                    hands::clear_row(row, CONFESS_COL);
                    let mut m = LineBuf::new();
                    let _ = write!(m, " [crossing] {} ...", shell.current_url());
                    put_str(0, row, m.as_str(), CONFESS_COL);
                }
                cross(&mut shell, &mut net, doc, reply, verb, witness);
                repaint = true;
            }
        }
        if repaint && pixels {
            shell.paint(said, doc);
        }
        core::hint::spin_loop();
    }
}
