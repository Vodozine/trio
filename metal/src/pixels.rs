//! paint, on pixels: a picture made in the back buffer, then handed to hands::present.
//! No hardware here, no heap, and no floating point: shapes are rasterized in exact
//! integer coordinates with an 8 x 8 subpixel grid on every boundary pixel for smooth edges.
//! The letters are the BIOS's own 8 x 16 glyphs, in the screen's own character set (cp437),
//! so the strip reads the same as it does in text.

use crate::field::{Field, Noun, Rgb, Shape, ShapeKind, CANVAS_MAX};

pub const GLYPH_W: usize = 8;
pub const GLYPH_H: usize = 16;

/// What a cut strip ends with, on any screen.
pub const CUT: &str = " ... (more than this screen holds)";

/// The screen's character set has no dashes or curly quotes; the nearest it has.
pub fn cp437(c: char) -> u8 {
    match c {
        ' '..='~' => c as u8,
        '·' => 0xFA,
        '—' | '–' => b'-',
        '“' | '”' => b'"',
        '‘' | '’' => b'\'',
        '×' => b'x',
        _ => b'?',
    }
}

/// One pixel in scaled subpixel space: 16 half-steps of 100_000 (CANVAS_MAX).
const UNIT: i64 = CANVAS_MAX as i64;
const PX: i64 = 16 * UNIT;
const HALF: i64 = 8 * UNIT;
const STEP: i64 = 2 * UNIT;

/// Picks a centered square `(ox, oy, side)` inside the box `(bx, by, bw, bh)`.
/// Prefers an exact multiple of 100 pixels whenever `>= 100` fits.
pub fn canvas_box_in(bx: usize, by: usize, bw: usize, bh: usize) -> (usize, usize, usize) {
    let avail_w = bw.saturating_sub(16);
    let avail_h = bh.saturating_sub(16);
    let avail = avail_w.min(avail_h);
    let side = if avail >= 100 { (avail / 100) * 100 } else { avail };
    let ox = bx + bw.saturating_sub(side) / 2;
    let oy = by + bh.saturating_sub(side) / 2;
    (ox, oy, side)
}

/// Picks a centered square `(ox, oy, side)` above the strip.
/// Prefers an exact multiple of 100 pixels (e.g. 500 x 500 on 800 x 600 = 5 px / hundredth).
pub fn canvas_box(width: usize, strip_top: usize) -> (usize, usize, usize) {
    canvas_box_in(0, 0, width, strip_top)
}

pub struct Surface<'a> {
    px: &'a mut [u32],
    pub width: usize,
    pub height: usize,
    shift: (u32, u32, u32),
}

impl<'a> Surface<'a> {
    /// `px` must hold at least width x height pixels; a surface never paints past it.
    pub fn new(px: &'a mut [u32], width: usize, height: usize, shift: (u32, u32, u32)) -> Option<Self> {
        if px.len() < width * height {
            return None;
        }
        Some(Surface { px, width, height, shift })
    }

    pub fn pixels(&self) -> &[u32] {
        &self.px[..self.width * self.height]
    }

    /// A colour as this screen keeps it.
    pub fn rgb(&self, r: u8, g: u8, b: u8) -> u32 {
        (r as u32) << self.shift.0 | (g as u32) << self.shift.1 | (b as u32) << self.shift.2
    }

    pub fn fill(&mut self, c: u32) {
        let n = self.width * self.height;
        for p in &mut self.px[..n] {
            *p = c;
        }
    }

    pub fn rect(&mut self, x: usize, y: usize, w: usize, h: usize, c: u32) {
        let (x1, y1) = ((x + w).min(self.width), (y + h).min(self.height));
        for yy in y.min(y1)..y1 {
            for p in &mut self.px[yy * self.width + x.min(x1)..yy * self.width + x1] {
                *p = c;
            }
        }
    }

