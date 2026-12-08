//! html — reads a document into 80-column text cells. Pure safe `no_std` Rust, no heap.
//! Headings, paragraphs, lists, preformatted text, rules and links flow to the width of the
//! screen; script, style, svg, iframe, media and hidden subtrees are left out and counted, so
//! [confession] can name them. <noscript> is read (its text is the page's own fallback).
//! Letters are drawn in the screen's code page 437 where it has them (á é í ó ú ö æ ...),
//! and spelled with the nearest letters where it has not (þ -> th, ð -> d).

use crate::http::{self, UrlBuf};

/// Text width: one column of margin on each side of the 80.
pub const W: usize = 78;
pub const LINES: usize = 2000;
pub const MAX_LINKS: usize = 400;

pub const BODY: u8 = 0;
pub const HEAD: u8 = 1;
pub const PRE: u8 = 2;
pub const DIM: u8 = 3;

#[derive(Clone, Copy)]
pub struct Cell {
    pub glyph: u8,
    pub style: u8,
    /// 1-based index into the link table; 0 when the cell is no link.
    pub link: u16,
}

const BLANK: Cell = Cell { glyph: b' ', style: BODY, link: 0 };

#[derive(Clone, Copy, Default, PartialEq, Eq)]
pub struct Unheld {
    pub scripts: u16,
    pub styles: u16,
    pub images: u16,
    pub forms: u16,
    pub iframes: u16,
    pub svgs: u16,
    pub media: u16,
}

impl Unheld {
    pub fn any(&self) -> bool {
        *self != Unheld::default()
    }
}

/// A page as the screen will show it.
pub struct Doc {
    pub cells: [[Cell; W]; LINES],
    pub lines: usize,
    pub links: [UrlBuf; MAX_LINKS],
    pub link_line: [u16; MAX_LINKS],
    pub link_count: usize,
    /// The page's <title>, in screen glyphs.
    pub title: [u8; W],
    pub title_len: usize,
    pub unheld: Unheld,
    /// The page ran past LINES (or its links past MAX_LINKS): the rest is not shown.
    pub cut: bool,
}

impl Doc {
    pub const fn new() -> Self {
        Doc {
            cells: [[BLANK; W]; LINES],
            lines: 0,
            links: [UrlBuf::empty(); MAX_LINKS],
            link_line: [0; MAX_LINKS],
            link_count: 0,
            title: [b' '; W],
            title_len: 0,
            unheld: Unheld { scripts: 0, styles: 0, images: 0, forms: 0, iframes: 0, svgs: 0, media: 0 },
            cut: false,
        }
    }

    pub fn link(&self, i: usize) -> &str {
        self.links[i].as_str()
    }
}

/// Flows text into a Doc: words wrap at W, blocks open and close, links are recorded.
pub struct Writer<'d> {
    doc: &'d mut Doc,
    width: usize,
    y: usize,
    col: usize,
    indent: usize,
    started: bool,
    content: bool,
    prev_blank: bool,
    full: bool,
    pending_space: bool,
    word: [Cell; W],
    word_len: usize,
    word_space: bool,
    pub style: u8,
    pub link: u16,
}

impl<'d> Writer<'d> {
    pub fn new(doc: &'d mut Doc) -> Self {
        Self::new_width(doc, W)
    }

    pub fn new_width(doc: &'d mut Doc, width: usize) -> Self {
        doc.lines = 0;
        doc.link_count = 0;
        doc.title_len = 0;
        doc.unheld = Unheld::default();
        doc.cut = false;
        Writer {
            doc,
            width: width.clamp(16, W),
            y: 0,
            col: 0,
            indent: 0,
            started: false,
            content: false,
            prev_blank: true,
            full: false,
            pending_space: false,
            word: [BLANK; W],
            word_len: 0,
            word_space: false,
            style: BODY,
            link: 0,
        }
    }

    fn start_line(&mut self) {
        if !self.started {
            self.started = true;
            self.doc.cells[self.y] = [BLANK; W];
            self.doc.lines = self.y + 1;
        }
    }

    fn newline(&mut self) {
        self.start_line();
        if self.y + 1 >= LINES {
            self.full = true;
            self.doc.cut = true;
            return;
        }
        self.prev_blank = !self.content;
        self.y += 1;
        self.started = false;
        self.content = false;
        self.col = self.indent;
    }

