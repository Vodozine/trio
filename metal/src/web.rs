//! web — bare-metal pixel-mode HTTP/HTML browser inside Mother (800 x 600 x 32).
//! Pure safe `no_std` Rust, zero heap, zero `unsafe`. Reuses `http.rs`, `html.rs`, and `net.rs`
//! directly, rendering `html::Doc` cells in the BIOS 8 x 16 font with PS/2 mouse link clicks,
//! Back/Forward trail, URL bar, scrolling, and honest border/feature confessions.

use core::fmt::{self, Write};

use crate::html::{Doc, BODY, DIM, HEAD, PRE, W};
use crate::http::UrlBuf;
use crate::pixels::{Surface, GLYPH_H, GLYPH_W};

pub const BROWSER_BAR_H: usize = 28;
pub const PAGE_PAD_X: usize = 24;
pub const PAGE_PAD_Y: usize = 6;
pub const MAX_TRAIL: usize = 16;

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum WebFocus {
    Prompt,
    UrlBar,
    Page,
}

#[derive(Clone, Copy)]
pub enum WebOutcome {
    Idle,
    Loaded {
        status: u16,
        bytes: usize,
        ms: u64,
        redirects: u8,
        ctype: [u8; 32],
        ctype_len: usize,
    },
    Refused {
        tag: &'static str,
        why: &'static str,
    },
}

pub struct WebView {
    pub active: bool,
    pub focus: WebFocus,
    pub url_input: UrlBuf,
    pub trail: [UrlBuf; MAX_TRAIL],
    pub trail_len: usize,
    pub trail_pos: usize,
    pub scroll: usize,
    pub selected_link: usize,
    pub outcome: WebOutcome,
}

impl WebView {
    pub const fn new() -> Self {
        WebView {
            active: false,
            focus: WebFocus::Prompt,
            url_input: UrlBuf::empty(),
            trail: [UrlBuf::empty(); MAX_TRAIL],
            trail_len: 0,
            trail_pos: 0,
            scroll: 0,
            selected_link: 0,
            outcome: WebOutcome::Idle,
        }
    }

    pub fn reset(&mut self) {
        self.active = false;
        self.focus = WebFocus::Prompt;
        self.url_input = UrlBuf::empty();
        self.trail_len = 0;
        self.trail_pos = 0;
        self.scroll = 0;
        self.selected_link = 0;
        self.outcome = WebOutcome::Idle;
    }

    pub fn current_url(&self) -> &str {
        if self.trail_len > 0 {
            self.trail[self.trail_pos].as_str()
        } else {
            self.url_input.as_str()
        }
    }

    pub fn can_back(&self) -> bool {
        self.trail_len > 0 && self.trail_pos > 0
    }

    pub fn can_forward(&self) -> bool {
        self.trail_len > 0 && self.trail_pos + 1 < self.trail_len
    }

    pub fn push_trail(&mut self, url: &str) {
        if url.is_empty() {
            return;
        }
        if self.trail_len > 0 && self.trail[self.trail_pos].as_str() == url {
            return;
        }
        let next = if self.trail_len == 0 { 0 } else { self.trail_pos + 1 };
        if next < MAX_TRAIL {
            self.trail[next].set(url);
            self.trail_pos = next;
            self.trail_len = next + 1;
        } else {
            for i in 1..MAX_TRAIL {
                self.trail[i - 1] = self.trail[i];
            }
            self.trail[MAX_TRAIL - 1].set(url);
            self.trail_pos = MAX_TRAIL - 1;
            self.trail_len = MAX_TRAIL;
        }
    }

    pub fn scroll_by(&mut self, delta: isize, doc: &Doc, visible_rows: usize) {
        let max_scroll = doc.lines.saturating_sub(visible_rows.max(1));
        if delta < 0 {
            self.scroll = self.scroll.saturating_sub((-delta) as usize);
        } else {
            self.scroll = (self.scroll + delta as usize).min(max_scroll);
        }
    }

    /// Maps a pixel click inside the page viewport to a 0-based link index in `doc.links`.
    pub fn hit_link(
        doc: &Doc,
        scroll: usize,
        page_x: usize,
        page_y: usize,
        click_x: usize,
        click_y: usize,
        visible_rows: usize,
    ) -> Option<usize> {
        if click_x < page_x || click_y < page_y {
            return None;
        }
        let col = (click_x - page_x) / GLYPH_W;
        let vis_row = (click_y - page_y) / GLYPH_H;
        if col >= W || vis_row >= visible_rows {
            return None;
        }
        let row = scroll + vis_row;
        if row >= doc.lines {
            return None;
        }
        let link = doc.cells[row][col].link;
        if link == 0 {
            return None;
        }
        let idx = (link as usize) - 1;
        if idx < doc.link_count { Some(idx) } else { None }
    }

