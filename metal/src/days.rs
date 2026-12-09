//! days — the bare-metal calendar species (Slice 1).
//!
//! Pure, heap-free, hardware-free Gregorian calendar math, settled specification,
//! live navigation state, and stage layout geometry. All RTC hardware reads stay
//! in hands.rs; all field parsing stays in field.rs.

use crate::field::{Field, Noun};
use crate::pixels::Surface;
use core::fmt::{self, Write};

/// A validated Gregorian civil date (UTC as kept by the CMOS RTC).
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct Date {
    pub year: i32,
    pub month: u8,
    pub day: u8,
}

/// True for Gregorian leap years (divisible by 4, except centuries unless divisible by 400).
pub const fn is_leap_year(year: i32) -> bool {
    (year % 4 == 0 && year % 100 != 0) || (year % 400 == 0)
}

/// Number of days in a Gregorian month, or 0 for an invalid month.
pub const fn days_in_month(year: i32, month: u8) -> u8 {
    match month {
        1 | 3 | 5 | 7 | 8 | 10 | 12 => 31,
        4 | 6 | 9 | 11 => 30,
        2 => {
            if is_leap_year(year) {
                29
            } else {
                28
            }
        }
        _ => 0,
    }
}

impl Date {
    /// Strictly validates year (1..=9999), month (1..=12), and day against the actual month
    /// length including leap years. Never normalizes an impossible date.
    pub const fn new(year: i32, month: u8, day: u8) -> Option<Self> {
        if year < 1 || year > 9999 {
            return None;
        }
        let dim = days_in_month(year, month);
        if dim == 0 || day < 1 || day > dim {
            return None;
        }
        Some(Date { year, month, day })
    }

    /// Days since 1970-01-01 (Howard Hinnant's civil-to-days algorithm).
    pub const fn to_days(self) -> i64 {
        let y = self.year as i64 - if self.month <= 2 { 1 } else { 0 };
        let era = y.div_euclid(400);
        let yoe = (y - era * 400) as u64;
        let mp = if self.month > 2 { self.month - 3 } else { self.month + 9 } as u64;
        let doy = (153 * mp + 2) / 5 + (self.day as u64) - 1;
        let doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
        era * 146_097 + (doe as i64) - 719_468
    }

    /// Inverse of `to_days` (Howard Hinnant's days-to-civil algorithm).
    pub const fn from_days(days: i64) -> Option<Self> {
        let z = days + 719_468;
        let era = z.div_euclid(146_097);
        let doe = (z - era * 146_097) as u64;
        let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
        let y = (yoe as i64) + era * 400;
        let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
        let mp = (5 * doy + 2) / 153;
        let d = (doy - (153 * mp + 2) / 5 + 1) as u8;
        let m = if mp < 10 { mp + 3 } else { mp - 9 } as u8;
        let year = (y + if m <= 2 { 1 } else { 0 }) as i32;
        Date::new(year, m, d)
    }

    /// Shifts this date by `delta` calendar days.
    pub const fn add_days(self, delta: i64) -> Option<Self> {
        Date::from_days(self.to_days() + delta)
    }

    /// Day of week: 0 = Sunday, 1 = Monday, ..., 6 = Saturday (matching Windows DateTime.DayOfWeek).
    pub const fn weekday(self) -> u8 {
        // 1970-01-01 (days == 0) was Thursday (4).
        (self.to_days() + 4).rem_euclid(7) as u8
    }
}

/// Column index (0..=6) of the 1st of `(year, month)` matching Windows Substrate.FirstDayIndex.
/// Default is Monday-first (`sunday_first == false`); `sunday_first == true` puts Sunday at col 0.
pub const fn first_day_col(year: i32, month: u8, sunday_first: bool) -> Option<usize> {
    let first = match Date::new(year, month, 1) {
        Some(d) => d,
        None => return None,
    };
    let dow = first.weekday() as usize;
    Some(if sunday_first { dow } else { (dow + 6) % 7 })
}