    fn put(&mut self, c: Cell) {
        if self.full {
            return;
        }
        if self.col >= self.width {
            self.newline();
            if self.full {
                return;
            }
        }
        self.start_line();
        self.doc.cells[self.y][self.col] = c;
        if c.link != 0 {
            let i = c.link as usize - 1;
            if self.doc.link_line[i] == u16::MAX {
                self.doc.link_line[i] = self.y as u16;
            }
        }
        self.col += 1;
        self.content = true;
    }

    fn flush_word(&mut self) {
        if self.word_len == 0 {
            return;
        }
        let gap = self.word_space && self.content;
        let need = self.word_len + gap as usize;
        if self.col + need > self.width && self.col > self.indent {
            self.newline();
        } else if gap {
            let link = if self.word[0].link != 0 && self.last_link() == self.word[0].link { self.word[0].link } else { 0 };
            self.put(Cell { glyph: b' ', style: self.word[0].style, link });
        }
        for i in 0..self.word_len {
            let c = self.word[i];
            self.put(c);
        }
        self.word_len = 0;
        self.word_space = false;
    }

    fn last_link(&self) -> u16 {
        if self.col == 0 || !self.started { 0 } else { self.doc.cells[self.y][self.col - 1].link }
    }

    /// One glyph of flowing text (already in code page 437).
    pub fn glyph(&mut self, g: u8) {
        if self.style == PRE {
            self.put(Cell { glyph: g, style: PRE, link: self.link });
            return;
        }
        if self.word_len == 0 {
            self.word_space = self.pending_space;
            self.pending_space = false;
        }
        if self.word_len >= self.width - self.indent.min(self.width - 8) {
            self.flush_word();
            self.word_space = false;
        }
        self.word[self.word_len] = Cell { glyph: g, style: self.style, link: self.link };
        self.word_len += 1;
    }

    /// White space in flowing text (or kept, inside preformatted text).
    pub fn space(&mut self, c: u8) {
        if self.style == PRE {
            match c {
                b'\n' => self.newline(),
                b'\t' => {
                    for _ in 0..(4 - self.col % 4) {
                        self.put(Cell { glyph: b' ', style: PRE, link: 0 });
                    }
                }
                b'\r' => {}
                _ => self.put(Cell { glyph: b' ', style: PRE, link: 0 }),
            }
            return;
        }
        self.flush_word();
        self.pending_space = true;
    }

    pub fn text(&mut self, s: &str) {
        for ch in s.chars() {
            if ch.is_whitespace() {
                self.space(if ch == '\n' { b'\n' } else { b' ' });
            } else {
                cp437(ch, |g| self.glyph(g));
            }
        }
    }

    /// Ends the line in progress (if any); `gap` asks for one blank line after it.
    pub fn block(&mut self, gap: bool) {
        self.flush_word();
        self.pending_space = false;
        if self.content {
            self.newline();
        }
        if gap && !self.prev_blank && self.y > 0 {
            self.start_line();
            self.newline();
        }
        self.col = self.indent;
    }

    /// A list marker and its space, at the start of an item.
    pub fn marker(&mut self, g: u8) {
        self.flush_word();
        self.pending_space = false;
        self.put(Cell { glyph: g, style: self.style, link: 0 });
        self.put(Cell { glyph: b' ', style: self.style, link: 0 });
    }

    pub fn line_break(&mut self) {
        self.flush_word();
        self.pending_space = false;
        self.start_line();
        self.newline();
    }

    pub fn set_indent(&mut self, n: usize) {
        self.indent = n.min(self.width / 2);
        if !self.content {
            self.col = self.indent;
        }
    }

    pub fn indent(&self) -> usize {
        self.indent
    }

    pub fn rule(&mut self) {
        self.block(false);
        for _ in self.col..self.width {
            self.put(Cell { glyph: 0xC4, style: DIM, link: 0 });
        }
        self.block(false);
    }

    /// Adds `url` to the link table; its 1-based number, or 0 when the table is full.
    pub fn add_link(&mut self, url: &str) -> u16 {
        let n = self.doc.link_count;
        if n >= MAX_LINKS {
            self.doc.cut = true;
            return 0;
        }
        self.doc.links[n].set(url);
        self.doc.link_line[n] = u16::MAX;
        self.doc.link_count += 1;
        (n + 1) as u16
    }

