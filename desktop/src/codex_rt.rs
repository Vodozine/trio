//! codex_rt — Stage 2 Desktop Reactive Runtime & Live Renderer for Trio Codex v1.
//!
//! Executes domain-blind Codex v1 fields directly on desktop (no app-specific nouns):
//! - Parsed ONCE in `CodexRuntime::new` into heap-owned `Vec<OwnedTriad>` (tiny stack footprint,
//!   fast 60 FPS settling/rendering, zero stack-overflow risk on Windows' 1 MB main thread stack).
//! - State cells (`cell`), wall `clock`, periodic `tick`
//! - Full reactive math/logic evaluator (`expr`) + formatted templates (`text`)
//! - Declarative transitions (`on ... [when ...] -> set ...`) with `strength` conflict resolution
//! - Live executable `result: [name] check <bool-expr>` invariants feeding the honesty strip
//! - Auto-layout (`none` / `row` / `col` / `grid`), dynamic `shape` bindings, 2D `surface` heatmap
//!   sampling, and interactive `button`, `slider`, `input`, and `pointer` controls on `pixels::Surface`.

use std::collections::HashMap;

use crate::codex::{self, AtomKind, CodexPlace, ProgressRing};
use crate::field::{self, Rgb, Shape, ShapeKind};
use crate::pixels::{Surface, GLYPH_H, GLYPH_W};

/// Live value held by a cell or computed triad.
#[derive(Clone, Debug, PartialEq)]
pub enum Val {
    Num(f64),
    Bool(bool),
    Text(String),
}

impl Val {
    pub fn as_num(&self) -> f64 {
        match self {
            Val::Num(n) => *n,
            Val::Bool(b) => if *b { 1.0 } else { 0.0 },
            Val::Text(s) => s.trim().parse::<f64>().unwrap_or(0.0),
        }
    }

    pub fn as_bool(&self) -> bool {
        match self {
            Val::Bool(b) => *b,
            Val::Num(n) => *n != 0.0 && !n.is_nan(),
            Val::Text(s) => !s.is_empty() && s != "false" && s != "0",
        }
    }

    pub fn as_text(&self) -> String {
        match self {
            Val::Text(s) => s.clone(),
            Val::Bool(b) => if *b { "true".into() } else { "false".into() },
            Val::Num(n) => {
                if (n - n.round()).abs() < 1e-9 && n.abs() < 1e15 {
                    format!("{}", n.round() as i64)
                } else {
                    let s = format!("{:.4}", n);
                    s.trim_end_matches('0').trim_end_matches('.').to_string()
                }
            }
        }
    }
}

/// Wall-clock + monotonic uptime snapshot passed into each settle/step.
#[derive(Clone, Copy, Debug)]
pub struct ClockSnapshot {
    pub year: i32,
    pub month: u8,
    pub day: u8,
    pub weekday: u8,
    pub hour: u8,
    pub min: u8,
    pub sec: u8,
    pub ms: u64,
}

impl Default for ClockSnapshot {
    fn default() -> Self {
        Self {
            year: 2026,
            month: 12,
            day: 17,
            weekday: 4,
            hour: 12,
            min: 0,
            sec: 0,
            ms: 0,
        }
    }
}

#[derive(Clone, Copy, Debug, Default)]
pub struct PointerState {
    pub x: f64,
    pub y: f64,
    pub down: bool,
    pub click: bool,
}

#[derive(Clone, Copy, Debug, Default)]
pub struct RectPx {
    pub x: usize,
    pub y: usize,
    pub w: usize,
    pub h: usize,
}

impl RectPx {
    pub fn contains(self, px: usize, py: usize) -> bool {
        px >= self.x && px < self.x + self.w && py >= self.y && py < self.y + self.h
    }
}

#[derive(Clone, Debug, PartialEq, Eq)]
enum OwnedPlace {
    Memory,
    Store,
    Field,
    Workspace,
    Inside(String),
    Border,
    Outside,
}

#[derive(Clone, Debug)]
struct OwnedTriad {
    name: String,
    place: OwnedPlace,
    atom: AtomKind,
    args: Vec<(String, String)>,
    check: Option<String>,
    strength: Option<u8>,
    ring: Option<ProgressRing<String>>,
}

impl ProgressRing<&str> {
    pub fn owned(self) -> ProgressRing<String> {
        ProgressRing {
            label: self.label.to_owned(),
            ink: self.ink,
            value: self.value.to_owned(),
            maximum: self.maximum.to_owned(),
        }
    }
}

impl OwnedTriad {
    fn arg(&self, key: &str) -> Option<&str> {
        self.args
            .iter()
            .find(|(k, _)| k.eq_ignore_ascii_case(key))
            .map(|(_, v)| v.as_str())
    }
}

/// Parse a Codex v1 field once into heap-owned triads on a dedicated small parse call
/// so `CodexField` never nests on the UI thread stack.
fn parse_owned(src: &str) -> (bool, String, Vec<OwnedTriad>) {
    let owned_src = src.replace("\r\n", "\n");
    // Run `codex::read` inside a dedicated 2 MB scoped thread so even debug builds never
    // pressure the caller's stack.
    std::thread::Builder::new()
        .name("codex-parse".into())
        .stack_size(2 * 1024 * 1024)
        .spawn(move || {
            own_field(&codex::read(&owned_src))
        })
        .expect("spawn codex-parse thread")
        .join()
        .expect("join codex-parse thread")
}

fn own_field(field: &codex::CodexField<'_>) -> (bool, String, Vec<OwnedTriad>) {
    let ok = field.ok();
    let mut conf = String::new();
    let _ = codex::write_confession(field, &mut conf);
    let mut triads = Vec::new();
    for t in field.triads() {
        if !t.held() {
            continue;
        }
        let Some(atom) = t.atom else {
            continue;
        };
        let place = match t.place {
            CodexPlace::Memory => OwnedPlace::Memory,
            CodexPlace::Store => OwnedPlace::Store,
            CodexPlace::Field => OwnedPlace::Field,
            CodexPlace::Workspace => OwnedPlace::Workspace,
            CodexPlace::Inside(p) => OwnedPlace::Inside(p.to_string()),
            CodexPlace::Border => OwnedPlace::Border,
            CodexPlace::Outside => OwnedPlace::Outside,
            CodexPlace::Unknown(_) => continue,
        };
        let args = t.args[..t.arg_count]
            .iter()
            .map(|a| (a.key.to_string(), a.val.to_string()))
            .collect();
        triads.push(OwnedTriad {
            name: t.name.to_string(),
            place,
            atom,
            args,
            check: t.check.map(|s| s.to_string()),
            strength: t.strength,
            ring: t.ring.map(ProgressRing::owned),
        });
    }
    (ok, conf, triads)
}

/// Owns a parsed Codex v1 field and its live reactive state.
pub struct CodexRuntime {
    triads: Vec<OwnedTriad>,
    pub cells: HashMap<String, Val>,
    pub values: HashMap<String, Val>,
    pub props: HashMap<String, Val>,
    pub tick_acc: HashMap<String, u64>,
    pub pointers: HashMap<String, PointerState>,
    pub rects: HashMap<String, RectPx>,
    pub focused_input: Option<String>,
    pub dragging_slider: Option<String>,
    pub audio_active: Vec<(String, f64, u8)>,
    pub broken_checks: Vec<(String, String)>,
    pub conflicts: Vec<String>,
    pub errors: Vec<(String, String)>,
    pub parse_ok: bool,
    pub parse_confession: String,
}

impl CodexRuntime {
    pub fn new(source: &str) -> Self {
        Self::from_owned(parse_owned(source))
    }

    pub fn from_parsed(field: &codex::CodexField<'_>) -> Self {
        Self::from_owned(own_field(field))
    }

    fn from_owned((parse_ok, parse_confession, triads): (bool, String, Vec<OwnedTriad>)) -> Self {
        let mut rt = Self {
            triads,
            cells: HashMap::new(),
            values: HashMap::new(),
            props: HashMap::new(),
            tick_acc: HashMap::new(),
            pointers: HashMap::new(),
            rects: HashMap::new(),
            focused_input: None,
            dragging_slider: None,
            audio_active: Vec::new(),
            broken_checks: Vec::new(),
            conflicts: Vec::new(),
            errors: Vec::new(),
            parse_ok,
            parse_confession,
        };
        rt.init_state();
        rt
    }

    fn init_state(&mut self) {
        let mut init_cells: Vec<(String, Val)> = Vec::new();
        let mut init_ticks: Vec<String> = Vec::new();
        let mut init_ptrs: Vec<String> = Vec::new();

        for t in &self.triads {
            match t.atom {
                AtomKind::Cell => {
                    let ty = t.arg("type").unwrap_or("num");
                    let init_s = t.arg("init").unwrap_or("");
                    let v = match ty {
                        "bool" => Val::Bool(init_s.eq_ignore_ascii_case("true") || init_s == "1"),
                        "text" => Val::Text(init_s.to_string()),
                        _ => Val::Num(init_s.parse::<f64>().unwrap_or(0.0)),
                    };
                    init_cells.push((t.name.clone(), v));
                }
                AtomKind::Tick => init_ticks.push(t.name.clone()),
                AtomKind::Pointer => init_ptrs.push(t.name.clone()),
                _ => {}
            }
        }
        for (n, v) in init_cells {
            self.cells.insert(n.clone(), v.clone());
            self.values.insert(n, v);
        }
        for n in init_ticks {
            self.tick_acc.insert(n.clone(), 0);
            self.props.insert(format!("{}.dt", n), Val::Num(0.0));
        }
        for n in init_ptrs {
            self.pointers.insert(n.clone(), PointerState::default());
            self.sync_pointer_props(&n, PointerState::default());
        }
        self.settle(ClockSnapshot::default());
    }

    fn sync_pointer_props(&mut self, name: &str, p: PointerState) {
        self.props.insert(format!("{}.x", name), Val::Num(p.x));
        self.props.insert(format!("{}.y", name), Val::Num(p.y));
        self.props.insert(format!("{}.down", name), Val::Bool(p.down));
        self.props.insert(format!("{}.click", name), Val::Bool(p.click));
    }