/// Full English month name for `1..=12`.
pub const fn month_name(month: u8) -> &'static str {
    match month {
        1 => "January",
        2 => "February",
        3 => "March",
        4 => "April",
        5 => "May",
        6 => "June",
        7 => "July",
        8 => "August",
        9 => "September",
        10 => "October",
        11 => "November",
        12 => "December",
        _ => "",
    }
}

/// Full English weekday name for `0 = Sunday .. 6 = Saturday`.
pub const fn weekday_name(dow: u8) -> &'static str {
    match dow {
        0 => "Sunday",
        1 => "Monday",
        2 => "Tuesday",
        3 => "Wednesday",
        4 => "Thursday",
        5 => "Friday",
        6 => "Saturday",
        _ => "",
    }
}

/// Three-letter weekday header for grid column `0..=6`.
pub const fn weekday_short(col: usize, sunday_first: bool) -> &'static str {
    let di = if sunday_first { col % 7 } else { (col + 1) % 7 };
    match di {
        0 => "Sun",
        1 => "Mon",
        2 => "Tue",
        3 => "Wed",
        4 => "Thu",
        5 => "Fri",
        _ => "Sat",
    }
}

/// True when column `col` (0..=6) is Saturday or Sunday.
pub const fn is_weekend_col(col: usize, sunday_first: bool) -> bool {
    let di = if sunday_first { col % 7 } else { (col + 1) % 7 };
    di == 0 || di == 6
}

/// One cell in a 6-row × 7-column month grid.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct GridCell {
    pub date: Date,
    pub in_month: bool,
    pub is_today: bool,
    pub is_weekend: bool,
}

/// Six-week (42-cell) Gregorian month grid for a viewed `(year, month)`.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct MonthGrid {
    pub view_year: i32,
    pub view_month: u8,
    pub sunday_first: bool,
    pub cells: [GridCell; 42],
}

impl MonthGrid {
    /// Builds the 6×7 Gregorian grid for `(view_year, view_month)`.
    /// Highlights `today` only when `show_today_badge` is true and `today` is visible in the grid.
    pub fn build(
        view_year: i32,
        view_month: u8,
        today: Option<Date>,
        sunday_first: bool,
        show_today_badge: bool,
    ) -> Option<Self> {
        let first = Date::new(view_year, view_month, 1)?;
        let lead = first_day_col(view_year, view_month, sunday_first)? as i64;
        let start = first.add_days(-lead)?;
        let empty = GridCell {
            date: first,
            in_month: false,
            is_today: false,
            is_weekend: false,
        };
        let mut cells = [empty; 42];
        for idx in 0..42usize {
            let d = start.add_days(idx as i64)?;
            let col = idx % 7;
            let in_month = d.year == view_year && d.month == view_month;
            let is_today = show_today_badge && today == Some(d);
            cells[idx] = GridCell {
                date: d,
                in_month,
                is_today,
                is_weekend: is_weekend_col(col, sunday_first),
            };
        }
        Some(MonthGrid {
            view_year,
            view_month,
            sunday_first,
            cells,
        })
    }

    pub fn cell(&self, row: usize, col: usize) -> Option<&GridCell> {
        if row < 6 && col < 7 {
            Some(&self.cells[row * 7 + col])
        } else {
            None
        }
    }
}

/// What a settled `.trio` field asks Days to hold (Slice 1).
#[derive(Clone, Copy, PartialEq, Eq, Debug, Default)]
pub struct DaysSpec {
    pub has_month: bool,
    pub sunday_first: bool,
    pub show_today_badge: bool,
    pub has_heading: bool,
    pub has_year: bool,
    pub has_today_line: bool,
    pub has_returning: bool,
}