    pub fn finish(mut self) {
        self.block(false);
        // Links whose text never reached the screen point at the line where they would be.
        for i in 0..self.doc.link_count {
            if self.doc.link_line[i] == u16::MAX {
                self.doc.link_line[i] = self.y.min(LINES - 1) as u16;
            }
        }
        // Trailing blank lines are not part of the page.
        while self.doc.lines > 1 && self.doc.cells[self.doc.lines - 1].iter().all(|c| c.glyph == b' ') {
            self.doc.lines -= 1;
        }
    }

    pub fn doc(&mut self) -> &mut Doc {
        self.doc
    }
}

/// A character drawn in the screen's code page 437, or spelled with the nearest letters.
pub fn cp437(ch: char, mut out: impl FnMut(u8)) {
    let c = ch as u32;
    if (0x20..0x7F).contains(&c) {
        out(c as u8);
        return;
    }
    let s: &[u8] = match ch {
        'Ç' => &[0x80], 'ü' => &[0x81], 'é' => &[0x82], 'â' => &[0x83], 'ä' => &[0x84], 'à' => &[0x85],
        'å' => &[0x86], 'ç' => &[0x87], 'ê' => &[0x88], 'ë' => &[0x89], 'è' => &[0x8A], 'ï' => &[0x8B],
        'î' => &[0x8C], 'ì' => &[0x8D], 'Ä' => &[0x8E], 'Å' => &[0x8F], 'É' => &[0x90], 'æ' => &[0x91],
        'Æ' => &[0x92], 'ô' => &[0x93], 'ö' => &[0x94], 'ò' => &[0x95], 'û' => &[0x96], 'ù' => &[0x97],
        'ÿ' => &[0x98], 'Ö' => &[0x99], 'Ü' => &[0x9A], '¢' => &[0x9B], '£' => &[0x9C], '¥' => &[0x9D],
        'á' => &[0xA0], 'í' => &[0xA1], 'ó' => &[0xA2], 'ú' => &[0xA3], 'ñ' => &[0xA4], 'Ñ' => &[0xA5],
        '¿' => &[0xA8], '½' => &[0xAB], '¼' => &[0xAC], '¡' => &[0xAD], '«' => &[0xAE], '»' => &[0xAF],
        'ß' => &[0xE1], '°' => &[0xF8], '·' => &[0xFA], '±' => &[0xF1], '÷' => &[0xF6], '§' => &[0x15],
        '¶' => &[0x14], '•' => &[0x07], '²' => &[0xFD], 'µ' => &[0xE6],
        'Á' => b"A", 'Í' => b"I", 'Ó' => b"O", 'Ú' => b"U", 'Ý' => b"Y", 'ý' => b"y", 'Ð' => b"D",
        'ð' => b"d", 'Þ' => b"Th", 'þ' => b"th", 'Ø' => b"O", 'ø' => b"o", 'È' => b"E", 'Ê' => b"E",
        'Ë' => b"E", 'Ã' => b"A", 'ã' => b"a", 'õ' => b"o", 'Õ' => b"O", 'Â' => b"A", 'À' => b"A",
        'Ô' => b"O", 'Ò' => b"O", 'Û' => b"U", 'Ù' => b"U", 'Î' => b"I", 'Ì' => b"I", 'Ï' => b"I",
        'š' => b"s", 'Š' => b"S", 'ž' => b"z", 'Ž' => b"Z", 'č' => b"c", 'Č' => b"C", 'ł' => b"l", 'Ł' => b"L",
        '\u{2018}' | '\u{2019}' | '\u{201A}' | '\u{2032}' => b"'",
        '\u{201C}' | '\u{201D}' | '\u{201E}' | '\u{2033}' => b"\"",
        '\u{2013}' | '\u{2014}' | '\u{2212}' | '\u{2010}' | '\u{2011}' => b"-",
        '\u{2026}' => b"...", '\u{25CF}' => &[0x07], '\u{2192}' => b"->", '\u{2190}' => b"<-",
        '©' => b"(c)", '®' => b"(R)", '™' => b"(TM)", '€' => b"EUR", '×' => b"x",
        '\u{00A0}' | '\u{2002}' | '\u{2003}' | '\u{2009}' | '\u{202F}' => b" ",
        '\u{200B}' | '\u{200C}' | '\u{200D}' | '\u{FEFF}' | '\u{00AD}' => b"",
        _ => b"?",
    };
    for &b in s {
        out(b);
    }
}

// ---- the reader ----

fn eq(a: &[u8], b: &str) -> bool {
    a.eq_ignore_ascii_case(b.as_bytes())
}