    /// Blends an ink pixel with coverage `cov` in `0..=64` over the existing back-buffer pixel.
    #[inline]
    pub(crate) fn blend(&mut self, idx: usize, color: Rgb, cov: u32) {
        if cov == 0 {
            return;
        }
        if cov >= 64 {
            self.px[idx] = self.rgb(color.0, color.1, color.2);
            return;
        }
        let dst = self.px[idx];
        let dr = ((dst >> self.shift.0) & 0xFF) as u32;
        let dg = ((dst >> self.shift.1) & 0xFF) as u32;
        let db = ((dst >> self.shift.2) & 0xFF) as u32;
        let inv = 64 - cov;
        let or = ((color.0 as u32 * cov + dr * inv + 32) >> 6) as u8;
        let og = ((color.1 as u32 * cov + dg * inv + 32) >> 6) as u8;
        let ob = ((color.2 as u32 * cov + db * inv + 32) >> 6) as u8;
        self.px[idx] = self.rgb(or, og, ob);
    }

    /// Paints every held shape in `f`, back to front in field order, into the `side x side`
    /// square starting at `(ox, oy)`.
    pub fn paint_field(&mut self, f: &Field<'_>, ox: usize, oy: usize, side: usize) {
        for it in f.intentions() {
            if it.held() {
                if let Some(Noun::Shape(shape)) = it.noun {
                    self.paint_shape(shape, ox, oy, side);
                }
            }
        }
    }

    /// Paints one shape with smooth edges (8 x 8 subpixel coverage on boundary pixels).
    pub fn paint_shape(&mut self, shape: Shape, ox: usize, oy: usize, side: usize) {
        if side == 0 {
            return;
        }
        match shape.kind {
            ShapeKind::Tile { x1, y1, x2, y2, r } | ShapeKind::Bar { x1, y1, x2, y2, r } => {
                self.paint_round_rect(shape.color, ox, oy, side, x1, y1, x2, y2, r);
            }
            ShapeKind::Disc { cx, cy, d } => {
                self.paint_disc(shape.color, ox, oy, side, cx, cy, d);
            }
            ShapeKind::Wedge { x1, y1, x2, y2, x3, y3 } => {
                self.paint_wedge(shape.color, ox, oy, side, x1, y1, x2, y2, x3, y3);
            }
        }
    }

    fn px_range(min_c: i32, max_c: i32, side: usize, origin: usize, limit: usize) -> (usize, usize) {
        let s = side as i64;
        let lo = ((min_c.max(0) as i64 * s) / UNIT) as usize;
        let hi = (((max_c.min(CANVAS_MAX) as i64 * s) + UNIT - 1) / UNIT) as usize;
        let p0 = lo.min(side);
        let p1 = hi.min(side);
        let max_rel = limit.saturating_sub(origin);
        (p0.min(max_rel), p1.min(max_rel))
    }