    pub fn get(&self, name: &str) -> Option<&Val> {
        self.values
            .get(name)
            .or_else(|| self.cells.get(name))
            .or_else(|| self.props.get(name))
    }

    pub fn set_cell(&mut self, name: &str, val: Val, clock: ClockSnapshot) {
        self.cells.insert(name.to_string(), val.clone());
        self.values.insert(name.to_string(), val);
        self.settle(clock);
    }

    /// Re-evaluate all reactive `clock`, `expr`, `text`, `audio`, and live `result: ... check ...` clauses.
    pub fn settle(&mut self, clock: ClockSnapshot) {
        for (k, v) in &self.cells {
            self.values.insert(k.clone(), v.clone());
        }

        // Publish clock props.
        let clock_names: Vec<String> = self
            .triads
            .iter()
            .filter(|t| t.atom == AtomKind::Clock)
            .map(|t| t.name.clone())
            .collect();
        for n in clock_names {
            self.props.insert(format!("{}.year", n), Val::Num(clock.year as f64));
            self.props.insert(format!("{}.month", n), Val::Num(clock.month as f64));
            self.props.insert(format!("{}.day", n), Val::Num(clock.day as f64));
            self.props.insert(format!("{}.weekday", n), Val::Num(clock.weekday as f64));
            self.props.insert(format!("{}.hour", n), Val::Num(clock.hour as f64));
            self.props.insert(format!("{}.min", n), Val::Num(clock.min as f64));
            self.props.insert(format!("{}.sec", n), Val::Num(clock.sec as f64));
            self.props.insert(format!("{}.ms", n), Val::Num(clock.ms as f64));
        }

        self.errors.clear();

        // Multi-pass settling so forward references converge cleanly.
        let triads_len = self.triads.len();
        for _pass in 0..16 {
            let mut changed = false;
            for i in 0..triads_len {
                match self.triads[i].atom {
                    AtomKind::Expr => {
                        let name = self.triads[i].name.clone();
                        if let Some(expr_str) = self.triads[i].arg("expr").map(|s| s.to_string()) {
                            if let Ok(v) = self.eval_expr_with(&expr_str, None) {
                                if self.values.get(&name) != Some(&v) {
                                    self.values.insert(name, v);
                                    changed = true;
                                }
                            }
                        }
                    }
                    AtomKind::Text => {
                        let name = self.triads[i].name.clone();
                        if let Some(tpl) = self.triads[i].arg("template").map(|s| s.to_string()) {
                            let v = Val::Text(self.eval_text(&tpl));
                            if self.values.get(&name) != Some(&v) {
                                self.values.insert(name, v);
                                changed = true;
                            }
                        }
                    }
                    _ => {}
                }
            }
            if !changed {
                break;
            }
        }

        // Collect any `expr` errors that remain after settling.
        let mut errs = Vec::new();
        for t in &self.triads {
            if t.atom == AtomKind::Expr {
                if let Some(expr_str) = t.arg("expr") {
                    if let Err(e) = self.eval_expr_with(expr_str, None) {
                        errs.push((t.name.clone(), e));
                    }
                }
            }
        }
        for item in &self.triads {
            if let Some(ring) = &item.ring {
                if let Err(why) = self.ring_fraction(ring) {
                    errs.push((item.name.clone(), why.into()));
                }
            }
        }
        self.errors = errs;

        // Audio border state.
        let mut audio = Vec::new();
        for t in &self.triads {
            if t.atom == AtomKind::Audio {
                let play = t
                    .arg("play")
                    .and_then(|e| self.eval_expr_with(e, None).ok())
                    .map(|v| v.as_bool())
                    .unwrap_or(false);
                if play {
                    let freq = t
                        .arg("freq")
                        .and_then(|e| self.eval_expr_with(e, None).ok())
                        .map(|v| v.as_num())
                        .unwrap_or(440.0);
                    let gain = t
                        .arg("gain")
                        .and_then(|e| e.parse::<u8>().ok())
                        .unwrap_or(50)
                        .min(100);
                    audio.push((t.name.clone(), freq, gain));
                }
            }
        }
        self.audio_active = audio;

        // Live executable `result: [name] check <bool-expr>` verification!
        let mut broken = Vec::new();
        for t in &self.triads {
            if let Some(ref chk) = t.check {
                match self.eval_expr_with(chk, None) {
                    Ok(v) if v.as_bool() => {}
                    Ok(_) => broken.push((t.name.clone(), format!("check failed: {}", chk))),
                    Err(e) => broken.push((t.name.clone(), format!("check error ({}): {}", e, chk))),
                }
            }
        }
        self.broken_checks = broken;
    }

    /// Fire a trigger (`[btn]`, `[tick]`, `[ptr.click]`, etc.) and apply matching `on` rules
    /// with deterministic `strength` conflict resolution.
    pub fn fire_trigger(&mut self, trigger: &str, clock: ClockSnapshot) {
        let trig_clean = trigger.trim().trim_start_matches('[').trim_end_matches(']');

        let mut writes: HashMap<String, (u8, Val, String)> = HashMap::new();
        let mut conflicts: Vec<String> = Vec::new();
        let mut rule_errs: Vec<(String, String)> = Vec::new();

        for t in &self.triads {
            if t.atom != AtomKind::On {
                continue;
            }
            let rule_trig = t
                .arg("trigger")
                .unwrap_or("")
                .trim()
                .trim_start_matches('[')
                .trim_end_matches(']');

            let matched = rule_trig.eq_ignore_ascii_case(trig_clean)
                || rule_trig
                    .strip_suffix(".pulse")
                    .map(|b| b.eq_ignore_ascii_case(trig_clean))
                    .unwrap_or(false)
                || trig_clean
                    .strip_suffix(".pulse")
                    .map(|b| b.eq_ignore_ascii_case(rule_trig))
                    .unwrap_or(false);
            if !matched {
                continue;
            }

            if let Some(when_expr) = t.arg("when") {
                match self.eval_expr_with(when_expr, None) {
                    Ok(v) if v.as_bool() => {}
                    Ok(_) => continue,
                    Err(e) => {
                        rule_errs.push((t.name.clone(), e));
                        continue;
                    }
                }
            }

            let strength = t.strength.unwrap_or(50);
            let effects = t.arg("effects").unwrap_or("");
            for eff in effects.split(';') {
                let e = eff.trim();
                if let Some(rest) = e.strip_prefix("set ") {
                    if let Some((lhs, rhs)) = rest.split_once('=') {
                        let cell_name = lhs
                            .trim()
                            .trim_start_matches('[')
                            .trim_end_matches(']');
                        match self.eval_expr_with(rhs.trim(), None) {
                            Ok(val) => {
                                if let Some((prev_str, prev_val, prev_rule)) = writes.get(cell_name) {
                                    if strength > *prev_str {
                                        writes.insert(
                                            cell_name.to_string(),
                                            (strength, val, t.name.clone()),
                                        );
                                    } else if strength == *prev_str && *prev_val != val {
                                        conflicts.push(format!(
                                            "conflict on [{}]: [{}] vs [{}] (equal strength {})",
                                            cell_name, prev_rule, t.name, strength
                                        ));
                                    }
                                } else {
                                    writes.insert(
                                        cell_name.to_string(),
                                        (strength, val, t.name.clone()),
                                    );
                                }
                            }
                            Err(err) => rule_errs.push((t.name.clone(), err)),
                        }
                    }
                }
            }
        }

        self.conflicts = conflicts;
        self.errors.extend(rule_errs);

        if !writes.is_empty() {
            for (cell, (_, val, _)) in writes {
                self.cells.insert(cell.clone(), val.clone());
                self.values.insert(cell, val);
            }
            self.settle(clock);
        }
    }

    /// Advance all active `tick` atoms by `dt_ms` milliseconds.
    pub fn step_ms(&mut self, dt_ms: u64, clock: ClockSnapshot) {
        if self.triads.iter().any(|item| item.atom == AtomKind::Clock) {
            self.settle(clock);
        }
        let mut to_fire: Vec<(String, f64)> = Vec::new();
        let tick_specs: Vec<(String, u64, Option<String>)> = self
            .triads
            .iter()
            .filter(|t| t.atom == AtomKind::Tick)
            .map(|t| {
                let period = t
                    .arg("ms")
                    .and_then(|m| m.parse::<u64>().ok())
                    .unwrap_or(1000)
                    .max(1);
                (t.name.clone(), period, t.arg("when").map(|s| s.to_string()))
            })
            .collect();

        for (name, period, when_opt) in tick_specs {
            let active = match when_opt {
                Some(ref w) => self
                    .eval_expr_with(w, None)
                    .map(|v| v.as_bool())
                    .unwrap_or(false),
                None => true,
            };
            if !active {
                continue;
            }
            let acc = self.tick_acc.entry(name.clone()).or_insert(0);
            *acc = acc.saturating_add(dt_ms);
            while *acc >= period {
                *acc -= period;
                to_fire.push((name.clone(), period as f64 / 1000.0));
            }
        }

        for (name, dt_sec) in to_fire {
            self.props.insert(format!("{}.dt", name), Val::Num(dt_sec));
            self.fire_trigger(&name, clock);
        }
    }