    /// Writes the honest HTTP + unheld HTML feature confession suffix into `out`.
    pub fn confess_strip(&self, doc: &Doc, out: &mut impl Write) {
        match self.outcome {
            WebOutcome::Idle => {}
            WebOutcome::Loaded { status, bytes, ms, redirects, ctype, ctype_len } => {
                let ct = core::str::from_utf8(&ctype[..ctype_len]).unwrap_or("");
                let _ = write!(out, "  ·  HTTP {} ({} B, {} ms", status, bytes, ms);
                if redirects > 0 {
                    let _ = write!(out, ", {} redir", redirects);
                }
                if !ct.is_empty() {
                    let _ = write!(out, ", {}", ct);
                }
                let _ = out.write_str(")");
            }
            WebOutcome::Refused { tag, why } => {
                let _ = write!(out, "  ·  border closed [{}]: {}", tag, why);
            }
        }
        if doc.unheld.any() {
            let _ = out.write_str("  ·  not held: ");
            let mut any = false;
            for (n, sg, pl) in [
                (doc.unheld.scripts, "script", "scripts"),
                (doc.unheld.styles, "style", "styles"),
                (doc.unheld.images, "image", "images"),
                (doc.unheld.forms, "form", "forms"),
                (doc.unheld.iframes, "iframe", "iframes"),
                (doc.unheld.svgs, "svg", "svgs"),
                (doc.unheld.media, "media", "media"),
            ] {
                if n > 0 {
                    if any {
                        let _ = out.write_str(", ");
                    }
                    let _ = write!(out, "{} {}", n, if n == 1 { sg } else { pl });
                    any = true;
                }
            }
        }
    }

    /// Button hit rects for the browser bar at `(rx, ry, rw, BROWSER_BAR_H)`:
    /// `[Back]` (8..64), `[Fwd]` (70..118), `[Reload]` (124..196), URL box (204..rw-68), `[ Go ]` (rw-62..rw-8).
    pub fn bar_action(&self, rx: usize, rw: usize, click_x: usize) -> Option<BarAction> {
        if click_x < rx || click_x >= rx + rw {
            return None;
        }
        let lx = click_x - rx;
        let go_x = rw.saturating_sub(62);
        if lx >= 8 && lx < 64 {
            Some(BarAction::Back)
        } else if lx >= 70 && lx < 118 {
            Some(BarAction::Forward)
        } else if lx >= 124 && lx < 196 {
            Some(BarAction::Reload)
        } else if lx >= go_x && lx < rw.saturating_sub(8) {
            Some(BarAction::Go)
        } else if lx >= 202 && lx < go_x.saturating_sub(4) {
            Some(BarAction::UrlBox)
        } else {
            None
        }
    }