    #[allow(clippy::too_many_arguments)]
    fn paint_round_rect(
        &mut self,
        color: Rgb,
        ox: usize,
        oy: usize,
        side: usize,
        x1: i32,
        y1: i32,
        x2: i32,
        y2: i32,
        r: i32,
    ) {
        let s = side as i64;
        let scale = 16 * s;
        let lx = x1 as i64 * scale;
        let ty = y1 as i64 * scale;
        let rx = x2 as i64 * scale;
        let by = y2 as i64 * scale;
        let rad = r.max(0) as i64 * scale;
        let ix0 = lx + rad;
        let ix1 = rx - rad;
        let iy0 = ty + rad;
        let iy1 = by - rad;
        let rad2 = (rad as i128) * (rad as i128);
        let solid = self.rgb(color.0, color.1, color.2);

        let (px0, px1) = Self::px_range(x1, x2, side, ox, self.width);
        let (py0, py1) = Self::px_range(y1, y2, side, oy, self.height);

        for py in py0..py1 {
            let uy0 = py as i64 * PX;
            let uy1 = uy0 + PX;
            let row_base = (oy + py) * self.width + ox;
            let y_in_bounds = uy0 >= ty && uy1 <= by;
            let y_in_core = uy0 >= iy0 && uy1 <= iy1;

            for px in px0..px1 {
                let ux0 = px as i64 * PX;
                let ux1 = ux0 + PX;
                let x_in_bounds = ux0 >= lx && ux1 <= rx;
                let x_in_core = ux0 >= ix0 && ux1 <= ix1;

                if (x_in_core && y_in_bounds) || (x_in_bounds && y_in_core) {
                    self.px[row_base + px] = solid;
                    continue;
                }

                // Fast check for pixels fully outside or fully inside a rounded corner arc.
                let dx_near = if ux1 < ix0 {
                    ix0 - ux1
                } else if ux0 > ix1 {
                    ux0 - ix1
                } else {
                    0
                };
                let dy_near = if uy1 < iy0 {
                    iy0 - uy1
                } else if uy0 > iy1 {
                    uy0 - iy1
                } else {
                    0
                };
                if dx_near > 0 && dy_near > 0 {
                    let d2 = (dx_near as i128) * (dx_near as i128) + (dy_near as i128) * (dy_near as i128);
                    if d2 > rad2 {
                        continue;
                    }
                }
                if x_in_bounds && y_in_bounds {
                    let dx_far = (ix0 - ux0).max(ux1 - ix1).max(0);
                    let dy_far = (iy0 - uy0).max(uy1 - iy1).max(0);
                    let d2 = (dx_far as i128) * (dx_far as i128) + (dy_far as i128) * (dy_far as i128);
                    if d2 <= rad2 {
                        self.px[row_base + px] = solid;
                        continue;
                    }
                }

                let mut cov: u32 = 0;
                for sy in 0..8i64 {
                    let uy = uy0 + (2 * sy + 1) * UNIT;
                    if uy < ty || uy > by {
                        continue;
                    }
                    let dy = if uy < iy0 {
                        iy0 - uy
                    } else if uy > iy1 {
                        uy - iy1
                    } else {
                        0
                    };
                    let dy2 = (dy as i128) * (dy as i128);
                    for sx in 0..8i64 {
                        let ux = ux0 + (2 * sx + 1) * UNIT;
                        if ux < lx || ux > rx {
                            continue;
                        }
                        let dx = if ux < ix0 {
                            ix0 - ux
                        } else if ux > ix1 {
                            ux - ix1
                        } else {
                            0
                        };
                        if dx == 0 || dy == 0 || (dx as i128) * (dx as i128) + dy2 <= rad2 {
                            cov += 1;
                        }
                    }
                }
                self.blend(row_base + px, color, cov);
            }
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn paint_disc(&mut self, color: Rgb, ox: usize, oy: usize, side: usize, cx: i32, cy: i32, d: i32) {
        let s = side as i64;
        let ccx = cx as i64 * 16 * s;
        let ccy = cy as i64 * 16 * s;
        let rad = d as i64 * 8 * s;
        let rad2 = (rad as i128) * (rad as i128);
        let solid = self.rgb(color.0, color.1, color.2);

        let r_ceil = (d + 1) / 2;
        let (px0, px1) = Self::px_range(cx - r_ceil, cx + r_ceil, side, ox, self.width);
        let (py0, py1) = Self::px_range(cy - r_ceil, cy + r_ceil, side, oy, self.height);

        for py in py0..py1 {
            let uy0 = py as i64 * PX;
            let uy1 = uy0 + PX;
            let row_base = (oy + py) * self.width + ox;
            let dy_near = if ccy < uy0 {
                uy0 - ccy
            } else if ccy > uy1 {
                ccy - uy1
            } else {
                0
            };
            let dy_near2 = (dy_near as i128) * (dy_near as i128);
            if dy_near2 > rad2 {
                continue;
            }
            let dy_far = (uy0 - ccy).abs().max((uy1 - ccy).abs());
            let dy_far2 = (dy_far as i128) * (dy_far as i128);

            for px in px0..px1 {
                let ux0 = px as i64 * PX;
                let ux1 = ux0 + PX;
                let dx_near = if ccx < ux0 {
                    ux0 - ccx
                } else if ccx > ux1 {
                    ccx - ux1
                } else {
                    0
                };
                if (dx_near as i128) * (dx_near as i128) + dy_near2 > rad2 {
                    continue;
                }
                let dx_far = (ux0 - ccx).abs().max((ux1 - ccx).abs());
                if (dx_far as i128) * (dx_far as i128) + dy_far2 <= rad2 {
                    self.px[row_base + px] = solid;
                    continue;
                }

                let mut cov: u32 = 0;
                for sy in 0..8i64 {
                    let dy = (uy0 + (2 * sy + 1) * UNIT - ccy) as i128;
                    let dy2 = dy * dy;
                    for sx in 0..8i64 {
                        let dx = (ux0 + (2 * sx + 1) * UNIT - ccx) as i128;
                        if dx * dx + dy2 <= rad2 {
                            cov += 1;
                        }
                    }
                }
                self.blend(row_base + px, color, cov);
            }
        }
    }

    #[allow(clippy::too_many_arguments)]
    fn paint_wedge(
        &mut self,
        color: Rgb,
        ox: usize,
        oy: usize,
        side: usize,
        x1: i32,
        y1: i32,
        x2: i32,
        y2: i32,
        x3: i32,
        y3: i32,
    ) {
        let s = side as i64;
        let scale = 16 * s;
        let (ax, ay) = (x1 as i64 * scale, y1 as i64 * scale);
        let (mut bx, mut by) = (x2 as i64 * scale, y2 as i64 * scale);
        let (mut cx, mut cy) = (x3 as i64 * scale, y3 as i64 * scale);

        let area2 = (bx - ax) as i128 * (cy - ay) as i128 - (by - ay) as i128 * (cx - ax) as i128;
        if area2 == 0 {
            return;
        }
        if area2 < 0 {
            core::mem::swap(&mut bx, &mut cx);
            core::mem::swap(&mut by, &mut cy);
        }

        // Edges: e0 = A->B, e1 = B->C, e2 = C->A; interior has all three >= 0.
        let (dx0, dy0) = ((bx - ax) as i128, (by - ay) as i128);
        let (dx1, dy1) = ((cx - bx) as i128, (cy - by) as i128);
        let (dx2, dy2) = ((ax - cx) as i128, (ay - cy) as i128);
        let m0 = (dx0.abs() + dy0.abs()) * HALF as i128;
        let m1 = (dx1.abs() + dy1.abs()) * HALF as i128;
        let m2 = (dx2.abs() + dy2.abs()) * HALF as i128;

        let min_x = x1.min(x2).min(x3);
        let max_x = x1.max(x2).max(x3);
        let min_y = y1.min(y2).min(y3);
        let max_y = y1.max(y2).max(y3);
        let (px0, px1) = Self::px_range(min_x, max_x, side, ox, self.width);
        let (py0, py1) = Self::px_range(min_y, max_y, side, oy, self.height);
        let solid = self.rgb(color.0, color.1, color.2);

        for py in py0..py1 {
            let uy0 = py as i64 * PX;
            let umy = (uy0 + HALF) as i128;
            let row_base = (oy + py) * self.width + ox;

            for px in px0..px1 {
                let ux0 = px as i64 * PX;
                let umx = (ux0 + HALF) as i128;

                let e0 = dx0 * (umy - ay as i128) - dy0 * (umx - ax as i128);
                let e1 = dx1 * (umy - by as i128) - dy1 * (umx - bx as i128);
                let e2 = dx2 * (umy - cy as i128) - dy2 * (umx - cx as i128);

                if e0 < -m0 || e1 < -m1 || e2 < -m2 {
                    continue;
                }
                if e0 >= m0 && e1 >= m1 && e2 >= m2 {
                    self.px[row_base + px] = solid;
                    continue;
                }

                let mut cov: u32 = 0;
                let base_y = (uy0 + UNIT) as i128;
                let base_x = (ux0 + UNIT) as i128;
                let mut r0 = dx0 * (base_y - ay as i128) - dy0 * (base_x - ax as i128);
                let mut r1 = dx1 * (base_y - by as i128) - dy1 * (base_x - bx as i128);
                let mut r2 = dx2 * (base_y - cy as i128) - dy2 * (base_x - cx as i128);
                let sx0 = -dy0 * STEP as i128;
                let sx1 = -dy1 * STEP as i128;
                let sx2 = -dy2 * STEP as i128;
                let sy0 = dx0 * STEP as i128;
                let sy1 = dx1 * STEP as i128;
                let sy2 = dx2 * STEP as i128;

                for _ in 0..8 {
                    let (mut v0, mut v1, mut v2) = (r0, r1, r2);
                    for _ in 0..8 {
                        if v0 >= 0 && v1 >= 0 && v2 >= 0 {
                            cov += 1;
                        }
                        v0 += sx0;
                        v1 += sx1;
                        v2 += sx2;
                    }
                    r0 += sy0;
                    r1 += sy1;
                    r2 += sy2;
                }
                self.blend(row_base + px, color, cov);
            }
        }
    }

    /// One glyph, top-left at x, y; only the lit bits are painted.
    pub fn glyph(&mut self, x: usize, y: usize, g: u8, c: u32, font: &[u8; 4096]) {
        for row in 0..GLYPH_H {
            let bits = font[g as usize * GLYPH_H + row];
            let yy = y + row;
            if yy >= self.height {
                return;
            }
            for col in 0..GLYPH_W {
                let xx = x + col;
                if bits & (0x80 >> col) != 0 && xx < self.width {
                    self.px[yy * self.width + xx] = c;
                }
            }
        }
    }

    /// Draws a single line of text at `(x, y)` in the BIOS 8 x 16 font, clipped to `max_w`.
    pub fn text(&mut self, x: usize, y: usize, s: &str, fg: u32, max_w: usize, font: &[u8; 4096]) {
        let max_cols = max_w / GLYPH_W;
        for (i, ch) in s.chars().take(max_cols).enumerate() {
            self.glyph(x + i * GLYPH_W, y, cp437(ch), fg, font);
        }
    }

    /// Generic text projection. The caller checks its whole bounds; never silently clip.
    pub fn scaled_text(&mut self, x: usize, y: usize, s: &str, scale: usize, fg: u32, font: &[u8; 4096]) {
        for (i, ch) in s.chars().enumerate() {
            let glyph = cp437(ch) as usize;
            for row in 0..GLYPH_H {
                let bits = font[glyph * GLYPH_H + row];
                for col in 0..GLYPH_W {
                    if bits & (0x80 >> col) != 0 {
                        self.rect(x + (i * GLYPH_W + col) * scale, y + row * scale, scale, scale, fg);
                    }
                }
            }
        }
    }

    /// Shared by Mother and the host pixel proof. Returns named projection failures.
    pub fn paint_bindings(
        &mut self, f: &Field<'_>, time: Option<[u8; 3]>,
        area: (usize, usize, usize, usize), font: &[u8; 4096],
    ) -> [Option<&'static str>; crate::field::MAX] {
        self.paint_bindings_in(f, time, area, font, None)
    }

    pub fn paint_bindings_in(
        &mut self, f: &Field<'_>, time: Option<[u8; 3]>,
        area: (usize, usize, usize, usize), font: &[u8; 4096],
        shared: Option<&crate::bindings::Scope<'_>>,
    ) -> [Option<&'static str>; crate::field::MAX] {
        use crate::{bindings::{self, Binding}, field::Place};
        let settled = bindings::settle_in(f, time, shared);
        let mut errors = settled.errors;
        let (rx, ry, rw, rh) = area;
        for (i, it) in f.intentions().iter().enumerate() {
            if !it.held() { continue; }
            if let (Some(Noun::Binding(Binding::Show { ink, .. })), Place::TextAt { x, y, scale }) = (it.noun, it.place) {
                if let Some(text) = settled.text(i) {
                    let dx = rw * x as usize / 100;
                    let dy = rh * y as usize / 100;
                    let scale = scale as usize;
                    if dx + text.len() * GLYPH_W * scale > rw || dy + GLYPH_H * scale > rh {
                        errors[i] = Some("text does not fit its pixel place");
                        continue;
                    }
                    let fg = self.rgb(ink.0, ink.1, ink.2);
                    self.scaled_text(rx + dx, ry + dy, text, scale, fg, font);
                }
            }
        }
        errors
    }

    /// Draws large crisp clock digits (0-9 and ':') centered around `(cx, cy)`.
    pub fn big_digits(&mut self, cx: usize, cy: usize, text: &str, scale: usize, fg: u32) {
        const DIGITS: [[u8; 5]; 10] = [
            [0b111, 0b101, 0b101, 0b101, 0b111],
            [0b010, 0b110, 0b010, 0b010, 0b111],
            [0b111, 0b001, 0b111, 0b100, 0b111],
            [0b111, 0b001, 0b111, 0b001, 0b111],
            [0b101, 0b101, 0b111, 0b001, 0b001],
            [0b111, 0b100, 0b111, 0b001, 0b111],
            [0b111, 0b100, 0b111, 0b101, 0b111],
            [0b111, 0b001, 0b001, 0b001, 0b001],
            [0b111, 0b101, 0b111, 0b101, 0b111],
            [0b111, 0b101, 0b111, 0b001, 0b111],
        ];
        const COLON: [u8; 5] = [0, 1, 0, 1, 0];
        let mut total_units = 0usize;
        for (i, b) in text.bytes().enumerate() {
            if i > 0 {
                total_units += 1;
            }
            total_units += if b == b':' { 1 } else { 3 };
        }
        let w = total_units * scale;
        let h = 5 * scale;
        let mut x = cx.saturating_sub(w / 2);
        let y0 = cy.saturating_sub(h / 2);
        for (i, b) in text.bytes().enumerate() {
            if i > 0 {
                x += scale;
            }
            let (rows, cols): (&[u8; 5], usize) = match b {
                b'0'..=b'9' => (&DIGITS[(b - b'0') as usize], 3),
                b':' => (&COLON, 1),
                _ => continue,
            };
            for (ry, &bits) in rows.iter().enumerate() {
                for rx in 0..cols {
                    if (bits >> (cols - 1 - rx)) & 1 != 0 {
                        self.rect(x + rx * scale, y0 + ry * scale, scale, scale, fg);
                    }
                }
            }
            x += cols * scale;
        }
    }

    /// The strip at the bottom, wrapped over as many rows as it needs (up to `max_rows`),
    /// on its own ground. Cut only with a sign. Returns the first pixel row it took.
    pub fn strip(&mut self, text: &str, fg: u32, bg: u32, max_rows: usize, font: &[u8; 4096]) -> usize {
        let cols = self.width / GLYPH_W;
        let n = text.chars().count();
        let rows = ((n + cols - 1) / cols.max(1)).clamp(1, max_rows.max(1));
        let top = self.height.saturating_sub(rows * GLYPH_H + 4);
        self.rect(0, top, self.width, self.height - top, bg);
        let cells = rows * cols;
        let cut = n > cells;
        let keep = if cut { cells.saturating_sub(CUT.chars().count()) } else { n };
        let tail = if cut { CUT } else { "" };
        for (i, ch) in text.chars().take(keep).chain(tail.chars()).enumerate() {
            let (col, row) = (i % cols, i / cols);
            self.glyph(col * GLYPH_W, top + 2 + row * GLYPH_H, cp437(ch), fg, font);
        }
        top
    }
}