    /// Compute pixel layout rectangles for all visual triads inside `area`.
    pub fn layout(&mut self, area: (usize, usize, usize, usize)) {
        self.rects.clear();
        let root_rect = RectPx {
            x: area.0,
            y: area.1,
            w: area.2,
            h: area.3,
        };

        for t in &self.triads {
            if t.place == OwnedPlace::Workspace {
                let r = self.resolve_rect_in(t.arg("rect"), root_rect);
                self.rects.insert(t.name.clone(), r);
            }
        }

        for _depth in 0..8 {
            let mut progressed = false;
            let n = self.triads.len();
            for pi in 0..n {
                let p_name = &self.triads[pi].name;
                let Some(&parent_rect) = self.rects.get(p_name.as_str()) else {
                    continue;
                };
                let children: Vec<usize> = self
                    .triads
                    .iter()
                    .enumerate()
                    .filter(|(_, c)| {
                        matches!(&c.place, OwnedPlace::Inside(pn) if pn.eq_ignore_ascii_case(p_name))
                            && matches!(
                                c.atom,
                                AtomKind::Box
                                    | AtomKind::Label
                                    | AtomKind::Shape
                                    | AtomKind::Surface
                                    | AtomKind::Button
                                    | AtomKind::Input
                                    | AtomKind::Slider
                            )
                    })
                    .map(|(idx, _)| idx)
                    .collect();

                if children.is_empty() {
                    continue;
                }

                let layout_mode = self.triads[pi].arg("layout").unwrap_or("none");
                let gap_pct = self.triads[pi]
                    .arg("gap")
                    .and_then(|g| g.parse::<f64>().ok())
                    .unwrap_or(2.0);
                let title_pad = if self.triads[pi].arg("title").is_some() {
                    GLYPH_H + 6
                } else {
                    0
                };
                let inner = RectPx {
                    x: parent_rect.x + 4,
                    y: parent_rect.y + 4 + title_pad,
                    w: parent_rect.w.saturating_sub(8),
                    h: parent_rect.h.saturating_sub(8 + title_pad),
                };

                if layout_mode.eq_ignore_ascii_case("col") {
                    let gap_px = ((inner.h as f64) * gap_pct / 100.0).round() as usize;
                    let total_gap = gap_px * children.len().saturating_sub(1);
                    let avail_h = inner.h.saturating_sub(total_gap);

                    // Standalone controls (button/slider/input) without an explicit rect get a
                    // crisp fixed height (48 px) so they never balloon into half-screen billboards;
                    // flexible children share the remaining vertical space proportionally.
                    let mut fixed_h: Vec<Option<usize>> = Vec::with_capacity(children.len());
                    let mut weights: Vec<f64> = Vec::with_capacity(children.len());
                    let mut total_fixed = 0usize;
                    for &ci in &children {
                        let explicit = self.rect_span_y(self.triads[ci].arg("rect"));
                        let is_ctrl = matches!(
                            self.triads[ci].atom,
                            AtomKind::Button | AtomKind::Input | AtomKind::Slider
                        );
                        if is_ctrl && explicit.is_none() {
                            let h = 48usize.min(avail_h / children.len().max(1)).max(24);
                            fixed_h.push(Some(h));
                            weights.push(0.0);
                            total_fixed += h;
                        } else {
                            fixed_h.push(None);
                            let w = explicit.unwrap_or_else(|| match self.triads[ci].atom {
                                AtomKind::Label => 14.0,
                                AtomKind::Button | AtomKind::Input | AtomKind::Slider => 12.0,
                                _ => 28.0,
                            });
                            weights.push(w.max(4.0));
                        }
                    }
                    let flex_avail = avail_h.saturating_sub(total_fixed);
                    let sum_w: f64 = weights.iter().sum::<f64>().max(1.0);
                    let mut cur_y = inner.y;
                    for (k, &ci) in children.iter().enumerate() {
                        let ch = match fixed_h[k] {
                            Some(h) => h,
                            None => ((flex_avail as f64) * (weights[k] / sum_w)).round() as usize,
                        };
                        let r = RectPx {
                            x: inner.x,
                            y: cur_y,
                            w: inner.w,
                            h: ch.max(12).min((inner.y + inner.h).saturating_sub(cur_y)),
                        };
                        cur_y = (cur_y + r.h + gap_px).min(inner.y + inner.h);
                        let cname = self.triads[ci].name.clone();
                        if !self.rects.contains_key(&cname) {
                            self.rects.insert(cname, r);
                            progressed = true;
                        }
                    }
                } else if layout_mode.eq_ignore_ascii_case("row") {
                    let gap_px = ((inner.w as f64) * gap_pct / 100.0).round() as usize;
                    let total_gap = gap_px * children.len().saturating_sub(1);
                    let avail_w = inner.w.saturating_sub(total_gap);
                    let each_w = (avail_w / children.len().max(1)).max(16);
                    let mut cur_x = inner.x;
                    for &ci in &children {
                        let r = RectPx {
                            x: cur_x,
                            y: inner.y,
                            w: each_w.min((inner.x + inner.w).saturating_sub(cur_x)),
                            h: inner.h,
                        };
                        cur_x = (cur_x + r.w + gap_px).min(inner.x + inner.w);
                        let cname = self.triads[ci].name.clone();
                        if !self.rects.contains_key(&cname) {
                            self.rects.insert(cname, r);
                            progressed = true;
                        }
                    }
                } else if layout_mode.eq_ignore_ascii_case("grid") {
                    let cols = self.triads[pi]
                        .arg("cols")
                        .and_then(|c| c.parse::<usize>().ok())
                        .unwrap_or(2)
                        .max(1);
                    let rows = (children.len() + cols - 1) / cols;
                    let gap_px = ((inner.w as f64) * gap_pct / 100.0).round() as usize;
                    let cw = inner.w.saturating_sub(gap_px * cols.saturating_sub(1)) / cols;
                    let ch = inner.h.saturating_sub(gap_px * rows.saturating_sub(1)) / rows.max(1);
                    for (k, &ci) in children.iter().enumerate() {
                        let c = k % cols;
                        let r_idx = k / cols;
                        let r = RectPx {
                            x: inner.x + c * (cw + gap_px),
                            y: inner.y + r_idx * (ch + gap_px),
                            w: cw,
                            h: ch,
                        };
                        let cname = self.triads[ci].name.clone();
                        if !self.rects.contains_key(&cname) {
                            self.rects.insert(cname, r);
                            progressed = true;
                        }
                    }
                } else {
                    for &ci in &children {
                        let cname = self.triads[ci].name.clone();
                        if !self.rects.contains_key(&cname) {
                            let r = self.resolve_rect_in(self.triads[ci].arg("rect"), parent_rect);
                            self.rects.insert(cname, r);
                            progressed = true;
                        }
                    }
                }
            }
            if !progressed {
                break;
            }
        }
    }

    fn rect_span_y(&self, rect_arg: Option<&str>) -> Option<f64> {
        let s = rect_arg?;
        let (a, b) = s.split_once("..")?;
        let y1 = self.eval_coord_token(a.split(',').nth(1)?)?;
        let y2 = self.eval_coord_token(b.split(',').nth(1)?)?;
        let span = (y2 - y1).abs();
        if span > 0.5 { Some(span) } else { None }
    }

    fn resolve_rect_in(&self, rect_arg: Option<&str>, parent: RectPx) -> RectPx {
        let Some(s) = rect_arg else {
            return parent;
        };
        let Some((a, b)) = s.split_once("..") else {
            return parent;
        };
        let mut pa = a.split(',');
        let mut pb = b.split(',');
        let x1 = pa.next().and_then(|t| self.eval_coord_token(t)).unwrap_or(0.0).clamp(0.0, 100.0);
        let y1 = pa.next().and_then(|t| self.eval_coord_token(t)).unwrap_or(0.0).clamp(0.0, 100.0);
        let x2 = pb.next().and_then(|t| self.eval_coord_token(t)).unwrap_or(100.0).clamp(0.0, 100.0);
        let y2 = pb.next().and_then(|t| self.eval_coord_token(t)).unwrap_or(100.0).clamp(0.0, 100.0);
        let (lx, rx) = if x1 <= x2 { (x1, x2) } else { (x2, x1) };
        let (ty, by) = if y1 <= y2 { (y1, y2) } else { (y2, y1) };
        RectPx {
            x: parent.x + ((parent.w as f64) * lx / 100.0).round() as usize,
            y: parent.y + ((parent.h as f64) * ty / 100.0).round() as usize,
            w: ((parent.w as f64) * (rx - lx) / 100.0).round() as usize,
            h: ((parent.h as f64) * (by - ty) / 100.0).round() as usize,
        }
    }

    fn eval_coord_token(&self, tok: &str) -> Option<f64> {
        let t = tok.trim();
        if let Some(inner) = t.strip_prefix('[').and_then(|x| x.strip_suffix(']')) {
            self.get(inner).map(|v| v.as_num())
        } else {
            t.parse::<f64>().ok()
        }
    }

    /// Handle pointer press/move/release in screen coordinates.
    pub fn pointer_event(
        &mut self,
        px: usize,
        py: usize,
        down: bool,
        just_pressed: bool,
        clock: ClockSnapshot,
    ) {
        if !down {
            self.dragging_slider = None;
        }

        let mut ptr_updates: Vec<(String, PointerState, bool)> = Vec::new();
        for t in &self.triads {
            if t.atom != AtomKind::Pointer {
                continue;
            }
            let target_box = t
                .arg("in")
                .unwrap_or("")
                .trim_start_matches('[')
                .trim_end_matches(']');
            if let Some(&r) = self.rects.get(target_box) {
                if r.w > 0 && r.h > 0 {
                    let inside = r.contains(px, py);
                    let nx = if inside {
                        (px - r.x) as f64 / r.w as f64 * 100.0
                    } else {
                        self.pointers.get(&t.name).map(|p| p.x).unwrap_or(50.0)
                    };
                    let ny = if inside {
                        (py - r.y) as f64 / r.h as f64 * 100.0
                    } else {
                        self.pointers.get(&t.name).map(|p| p.y).unwrap_or(50.0)
                    };
                    let clicked = just_pressed && inside;
                    let ps = PointerState {
                        x: nx,
                        y: ny,
                        down: down && inside,
                        click: clicked,
                    };
                    ptr_updates.push((t.name.clone(), ps, clicked));
                }
            }
        }

        let mut click_triggers: Vec<String> = Vec::new();
        for (name, ps, clicked) in ptr_updates {
            self.pointers.insert(name.clone(), ps);
            self.sync_pointer_props(&name, ps);
            if clicked {
                click_triggers.push(format!("{}.click", name));
            }
        }

        let mut btn_triggers: Vec<String> = Vec::new();
        let mut slider_update: Option<(String, f64)> = None;
        let mut new_drag: Option<String> = None;

        if just_pressed {
            self.focused_input = None;
        }

        for t in &self.triads {
            let Some(&r) = self.rects.get(&t.name) else {
                continue;
            };
            match t.atom {
                AtomKind::Button if just_pressed && r.contains(px, py) => {
                    btn_triggers.push(t.name.clone());
                }
                AtomKind::Input if just_pressed && r.contains(px, py) => {
                    self.focused_input = Some(t.name.clone());
                }
                AtomKind::Slider => {
                    let hit = just_pressed && r.contains(px, py);
                    let dragging = down
                        && self
                            .dragging_slider
                            .as_deref()
                            .map(|d| d == t.name)
                            .unwrap_or(false);
                    if hit {
                        new_drag = Some(t.name.clone());
                    }
                    if (hit || dragging) && r.w > 0 {
                        let min_v = t.arg("min").and_then(|v| v.parse::<f64>().ok()).unwrap_or(0.0);
                        let max_v = t.arg("max").and_then(|v| v.parse::<f64>().ok()).unwrap_or(100.0);
                        let step = t.arg("step").and_then(|v| v.parse::<f64>().ok()).unwrap_or(1.0);
                        let frac = ((px.saturating_sub(r.x)) as f64 / r.w as f64).clamp(0.0, 1.0);
                        let mut val = min_v + frac * (max_v - min_v);
                        if step > 0.0 {
                            val = (val / step).round() * step;
                        }
                        val = val.clamp(min_v.min(max_v), min_v.max(max_v));
                        let cell = t
                            .arg("bind")
                            .unwrap_or("")
                            .trim_start_matches('[')
                            .trim_end_matches(']');
                        if !cell.is_empty() {
                            slider_update = Some((cell.to_string(), val));
                        }
                    }
                }
                _ => {}
            }
        }
        if let Some(d) = new_drag {
            self.dragging_slider = Some(d);
        }

        if let Some((cell, val)) = slider_update {
            self.set_cell(&cell, Val::Num(val), clock);
        }
        for trig in btn_triggers {
            self.fire_trigger(&trig, clock);
        }
        for trig in click_triggers {
            self.fire_trigger(&trig, clock);
        }
    }