impl DaysSpec {
    pub fn from_field(f: &Field<'_>) -> Self {
        let mut s = DaysSpec::default();
        for it in f.intentions() {
            if !it.held() {
                continue;
            }
            match it.noun {
                Some(Noun::DaysMonth { sunday_first, today_badge }) => {
                    s.has_month = true;
                    s.sunday_first = sunday_first;
                    s.show_today_badge = today_badge;
                }
                Some(Noun::DaysHeading) => s.has_heading = true,
                Some(Noun::DaysYear) => s.has_year = true,
                Some(Noun::DaysTodayLine) => s.has_today_line = true,
                Some(Noun::DaysReturning) => s.has_returning = true,
                _ => {}
            }
        }
        s
    }

    pub const fn is_active(&self) -> bool {
        self.has_month || self.has_heading || self.has_year || self.has_today_line || self.has_returning
    }
}

/// Live mutable runtime state for a settled Days field (never written back to `.trio`).
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct DaysState {
    pub spec: DaysSpec,
    pub today: Date,
    pub view_year: i32,
    pub view_month: u8,
}

impl DaysState {
    /// Opens at the RTC's current month.
    pub const fn open(spec: DaysSpec, today: Date) -> Self {
        DaysState {
            spec,
            today,
            view_year: today.year,
            view_month: today.month,
        }
    }

    /// Steps one month backward (rolling January -> December of the previous year).
    /// No-op returning `false` when `returning` was not held by the field.
    pub fn step_prev(&mut self) -> bool {
        if !self.spec.has_returning {
            return false;
        }
        if self.view_month == 1 {
            if self.view_year <= 1 {
                return false;
            }
            self.view_year -= 1;
            self.view_month = 12;
        } else {
            self.view_month -= 1;
        }
        true
    }

    /// Steps one month forward (rolling December -> January of the next year).
    /// No-op returning `false` when `returning` was not held by the field.
    pub fn step_next(&mut self) -> bool {
        if !self.spec.has_returning {
            return false;
        }
        if self.view_month == 12 {
            if self.view_year >= 9999 {
                return false;
            }
            self.view_year += 1;
            self.view_month = 1;
        } else {
            self.view_month += 1;
        }
        true
    }

    /// Returns to the current RTC month.
    /// No-op returning `false` when `returning` was not held by the field.
    pub fn return_today(&mut self) -> bool {
        if !self.spec.has_returning {
            return false;
        }
        self.view_year = self.today.year;
        self.view_month = self.today.month;
        true
    }

    /// Current month's 6×7 grid under the settled spec.
    pub fn grid(&self) -> Option<MonthGrid> {
        if !self.spec.has_month {
            return None;
        }
        MonthGrid::build(
            self.view_year,
            self.view_month,
            Some(self.today),
            self.spec.sunday_first,
            self.spec.show_today_badge,
        )
    }
}

/// Simple integer rectangle for stage rendering and pointer hit-testing.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct Rect {
    pub x: usize,
    pub y: usize,
    pub w: usize,
    pub h: usize,
}

impl Rect {
    pub const fn contains(&self, px: usize, py: usize) -> bool {
        self.w > 0 && self.h > 0 && px >= self.x && px < self.x + self.w && py >= self.y && py < self.y + self.h
    }
}

/// Action triggered by clicking a returning hand-hold.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum ControlHit {
    Today,
    Prev,
    Next,
}

/// Computed hit regions for the Slice 1 Days stage header.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct StageControls {
    pub today_btn: Rect,
    pub prev_btn: Rect,
    pub next_btn: Rect,
}

impl StageControls {
    /// Computes header button boxes inside a stage rectangle `(sx, sy, sw, sh)`.
    pub const fn for_stage(sx: usize, sy: usize, _sw: usize, _sh: usize, has_returning: bool) -> Self {
        if !has_returning {
            let zero = Rect { x: 0, y: 0, w: 0, h: 0 };
            return StageControls { today_btn: zero, prev_btn: zero, next_btn: zero };
        }
        let by = sy + 10;
        let bh = 26;
        let today_btn = Rect { x: sx + 14, y: by, w: 66, h: bh };
        let prev_btn = Rect { x: sx + 88, y: by, w: 28, h: bh };
        let next_btn = Rect { x: sx + 122, y: by, w: 28, h: bh };
        StageControls { today_btn, prev_btn, next_btn }
    }