fn find_ci(hay: &[u8], needle: &[u8]) -> Option<usize> {
    if needle.len() > hay.len() {
        return None;
    }
    (0..=hay.len() - needle.len()).find(|&i| hay[i..i + needle.len()].eq_ignore_ascii_case(needle))
}

/// One tag, taken apart.
struct Tag<'a> {
    name: &'a [u8],
    close: bool,
    attrs: &'a [u8],
}

impl<'a> Tag<'a> {
    /// The value of attribute `want`, if the tag has it (Some(b"") for a bare attribute).
    fn attr(&self, want: &str) -> Option<&'a [u8]> {
        let a = self.attrs;
        let mut i = 0;
        while i < a.len() {
            while i < a.len() && (a[i].is_ascii_whitespace() || a[i] == b'/') {
                i += 1;
            }
            let ns = i;
            while i < a.len() && !a[i].is_ascii_whitespace() && a[i] != b'=' && a[i] != b'/' {
                i += 1;
            }
            let name = &a[ns..i];
            while i < a.len() && a[i].is_ascii_whitespace() {
                i += 1;
            }
            let mut value: &[u8] = b"";
            if i < a.len() && a[i] == b'=' {
                i += 1;
                while i < a.len() && a[i].is_ascii_whitespace() {
                    i += 1;
                }
                if i < a.len() && (a[i] == b'"' || a[i] == b'\'') {
                    let q = a[i];
                    let vs = i + 1;
                    i = vs;
                    while i < a.len() && a[i] != q {
                        i += 1;
                    }
                    value = &a[vs..i];
                    i += 1;
                } else {
                    let vs = i;
                    while i < a.len() && !a[i].is_ascii_whitespace() {
                        i += 1;
                    }
                    value = &a[vs..i];
                }
            }
            if !name.is_empty() && eq(name, want) {
                return Some(value);
            }
            if name.is_empty() {
                i += 1;
            }
        }
        None
    }

    fn hidden(&self) -> bool {
        if self.attr("hidden").is_some() {
            return true;
        }
        if let Some(v) = self.attr("aria-hidden") {
            if eq(v, "true") {
                return true;
            }
        }
        if let Some(s) = self.attr("style") {
            let mut compact = [0u8; 64];
            let mut n = 0;
            for &c in s {
                if !c.is_ascii_whitespace() && n < 64 {
                    compact[n] = c.to_ascii_lowercase();
                    n += 1;
                }
            }
            if find_ci(&compact[..n], b"display:none").is_some() || find_ci(&compact[..n], b"visibility:hidden").is_some() {
                return true;
            }
        }
        false
    }
}

const VOID: [&str; 14] = ["area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr"];

fn is_void(name: &[u8]) -> bool {
    VOID.iter().any(|v| eq(name, v))
}

/// Reads `body` (UTF-8, or Latin-1 when `latin1`) from `base` into `doc` at full 78-column width.
pub fn read(body: &[u8], latin1: bool, base: &str, doc: &mut Doc) {
    read_width(body, latin1, base, W, doc);
}