    /// Handle a key press (`"space"`, `"r"`, `"enter"`, `"backspace"`, or printable char).
    pub fn key_event(&mut self, key_name: &str, ch: Option<char>, clock: ClockSnapshot) {
        if let Some(inp_name) = self.focused_input.clone() {
            let cell_name = self
                .triads
                .iter()
                .find(|t| t.name == inp_name)
                .and_then(|t| t.arg("bind"))
                .map(|b| b.trim_start_matches('[').trim_end_matches(']').to_string())
                .unwrap_or_default();
            if !cell_name.is_empty() {
                if key_name.eq_ignore_ascii_case("enter") {
                    self.fire_trigger(&inp_name, clock);
                    return;
                }
                let mut cur = self
                    .cells
                    .get(&cell_name)
                    .map(|v| v.as_text())
                    .unwrap_or_default();
                let is_num = matches!(self.cells.get(&cell_name), Some(Val::Num(_)));
                if key_name.eq_ignore_ascii_case("backspace") {
                    cur.pop();
                } else if let Some(c) = ch {
                    if !is_num || c.is_ascii_digit() || c == '.' || c == '-' {
                        cur.push(c);
                    }
                }
                let next = if is_num {
                    Val::Num(cur.parse::<f64>().unwrap_or(0.0))
                } else {
                    Val::Text(cur)
                };
                self.set_cell(&cell_name, next, clock);
                return;
            }
        }

        let triggers: Vec<String> = self
            .triads
            .iter()
            .filter(|t| {
                t.atom == AtomKind::Button
                    && t.arg("key")
                        .map(|k| k.eq_ignore_ascii_case(key_name))
                        .unwrap_or(false)
            })
            .map(|t| t.name.clone())
            .collect();
        for trig in triggers {
            self.fire_trigger(&trig, clock);
        }
    }

    pub fn visual_context(&self) -> String {
        let mut context = String::new();
        for item in &self.triads {
            let name = &item.name;
            match item.atom {
                AtomKind::Label => context.push_str(&format!("label [{name}] displays {}\n", item.arg("value").unwrap_or(""))),
                AtomKind::Cell if item.arg("type").unwrap_or("num") == "num" => {
                    context.push_str(&format!("number [{name}] starts at {}\n", item.arg("init").unwrap_or("0")));
                }
                AtomKind::Expr if matches!(self.get(name), Some(Val::Num(_))) => {
                    context.push_str(&format!("number [{name}] = {}\n", item.arg("expr").unwrap_or("")));
                }
                AtomKind::Text => context.push_str(&format!("text [{name}] = {}\n", item.arg("template").unwrap_or(""))),
                AtomKind::Slider => context.push_str(&format!(
                    "range {}: {} to {}\n",
                    item.arg("bind").unwrap_or(""),
                    item.arg("min").unwrap_or("0"),
                    item.arg("max").unwrap_or("100"),
                )),
                _ => {}
            }
        }
        context
    }