    pub const fn hit(&self, px: usize, py: usize) -> Option<ControlHit> {
        if self.today_btn.contains(px, py) {
            Some(ControlHit::Today)
        } else if self.prev_btn.contains(px, py) {
            Some(ControlHit::Prev)
        } else if self.next_btn.contains(px, py) {
            Some(ControlHit::Next)
        } else {
            None
        }
    }
}

struct LineBuf<const N: usize> {
    bytes: [u8; N],
    len: usize,
}

impl<const N: usize> LineBuf<N> {
    const fn new() -> Self {
        LineBuf { bytes: [0; N], len: 0 }
    }
    fn as_str(&self) -> &str {
        core::str::from_utf8(&self.bytes[..self.len]).unwrap_or("")
    }
}

impl<const N: usize> Write for LineBuf<N> {
    fn write_str(&mut self, s: &str) -> fmt::Result {
        for &b in s.as_bytes() {
            if self.len < N {
                self.bytes[self.len] = b;
                self.len += 1;
            }
        }
        Ok(())
    }
}

fn outline_rect(s: &mut Surface<'_>, r: Rect, fill: u32, border: u32) {
    if r.w < 2 || r.h < 2 {
        return;
    }
    s.rect(r.x, r.y, r.w, r.h, fill);
    s.rect(r.x, r.y, r.w, 1, border);
    s.rect(r.x, r.y + r.h - 1, r.w, 1, border);
    s.rect(r.x, r.y, 1, r.h, border);
    s.rect(r.x + r.w - 1, r.y, 1, r.h, border);
}