/// Reads `body` (UTF-8, or Latin-1 when `latin1`) from `base` into `doc`, wrapping at `max_cols`.
pub fn read_width(body: &[u8], latin1: bool, base: &str, max_cols: usize, doc: &mut Doc) {
    let mut w = Writer::new_width(doc, max_cols);
    let mut latin1 = latin1 || meta_latin1(body);
    let mut i = 0;
    let mut heading = 0u8;
    let mut pre = 0u8;
    let mut lists = 0usize;
    let mut in_title = false;
    let mut title_text = [0u8; W];
    let mut title_len = 0;

    while i < body.len() {
        let b = body[i];
        if b == b'<' {
            // comments and declarations
            if body[i..].starts_with(b"<!--") {
                i = match find_ci(&body[i + 4..], b"-->") { Some(e) => i + 4 + e + 3, None => body.len() };
                continue;
            }
            if body.get(i + 1) == Some(&b'!') || body.get(i + 1) == Some(&b'?') {
                i = match body[i..].iter().position(|&c| c == b'>') { Some(e) => i + e + 1, None => body.len() };
                continue;
            }
            let (tag, next) = match tag_at(body, i) {
                Some(t) => t,
                None => {
                    // a lone '<' is text
                    if in_title { push_title(&mut title_text, &mut title_len, b'<'); } else { w.glyph(b'<'); }
                    i += 1;
                    continue;
                }
            };
            i = next;
            let name = tag.name;

            // Elements whose content is never read: skip to their end, and count them.
            if !tag.close {
                let raw: Option<(&str, &mut u16)> = if eq(name, "script") {
                    Some(("script", &mut w.doc().unheld.scripts))
                } else if eq(name, "style") {
                    Some(("style", &mut w.doc().unheld.styles))
                } else if eq(name, "svg") {
                    Some(("svg", &mut w.doc().unheld.svgs))
                } else if eq(name, "iframe") {
                    Some(("iframe", &mut w.doc().unheld.iframes))
                } else if eq(name, "video") || eq(name, "audio") || eq(name, "canvas") || eq(name, "object") {
                    let n = if eq(name, "video") { "video" } else if eq(name, "audio") { "audio" } else if eq(name, "canvas") { "canvas" } else { "object" };
                    Some((n, &mut w.doc().unheld.media))
                } else {
                    None
                };
                if let Some((n, count)) = raw {
                    *count = count.saturating_add(1);
                    if !tag_self_closed(body, next) {
                        i = skip_to_close(body, i, n);
                    }
                    continue;
                }
                if eq(name, "template") || eq(name, "select") || eq(name, "textarea") || eq(name, "datalist") {
                    let n = core::str::from_utf8(name).unwrap_or("template");
                    let mut lower = [0u8; 16];
                    let l = n.len().min(16);
                    lower[..l].copy_from_slice(&n.as_bytes()[..l]);
                    lower[..l].make_ascii_lowercase();
                    if eq(name, "select") || eq(name, "textarea") {
                        w.style = DIM;
                        w.text(if eq(name, "select") { "[choice]" } else { "[text box]" });
                        w.style = if heading > 0 { HEAD } else { BODY };
                    }
                    i = skip_to_close(body, i, core::str::from_utf8(&lower[..l]).unwrap_or("template"));
                    continue;
                }
                if eq(name, "title") {
                    in_title = true;
                    continue;
                }
                if !is_void(name) && tag.hidden() {
                    let n = core::str::from_utf8(name).unwrap_or("div");
                    let mut lower = [0u8; 16];
                    let l = n.len().min(16);
                    lower[..l].copy_from_slice(&n.as_bytes()[..l]);
                    lower[..l].make_ascii_lowercase();
                    i = skip_nested(body, i, &lower[..l]);
                    continue;
                }
            } else if eq(name, "title") {
                in_title = false;
                continue;
            }

            match &name.to_ascii_lowercase_arr()[..name.len().min(12)] {
                b"h1" | b"h2" | b"h3" | b"h4" | b"h5" | b"h6" => {
                    w.block(true);
                    if tag.close {
                        heading = heading.saturating_sub(1);
                    } else {
                        heading += 1;
                    }
                    w.style = if pre > 0 { PRE } else if heading > 0 { HEAD } else { BODY };
                }
                b"p" | b"table" | b"figure" | b"address" | b"dl" | b"details" | b"fieldset" => w.block(true),
                b"div" | b"section" | b"article" | b"header" | b"footer" | b"main" | b"nav" | b"aside" | b"tr"
                | b"dt" | b"figcaption" | b"summary" | b"caption" | b"center" | b"tbody" | b"thead" | b"tfoot" => w.block(false),
                b"dd" => {
                    w.block(false);
                    if tag.close { w.set_indent(w.indent().saturating_sub(2)); } else { w.set_indent(w.indent() + 2); }
                }
                b"form" => {
                    if !tag.close {
                        w.doc().unheld.forms = w.doc().unheld.forms.saturating_add(1);
                    }
                    w.block(false);
                }
                b"ul" | b"ol" | b"menu" => {
                    if tag.close {
                        lists = lists.saturating_sub(1);
                        w.set_indent(lists * 2);
                        w.block(lists == 0);
                    } else {
                        w.block(lists == 0);
                        lists += 1;
                        w.set_indent(lists * 2);
                    }
                }
                b"li" => {
                    if !tag.close {
                        let depth = lists.max(1);
                        w.set_indent(depth * 2 - 2);
                        w.block(false);
                        w.marker(0x07);
                        w.set_indent(depth * 2);
                    } else {
                        w.block(false);
                    }
                }
                b"blockquote" => {
                    w.block(true);
                    if tag.close { w.set_indent(w.indent().saturating_sub(4)); } else { w.set_indent(w.indent() + 4); }
                }
                b"pre" | b"listing" | b"xmp" => {
                    w.block(true);
                    if tag.close { pre = pre.saturating_sub(1); } else { pre += 1; }
                    w.style = if pre > 0 { PRE } else if heading > 0 { HEAD } else { BODY };
                    // a newline right after <pre> is not part of the text
                    if !tag.close && body.get(i) == Some(&b'\n') {
                        i += 1;
                    } else if !tag.close && body.get(i) == Some(&b'\r') && body.get(i + 1) == Some(&b'\n') {
                        i += 2;
                    }
                }
                b"br" => w.line_break(),
                b"hr" => w.rule(),
                b"td" | b"th" => {
                    if !tag.close {
                        w.space(b' ');
                        w.glyph(b' ');
                    }
                }
                b"a" => {
                    if tag.close {
                        w.link = 0;
                    } else if let Some(href) = tag.attr("href") {
                        let mut decoded = UrlBuf::empty();
                        for_each_char(href, latin1, |ch| {
                            if (ch as u32) < 0x80 {
                                decoded.push(ch as u8);
                            }
                        });
                        let mut target = UrlBuf::empty();
                        w.link = if http::resolve(base, decoded.as_str(), &mut target) { w.add_link(target.as_str()) } else { 0 };
                    }
                }
                b"img" => {
                    let tiny = tag.attr("width").map(|v| v == b"1" || v == b"0").unwrap_or(false)
                        || tag.attr("height").map(|v| v == b"1" || v == b"0").unwrap_or(false);
                    if !tiny && !tag.hidden() {
                        w.doc().unheld.images = w.doc().unheld.images.saturating_add(1);
                        let alt = tag.attr("alt").unwrap_or(b"");
                        let keep = w.style;
                        w.style = DIM;
                        w.text("[img");
                        if !alt.is_empty() {
                            w.text(": ");
                            for_each_char(alt, latin1, |ch| if ch.is_whitespace() { w.space(b' ') } else { cp437(ch, |g| w.glyph(g)) });
                        }
                        w.glyph(b']');
                        w.style = keep;
                    }
                }
                b"link" => {
                    if tag.attr("rel").map(|r| find_ci(r, b"stylesheet").is_some()).unwrap_or(false) {
                        w.doc().unheld.styles = w.doc().unheld.styles.saturating_add(1);
                    }
                }
                b"input" | b"button" => {
                    if eq(name, "input") {
                        let t = tag.attr("type").unwrap_or(b"text");
                        if !eq(t, "hidden") {
                            let keep = w.style;
                            w.style = DIM;
                            if eq(t, "submit") || eq(t, "button") {
                                w.text("[");
                                let v = tag.attr("value").unwrap_or(b"submit");
                                for_each_char(v, latin1, |ch| cp437(ch, |g| w.glyph(g)));
                                w.text("]");
                            } else {
                                w.text("[field]");
                            }
                            w.style = keep;
                        }
                    }
                }
                b"meta" => {
                    if let Some(cs) = tag.attr("charset") {
                        if find_ci(cs, b"8859-1").is_some() || find_ci(cs, b"1252").is_some() {
                            latin1 = true;
                        }
                    }
                }
                _ => {}
            }
            continue;
        }

        if b == b'&' {
            let (ch, used) = entity(&body[i..]);
            i += used;
            if in_title {
                cp437(ch, |g| push_title(&mut title_text, &mut title_len, g));
            } else if ch == '\u{00A0}' {
                w.glyph(b' ');
            } else if ch.is_whitespace() {
                w.space(b' ');
            } else {
                cp437(ch, |g| w.glyph(g));
            }
            continue;
        }

        let (ch, used) = decode(&body[i..], latin1);
        i += used;
        if in_title {
            if ch.is_whitespace() {
                if title_len > 0 && title_text[title_len - 1] != b' ' {
                    push_title(&mut title_text, &mut title_len, b' ');
                }
            } else {
                cp437(ch, |g| push_title(&mut title_text, &mut title_len, g));
            }
        } else if ch.is_whitespace() {
            w.space(if ch == '\n' { b'\n' } else if ch == '\t' { b'\t' } else if ch == '\r' { b'\r' } else { b' ' });
        } else {
            cp437(ch, |g| w.glyph(g));
        }
    }
    w.finish();
    // the title, in screen glyphs (kept as bytes; the shell paints them directly)
    let t = &title_text[..title_len];
    let t = trim_bytes(t);
    doc.title[..t.len()].copy_from_slice(t);
    doc.title_len = t.len();
}