    fn ring_fraction(&self, ring: &ProgressRing<String>) -> Result<f64, &'static str> {
        let number = |token: &str| {
            let value = match token.strip_prefix('[').and_then(|name| name.strip_suffix(']')) {
                Some(name) => match self.get(name) {
                    Some(Val::Num(value)) => Some(*value),
                    _ => None,
                },
                None => token.parse::<f64>().ok(),
            };
            value.filter(|value| value.is_finite()).ok_or("ring needs finite numeric values")
        };
        let maximum = number(&ring.maximum)?;
        if maximum <= 0.0 {
            return Err("ring maximum must be positive");
        }
        Ok((number(&ring.value)? / maximum).clamp(0.0, 1.0))
    }

    pub fn replace_ring(
        &mut self,
        label: &str,
        ring: Option<ProgressRing<String>>,
    ) -> Result<Option<ProgressRing<String>>, &'static str> {
        let target = self.triads.iter().position(|item| item.atom == AtomKind::Label && item.name == label)
            .ok_or("ring target must name a label")?;
        if let Some(spec) = &ring {
            if spec.label != label {
                return Err("ring target does not match the label");
            }
            self.ring_fraction(spec)?;
            let rect = self.rects.get(label).ok_or("ring target has no layout")?;
            ring_scale(*rect, &self.label_text(&self.triads[target]))?;
        }
        self.errors.retain(|(name, _)| name != label);
        Ok(std::mem::replace(&mut self.triads[target].ring, ring))
    }

    fn label_text(&self, item: &OwnedTriad) -> String {
        match item.arg("value") {
            Some(value) if value.starts_with('[') && value.ends_with(']') => {
                self.get(&value[1..value.len() - 1]).map(Val::as_text).unwrap_or_default()
            }
            Some(value) => value.to_string(),
            None => String::new(),
        }
    }

    /// Paint the live Codex v1 field onto `surface` plus a live honesty strip if anything is broken.
    pub fn paint(
        &mut self,
        surface: &mut Surface<'_>,
        area: (usize, usize, usize, usize),
        font: &[u8; 4096],
    ) {
        let has_strip = !self.parse_ok
            || !self.broken_checks.is_empty()
            || !self.conflicts.is_empty()
            || !self.errors.is_empty();
        let strip_h = if has_strip { GLYPH_H + 10 } else { 0 };
        let stage = (area.0, area.1, area.2, area.3.saturating_sub(strip_h));
        self.layout(stage);

        let bg = surface.rgb(18, 20, 26);
        surface.rect(area.0, area.1, area.2, area.3, bg);

        let mut layout_error = None;
        for t in &self.triads {
            let Some(&r) = self.rects.get(&t.name) else {
                continue;
            };
            if r.w == 0 || r.h == 0 {
                continue;
            }
            match t.atom {
                AtomKind::Box => {
                    if let Some(fill) = t.arg("fill").and_then(field::ink) {
                        let c = surface.rgb(fill.0, fill.1, fill.2);
                        surface.rect(r.x, r.y, r.w, r.h, c);
                    }
                    if let Some(border) = t.arg("border").and_then(field::ink) {
                        let c = surface.rgb(border.0, border.1, border.2);
                        draw_border(surface, r, c);
                    }
                    if let Some(title) = t.arg("title") {
                        let fg = surface.rgb(210, 215, 225);
                        surface.text(r.x + 6, r.y + 3, title, fg, r.w.saturating_sub(12), font);
                    }
                }
                AtomKind::Label => {
                    let text = self.label_text(t);
                    let ink = t.arg("ink").and_then(field::ink).unwrap_or(Rgb(255, 255, 255));
                    let fg = surface.rgb(ink.0, ink.1, ink.2);
                    let req_scale = t
                        .arg("size")
                        .and_then(|s| s.parse::<usize>().ok())
                        .unwrap_or(2)
                        .clamp(1, 8);
                    let max_h_scale = (r.h / GLYPH_H).max(1);
                    let max_w_scale = if text.is_empty() {
                        req_scale
                    } else {
                        (r.w / (text.len() * GLYPH_W).max(1)).max(1)
                    };
                    let mut scale = req_scale.min(max_h_scale).min(max_w_scale).max(1);
                    if let Some(ring) = &t.ring {
                        match (ring_scale(r, &text), self.ring_fraction(ring)) {
                            (Ok(limit), Ok(fraction)) => {
                                scale = scale.min(limit);
                                paint_ring(surface, r, ring.ink, fraction);
                            }
                            (Err(why), _) | (_, Err(why)) => {
                                layout_error = Some(format!("[{}]: {}", t.name, why));
                            }
                        }
                    }
                    let tw = text.len() * GLYPH_W * scale;
                    let th = GLYPH_H * scale;
                    let align = if t.ring.is_some() { "center" } else { t.arg("align").unwrap_or("left") };
                    let tx = match align {
                        "center" => r.x + r.w.saturating_sub(tw) / 2,
                        "right" => r.x + r.w.saturating_sub(tw),
                        _ => r.x + 4,
                    };
                    let ty = r.y + r.h.saturating_sub(th) / 2;
                    if scale == 1 {
                        surface.text(tx, ty, &text, fg, r.w.saturating_sub(4), font);
                    } else {
                        surface.scaled_text(tx, ty, &text, scale, fg, font);
                    }
                }
                AtomKind::Shape => {
                    self.paint_shape_triad(surface, t, r);
                }
                AtomKind::Surface => {
                    self.paint_surface_triad(surface, t, r);
                }
                AtomKind::Button => {
                    let fill = surface.rgb(44, 54, 72);
                    let edge = surface.rgb(79, 209, 197);
                    let fg = surface.rgb(245, 248, 255);
                    surface.rect(r.x, r.y, r.w, r.h, fill);
                    draw_border(surface, r, edge);
                    let lbl = t.arg("label").unwrap_or(&t.name);
                    let tw = lbl.len() * GLYPH_W;
                    let tx = r.x + r.w.saturating_sub(tw) / 2;
                    let ty = r.y + r.h.saturating_sub(GLYPH_H) / 2;
                    surface.text(tx, ty, lbl, fg, r.w.saturating_sub(8), font);
                }
                AtomKind::Slider => {
                    let min_v = t.arg("min").and_then(|v| v.parse::<f64>().ok()).unwrap_or(0.0);
                    let max_v = t.arg("max").and_then(|v| v.parse::<f64>().ok()).unwrap_or(100.0);
                    let cell = t
                        .arg("bind")
                        .unwrap_or("")
                        .trim_start_matches('[')
                        .trim_end_matches(']');
                    let cur = self.get(cell).map(|v| v.as_num()).unwrap_or(min_v);
                    let frac = if (max_v - min_v).abs() > 1e-9 {
                        ((cur - min_v) / (max_v - min_v)).clamp(0.0, 1.0)
                    } else {
                        0.0
                    };
                    let track_c = surface.rgb(42, 46, 56);
                    let fill_c = surface.rgb(79, 209, 197);
                    let fg = surface.rgb(240, 244, 250);
                    surface.rect(r.x, r.y, r.w, r.h, track_c);
                    let fw = ((r.w as f64) * frac).round() as usize;
                    surface.rect(r.x, r.y, fw, r.h, fill_c);
                    draw_border(surface, r, surface.rgb(100, 110, 125));
                    let lbl = format!("{}: {}", t.arg("label").unwrap_or(cell), Val::Num(cur).as_text());
                    let ty = r.y + r.h.saturating_sub(GLYPH_H) / 2;
                    surface.text(r.x + 6, ty, &lbl, fg, r.w.saturating_sub(12), font);
                }
                AtomKind::Input => {
                    let focused = self.focused_input.as_deref() == Some(t.name.as_str());
                    let cell = t
                        .arg("bind")
                        .unwrap_or("")
                        .trim_start_matches('[')
                        .trim_end_matches(']');
                    let val_s = self.get(cell).map(|v| v.as_text()).unwrap_or_default();
                    let show = if val_s.is_empty() {
                        t.arg("placeholder").unwrap_or("")
                    } else {
                        val_s.as_str()
                    };
                    surface.rect(r.x, r.y, r.w, r.h, surface.rgb(24, 28, 36));
                    let edge = if focused {
                        surface.rgb(232, 180, 74)
                    } else {
                        surface.rgb(110, 115, 130)
                    };
                    draw_border(surface, r, edge);
                    let fg = if val_s.is_empty() {
                        surface.rgb(130, 136, 150)
                    } else {
                        surface.rgb(255, 255, 255)
                    };
                    let ty = r.y + r.h.saturating_sub(GLYPH_H) / 2;
                    surface.text(r.x + 6, ty, show, fg, r.w.saturating_sub(12), font);
                }
                _ => {}
            }
        }

        if has_strip || layout_error.is_some() {
            let strip_h = GLYPH_H + 10;
            let sy = area.1 + area.3.saturating_sub(strip_h);
            surface.rect(area.0, sy, area.2, strip_h, surface.rgb(120, 32, 32));
            let msg = if let Some((name, why)) = self.broken_checks.first() {
                format!("HONESTY BROKEN [{}]: {}", name, why)
            } else if let Some(c) = self.conflicts.first() {
                format!("HONESTY CONFLICT: {}", c)
            } else if let Some((name, err)) = self.errors.first() {
                format!("HONESTY ERROR [{}]: {}", name, err)
            } else if let Some(message) = layout_error {
                message
            } else {
                self.parse_confession
                    .lines()
                    .find(|line| line.trim_start().starts_with("refused "))
                    .or_else(|| self.parse_confession.lines().next())
                    .unwrap_or("codex field refused")
                    .to_string()
            };
            let fg = surface.rgb(255, 245, 235);
            surface.text(area.0 + 8, sy + 5, &msg, fg, area.2.saturating_sub(16), font);
        }
    }

    fn paint_shape_triad(&self, surface: &mut Surface<'_>, t: &OwnedTriad, r: RectPx) {
        let kind = t.arg("kind").unwrap_or("tile");
        let ink = t.arg("ink").and_then(field::ink).unwrap_or(Rgb(255, 255, 255));
        let col = surface.rgb(ink.0, ink.1, ink.2);
        let parent = match &t.place {
            OwnedPlace::Inside(pn) => self.rects.get(pn.as_str()).copied().unwrap_or(r),
            _ => r,
        };
        let side = parent.w.min(parent.h).max(1);

        match kind {
            "tile" | "bar" => surface.rect(r.x, r.y, r.w, r.h, col),
            "disc" => {
                let (cx, cy) = self.resolve_at_pct(t.arg("at")).unwrap_or((50.0, 50.0));
                let d = t.arg("d").and_then(|v| self.eval_coord_token(v)).unwrap_or(10.0);
                let px_cx = parent.x + ((parent.w as f64) * cx / 100.0).round() as usize;
                let px_cy = parent.y + ((parent.h as f64) * cy / 100.0).round() as usize;
                let rad = (((side as f64) * d / 200.0).round() as isize).max(2);
                let shape = Shape {
                    color: ink,
                    kind: ShapeKind::Disc {
                        cx: 50_000,
                        cy: 50_000,
                        d: 96_000,
                    },
                };
                let box_side = (rad * 2) as usize;
                let ox = px_cx.saturating_sub(rad as usize);
                let oy = px_cy.saturating_sub(rad as usize);
                surface.paint_shape(shape, ox, oy, box_side);
            }
            "crosshair" => {
                let (cx, cy) = self.resolve_at_pct(t.arg("at")).unwrap_or((50.0, 50.0));
                let d = t.arg("d").and_then(|v| self.eval_coord_token(v)).unwrap_or(6.0);
                let px_cx = parent.x + ((parent.w as f64) * cx / 100.0).round() as usize;
                let px_cy = parent.y + ((parent.h as f64) * cy / 100.0).round() as usize;
                let arm = (((side as f64) * d / 200.0).round() as usize).max(4);
                surface.rect(px_cx.saturating_sub(arm), px_cy.saturating_sub(1), arm * 2 + 1, 2, col);
                surface.rect(px_cx.saturating_sub(1), px_cy.saturating_sub(arm), 2, arm * 2 + 1, col);
            }
            "line" => {
                let (x1, y1) = self.resolve_at_pct(t.arg("at")).unwrap_or((0.0, 0.0));
                let (x2, y2) = self.resolve_at_pct(t.arg("to")).unwrap_or((100.0, 100.0));
                let px1 = parent.x + ((parent.w as f64) * x1 / 100.0).round() as usize;
                let py1 = parent.y + ((parent.h as f64) * y1 / 100.0).round() as usize;
                let px2 = parent.x + ((parent.w as f64) * x2 / 100.0).round() as usize;
                let py2 = parent.y + ((parent.h as f64) * y2 / 100.0).round() as usize;
                let steps = px1.abs_diff(px2).max(py1.abs_diff(py2)).max(1);
                for s in 0..=steps {
                    let lx = px1 as f64 + (px2 as f64 - px1 as f64) * (s as f64 / steps as f64);
                    let ly = py1 as f64 + (py2 as f64 - py1 as f64) * (s as f64 / steps as f64);
                    surface.rect(
                        (lx.round() as usize).saturating_sub(1),
                        (ly.round() as usize).saturating_sub(1),
                        3,
                        3,
                        col,
                    );
                }
            }
            _ => surface.rect(r.x, r.y, r.w, r.h, col),
        }
    }

    fn paint_surface_triad(&self, surface: &mut Surface<'_>, t: &OwnedTriad, r: RectPx) {
        let Some(sample_ref) = t.arg("sample") else {
            return;
        };
        let target_name = sample_ref.trim_start_matches('[').trim_end_matches(']');
        let Some(expr_str) = self
            .triads
            .iter()
            .find(|tr| tr.name.eq_ignore_ascii_case(target_name))
            .and_then(|tr| tr.arg("expr"))
        else {
            return;
        };
        let Some((x_var, x0, x1)) = t.arg("x").and_then(parse_axis) else {
            return;
        };
        let Some((y_var, y0, y1)) = t.arg("y").and_then(parse_axis) else {
            return;
        };
        let stops = parse_stops(t.arg("stops").unwrap_or("0.5:blue,teal"));

        let step = 4usize;
        let mut overrides = HashMap::new();
        let mut py = 0usize;
        while py < r.h {
            let yf = (py as f64 + 0.5 * step as f64) / r.h as f64;
            let yv = y0 + (y1 - y0) * yf;
            overrides.insert(y_var.to_string(), Val::Num(yv));
            let mut px = 0usize;
            while px < r.w {
                let xf = (px as f64 + 0.5 * step as f64) / r.w as f64;
                let xv = x0 + (x1 - x0) * xf;
                overrides.insert(x_var.to_string(), Val::Num(xv));
                let v = self
                    .eval_expr_with(expr_str, Some(&overrides))
                    .map(|val| val.as_num())
                    .unwrap_or(0.0);
                let rgb = pick_stop(v, &stops);
                let c = surface.rgb(rgb.0, rgb.1, rgb.2);
                surface.rect(r.x + px, r.y + py, step.min(r.w - px), step.min(r.h - py), c);
                px += step;
            }
            py += step;
        }
    }

    fn resolve_at_pct(&self, at_arg: Option<&str>) -> Option<(f64, f64)> {
        let (a, b) = at_arg?.split_once(',')?;
        Some((
            self.eval_coord_token(a)?.clamp(0.0, 100.0),
            self.eval_coord_token(b)?.clamp(0.0, 100.0),
        ))
    }

    /// Evaluate a Codex v1 `text` template (`"[mm:02]:[ss:02]"`, `"Tip: [tipAmt:.2]"`).
    pub fn eval_text(&self, template: &str) -> String {
        let mut out = String::with_capacity(template.len() + 16);
        let bytes = template.as_bytes();
        let mut i = 0;
        while i < bytes.len() {
            if bytes[i] == b'[' {
                if let Some(rel_end) = template[i + 1..].find(']') {
                    let inner = &template[i + 1..i + 1 + rel_end];
                    let (name, fmt) = match inner.split_once(':') {
                        Some((n, f)) => (n, Some(f)),
                        None => (inner, None),
                    };
                    if let Some(val) = self.get(name) {
                        match fmt {
                            Some(f) if f.starts_with('.') => {
                                let prec = f[1..].parse::<usize>().unwrap_or(2).min(6);
                                out.push_str(&format!("{:.*}", prec, val.as_num()));
                            }
                            Some(f) if f.starts_with('0') => {
                                let width = f.parse::<usize>().unwrap_or(2).min(12);
                                out.push_str(&format!("{:0width$}", val.as_num().round() as i64, width = width));
                            }
                            _ => out.push_str(&val.as_text()),
                        }
                    } else {
                        out.push('?');
                    }
                    i += rel_end + 2;
                    continue;
                }
            }
            out.push(bytes[i] as char);
            i += 1;
        }
        out
    }

    /// Evaluate a Codex v1 expression string with optional temporary variable overrides.
    pub fn eval_expr_with(
        &self,
        expr: &str,
        overrides: Option<&HashMap<String, Val>>,
    ) -> Result<Val, String> {
        let mut p = ExprParser::new(expr, self, overrides);
        let v = p.parse_or()?;
        p.skip_ws();
        if !p.eof() {
            return Err(format!("unexpected token '{}'", &p.src[p.pos..]));
        }
        Ok(v)
    }
}

