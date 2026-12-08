//! chat — bare-metal AI conversation side-by-side dock inside Mother (F4 toggle).
//! Pure safe `no_std` Rust, zero heap, zero `unsafe`.
//! Classifies AI replies cleanly (Trio field vs honest plain-English prose vs mixed),
//! keeps a fixed FIFO transcript for multi-turn LAN HTTP chat, and word-wraps into a
//! scrollable right-hand dock in BIOS 8 x 16 pixels.

use crate::pixels::{Surface, GLYPH_H, GLYPH_W};

pub const DOCK_W: usize = 278;
pub const DOCK_HDR_H: usize = 24;
pub const MAX_TURNS: usize = 16;
pub const MAX_MSG: usize = 768;
const MAX_VIS_LINES: usize = 256;

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Role {
    User,
    Assistant,
    System,
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum ReplyKind<'a> {
    Field(&'a str),
    Prose(&'a str),
    Both { prose: &'a str, field: &'a str },
}

fn starts_with_field_ci(s: &str) -> bool {
    let b = s.as_bytes();
    b.len() >= 6
        && b[0].eq_ignore_ascii_case(&b'f')
        && b[1].eq_ignore_ascii_case(&b'i')
        && b[2].eq_ignore_ascii_case(&b'e')
        && b[3].eq_ignore_ascii_case(&b'l')
        && b[4].eq_ignore_ascii_case(&b'd')
        && b[5] == b':'
}

/// Classifies an AI reply as a raw Trio field, plain-English prose, or leading prose + Trio field.
pub fn classify_reply(raw: &str) -> ReplyKind<'_> {
    let trimmed = raw.trim();
    if trimmed.is_empty() {
        return ReplyKind::Prose("");
    }
    if starts_with_field_ci(trimmed) {
        return ReplyKind::Field(trimmed);
    }
    let bytes = trimmed.as_bytes();
    let mut i = 0usize;
    while i < bytes.len() {
        if bytes[i] == b'\n' {
            let line_start = i + 1;
            let rest = &trimmed[line_start..];
            let ls = rest.trim_start_matches(|c| c == ' ' || c == '\t' || c == '\r');
            if starts_with_field_ci(ls) {
                let prose = trimmed[..i].trim();
                let field = ls.trim();
                if prose.is_empty() {
                    return ReplyKind::Field(field);
                }
                return ReplyKind::Both { prose, field };
            }
        }
        i += 1;
    }
    ReplyKind::Prose(trimmed)
}

#[derive(Clone, Copy)]
pub struct Turn {
    pub role: Role,
    buf: [u8; MAX_MSG],
    len: usize,
}

impl Turn {
    const EMPTY: Self = Turn {
        role: Role::System,
        buf: [0; MAX_MSG],
        len: 0,
    };

    pub fn as_str(&self) -> &str {
        core::str::from_utf8(&self.buf[..self.len]).unwrap_or("")
    }
}

pub struct ChatLog {
    turns: [Turn; MAX_TURNS],
    count: usize,
    pub open: bool,
    pub focused: bool,
    pub scroll_from_bottom: usize,
}

impl ChatLog {
    pub const fn new() -> Self {
        ChatLog {
            turns: [Turn::EMPTY; MAX_TURNS],
            count: 0,
            open: false,
            focused: false,
            scroll_from_bottom: 0,
        }
    }

    #[allow(dead_code)]
    pub fn len(&self) -> usize {
        self.count
    }

    #[allow(dead_code)]
    pub fn is_empty(&self) -> bool {
        self.count == 0
    }

    #[allow(dead_code)]
    pub fn turn(&self, idx: usize) -> Option<&Turn> {
        if idx < self.count { Some(&self.turns[idx]) } else { None }
    }

    pub fn clear(&mut self) {
        self.count = 0;
        self.scroll_from_bottom = 0;
    }

    pub fn push(&mut self, role: Role, text: &str) {
        let cleaned = text.trim();
        if cleaned.is_empty() {
            return;
        }
        if self.count == MAX_TURNS {
            for i in 1..MAX_TURNS {
                self.turns[i - 1] = self.turns[i];
            }
            self.count = MAX_TURNS - 1;
        }
        let slot = &mut self.turns[self.count];
        slot.role = role;
        let mut n = 0usize;
        for ch in cleaned.chars() {
            let mut enc = [0u8; 4];
            let s = ch.encode_utf8(&mut enc);
            if n + s.len() > MAX_MSG {
                break;
            }
            slot.buf[n..n + s.len()].copy_from_slice(s.as_bytes());
            n += s.len();
        }
        slot.len = n;
        self.count += 1;
        self.scroll_from_bottom = 0;
    }

    /// Collects up to the most recent `N` User/Assistant turns in chronological order for wire history.
    pub fn recent_wire_history<'a, const N: usize>(&'a self, out: &mut [(&'a str, &'a str); N]) -> usize {
        let mut idxs = [0usize; N];
        let mut found = 0usize;
        for i in (0..self.count).rev() {
            let r = self.turns[i].role;
            if matches!(r, Role::User | Role::Assistant) {
                idxs[found] = i;
                found += 1;
                if found == N {
                    break;
                }
            }
        }
        for j in 0..found {
            let t = &self.turns[idxs[found - 1 - j]];
            let role_str = match t.role {
                Role::User => "user",
                Role::Assistant => "assistant",
                Role::System => "system",
            };
            out[j] = (role_str, t.as_str());
        }
        found
    }

    pub fn scroll_up(&mut self, delta: usize, max_scroll: usize) {
        self.scroll_from_bottom = (self.scroll_from_bottom + delta).min(max_scroll);
    }

    pub fn scroll_down(&mut self, delta: usize) {
        self.scroll_from_bottom = self.scroll_from_bottom.saturating_sub(delta);
    }

    /// Counts wrapped visual lines for a given column width.
    pub fn visual_line_count(&self, cols: usize) -> usize {
        let mut lines = [VisLine::EMPTY; MAX_VIS_LINES];
        self.layout_lines(cols.max(8), &mut lines)
    }

    fn layout_lines<'a>(&'a self, cols: usize, out: &mut [VisLine<'a>; MAX_VIS_LINES]) -> usize {
        let mut n = 0usize;
        for i in 0..self.count {
            let t = &self.turns[i];
            if n >= MAX_VIS_LINES {
                break;
            }
            let (tag, tag_kind) = match t.role {
                Role::User => ("YOU:", LineKind::UserTag),
                Role::Assistant => ("AI:", LineKind::AiTag),
                Role::System => ("METAL:", LineKind::SysTag),
            };
            out[n] = VisLine { kind: tag_kind, text: tag };
            n += 1;

            let body_kind = match t.role {
                Role::User => LineKind::UserBody,
                Role::Assistant => LineKind::AiBody,
                Role::System => LineKind::SysBody,
            };
            for raw_line in t.as_str().split('\n') {
                let mut rest = raw_line.trim_end_matches('\r');
                if rest.is_empty() {
                    if n < MAX_VIS_LINES {
                        out[n] = VisLine { kind: body_kind, text: "" };
                        n += 1;
                    }
                    continue;
                }
                while !rest.is_empty() && n < MAX_VIS_LINES {
                    let take = wrap_prefix(rest, cols);
                    let chunk = rest[..take].trim_end();
                    out[n] = VisLine { kind: body_kind, text: chunk };
                    n += 1;
                    rest = rest[take..].trim_start_matches(' ');
                }
            }
            if n < MAX_VIS_LINES && i + 1 < self.count {
                out[n] = VisLine { kind: LineKind::Spacer, text: "" };
                n += 1;
            }
        }
        n
    }

    /// Renders the right-hand AI conversation dock inside `(rx, ry, rw, rh)`.
    pub fn paint(
        &self,
        surface: &mut Surface<'_>,
        rx: usize,
        ry: usize,
        rw: usize,
        rh: usize,
        font: &[u8; 4096],
    ) {
        let bg = surface.rgb(14, 16, 24);
        let hdr_bg = surface.rgb(24, 28, 40);
        let line = surface.rgb(58, 66, 86);
        let gold = surface.rgb(232, 180, 74);
        let teal = surface.rgb(79, 209, 197);
        let white = surface.rgb(244, 246, 252);
        let soft = surface.rgb(206, 214, 228);
        let dim = surface.rgb(122, 130, 148);
        let amber = surface.rgb(218, 164, 92);

        surface.rect(rx, ry, rw, rh, bg);

        // Header bar (24 px)
        let border_col = if self.focused { gold } else { line };
        surface.rect(rx, ry, rw, DOCK_HDR_H, hdr_bg);
        surface.rect(rx, ry, rw, if self.focused { 2 } else { 1 }, border_col);
        surface.rect(rx, ry + DOCK_HDR_H - 1, rw, 1, line);
        surface.text(
            rx + 8,
            ry + 5,
            if self.focused { "AI CHAT [SCROLL]" } else { "AI CHAT" },
            if self.focused { gold } else { teal },
            rw.saturating_sub(72),
            font,
        );
        surface.text(rx + rw.saturating_sub(42), ry + 5, "[F4]", dim, 36, font);

        let body_y = ry + DOCK_HDR_H + 6;
        let body_h = rh.saturating_sub(DOCK_HDR_H + 12);
        let visible_rows = body_h / GLYPH_H;
        let cols = rw.saturating_sub(20) / GLYPH_W;
        if visible_rows == 0 || cols < 8 {
            return;
        }

        if self.count == 0 {
            let intro = [
                "Ask a question or ask for",
                "a field above.",
                "",
                "What bare metal holds:",
                " - pictures (shapes)",
                " - live clock & timer",
                " - split workspaces",
                " - plain HTTP browser",
                "",
                "Anything unheld is",
                "answered honestly here",
                "instead of faked.",
            ];
            for (i, ln) in intro.iter().enumerate() {
                if i >= visible_rows {
                    break;
                }
                let col = if i < 2 { soft } else { dim };
                surface.text(rx + 8, body_y + i * GLYPH_H, ln, col, rw.saturating_sub(16), font);
            }
            return;
        }

        let mut lines = [VisLine::EMPTY; MAX_VIS_LINES];
        let total = self.layout_lines(cols, &mut lines);
        let max_scroll = total.saturating_sub(visible_rows);
        let clamped_scroll = self.scroll_from_bottom.min(max_scroll);
        let start = max_scroll.saturating_sub(clamped_scroll);

        for r in 0..visible_rows {
            let idx = start + r;
            if idx >= total {
                break;
            }
            let vl = lines[idx];
            if vl.text.is_empty() {
                continue;
            }
            let col = match vl.kind {
                LineKind::UserTag => gold,
                LineKind::UserBody => white,
                LineKind::AiTag => teal,
                LineKind::AiBody => soft,
                LineKind::SysTag => amber,
                LineKind::SysBody => dim,
                LineKind::Spacer => dim,
            };
            surface.text(rx + 8, body_y + r * GLYPH_H, vl.text, col, rw.saturating_sub(18), font);
        }

        // Slim scrollbar on right edge when transcript overflows viewport
        if total > visible_rows && body_h > 20 {
            let track_x = rx + rw.saturating_sub(6);
            surface.rect(track_x, body_y, 3, body_h, hdr_bg);
            let thumb_h = ((visible_rows * body_h) / total).max(16).min(body_h);
            let thumb_y = body_y + (start * (body_h - thumb_h)) / max_scroll.max(1);
            surface.rect(track_x, thumb_y, 3, thumb_h, line);
        }
    }
}

#[derive(Clone, Copy)]
enum LineKind {
    UserTag,
    UserBody,
    AiTag,
    AiBody,
    SysTag,
    SysBody,
    Spacer,
}

#[derive(Clone, Copy)]
struct VisLine<'a> {
    kind: LineKind,
    text: &'a str,
}

impl VisLine<'_> {
    const EMPTY: Self = VisLine { kind: LineKind::Spacer, text: "" };
}

/// Returns a valid UTF-8 byte index <= `s.len()` fitting at most `cols` chars, preferring word breaks.
fn wrap_prefix(s: &str, cols: usize) -> usize {
    let mut chars = 0usize;
    let mut last_space = 0usize;
    let mut limit_byte = s.len();
    for (idx, ch) in s.char_indices() {
        if chars == cols {
            limit_byte = idx;
            break;
        }
        if ch == ' ' {
            last_space = idx + 1;
        }
        chars += 1;
    }
    if limit_byte == s.len() {
        return s.len();
    }
    if last_space > 0 {
        last_space
    } else {
        limit_byte.max(1)
    }
}