/// Reads plain text (preformatted) into `doc` at full 78-column width.
pub fn read_text(body: &[u8], latin1: bool, doc: &mut Doc) {
    read_text_width(body, latin1, W, doc);
}

/// Reads plain text (preformatted) into `doc`, wrapping at `max_cols`.
pub fn read_text_width(body: &[u8], latin1: bool, max_cols: usize, doc: &mut Doc) {
    let mut w = Writer::new_width(doc, max_cols);
    w.style = PRE;
    let mut i = 0;
    while i < body.len() {
        let (ch, used) = decode(&body[i..], latin1);
        i += used;
        if ch == '\n' || ch == '\t' || ch == ' ' || ch == '\r' {
            w.space(ch as u8);
        } else {
            cp437(ch, |g| w.glyph(g));
        }
    }
    w.finish();
}

fn trim_bytes(b: &[u8]) -> &[u8] {
    let s = b.iter().position(|&c| c != b' ').unwrap_or(b.len());
    let e = b.iter().rposition(|&c| c != b' ').map(|i| i + 1).unwrap_or(s);
    &b[s..e.max(s)]
}

fn push_title(t: &mut [u8; W], n: &mut usize, g: u8) {
    if *n < t.len() {
        t[*n] = g;
        *n += 1;
    }
}