fn draw_border(surface: &mut Surface<'_>, r: RectPx, c: u32) {
    if r.w < 2 || r.h < 2 {
        return;
    }
    surface.rect(r.x, r.y, r.w, 1, c);
    surface.rect(r.x, r.y + r.h - 1, r.w, 1, c);
    surface.rect(r.x, r.y, 1, r.h, c);
    surface.rect(r.x + r.w - 1, r.y, 1, r.h, c);
}

pub(super) fn parse_axis(s: &str) -> Option<(&str, f64, f64)> {
    let (var_part, range_part) = s.split_once(':')?;
    let var = var_part.trim().trim_start_matches('[').trim_end_matches(']');
    let (a, b) = range_part.split_once("..")?;
    Some((var, a.trim().parse().ok()?, b.trim().parse().ok()?))
}

fn parse_stops(s: &str) -> Vec<(Option<f64>, Rgb)> {
    let mut out = Vec::new();
    for item in s.split(',') {
        let it = item.trim();
        if let Some((thresh, ink_name)) = it.split_once(':') {
            if let (Ok(t), Some(rgb)) = (thresh.trim().parse::<f64>(), field::ink(ink_name.trim())) {
                out.push((Some(t), rgb));
            }
        } else if let Some(rgb) = field::ink(it) {
            out.push((None, rgb));
        }
    }
    out
}

fn pick_stop(v: f64, stops: &[(Option<f64>, Rgb)]) -> Rgb {
    for (thresh, rgb) in stops {
        match thresh {
            Some(t) if v < *t => return *rgb,
            None => return *rgb,
            _ => {}
        }
    }
    stops.last().map(|(_, rgb)| *rgb).unwrap_or(Rgb(120, 120, 130))
}

// ---------------------------------------------------------------------------
// Recursive-descent expression parser (pure, zero unsafe)
// ---------------------------------------------------------------------------

struct ExprParser<'a> {
    src: &'a str,
    bytes: &'a [u8],
    pos: usize,
    rt: &'a CodexRuntime,
    overrides: Option<&'a HashMap<String, Val>>,
}

impl<'a> ExprParser<'a> {
    fn new(
        src: &'a str,
        rt: &'a CodexRuntime,
        overrides: Option<&'a HashMap<String, Val>>,
    ) -> Self {
        Self {
            src,
            bytes: src.as_bytes(),
            pos: 0,
            rt,
            overrides,
        }
    }

    fn eof(&self) -> bool {
        self.pos >= self.bytes.len()
    }

    fn skip_ws(&mut self) {
        while self.pos < self.bytes.len() && self.bytes[self.pos].is_ascii_whitespace() {
            self.pos += 1;
        }
    }

    fn peek(&self) -> Option<u8> {
        self.bytes.get(self.pos).copied()
    }

    fn eat_str(&mut self, s: &str) -> bool {
        self.skip_ws();
        if self.src[self.pos..].starts_with(s) {
            self.pos += s.len();
            true
        } else {
            false
        }
    }

    fn eat_kw(&mut self, kw: &str) -> bool {
        self.skip_ws();
        let rest = &self.src[self.pos..];
        if rest.len() >= kw.len() && rest[..kw.len()].eq_ignore_ascii_case(kw) {
            let after = rest.as_bytes().get(kw.len()).copied();
            if after.map(|b| !b.is_ascii_alphanumeric() && b != b'_').unwrap_or(true) {
                self.pos += kw.len();
                return true;
            }
        }
        false
    }

    fn parse_or(&mut self) -> Result<Val, String> {
        let mut v = self.parse_and()?;
        while self.eat_kw("or") {
            let rhs = self.parse_and()?;
            v = Val::Bool(v.as_bool() || rhs.as_bool());
        }
        Ok(v)
    }

    fn parse_and(&mut self) -> Result<Val, String> {
        let mut v = self.parse_cmp()?;
        while self.eat_kw("and") {
            let rhs = self.parse_cmp()?;
            v = Val::Bool(v.as_bool() && rhs.as_bool());
        }
        Ok(v)
    }

    fn parse_cmp(&mut self) -> Result<Val, String> {
        let lhs = self.parse_add()?;
        self.skip_ws();
        let op = if self.eat_str("==") {
            Some("==")
        } else if self.eat_str("!=") {
            Some("!=")
        } else if self.eat_str("<=") {
            Some("<=")
        } else if self.eat_str(">=") {
            Some(">=")
        } else if self.eat_str("<") {
            Some("<")
        } else if self.eat_str(">") {
            Some(">")
        } else {
            None
        };
        let Some(op) = op else {
            return Ok(lhs);
        };
        let rhs = self.parse_add()?;
        let res = match (&lhs, &rhs) {
            (Val::Text(a), Val::Text(b)) => match op {
                "==" => a == b,
                "!=" => a != b,
                "<" => a < b,
                "<=" => a <= b,
                ">" => a > b,
                ">=" => a >= b,
                _ => false,
            },
            _ => {
                let (a, b) = (lhs.as_num(), rhs.as_num());
                match op {
                    "==" => (a - b).abs() < 1e-9,
                    "!=" => (a - b).abs() >= 1e-9,
                    "<" => a < b,
                    "<=" => a <= b,
                    ">" => a > b,
                    ">=" => a >= b,
                    _ => false,
                }
            }
        };
        Ok(Val::Bool(res))
    }

    fn parse_add(&mut self) -> Result<Val, String> {
        let mut v = self.parse_mul()?;
        loop {
            if self.eat_str("+") {
                let rhs = self.parse_mul()?;
                v = Val::Num(v.as_num() + rhs.as_num());
            } else if self.eat_str("-") {
                let rhs = self.parse_mul()?;
                v = Val::Num(v.as_num() - rhs.as_num());
            } else {
                break;
            }
        }
        Ok(v)
    }

    fn parse_mul(&mut self) -> Result<Val, String> {
        let mut v = self.parse_pow()?;
        loop {
            if self.eat_str("*") {
                let rhs = self.parse_pow()?;
                v = Val::Num(v.as_num() * rhs.as_num());
            } else if self.eat_str("/") {
                let rhs = self.parse_pow()?;
                let d = rhs.as_num();
                if d.abs() < 1e-12 {
                    return Err("division by zero".into());
                }
                v = Val::Num(v.as_num() / d);
            } else if self.eat_str("%") {
                let rhs = self.parse_pow()?;
                let d = rhs.as_num();
                if d.abs() < 1e-12 {
                    return Err("modulo by zero".into());
                }
                v = Val::Num(v.as_num() % d);
            } else {
                break;
            }
        }
        Ok(v)
    }

    fn parse_pow(&mut self) -> Result<Val, String> {
        let base = self.parse_unary()?;
        if self.eat_str("^") {
            let exp = self.parse_pow()?;
            Ok(Val::Num(base.as_num().powf(exp.as_num())))
        } else {
            Ok(base)
        }
    }

    fn parse_unary(&mut self) -> Result<Val, String> {
        if self.eat_kw("not") {
            let v = self.parse_unary()?;
            return Ok(Val::Bool(!v.as_bool()));
        }
        if self.eat_str("-") {
            let v = self.parse_unary()?;
            return Ok(Val::Num(-v.as_num()));
        }
        if self.eat_str("+") {
            let v = self.parse_unary()?;
            return Ok(Val::Num(v.as_num()));
        }
        self.parse_primary()
    }