    /// Renders the live browser toolbar and fetched HTML page into `(rx, ry, rw, rh)`.
    pub fn paint(
        &self,
        surface: &mut Surface<'_>,
        doc: &Doc,
        rx: usize,
        ry: usize,
        rw: usize,
        rh: usize,
        font: &[u8; 4096],
    ) {
        let bg = surface.rgb(10, 12, 18);
        let bar_bg = surface.rgb(24, 28, 40);
        let bar_line = surface.rgb(58, 66, 86);
        let url_bg = surface.rgb(14, 16, 24);
        let btn_bg = surface.rgb(34, 40, 56);
        let white = surface.rgb(245, 247, 252);
        let soft = surface.rgb(205, 212, 226);
        let dim = surface.rgb(112, 120, 138);
        let teal = surface.rgb(79, 209, 197);
        let gold = surface.rgb(232, 180, 74);
        let coral = surface.rgb(242, 125, 114);
        let sel_bg = surface.rgb(42, 60, 82);

        surface.rect(rx, ry, rw, rh, bg);

        // 1. Browser bar (28 px)
        surface.rect(rx, ry, rw, BROWSER_BAR_H, bar_bg);
        surface.rect(rx, ry + BROWSER_BAR_H - 1, rw, 1, bar_line);

        let go_x = rw.saturating_sub(62);
        // [Back] [Fwd] [Reload]
        surface.rect(rx + 8, ry + 4, 56, 20, btn_bg);
        surface.text(rx + 12, ry + 6, "[Back]", if self.can_back() { white } else { dim }, 48, font);

        surface.rect(rx + 70, ry + 4, 48, 20, btn_bg);
        surface.text(rx + 74, ry + 6, "[Fwd]", if self.can_forward() { white } else { dim }, 40, font);

        surface.rect(rx + 124, ry + 4, 72, 20, btn_bg);
        surface.text(rx + 128, ry + 6, "[Reload]", soft, 64, font);

        // URL input box
        let url_x = rx + 202;
        let url_w = go_x.saturating_sub(208);
        let url_border = if self.focus == WebFocus::UrlBar { gold } else { bar_line };
        surface.rect(url_x, ry + 3, url_w, 22, url_border);
        surface.rect(url_x + 1, ry + 4, url_w.saturating_sub(2), 20, url_bg);

        let mut udisp = SmallLine::<120>::new();
        let raw_url = self.url_input.as_str();
        let max_chars = url_w.saturating_sub(14) / GLYPH_W;
        if self.focus == WebFocus::UrlBar {
            let show = if raw_url.len() + 1 > max_chars && max_chars > 1 {
                &raw_url[raw_url.len() + 1 - max_chars..]
            } else {
                raw_url
            };
            let _ = write!(udisp, "{}_", show);
        } else {
            let _ = udisp.write_str(raw_url);
        }
        surface.text(
            url_x + 6,
            ry + 6,
            udisp.as_str(),
            if self.focus == WebFocus::UrlBar { gold } else { white },
            url_w.saturating_sub(10),
            font,
        );

        // [ Go ]
        surface.rect(rx + go_x, ry + 4, 54, 20, btn_bg);
        surface.text(rx + go_x + 3, ry + 6, "[ Go ]", teal, 48, font);

        // 2. Page viewport
        let page_x = rx + PAGE_PAD_X;
        let page_y = ry + BROWSER_BAR_H + PAGE_PAD_Y;
        let view_px_h = rh.saturating_sub(BROWSER_BAR_H + PAGE_PAD_Y * 2);
        let visible_rows = view_px_h / GLYPH_H;
        let max_cols = rw.saturating_sub(PAGE_PAD_X * 2) / GLYPH_W;
        let cols = W.min(max_cols);

        if doc.lines == 0 {
            if let WebOutcome::Refused { tag, why } = self.outcome {
                let mut hdr = SmallLine::<96>::new();
                let _ = write!(hdr, "Border closed [{}]", tag);
                surface.text(page_x, page_y + 16, hdr.as_str(), coral, rw.saturating_sub(48), font);
                surface.text(page_x, page_y + 42, why, soft, rw.saturating_sub(48), font);
                surface.text(
                    page_x,
                    page_y + 76,
                    "Click the URL bar above (or Ctrl+L) to try a plain http:// address.",
                    dim,
                    rw.saturating_sub(48),
                    font,
                );
            } else {
                surface.text(page_x, page_y + 16, "Waiting for HTTP crossing...", dim, rw.saturating_sub(48), font);
            }
            return;
        }

        for r in 0..visible_rows {
            let line_idx = self.scroll + r;
            if line_idx >= doc.lines {
                break;
            }
            let y = page_y + r * GLYPH_H;
            let row = &doc.cells[line_idx];
            for c in 0..cols {
                let cell = row[c];
                let x = page_x + c * GLYPH_W;
                if cell.link > 0 {
                    let is_sel = self.focus == WebFocus::Page && (cell.link as usize) - 1 == self.selected_link;
                    if is_sel {
                        surface.rect(x, y, GLYPH_W, GLYPH_H, sel_bg);
                    }
                    let fg = if is_sel { gold } else { teal };
                    if cell.glyph != b' ' {
                        surface.glyph(x, y, cell.glyph, fg, font);
                    }
                    // Subtle 1 px underline under link text
                    surface.rect(x, y + GLYPH_H - 1, GLYPH_W, 1, fg);
                } else if cell.glyph != b' ' {
                    let fg = match cell.style {
                        HEAD => white,
                        PRE => teal,
                        DIM => dim,
                        BODY | _ => soft,
                    };
                    surface.glyph(x, y, cell.glyph, fg, font);
                }
            }
        }

        // 3. Slim scrollbar on right edge when document exceeds viewport
        if doc.lines > visible_rows && visible_rows > 0 && view_px_h > 20 {
            let track_x = rx + rw.saturating_sub(10);
            surface.rect(track_x, page_y, 4, view_px_h, bar_bg);
            let thumb_h = ((visible_rows * view_px_h) / doc.lines).max(16).min(view_px_h);
            let max_scroll = doc.lines - visible_rows;
            let thumb_y = page_y + (self.scroll * (view_px_h - thumb_h)) / max_scroll.max(1);
            surface.rect(track_x, thumb_y, 4, thumb_h, bar_line);
        }
    }
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum BarAction {
    Back,
    Forward,
    Reload,
    UrlBox,
    Go,
}

struct SmallLine<const N: usize> {
    buf: [u8; N],
    len: usize,
}

impl<const N: usize> SmallLine<N> {
    const fn new() -> Self {
        SmallLine { buf: [0; N], len: 0 }
    }
    fn as_str(&self) -> &str {
        core::str::from_utf8(&self.buf[..self.len]).unwrap_or("")
    }
}

impl<const N: usize> Write for SmallLine<N> {
    fn write_str(&mut self, s: &str) -> fmt::Result {
        for &b in s.as_bytes() {
            if self.len < N {
                self.buf[self.len] = b;
                self.len += 1;
            }
        }
        Ok(())
    }
}