trait LowerArr {
    fn to_ascii_lowercase_arr(&self) -> [u8; 12];
}

impl LowerArr for [u8] {
    fn to_ascii_lowercase_arr(&self) -> [u8; 12] {
        let mut a = [0u8; 12];
        for (i, c) in self.iter().take(12).enumerate() {
            a[i] = c.to_ascii_lowercase();
        }
        a
    }
}

/// The tag starting at body[i] == '<': the tag and the index just past its '>'.
fn tag_at(body: &[u8], i: usize) -> Option<(Tag<'_>, usize)> {
    let mut j = i + 1;
    let close = body.get(j) == Some(&b'/');
    if close {
        j += 1;
    }
    if !body.get(j).map(|c| c.is_ascii_alphabetic()).unwrap_or(false) {
        return None;
    }
    let ns = j;
    while j < body.len() && (body[j].is_ascii_alphanumeric() || body[j] == b'-' || body[j] == b':') {
        j += 1;
    }
    let name = &body[ns..j];
    let as_ = j;
    let mut quote = 0u8;
    while j < body.len() {
        let c = body[j];
        if quote != 0 {
            if c == quote {
                quote = 0;
            }
        } else if c == b'"' || c == b'\'' {
            quote = c;
        } else if c == b'>' {
            break;
        }
        j += 1;
    }
    let attrs = &body[as_..j.min(body.len())];
    Some((Tag { name, close, attrs }, (j + 1).min(body.len())))
}

fn tag_self_closed(body: &[u8], next: usize) -> bool {
    next >= 2 && body.get(next - 2) == Some(&b'/')
}

/// Past the matching "</name>" (raw text: script, style; or nested: svg, iframe, media).
fn skip_to_close(body: &[u8], from: usize, name: &str) -> usize {
    let mut needle = [0u8; 18];
    needle[0] = b'<';
    needle[1] = b'/';
    let n = name.len().min(16);
    needle[2..2 + n].copy_from_slice(&name.as_bytes()[..n]);
    match find_ci(&body[from..], &needle[..2 + n]) {
        Some(e) => {
            let at = from + e;
            match body[at..].iter().position(|&c| c == b'>') {
                Some(g) => at + g + 1,
                None => body.len(),
            }
        }
        None => body.len(),
    }
}

/// Past the end of a hidden element, counting nested elements of the same name.
fn skip_nested(body: &[u8], from: usize, name: &[u8]) -> usize {
    let mut depth = 1usize;
    let mut i = from;
    while i < body.len() {
        if body[i] == b'<' {
            if body[i..].starts_with(b"<!--") {
                i = match find_ci(&body[i + 4..], b"-->") { Some(e) => i + 4 + e + 3, None => body.len() };
                continue;
            }
            if let Some((t, next)) = tag_at(body, i) {
                if t.name.eq_ignore_ascii_case(name) {
                    if t.close {
                        depth -= 1;
                        if depth == 0 {
                            return next;
                        }
                    } else if !tag_self_closed(body, next) {
                        depth += 1;
                    }
                }
                i = next;
                continue;
            }
        }
        i += 1;
    }
    body.len()
}