    fn parse_primary(&mut self) -> Result<Val, String> {
        self.skip_ws();
        let Some(b) = self.peek() else {
            return Err("unexpected end of expression".into());
        };

        if b == b'(' {
            self.pos += 1;
            let v = self.parse_or()?;
            if !self.eat_str(")") {
                return Err("missing closing ')'".into());
            }
            return Ok(v);
        }

        if b == b'"' {
            self.pos += 1;
            let start = self.pos;
            while self.pos < self.bytes.len() && self.bytes[self.pos] != b'"' {
                self.pos += 1;
            }
            if self.eof() {
                return Err("unclosed string literal".into());
            }
            let s = &self.src[start..self.pos];
            self.pos += 1;
            return Ok(Val::Text(s.to_string()));
        }

        if b == b'[' {
            self.pos += 1;
            let start = self.pos;
            while self.pos < self.bytes.len() && self.bytes[self.pos] != b']' {
                self.pos += 1;
            }
            if self.eof() {
                return Err("unclosed [ref]".into());
            }
            let name = &self.src[start..self.pos];
            self.pos += 1;
            if let Some(ov) = self.overrides.and_then(|m| m.get(name)) {
                return Ok(ov.clone());
            }
            return self
                .rt
                .get(name)
                .cloned()
                .ok_or_else(|| format!("undefined ref [{}]", name));
        }

        if b.is_ascii_digit() || b == b'.' {
            let start = self.pos;
            while self.pos < self.bytes.len()
                && (self.bytes[self.pos].is_ascii_digit() || self.bytes[self.pos] == b'.')
            {
                self.pos += 1;
            }
            let num: f64 = self.src[start..self.pos]
                .parse()
                .map_err(|_| format!("invalid number '{}'", &self.src[start..self.pos]))?;
            return Ok(Val::Num(num));
        }

        if b.is_ascii_alphabetic() || b == b'_' {
            let start = self.pos;
            while self.pos < self.bytes.len()
                && (self.bytes[self.pos].is_ascii_alphanumeric() || self.bytes[self.pos] == b'_')
            {
                self.pos += 1;
            }
            let ident = &self.src[start..self.pos];
            if ident.eq_ignore_ascii_case("true") {
                return Ok(Val::Bool(true));
            }
            if ident.eq_ignore_ascii_case("false") {
                return Ok(Val::Bool(false));
            }
            if self.eat_str("(") {
                let mut args = Vec::new();
                if !self.eat_str(")") {
                    loop {
                        args.push(self.parse_or()?);
                        if self.eat_str(",") {
                            continue;
                        }
                        if self.eat_str(")") {
                            break;
                        }
                        return Err(format!("expected ',' or ')' in {}()", ident));
                    }
                }
                return eval_builtin(ident, &args);
            }
            return Err(format!("unknown identifier '{}'", ident));
        }

        Err(format!("unexpected character '{}'", b as char))
    }
}

fn eval_builtin(name: &str, args: &[Val]) -> Result<Val, String> {
    let need = |n: usize| -> Result<(), String> {
        if args.len() != n {
            Err(format!("{}() expects {} args, got {}", name, n, args.len()))
        } else {
            Ok(())
        }
    };
    match name.to_ascii_lowercase().as_str() {
        "if" => {
            need(3)?;
            Ok(if args[0].as_bool() { args[1].clone() } else { args[2].clone() })
        }
        "min" => {
            need(2)?;
            Ok(Val::Num(args[0].as_num().min(args[1].as_num())))
        }
        "max" => {
            need(2)?;
            Ok(Val::Num(args[0].as_num().max(args[1].as_num())))
        }
        "clamp" => {
            need(3)?;
            let (v, lo, hi) = (args[0].as_num(), args[1].as_num(), args[2].as_num());
            Ok(Val::Num(v.clamp(lo.min(hi), lo.max(hi))))
        }
        "abs" => {
            need(1)?;
            Ok(Val::Num(args[0].as_num().abs()))
        }
        "floor" => {
            need(1)?;
            Ok(Val::Num(args[0].as_num().floor()))
        }
        "ceil" => {
            need(1)?;
            Ok(Val::Num(args[0].as_num().ceil()))
        }
        "round" => {
            need(1)?;
            Ok(Val::Num(args[0].as_num().round()))
        }
        "sqrt" => {
            need(1)?;
            let x = args[0].as_num();
            if x < 0.0 {
                Err("sqrt of negative number".into())
            } else {
                Ok(Val::Num(x.sqrt()))
            }
        }
        "exp" => {
            need(1)?;
            Ok(Val::Num(args[0].as_num().exp()))
        }
        "ln" => {
            need(1)?;
            let x = args[0].as_num();
            if x <= 0.0 {
                Err("ln of non-positive number".into())
            } else {
                Ok(Val::Num(x.ln()))
            }
        }
        "sin" => {
            need(1)?;
            Ok(Val::Num(args[0].as_num().sin()))
        }
        "cos" => {
            need(1)?;
            Ok(Val::Num(args[0].as_num().cos()))
        }
        "len" => {
            need(1)?;
            Ok(Val::Num(args[0].as_text().len() as f64))
        }
        _ => Err(format!("unknown function '{}()'", name)),
    }
}

fn ring_scale(rect: RectPx, text: &str) -> Result<usize, &'static str> {
    let available = rect.w.min(rect.h).saturating_sub(20);
    let diagonal = ((text.len() * GLYPH_W) as f64).hypot(GLYPH_H as f64);
    let scale = (available as f64 / diagonal) as usize;
    if scale == 0 {
        return Err("label too small for a ring around its text");
    }
    Ok(scale)
}

fn paint_ring(surface: &mut Surface<'_>, rect: RectPx, ink: Rgb, fraction: f64) {
    if fraction <= 0.0 {
        return;
    }
    let side = rect.w.min(rect.h);
    let left = rect.x + (rect.w - side) / 2;
    let top = rect.y + (rect.h - side) / 2;
    let center = side as f64 / 2.0;
    let radius = center - 5.0;
    let sweep = std::f64::consts::TAU * fraction;
    for row in top..(top + side).min(surface.height) {
        let dy = row as f64 + 0.5 - top as f64 - center;
        let span = |distance: f64| (distance * distance - dy * dy).max(0.0).sqrt();
        let outer = span(radius + 2.0);
        let inner = span(radius - 2.0);
        for (start, end) in [(-outer, -inner), (inner, outer)] {
            let first = left + (center + start).floor() as usize;
            let last = left + (center + end).ceil() as usize;
            for column in first..last.min(surface.width) {
                let dx = column as f64 + 0.5 - left as f64 - center;
                let angle = dx.atan2(-dy).rem_euclid(std::f64::consts::TAU);
                if angle < sweep {
                    let coverage = (2.0 - (dx.hypot(dy) - radius).abs()).clamp(0.0, 1.0);
                    surface.blend(row * surface.width + column, ink, (coverage * 64.0).round() as u32);
                }
            }
        }
    }
}

#[cfg(test)]
mod stage2_tests {
    use super::*;

    const FONT: &[u8; 4096] = include_bytes!("font16.bin");

    fn test_surface(w: usize, h: usize) -> Vec<u32> {
        vec![0u32; w * h]
    }

    #[test]
    fn runs_clicks_and_spacebar_cleanly_on_tiny_1mb_windows_stack() {
        // Reproduces Windows' default 1 MB main-thread stack limit and exercises
        // click + spacebar + paint without stack overflow.
        let handle = std::thread::Builder::new()
            .name("tiny-stack".into())
            .stack_size(1024 * 1024)
            .spawn(|| {
                let src = r#"field: welcome

there: memory
that: cell type=num init=0
result: [clicks] check [clicks] >= 0

there: field
that: text "Clicks: [clicks]"
result: [click_str]

there: workspace
that: box rect=2,2..98,98 layout=col gap=4 fill=midnight
result: [root]

there: inside [root]
that: label value=[click_str] size=3 ink=teal align=center
result: [cnt_lbl]

there: inside [root]
that: button label="Test Click (Space)" key="space"
result: [btn]

there: field
that: on [btn] -> set [clicks] = [clicks] + 1
result: [inc_rule]
"#;
                let clk = ClockSnapshot::default();
                let mut rt = CodexRuntime::new(src);
                rt.layout((0, 0, 700, 680));
                let br = *rt.rects.get("btn").unwrap();
                assert!(br.h <= 48, "standalone button in col layout should stay crisp (<=48px), got {}", br.h);
                rt.pointer_event(br.x + br.w / 2, br.y + br.h / 2, true, true, clk);
                assert_eq!(rt.get("clicks"), Some(&Val::Num(1.0)));
                rt.key_event("space", Some(' '), clk);
                assert_eq!(rt.get("clicks"), Some(&Val::Num(2.0)));
                let mut fb = vec![0u32; 700 * 680];
                let mut surf = Surface::new(&mut fb, 700, 680, (16, 8, 0)).unwrap();
                rt.paint(&mut surf, (0, 0, 700, 680), FONT);
            })
            .unwrap();
        handle.join().expect("1 MB stack click + spacebar must not overflow");
    }

    #[test]
    fn countdown_with_icon_accepts_tick_events_and_reads_interval() {
        let source = r#"field: timer

there: field
that: on [t] when [left] > 0 -> set [left] = [left] - [t.dt]
result: [dec]

there: border
that: tick ms=1000 when=[run]
result: [t]

there: memory
that: cell type=num init=300
result: [left] check [left] >= 0

there: memory
that: cell type=bool init=false
result: [run]

there: workspace
that: button label="Start" key="s"
result: [start]

there: field
that: on [start] -> set [run] = true
result: [begin]

there: field
that: text "[left:02]"
result: [readout]

there: workspace
that: shape kind=line at=90,10 to=90,5 ink=gold
result: [hand]
"#;
        let clock = ClockSnapshot::default();
        let mut runtime = CodexRuntime::new(source);
        assert!(runtime.parse_ok, "{}", runtime.parse_confession);
        runtime.step_ms(1000, clock);
        assert_eq!(runtime.get("left"), Some(&Val::Num(300.0)));
        runtime.key_event("s", Some('s'), clock);
        runtime.step_ms(1000, clock);
        assert_eq!(runtime.get("readout"), Some(&Val::Text("299".into())));
        assert!(runtime.errors.is_empty());
        assert!(runtime.broken_checks.is_empty());
    }