/// Paints a settled Slice 1 Days field inside the given stage rectangle `(sx, sy, sw, sh)`.
/// Honors every held intention: omits year, today-line, returning buttons, or today badge
/// whenever the field did not ask for them.
pub fn paint(
    st: &DaysState,
    s: &mut Surface<'_>,
    sx: usize,
    sy: usize,
    sw: usize,
    sh: usize,
    font: &[u8; 4096],
    focused: bool,
) {
    if sw < 120 || sh < 90 {
        return;
    }
    let bg = s.rgb(22, 22, 30);
    let hdr_bg = s.rgb(30, 30, 42);
    let line = s.rgb(56, 58, 76);
    let btn_bg = s.rgb(44, 46, 66);
    let btn_border = if focused { s.rgb(167, 139, 250) } else { s.rgb(92, 96, 122) };
    let text = s.rgb(242, 242, 248);
    let dim = s.rgb(142, 144, 162);
    let faint = s.rgb(84, 86, 104);
    let weekend = s.rgb(242, 125, 114);
    let gold = s.rgb(232, 180, 74);
    let today_fill = s.rgb(58, 30, 52);
    let today_edge = s.rgb(236, 106, 156);
    let today_badge = s.rgb(214, 74, 132);

    s.rect(sx, sy, sw, sh, bg);

    // 1. Header bar
    let hdr_h = 56usize.min(sh);
    s.rect(sx, sy, sw, hdr_h, hdr_bg);
    s.rect(sx, sy + hdr_h.saturating_sub(1), sw, 1, line);

    if st.spec.has_returning {
        let ctrls = StageControls::for_stage(sx, sy, sw, sh, true);
        outline_rect(s, ctrls.today_btn, btn_bg, btn_border);
        s.text(ctrls.today_btn.x + 13, ctrls.today_btn.y + 5, "Today", text, ctrls.today_btn.w, font);

        outline_rect(s, ctrls.prev_btn, btn_bg, btn_border);
        s.text(ctrls.prev_btn.x + 10, ctrls.prev_btn.y + 5, "<", text, ctrls.prev_btn.w, font);

        outline_rect(s, ctrls.next_btn, btn_bg, btn_border);
        s.text(ctrls.next_btn.x + 10, ctrls.next_btn.y + 5, ">", text, ctrls.next_btn.w, font);
    }

    let hx = if st.spec.has_returning { sx + 166 } else { sx + 18 };
    let hmax = (sx + sw).saturating_sub(hx + 14);
    if st.spec.has_heading {
        let mname = month_name(st.view_month);
        s.text(hx, sy + 10, mname, text, hmax, font);
        if st.spec.has_year {
            let mut ybuf = LineBuf::<16>::new();
            let _ = write!(ybuf, "{}", st.view_year);
            let yx = hx + (mname.len() + 1) * 8;
            if yx < sx + sw.saturating_sub(16) {
                s.text(yx, sy + 10, ybuf.as_str(), gold, (sx + sw).saturating_sub(yx + 8), font);
            }
        }
        if st.spec.has_today_line {
            let mut tbuf = LineBuf::<64>::new();
            let _ = write!(
                tbuf,
                "Today: {}, {} {}, {}",
                weekday_name(st.today.weekday()),
                month_name(st.today.month),
                st.today.day,
                st.today.year
            );
            s.text(hx, sy + 32, tbuf.as_str(), dim, hmax, font);
        }
    }

    // 2. Month grid
    let Some(grid) = st.grid() else {
        return;
    };
    let gx = sx + 14;
    let gy = sy + hdr_h + 6;
    let gw = sw.saturating_sub(28);
    let gh = sh.saturating_sub(hdr_h + 14);
    let col_hdr_h = 24usize;
    if gw < 70 || gh <= col_hdr_h + 60 {
        return;
    }
    let cw = gw / 7;
    let ch = (gh - col_hdr_h) / 6;
    let total_w = cw * 7;
    let total_h = ch * 6;
    let grid_top = gy + col_hdr_h;

    for c in 0..7usize {
        let lbl = weekday_short(c, st.spec.sunday_first);
        let lx = gx + c * cw + cw.saturating_sub(lbl.len() * 8) / 2;
        let col_fg = if is_weekend_col(c, st.spec.sunday_first) { weekend } else { dim };
        s.text(lx, gy + 4, lbl, col_fg, cw, font);
    }

    // Faint grid rules
    for r in 0..=6usize {
        s.rect(gx, grid_top + r * ch, total_w + 1, 1, line);
    }
    for c in 0..=7usize {
        s.rect(gx + c * cw, grid_top, 1, total_h + 1, line);
    }

    // Day cells
    for row in 0..6usize {
        for col in 0..7usize {
            let cell = grid.cells[row * 7 + col];
            let cx = gx + col * cw;
            let cy = grid_top + row * ch;
            let mut dbuf = LineBuf::<4>::new();
            let _ = write!(dbuf, "{}", cell.date.day);
            if cell.is_today {
                if cw > 4 && ch > 4 {
                    outline_rect(
                        s,
                        Rect { x: cx + 2, y: cy + 2, w: cw - 4, h: ch - 4 },
                        today_fill,
                        today_edge,
                    );
                }
                let bw = 26usize.min(cw.saturating_sub(8));
                let bh = 20usize.min(ch.saturating_sub(8));
                if bw >= 16 && bh >= 16 {
                    s.rect(cx + 6, cy + 5, bw, bh, today_badge);
                }
                s.text(cx + 10, cy + 7, dbuf.as_str(), text, cw.saturating_sub(12), font);
            } else {
                let fg = if cell.in_month { text } else { faint };
                s.text(cx + 10, cy + 7, dbuf.as_str(), fg, cw.saturating_sub(12), font);
            }
        }
    }
}