/// One character from UTF-8 (or Latin-1): the character and the bytes used. A byte that is
/// not UTF-8 is read as Latin-1, so nothing is lost.
fn decode(b: &[u8], latin1: bool) -> (char, usize) {
    let c0 = b[0];
    if c0 < 0x80 || latin1 {
        return (c0 as char, 1);
    }
    let (n, init) = if c0 & 0xE0 == 0xC0 {
        (2, (c0 & 0x1F) as u32)
    } else if c0 & 0xF0 == 0xE0 {
        (3, (c0 & 0x0F) as u32)
    } else if c0 & 0xF8 == 0xF0 {
        (4, (c0 & 0x07) as u32)
    } else {
        return (c0 as char, 1);
    };
    if b.len() < n {
        return (c0 as char, 1);
    }
    let mut v = init;
    for k in 1..n {
        if b[k] & 0xC0 != 0x80 {
            return (c0 as char, 1);
        }
        v = (v << 6) | (b[k] & 0x3F) as u32;
    }
    (char::from_u32(v).unwrap_or('?'), n)
}

fn for_each_char(b: &[u8], latin1: bool, mut f: impl FnMut(char)) {
    let mut i = 0;
    while i < b.len() {
        if b[i] == b'&' {
            let (ch, used) = entity(&b[i..]);
            f(ch);
            i += used;
        } else {
            let (ch, used) = decode(&b[i..], latin1);
            f(ch);
            i += used;
        }
    }
}

/// A character reference at b[0] == '&': the character and the bytes used. An unknown one
/// is just an ampersand.
fn entity(b: &[u8]) -> (char, usize) {
    let end = match b.iter().take(12).position(|&c| c == b';') {
        Some(e) => e,
        None => return ('&', 1),
    };
    let name = &b[1..end];
    let used = end + 1;
    if let Some(num) = name.strip_prefix(b"#") {
        let v = if num.first().map(|c| *c == b'x' || *c == b'X').unwrap_or(false) {
            core::str::from_utf8(&num[1..]).ok().and_then(|h| u32::from_str_radix(h, 16).ok())
        } else {
            core::str::from_utf8(num).ok().and_then(|d| d.parse::<u32>().ok())
        };
        return match v.and_then(char::from_u32) {
            Some(c) => (c, used),
            None => ('?', used),
        };
    }
    const NAMED: [(&str, char); 52] = [
        ("amp", '&'), ("lt", '<'), ("gt", '>'), ("quot", '"'), ("apos", '\''), ("nbsp", '\u{00A0}'),
        ("copy", '©'), ("reg", '®'), ("trade", '™'), ("mdash", '—'), ("ndash", '–'), ("hellip", '…'),
        ("laquo", '«'), ("raquo", '»'), ("lsquo", '‘'), ("rsquo", '’'), ("ldquo", '“'), ("rdquo", '”'),
        ("bull", '•'), ("middot", '·'), ("deg", '°'), ("times", '×'), ("divide", '÷'), ("euro", '€'),
        ("pound", '£'), ("sect", '§'), ("para", '¶'), ("rarr", '→'), ("larr", '←'), ("shy", '\u{00AD}'),
        ("aacute", 'á'), ("Aacute", 'Á'), ("eacute", 'é'), ("Eacute", 'É'), ("iacute", 'í'), ("Iacute", 'Í'),
        ("oacute", 'ó'), ("Oacute", 'Ó'), ("uacute", 'ú'), ("Uacute", 'Ú'), ("yacute", 'ý'), ("Yacute", 'Ý'),
        ("eth", 'ð'), ("ETH", 'Ð'), ("thorn", 'þ'), ("THORN", 'Þ'), ("aelig", 'æ'), ("AElig", 'Æ'),
        ("ouml", 'ö'), ("Ouml", 'Ö'), ("uuml", 'ü'), ("szlig", 'ß'),
    ];
    for (n, c) in NAMED {
        if name == n.as_bytes() {
            return (c, used);
        }
    }
    ('&', 1)
}

/// Whether the document names a Latin-1 charset in a <meta> near its top.
fn meta_latin1(body: &[u8]) -> bool {
    let head = &body[..body.len().min(2048)];
    match find_ci(head, b"charset=") {
        Some(at) => {
            let v = &head[at + 8..head.len().min(at + 24)];
            let v = if v.first() == Some(&b'"') || v.first() == Some(&b'\'') { &v[1..] } else { v };
            find_ci(v, b"iso-8859-1").map(|p| p == 0).unwrap_or(false) || find_ci(v, b"windows-1252").map(|p| p == 0).unwrap_or(false)
        }
        None => false,
    }
}