    #[test]
    fn pomodoro_counts_down_chimes_and_catches_real_off_by_one_via_live_check() {
        let thanos_pomo = r#"field: pomodoro

there: memory
that: cell type=num init=5
result: [left] check [left] >= 0

there: memory
that: cell type=num init=0
result: [run]

there: memory
that: cell type=num init=0
result: [done]

there: border
that: tick ms=1000 when=[run]
result: [t]

there: field
that: on [t.pulse] when [run] -> set [left] = [left] - 1
result: [tickdown]

there: field
that: on [t.pulse] when [left] <= 0 -> set [done] = 1; set [run] = 0
result: [finish]

there: field
that: expr floor([left] / 60)
result: [mm]

there: field
that: expr [left] % 60
result: [ss]

there: field
that: text "[mm:02]:[ss:02]"
result: [clockstr]

there: workspace
that: box rect=2,2..98,98 layout=col gap=4 fill=midnight
result: [root]

there: inside [root]
that: label value=[clockstr] size=6 ink=white align=center
result: [time]

there: inside [root]
that: button label="Start" key="s"
result: [start]

there: field
that: on [start] when [left] > 0 -> set [run] = 1; set [done] = 0
result: [start_rule]

there: border
that: audio freq=880 play=[done] gain=70
result: [chime]
"#;
        let clk = ClockSnapshot::default();
        let mut rt = CodexRuntime::new(thanos_pomo);
        assert!(rt.parse_ok, "{}", rt.parse_confession);
        assert_eq!(rt.get("clockstr"), Some(&Val::Text("00:05".into())));
        assert!(rt.broken_checks.is_empty());

        rt.key_event("s", Some('s'), clk);
        assert_eq!(rt.get("run"), Some(&Val::Num(1.0)));

        rt.step_ms(5000, clk);
        assert_eq!(rt.get("left"), Some(&Val::Num(0.0)));
        assert_eq!(rt.get("clockstr"), Some(&Val::Text("00:00".into())));
        assert!(rt.broken_checks.is_empty());

        rt.step_ms(1000, clk);
        assert_eq!(rt.get("left"), Some(&Val::Num(-1.0)));
        assert_eq!(rt.audio_active.len(), 1);
        assert_eq!(rt.audio_active[0].0, "chime");
        assert_eq!(rt.broken_checks.len(), 1);
        assert_eq!(rt.broken_checks[0].0, "left");

        let mut fb = test_surface(400, 300);
        let mut surf = Surface::new(&mut fb, 400, 300, (16, 8, 0)).unwrap();
        rt.paint(&mut surf, (0, 0, 400, 300), FONT);
        let strip_red = surf.rgb(120, 32, 32);
        assert!(
            surf.pixels()[290 * 400..295 * 400].contains(&strip_red),
            "honesty strip should light up red when check [left] >= 0 breaks"
        );
    }

    #[test]
    fn bill_splitter_evaluates_math_slider_drag_and_button_reset() {
        let bill = r#"field: bill-splitter

there: memory
that: cell type=num init=42.5
result: [bill] check [bill] >= 0

there: memory
that: cell type=num init=18
result: [tipPct] check [tipPct] >= 0 and [tipPct] <= 30

there: memory
that: cell type=num init=2
result: [people] check [people] >= 1 and [people] <= 10

there: field
that: expr [bill] * [tipPct] / 100
result: [tipAmt]

there: field
that: expr [bill] + [tipAmt]
result: [grand]

there: field
that: expr [grand] / [people]
result: [perPerson]

there: field
that: text "Tip: [tipAmt:.2]"
result: [tipText]

there: field
that: text "Grand total: [grand:.2]"
result: [grandText]

there: field
that: text "Per person: [perPerson:.2]"
result: [perText]

there: workspace
that: box rect=2,2..98,98 layout=col gap=3 fill=midnight border=teal
result: [root]

there: inside [root]
that: slider bind=[tipPct] min=0 max=30 step=1 label="Tip %"
result: [tipSlider]

there: inside [root]
that: slider bind=[people] min=1 max=10 step=1 label="People"
result: [peopleSlider]

there: inside [root]
that: label value=[perText] size=4 ink=gold align=left
result: [perOut]

there: inside [root]
that: button label="Reset" key="r"
result: [reset]

there: field
that: on [reset] -> set [bill] = 42.5; set [tipPct] = 18; set [people] = 2
result: [reset_rule]
"#;
        let clk = ClockSnapshot::default();
        let mut rt = CodexRuntime::new(bill);
        assert!(rt.parse_ok, "{}", rt.parse_confession);
        assert!(rt.broken_checks.is_empty());
        assert_eq!(rt.get("tipText"), Some(&Val::Text("Tip: 7.65".into())));
        assert_eq!(rt.get("grandText"), Some(&Val::Text("Grand total: 50.15".into())));
        assert_eq!(rt.get("perText"), Some(&Val::Text("Per person: 25.07".into())));

        rt.layout((0, 0, 600, 400));
        let sr = *rt.rects.get("tipSlider").expect("tipSlider layout rect");
        rt.pointer_event(sr.x + sr.w - 1, sr.y + sr.h / 2, true, true, clk);
        assert_eq!(rt.get("tipPct"), Some(&Val::Num(30.0)));
        assert_eq!(rt.get("tipText"), Some(&Val::Text("Tip: 12.75".into())));

        let br = *rt.rects.get("reset").expect("reset button rect");
        rt.pointer_event(br.x + br.w / 2, br.y + br.h / 2, true, true, clk);
        assert_eq!(rt.get("tipPct"), Some(&Val::Num(18.0)));
        assert_eq!(rt.get("perText"), Some(&Val::Text("Per person: 25.07".into())));
    }

    #[test]
    fn vpd_computes_tetens_formula_and_paints_2d_heatmap_bands() {
        let vpd = r#"field: vpd

there: memory
that: cell type=num init=50
result: [rh] check [rh] >= 10 and [rh] <= 100

there: memory
that: cell type=num init=25
result: [air]

there: memory
that: cell type=num init=23
result: [leaf]

there: field
that: expr 0.61078*exp(17.27*[leaf]/([leaf]+237.3)) - 0.61078*exp(17.27*[air]/([air]+237.3))*[rh]/100
result: [vpd]

there: field
that: text "[vpd:.2] kPa"
result: [vpd_text]

there: workspace
that: box rect=2,2..98,98 layout=none fill=midnight
result: [map_box]

there: inside [map_box]
that: surface sample=[vpd] x=[rh]:100..10 y=[air]:5..45 stops="0.4:blue,0.8:teal,1.2:green,1.6:yellow,red"
result: [map]

there: field
that: expr (100 - [rh]) / 90 * 100
result: [cx]

there: field
that: expr ([air] - 5) / 40 * 100
result: [cy]

there: inside [map_box]
that: shape kind=crosshair ink=white at=[cx],[cy] d=6
result: [marker]
"#;
        let mut rt = CodexRuntime::new(vpd);
        assert!(rt.parse_ok, "{}", rt.parse_confession);
        let v = rt.get("vpd").unwrap().as_num();
        assert!((v - 1.226).abs() < 0.02, "expected VPD ~1.226, got {}", v);
        assert!(rt.broken_checks.is_empty());

        let mut fb = test_surface(300, 300);
        let mut surf = Surface::new(&mut fb, 300, 300, (16, 8, 0)).unwrap();
        rt.paint(&mut surf, (0, 0, 300, 300), FONT);

        let blue = surf.rgb(106, 155, 245);
        let green = surf.rgb(119, 181, 76);
        let red = surf.rgb(214, 74, 60);
        let white = surf.rgb(255, 255, 255);
        let px = surf.pixels();
        assert!(px.contains(&blue), "heatmap should contain blue band");
        assert!(px.contains(&green), "heatmap should contain green band");
        assert!(px.contains(&red), "heatmap should contain red band");
        assert!(px.contains(&white), "crosshair should paint white marker");
    }

    #[test]
    fn bouncing_ball_moves_bounces_and_boosts_on_arena_click() {
        let bounce = r#"field: bounce

there: memory
that: cell type=num init=90
result: [bx] check [bx] >= 0

there: memory
that: cell type=num init=50
result: [by] check [by] >= 0

there: memory
that: cell type=num init=5
result: [vx]

there: memory
that: cell type=num init=0
result: [vy]

there: memory
that: cell type=num init=1
result: [speed] check [speed] >= 1

there: workspace
that: box rect=2,2..98,98 layout=none fill=black border=teal
result: [arena]

there: inside [arena]
that: shape kind=disc ink=coral at=[bx],[by] d=8
result: [ball]

there: inside [arena]
that: pointer in=[arena]
result: [ptr]

there: border
that: tick ms=33
result: [frame]

there: field
that: on [frame] -> set [bx] = clamp([bx] + [vx] * [speed], 4, 96); set [by] = clamp([by] + [vy] * [speed], 4, 96)
result: [move]

there: field
that: on [frame] when [bx] <= 4 or [bx] >= 96 -> set [vx] = -[vx]
result: [flip_x]

there: field
that: on [ptr.click] -> set [speed] = min([speed] + 0.25, 8)
result: [boost]
"#;
        let clk = ClockSnapshot::default();
        let mut rt = CodexRuntime::new(bounce);
        assert!(rt.parse_ok, "{}", rt.parse_confession);
        rt.layout((0, 0, 400, 400));

        rt.step_ms(99, clk);
        assert_eq!(rt.get("vx"), Some(&Val::Num(-5.0)));

        let ar = *rt.rects.get("arena").unwrap();
        rt.pointer_event(ar.x + ar.w / 2, ar.y + ar.h / 2, true, true, clk);
        assert_eq!(rt.get("speed"), Some(&Val::Num(1.25)));

        let mut fb = test_surface(400, 400);
        let mut surf = Surface::new(&mut fb, 400, 400, (16, 8, 0)).unwrap();
        rt.paint(&mut surf, (0, 0, 400, 400), FONT);
        let coral = surf.rgb(242, 125, 114);
        assert!(surf.pixels().contains(&coral), "coral ball should paint in arena");
    }

    #[test]
    fn strength_resolves_conflicts_deterministically_and_confesses_ties() {
        let src = r#"field: strength-test

there: memory
that: cell type=num init=0
result: [x]

there: memory
that: cell type=num init=0
result: [y]

there: workspace
that: box rect=0,0..100,100 layout=row
result: [root]

there: inside [root]
that: button label="Go"
result: [go]

there: field
that: on [go] -> set [x] = 10
result: [weak_rule] strength 20

there: field
that: on [go] -> set [x] = 99
result: [strong_rule] strength 80

there: field
that: on [go] -> set [y] = 1
result: [tie_a] strength 50

there: field
that: on [go] -> set [y] = 2
result: [tie_b] strength 50
"#;
        let clk = ClockSnapshot::default();
        let mut rt = CodexRuntime::new(src);
        assert!(rt.parse_ok, "{}", rt.parse_confession);
        rt.fire_trigger("go", clk);
        assert_eq!(rt.get("x"), Some(&Val::Num(99.0)));
        assert_eq!(rt.conflicts.len(), 1);
        assert!(rt.conflicts[0].contains("[y]"));
    }
}
