//! codex — Trio Atomic Codex v1: one zero-heap, `no_std`, zero-`unsafe` primitive registry
//! that drives BOTH the key=value triad parser AND Mother's live LLM prompt.
//!
//! Laws enforced here (docs/CODEX-V1.md):
//! 1. No App Nouns: only 22 orthogonal, domain-blind atoms exist in the core codex.
//! 2. One Source of Truth: `ATOMS` generates `write_prompt()` and validates `read()`.
//! 3. Honest Refusal: unknown atoms, bad places, undefined `[ref]`s, out-of-range coords,
//!    bad inks, duplicate result names, and overflow are all named plainly — never dropped.

use core::fmt::{self, Write};

/// Raised intention capacity for Codex v1 fields (up from legacy MAX = 24).
pub const CODEX_MAX: usize = 128;

/// Maximum `key=value` arguments per triad.
pub const MAX_ARGS: usize = 12;

/// Mother's live AI system prompt buffer limit (must match `mother::AI_PROMPT_MAX`).
pub const MAX_PROMPT_BUDGET: usize = 5120;

// Allowed place bitmask flags.
pub const PLACE_MEMORY: u8 = 1 << 0;
pub const PLACE_STORE: u8 = 1 << 1;
pub const PLACE_FIELD: u8 = 1 << 2;
pub const PLACE_WORKSPACE: u8 = 1 << 3;
pub const PLACE_INSIDE: u8 = 1 << 4;
pub const PLACE_BORDER: u8 = 1 << 5;
pub const PLACE_OUTSIDE: u8 = 1 << 6;

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Family {
    State,
    Compute,
    Layout,
    Hand,
    Border,
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum AtomKind {
    // State & Store (3)
    Cell,
    Table,
    Blob,
    // Compute & Time (5)
    Clock,
    Tick,
    Expr,
    Text,
    Query,
    // Layout & Surface (6)
    Box,
    Label,
    Shape,
    Surface,
    Repeat,
    Embed,
    // Hand & Transitions (5)
    Button,
    Input,
    Slider,
    Pointer,
    On,
    // Borders & Ships (3)
    Http,
    Audio,
    Ship,
}

#[derive(Clone, Copy, Debug)]
pub struct AtomSpec {
    pub kind: AtomKind,
    pub name: &'static str,
    pub family: Family,
    pub places: u8,
    pub doc: &'static str,
}

/// Single source of truth for all 22 Codex v1 domain-blind atoms.
/// Both the parser and `write_prompt()` read this exact table.
pub const ATOMS: [AtomSpec; 22] = [
    // State & Store (3)
    AtomSpec {
        kind: AtomKind::Cell,
        name: "cell",
        family: Family::State,
        places: PLACE_MEMORY | PLACE_STORE,
        doc: "cell type=num|text|bool init=<val>",
    },
    AtomSpec {
        kind: AtomKind::Table,
        name: "table",
        family: Family::State,
        places: PLACE_MEMORY | PLACE_STORE,
        doc: "table cols=\"c1:num,c2:text\" max=64 (optional: seed=\"r1;r2\")",
    },
    AtomSpec {
        kind: AtomKind::Blob,
        name: "blob",
        family: Family::State,
        places: PLACE_MEMORY | PLACE_STORE,
        doc: "blob file=\"<name>\" (or bytes=<n>)",
    },
    // Compute & Time (5)
    AtomSpec {
        kind: AtomKind::Clock,
        name: "clock",
        family: Family::Compute,
        places: PLACE_BORDER | PLACE_FIELD,
        doc: "clock (props on result: .year .month .day .weekday .hour .min .sec .ms)",
    },
    AtomSpec {
        kind: AtomKind::Tick,
        name: "tick",
        family: Family::Compute,
        places: PLACE_BORDER | PLACE_FIELD,
        doc: "tick ms=<n> (optional: when=<expr>) (on [name] fires; [name] is NOT a value. Read [name.dt] for interval seconds; keep changing state in a cell.)",
    },
    AtomSpec {
        kind: AtomKind::Expr,
        name: "expr",
        family: Family::Compute,
        places: PLACE_FIELD,
        doc: "expr <expression> (ops: + - * / % ^ == != < <= > >= and or not; fn: if(c,a,b) clamp min max abs floor ceil round sqrt exp ln sin cos len)",
    },
    AtomSpec {
        kind: AtomKind::Text,
        name: "text",
        family: Family::Compute,
        places: PLACE_FIELD,
        doc: "text \"<template with [ref], [ref:02], or [ref:.2]>\"",
    },
    AtomSpec {
        kind: AtomKind::Query,
        name: "query",
        family: Family::Compute,
        places: PLACE_FIELD,
        doc: "query from=[tbl] (optional: where=<expr> sort=<col> limit=<n> agg=count|sum:<col>|min:<col>|max:<col> at=<expr>)",
    },
    // Layout & Surface (6)
    AtomSpec {
        kind: AtomKind::Box,
        name: "box",
        family: Family::Layout,
        places: PLACE_WORKSPACE | PLACE_INSIDE,
        doc: "box layout=none|row|col|grid (optional: rect=x1,y1..x2,y2 cols=<n> gap=<n> fill=<ink> border=<ink> scroll=true title=\"...\")",
    },
    AtomSpec {
        kind: AtomKind::Label,
        name: "label",
        family: Family::Layout,
        places: PLACE_WORKSPACE | PLACE_INSIDE,
        doc: "label value=[ref]|\"...\" size=1..8 ink=<ink> (optional: align=left|center|right)",
    },
    AtomSpec {
        kind: AtomKind::Shape,
        name: "shape",
        family: Family::Layout,
        places: PLACE_WORKSPACE | PLACE_INSIDE,
        doc: "shape kind=tile|bar|disc|wedge|line|crosshair ink=<ink> (optional: rect=x1,y1..x2,y2 at=x,y d=<n> to=x,y r=<n> alpha=0..100)",
    },
    AtomSpec {
        kind: AtomKind::Surface,
        name: "surface",
        family: Family::Layout,
        places: PLACE_WORKSPACE | PLACE_INSIDE,
        doc: "surface from=[ref] (or: sample=<expr> x=[v]:a..b y=[v]:c..d stops=\"t:ink,...,ink\")",
    },
    AtomSpec {
        kind: AtomKind::Repeat,
        name: "repeat",
        family: Family::Layout,
        places: PLACE_WORKSPACE | PLACE_INSIDE,
        doc: "repeat over=[tbl_or_query] as=<var> (children placed at: inside [<repeat_name>]; read [var.<col>] and [var.index])",
    },
    AtomSpec {
        kind: AtomKind::Embed,
        name: "embed",
        family: Family::Layout,
        places: PLACE_WORKSPACE | PLACE_INSIDE,
        doc: "embed field=\"<saved_name>\"",
    },
    // Hand & Transitions (5)
    AtomSpec {
        kind: AtomKind::Button,
        name: "button",
        family: Family::Hand,
        places: PLACE_INSIDE | PLACE_WORKSPACE | PLACE_BORDER,
        doc: "button label=\"...\" (optional: key=\"...\")",
    },
    AtomSpec {
        kind: AtomKind::Input,
        name: "input",
        family: Family::Hand,
        places: PLACE_INSIDE | PLACE_WORKSPACE,
        doc: "input bind=[cell] (optional: placeholder=\"...\")",
    },
    AtomSpec {
        kind: AtomKind::Slider,
        name: "slider",
        family: Family::Hand,
        places: PLACE_INSIDE | PLACE_WORKSPACE,
        doc: "slider bind=[cell] min=<a> max=<b> step=<s> label=\"...\"",
    },
    AtomSpec {
        kind: AtomKind::Pointer,
        name: "pointer",
        family: Family::Hand,
        places: PLACE_INSIDE | PLACE_WORKSPACE | PLACE_FIELD,
        doc: "pointer in=[box] (props on result: .x .y .down .click)",
    },
    AtomSpec {
        kind: AtomKind::On,
        name: "on",
        family: Family::Hand,
        places: PLACE_FIELD,
        doc: "on [trigger] (optional: when <expr>) -> <effect>; <effect> (effects: set [c]=<expr> | push [t] k=<expr>,... | update [t] at=<i> k=<expr> | delete [t] at=<i> | clear [t])",
    },
    // Borders & Ships (3)
    AtomSpec {
        kind: AtomKind::Http,
        name: "http",
        family: Family::Border,
        places: PLACE_BORDER,
        doc: "http url=[ref] method=GET|POST (optional: body=[ref] on=[trigger]) (props on result: .status .url .type .body .error .pending)",
    },
    AtomSpec {
        kind: AtomKind::Audio,
        name: "audio",
        family: Family::Border,
        places: PLACE_BORDER,
        doc: "audio freq=<expr> play=<expr> (optional: gain=0..100)",
    },
    AtomSpec {
        kind: AtomKind::Ship,
        name: "ship",
        family: Family::Border,
        places: PLACE_BORDER,
        doc: "ship room=[mother.<r>] mod=[harbour.<m>] in=[blob] arg=<expr>",
    },
];

pub fn lookup(name: &str) -> Option<&'static AtomSpec> {
    ATOMS.iter().find(|a| a.name.eq_ignore_ascii_case(name))
}

/// Emit Mother's complete Codex v1 prompt directly from `ATOMS`.
/// Guaranteed to stay in sync with the parser and fit inside `MAX_PROMPT_BUDGET`.
pub fn write_prompt(out: &mut impl Write) -> fmt::Result {
    out.write_str(
        "TRIO CODEX v1 — Compose ONLY from the 22 atoms below. Never invent atoms or fake missing capabilities.\n\n\
         TWO MODES:\n\
         1) Composable ask: output ONLY raw Trio field text starting with 'field: <name>'. No markdown, no code fences, no commentary before or after.\n\
         2) Impossible ask (e.g., 3D/WebGL, camera, printing, Bluetooth, STL export): reply in 2-4 plain-English sentences naming what is not held and what can be composed instead.\n\n\
         STRICT FORMAT RULES:\n\
         - Every item is its OWN 3-line triad separated by a blank line:\n\
           there: <place>\n\
           that: <atom> <args>\n\
           result: [<name>]\n\
         - NEVER put multiple that: lines under one there:. NEVER use indentation blocks.\n\
         - Every result: MUST start with [<name>]. Optional live check: result: [<name>] check <bool-expr>\n\
         - Coords are 0..100 (percent of canvas/parent). Put math in an expr triad, NOT inside rect= or at=.\n\
         - Separate multiple effects in on with semicolons `;`. Never put brackets around when.\n\n\
         PLACES: memory (volatile) | store (persisted across restarts) | field | workspace | inside [<box>] | border | outside\n\
         INKS: midnight, black, gray, white, purple, blue, teal, green, yellow, gold, coral, red, pink\n\n\
         ATOMS (22):\n",
    )?;
    for (fam, hdr) in [
        (Family::State, "STATE (there: memory for volatile, store for persisted — no blob needed to persist cell/table):\n"),
        (Family::Compute, "COMPUTE (there: field; clock and tick at border):\n"),
        (Family::Layout, "LAYOUT & SURFACE (there: workspace | inside [<box>]):\n"),
        (Family::Hand, "HAND & TRANSITIONS (controls at inside [<box>]; on at field):\n"),
        (Family::Border, "BORDERS (there: border):\n"),
    ] {
        out.write_str(hdr)?;
        for a in ATOMS.iter().filter(|a| a.family == fam) {
            out.write_str("  ")?;
            out.write_str(a.doc)?;
            out.write_str("\n")?;
        }
    }
    out.write_str(
        "\nMINI EXAMPLE:\n\
         field: counter\n\n\
         there: memory\n\
         that: cell type=num init=0\n\
         result: [n] check [n] >= 0\n\n\
         there: workspace\n\
         that: box rect=2,2..98,98 layout=col gap=4 fill=midnight\n\
         result: [root]\n\n\
         there: inside [root]\n\
         that: label value=[n] size=6 ink=white align=center\n\
         result: [out]\n\n\
         there: inside [root]\n\
         that: button label=\"Add 1\" key=\"space\"\n\
         result: [inc]\n\n\
         there: field\n\
         that: on [inc] -> set [n] = [n] + 1\n\
         result: [add_rule]\n",
    )
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum CodexPlace<'a> {
    Memory,
    Store,
    Field,
    Workspace,
    Inside(&'a str),
    Border,
    Outside,
    Unknown(&'a str),
}

impl<'a> CodexPlace<'a> {
    pub fn mask(self) -> u8 {
        match self {
            CodexPlace::Memory => PLACE_MEMORY,
            CodexPlace::Store => PLACE_STORE,
            CodexPlace::Field => PLACE_FIELD,
            CodexPlace::Workspace => PLACE_WORKSPACE,
            CodexPlace::Inside(_) => PLACE_INSIDE,
            CodexPlace::Border => PLACE_BORDER,
            CodexPlace::Outside => PLACE_OUTSIDE,
            CodexPlace::Unknown(_) => 0,
        }
    }
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct Arg<'a> {
    pub key: &'a str,
    pub val: &'a str,
}

impl<'a> Arg<'a> {
    pub const EMPTY: Self = Self { key: "", val: "" };
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum TriadStatus {
    Held,
    Witnessed,
    Refused(&'static str),
}

pub const VISUAL_RULE: &str = "visual: a thin <ink> ring around [label] showing [value] of [maximum] (or a positive number instead of [maximum])";

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct ProgressRing<Ref> {
    pub label: Ref,
    pub ink: crate::field::Rgb,
    pub value: Ref,
    pub maximum: Ref,
}

impl<'a> ProgressRing<&'a str> {
    pub fn parse(line: &'a str) -> Result<Self, &'static str> {
        if line.contains(['\r', '\n']) {
            return Err("expected one visual declaration");
        }
        let mut words = line.split_whitespace();
        let mut next = || words.next().ok_or(VISUAL_RULE);
        if next()? != "visual:" || next()? != "a" || next()? != "thin" {
            return Err(VISUAL_RULE);
        }
        let ink = crate::field::ink(next()?).ok_or("unknown ring ink")?;
        if next()? != "ring" || next()? != "around" {
            return Err(VISUAL_RULE);
        }
        let label = bare_name(next()?).ok_or("ring needs a [label]")?;
        if next()? != "showing" {
            return Err(VISUAL_RULE);
        }
        let value = next()?;
        bare_name(value).ok_or("ring needs a numeric [value]")?;
        if next()? != "of" {
            return Err(VISUAL_RULE);
        }
        let maximum = next()?;
        if words.next().is_some() {
            return Err("unexpected words after ring maximum");
        }
        if bare_name(maximum).is_none()
            && !maximum.parse::<f64>().is_ok_and(|number| number.is_finite() && number > 0.0)
        {
            return Err("ring maximum must be a positive number or [reference]");
        }
        Ok(Self { label, ink, value, maximum })
    }
}

fn bare_name(token: &str) -> Option<&str> {
    token.strip_prefix('[')?.strip_suffix(']').filter(|name| is_ident(name))
}

#[derive(Clone, Copy, Debug)]
pub struct Triad<'a> {
    pub there_raw: &'a str,
    pub that_raw: &'a str,
    pub result_raw: &'a str,
    pub place: CodexPlace<'a>,
    pub atom: Option<AtomKind>,
    pub args: [Arg<'a>; MAX_ARGS],
    pub arg_count: usize,
    pub name: &'a str,
    pub check: Option<&'a str>,
    pub strength: Option<u8>,
    pub status: TriadStatus,
    pub bad_ref: Option<&'a str>,
    pub ring: Option<ProgressRing<&'a str>>,
}

impl<'a> Triad<'a> {
    pub const EMPTY: Self = Self {
        there_raw: "",
        that_raw: "",
        result_raw: "",
        place: CodexPlace::Unknown(""),
        atom: None,
        args: [Arg::EMPTY; MAX_ARGS],
        arg_count: 0,
        name: "",
        check: None,
        strength: None,
        status: TriadStatus::Refused("empty triad"),
        bad_ref: None,
        ring: None,
    };

    pub fn arg(&self, key: &str) -> Option<&'a str> {
        self.args[..self.arg_count]
            .iter()
            .find(|a| a.key.eq_ignore_ascii_case(key))
            .map(|a| a.val)
    }

    pub fn held(&self) -> bool {
        matches!(self.status, TriadStatus::Held)
    }
}

pub struct CodexField<'a> {
    pub name: &'a str,
    pub triads: [Triad<'a>; CODEX_MAX],
    pub count: usize,
    pub overflow: bool,
    pub header_err: Option<&'static str>,
}

impl<'a> CodexField<'a> {
    pub fn triads(&self) -> &[Triad<'a>] {
        &self.triads[..self.count]
    }

    pub fn held_count(&self) -> usize {
        self.triads().iter().filter(|t| t.held()).count()
    }

    pub fn refused_count(&self) -> usize {
        self.triads()
            .iter()
            .filter(|t| matches!(t.status, TriadStatus::Refused(_)))
            .count()
    }

    pub fn ok(&self) -> bool {
        self.header_err.is_none() && !self.overflow && self.count > 0 && self.refused_count() == 0
    }
}

/// Heuristic detector so Mother can distinguish Codex v1 fields from legacy prose fields.
pub fn looks_like_codex(src: &str) -> bool {
    let mut saw_field = false;
    for raw in src.lines() {
        let l = raw.trim();
        if l.is_empty() {
            continue;
        }
        if !saw_field {
            if l.starts_with("field:") {
                saw_field = true;
                continue;
            }
            return false;
        }
        if let Some(rest) = l.strip_prefix("that:") {
            let first = rest.trim().split_whitespace().next().unwrap_or("");
            if lookup(first).is_some() {
                return true;
            }
        }
    }
    false
}

fn is_ident(s: &str) -> bool {
    !s.is_empty()
        && s.bytes()
            .all(|b| b.is_ascii_alphanumeric() || b == b'_' || b == b'-')
}

fn is_ref_inner(s: &str) -> bool {
    let base = s.split(':').next().unwrap_or("");
    if base.is_empty() {
        return false;
    }
    let mut parts = base.split('.');
    let first = parts.next().unwrap_or("");
    if !is_ident(first) {
        return false;
    }
    for p in parts {
        if !is_ident(p) {
            return false;
        }
    }
    true
}

fn parse_place<'a>(s: &'a str) -> CodexPlace<'a> {
    let t = s.trim();
    if t.eq_ignore_ascii_case("memory") {
        CodexPlace::Memory
    } else if t.eq_ignore_ascii_case("store") {
        CodexPlace::Store
    } else if t.eq_ignore_ascii_case("field") {
        CodexPlace::Field
    } else if t.eq_ignore_ascii_case("workspace") {
        CodexPlace::Workspace
    } else if t.eq_ignore_ascii_case("border") {
        CodexPlace::Border
    } else if t.eq_ignore_ascii_case("outside")
        || t.starts_with("outside ")
        || t.starts_with("outside —")
    {
        CodexPlace::Outside
    } else if let Some(rest) = t.strip_prefix("inside ") {
        let r = rest.trim();
        if let Some(inner) = r.strip_prefix('[').and_then(|x| x.strip_suffix(']')) {
            if is_ident(inner) {
                return CodexPlace::Inside(inner);
            }
        }
        CodexPlace::Unknown(t)
    } else {
        CodexPlace::Unknown(t)
    }
}

fn parse_result<'a>(
    raw: &'a str,
) -> Result<(&'a str, Option<&'a str>, Option<u8>), &'static str> {
    let s = raw.trim();
    let rest = s
        .strip_prefix('[')
        .ok_or("result must start with [<name>]")?;
    let end = rest.find(']').ok_or("unclosed [name] in result")?;
    let name = &rest[..end];
    if !is_ident(name) {
        return Err("invalid result identifier");
    }
    let mut tail = rest[end + 1..].trim();
    if tail.is_empty() {
        return Ok((name, None, None));
    }
    let mut check: Option<&'a str> = None;
    let mut strength: Option<u8> = None;

    if let Some(after_check) = tail.strip_prefix("check ") {
        if let Some(pos) = after_check.find(" strength ") {
            let expr = after_check[..pos].trim();
            if expr.is_empty() {
                return Err("empty check expression in result");
            }
            check = Some(expr);
            tail = after_check[pos + 1..].trim();
        } else {
            let expr = after_check.trim();
            if expr.is_empty() {
                return Err("empty check expression in result");
            }
            check = Some(expr);
            tail = "";
        }
    }

    if !tail.is_empty() {
        if let Some(after_str) = tail.strip_prefix("strength ") {
            let v: u8 = after_str
                .trim()
                .parse()
                .map_err(|_| "strength must be an integer 1..100")?;
            if v == 0 || v > 100 {
                return Err("strength must be in 1..100");
            }
            strength = Some(v);
        } else {
            return Err("unexpected trailing clause in result (expected check or strength)");
        }
    }

    Ok((name, check, strength))
}

/// Tokenize `key=value` pairs without splitting inside quotes `"..."` or parentheses `(...)`.
fn parse_kv_args<'a>(
    mut rest: &'a str,
    out: &mut [Arg<'a>; MAX_ARGS],
) -> Result<usize, &'static str> {
    let mut n = 0usize;
    let bytes = rest.as_bytes();
    let mut i = 0usize;
    while i < bytes.len() {
        while i < bytes.len() && bytes[i].is_ascii_whitespace() {
            i += 1;
        }
        if i >= bytes.len() {
            break;
        }
        let key_start = i;
        while i < bytes.len() && bytes[i] != b'=' && !bytes[i].is_ascii_whitespace() {
            i += 1;
        }
        if i >= bytes.len() || bytes[i] != b'=' {
            return Err("arguments must use key=value syntax");
        }
        let key = &rest[key_start..i];
        if !is_ident(key) {
            return Err("invalid argument key");
        }
        i += 1; // skip '='
        if i >= bytes.len() {
            return Err("missing value after '='");
        }
        let val_start = i;
        let mut in_quote = false;
        let mut paren_depth: i32 = 0;
        let mut bracket_depth: i32 = 0;
        while i < bytes.len() {
            let b = bytes[i];
            if in_quote {
                if b == b'"' {
                    in_quote = false;
                }
            } else {
                match b {
                    b'"' => in_quote = true,
                    b'(' => paren_depth += 1,
                    b')' => {
                        paren_depth -= 1;
                        if paren_depth < 0 {
                            return Err("unmatched ')' in argument");
                        }
                    }
                    b'[' => bracket_depth += 1,
                    b']' => {
                        bracket_depth -= 1;
                        if bracket_depth < 0 {
                            return Err("unmatched ']' in argument");
                        }
                    }
                    _ if b.is_ascii_whitespace() && paren_depth == 0 && bracket_depth == 0 => break,
                    _ => {}
                }
            }
            i += 1;
        }
        if in_quote {
            return Err("unclosed string quote in argument");
        }
        if paren_depth != 0 {
            return Err("unclosed '(' in argument");
        }
        if bracket_depth != 0 {
            return Err("unclosed '[' in argument");
        }
        let raw_val = &rest[val_start..i];
        let val = raw_val
            .strip_prefix('"')
            .and_then(|v| v.strip_suffix('"'))
            .unwrap_or(raw_val);
        if n >= MAX_ARGS {
            return Err("triad exceeds maximum 12 arguments");
        }
        out[n] = Arg { key, val };
        n += 1;
    }
    let _ = &mut rest;
    Ok(n)
}

fn parse_that<'a>(
    raw: &'a str,
    args_out: &mut [Arg<'a>; MAX_ARGS],
) -> Result<(AtomKind, usize), &'static str> {
    let s = raw.trim();
    if s.is_empty() {
        return Err("empty that clause");
    }
    let (atom_word, rest) = match s.find(|c: char| c.is_ascii_whitespace()) {
        Some(idx) => (&s[..idx], s[idx..].trim()),
        None => (s, ""),
    };
    let spec = lookup(atom_word).ok_or("unknown atom (not in the 22-atom Codex v1)")?;

    match spec.kind {
        AtomKind::Expr => {
            if rest.is_empty() {
                return Err("expr requires an expression");
            }
            args_out[0] = Arg { key: "expr", val: rest };
            Ok((AtomKind::Expr, 1))
        }
        AtomKind::Text => {
            let inner = rest
                .strip_prefix('"')
                .and_then(|v| v.strip_suffix('"'))
                .ok_or("text requires a quoted template string")?;
            args_out[0] = Arg {
                key: "template",
                val: inner,
            };
            Ok((AtomKind::Text, 1))
        }
        AtomKind::On => {
            let (lhs, rhs) = rest
                .split_once("->")
                .ok_or("on rule requires '->' before effects")?;
            let lhs = lhs.trim();
            let rhs = rhs.trim();
            if lhs.is_empty() || rhs.is_empty() {
                return Err("on rule needs both trigger and effect");
            }
            if lhs.contains("[when ") {
                return Err("do not wrap 'when' in square brackets");
            }
            let (trigger, when_opt) = if let Some((trig, cond)) = lhs.split_once(" when ") {
                (trig.trim(), Some(cond.trim()))
            } else {
                (lhs, None)
            };
            if !(trigger.starts_with('[') && trigger.ends_with(']')) {
                return Err("on trigger must be a [result] reference");
            }
            // Validate every semicolon-separated effect starts with a known verb.
            for eff in rhs.split(';') {
                let e = eff.trim();
                let verb = e.split_whitespace().next().unwrap_or("");
                if !matches!(verb, "set" | "push" | "update" | "delete" | "clear") {
                    return Err("on effect must start with set, push, update, delete, or clear");
                }
            }
            let mut n = 0;
            args_out[n] = Arg {
                key: "trigger",
                val: trigger,
            };
            n += 1;
            if let Some(w) = when_opt {
                if w.is_empty() {
                    return Err("empty when condition in on rule");
                }
                args_out[n] = Arg { key: "when", val: w };
                n += 1;
            }
            args_out[n] = Arg {
                key: "effects",
                val: rhs,
            };
            n += 1;
            Ok((AtomKind::On, n))
        }
        _ => {
            let count = parse_kv_args(rest, args_out)?;
            Ok((spec.kind, count))
        }
    }
}

fn check_coord_bounds(val: &str) -> Result<(), &'static str> {
    // Handles `x1,y1..x2,y2` or `x,y` where each component is either a number 0..=100 or `[ref]`.
    for pair in val.split("..") {
        for part in pair.split(',') {
            let p = part.trim();
            if p.is_empty() {
                return Err("empty coordinate component");
            }
            if p.starts_with('[') && p.ends_with(']') {
                continue;
            }
            let v: f64 = p
                .parse()
                .map_err(|_| "coordinate must be a 0..100 number or [ref]")?;
            if !(0.0..=100.0).contains(&v) {
                return Err("coordinate outside 0..100 range");
            }
        }
    }
    Ok(())
}

#[derive(Clone, Copy, PartialEq, Eq)]
enum RefUse {
    Value,
    Template,
    Trigger,
    Cell,
    Link,
}

fn check_reference(
    inner: &str,
    usage: RefUse,
    triads: &[Triad<'_>],
    repeat_vars: &[&str],
) -> Result<(), &'static str> {
    if !is_ref_inner(inner) {
        return Err("malformed [reference] syntax");
    }
    let path = match inner.split_once(':') {
        Some((path, _)) if usage == RefUse::Template => path,
        Some(_) => return Err("format suffixes are only valid in text templates"),
        None => inner,
    };
    let (base, prop) = path.split_once('.').unwrap_or((path, ""));
    let Some(result) = triads.iter().find(|item| item.name == base) else {
        if matches!(usage, RefUse::Link | RefUse::Value | RefUse::Template)
            && (matches!(base, "mother" | "harbour") || repeat_vars.contains(&base))
        {
            return Ok(());
        }
        if triads.iter().any(|item| item.name.eq_ignore_ascii_case(base)) {
            return Err("reference must match the result name's case");
        }
        return Err("reference points to an undefined result name");
    };
    let atom = result.atom.ok_or("reference has no held atom")?;
    match usage {
        RefUse::Trigger => match (atom, prop) {
            (AtomKind::Tick, "" | "pulse")
            | (AtomKind::Button | AtomKind::Input, "")
            | (AtomKind::Pointer, "click") => Ok(()),
            _ => Err("trigger requires a tick, button, input or pointer.click event"),
        },
        RefUse::Cell => match (atom, prop) {
            (AtomKind::Cell, "") => Ok(()),
            _ => Err("set and bind require a writable cell"),
        },
        RefUse::Link => Ok(()),
        RefUse::Value | RefUse::Template => match (atom, prop) {
            (AtomKind::Tick, "dt") => Ok(()),
            (AtomKind::Tick, _) => Err("tick is an event, not a value; use on [name] to update a cell, or [name.dt] for interval seconds"),
            (AtomKind::Button | AtomKind::Input, _) => Err("event is not a value; read a cell instead"),
            (AtomKind::Cell | AtomKind::Expr | AtomKind::Text, "") => Ok(()),
            (AtomKind::Cell | AtomKind::Expr | AtomKind::Text, _) => Err("scalar result has no properties"),
            (AtomKind::Clock, "year" | "month" | "day" | "weekday" | "hour" | "min" | "sec" | "ms") => Ok(()),
            (AtomKind::Clock, _) => Err("clock needs a time property such as .sec"),
            (AtomKind::Pointer, "x" | "y" | "down" | "click") => Ok(()),
            (AtomKind::Pointer, _) => Err("pointer needs .x, .y, .down or .click"),
            (AtomKind::Box | AtomKind::Shape | AtomKind::Label | AtomKind::Surface
                | AtomKind::Repeat | AtomKind::Embed | AtomKind::Slider | AtomKind::On, _) =>
                Err("result has no scalar value; read a cell or expression instead"),
            _ => Ok(()),
        },
    }
}

type RefError<'a> = (&'static str, &'a str);

fn check_refs_in<'a>(
    s: &'a str,
    usage: RefUse,
    triads: &[Triad<'_>],
    repeat_vars: &[&str],
) -> Result<(), RefError<'a>> {
    if matches!(usage, RefUse::Trigger | RefUse::Cell) {
        let inner = s.strip_prefix('[').and_then(|rest| rest.strip_suffix(']'))
            .ok_or(("expected a single [reference]", s))?;
        return check_reference(inner, usage, triads, repeat_vars).map_err(|why| (why, s));
    }
    let bytes = s.as_bytes();
    let mut i = 0usize;
    while i < bytes.len() {
        if bytes[i] == b'[' {
            let start = i + 1;
            let mut end = start;
            while end < bytes.len() && bytes[end] != b']' {
                end += 1;
            }
            if end >= bytes.len() {
                return Err(("unclosed '[' reference", &s[i..]));
            }
            let inner = &s[start..end];
            check_reference(inner, usage, triads, repeat_vars)
                .map_err(|why| (why, &s[i..=end]))?;
            i = end + 1;
        } else {
            i += 1;
        }
    }
    Ok(())
}

fn check_triad_refs<'a>(
    item: &Triad<'a>,
    triads: &[Triad<'_>],
    repeat_vars: &[&str],
) -> Result<(), RefError<'a>> {
    let check = |text, usage| check_refs_in(text, usage, triads, repeat_vars);
    check(item.there_raw, RefUse::Link)?;
    for arg in &item.args[..item.arg_count] {
        let usage = match (item.atom, arg.key) {
            (Some(AtomKind::On), "trigger") => RefUse::Trigger,
            (Some(AtomKind::Http), key) if key.eq_ignore_ascii_case("on") => RefUse::Trigger,
            (Some(AtomKind::Input | AtomKind::Slider), key) if key.eq_ignore_ascii_case("bind") => RefUse::Cell,
            (Some(AtomKind::Text), _) => RefUse::Template,
            (Some(AtomKind::On), "effects") => {
                for effect in arg.val.split(';').map(str::trim) {
                    if let Some(rest) = effect.strip_prefix("set ") {
                        let (target, value) = rest.split_once('=')
                            .ok_or(("expected set [cell] = <expr>", effect))?;
                        check(target.trim(), RefUse::Cell)?;
                        check(value, RefUse::Value)?;
                    } else {
                        check(effect, RefUse::Value)?;
                    }
                }
                continue;
            }
            (Some(AtomKind::Pointer), key) if key.eq_ignore_ascii_case("in") => RefUse::Link,
            _ => RefUse::Value,
        };
        check(arg.val, usage)?;
    }
    if let Some(condition) = item.check {
        check(condition, RefUse::Value)?;
    }
    Ok(())
}

/// Parse and strictly validate a Codex v1 field with zero heap allocation.
pub fn read<'a>(src: &'a str) -> CodexField<'a> {
    let mut f = CodexField {
        name: "",
        triads: [Triad::EMPTY; CODEX_MAX],
        count: 0,
        overflow: false,
        header_err: None,
    };

    let trimmed = src.trim();
    if trimmed.is_empty() {
        f.header_err = Some("empty field");
        return f;
    }
    if trimmed.contains("```") {
        f.header_err = Some("markdown code fences are not valid Trio field syntax");
        return f;
    }

    let mut lines = trimmed.lines();
    let first = lines.next().unwrap_or("").trim();
    match first.strip_prefix("field:") {
        Some(n) => {
            let name = n.trim();
            if name.is_empty() {
                f.header_err = Some("field: header needs a name");
                return f;
            }
            f.name = name;
        }
        None => {
            f.header_err = Some("field must begin with 'field: <name>'");
            return f;
        }
    }

    // Parse blank-line separated triad blocks.
    let mut cur_there: Option<&'a str> = None;
    let mut cur_that: Option<&'a str> = None;
    let mut cur_res: Option<&'a str> = None;
    let mut block_err: Option<&'static str> = None;
    let mut in_block = false;

    let flush = |f: &mut CodexField<'a>,
                 there: &mut Option<&'a str>,
                 that: &mut Option<&'a str>,
                 res: &mut Option<&'a str>,
                 err: &mut Option<&'static str>,
                 active: &mut bool| {
        if !*active {
            return;
        }
        *active = false;
        if f.count >= CODEX_MAX {
            f.overflow = true;
            *there = None;
            *that = None;
            *res = None;
            *err = None;
            return;
        }
        let mut t = Triad::EMPTY;
        t.there_raw = there.unwrap_or("");
        t.that_raw = that.unwrap_or("");
        t.result_raw = res.unwrap_or("");

        if let Some(e) = *err {
            t.status = TriadStatus::Refused(e);
        } else if there.is_none() || that.is_none() || res.is_none() {
            t.status = TriadStatus::Refused("incomplete triad (must have there:, that:, and result:)");
        } else {
            t.place = parse_place(t.there_raw);
            match parse_result(t.result_raw) {
                Err(e) => t.status = TriadStatus::Refused(e),
                Ok((name, check, strength)) => {
                    t.name = name;
                    t.check = check;
                    t.strength = strength;
                    if matches!(t.place, CodexPlace::Outside) {
                        t.status = TriadStatus::Witnessed;
                    } else if matches!(t.place, CodexPlace::Unknown(_)) {
                        t.status = TriadStatus::Refused("unknown there: place");
                    } else {
                        match parse_that(t.that_raw, &mut t.args) {
                            Err(e) => t.status = TriadStatus::Refused(e),
                            Ok((atom, argc)) => {
                                t.atom = Some(atom);
                                t.arg_count = argc;
                                let spec = ATOMS.iter().find(|a| a.kind == atom).unwrap();
                                if (spec.places & t.place.mask()) == 0 {
                                    t.status = TriadStatus::Refused("atom cannot stand in this there: place");
                                } else {
                                    t.status = TriadStatus::Held;
                                }
                            }
                        }
                    }
                }
            }
        }

        f.triads[f.count] = t;
        f.count += 1;
        *there = None;
        *that = None;
        *res = None;
        *err = None;
    };

    let mut visuals = false;
    for raw in lines {
        let l = raw.trim();
        if l.starts_with("visual:") {
            visuals = true;
            continue;
        }
        if visuals && !l.is_empty() {
            f.header_err = Some("visual declarations must follow all triads");
            return f;
        }
        if l.is_empty() {
            flush(
                &mut f,
                &mut cur_there,
                &mut cur_that,
                &mut cur_res,
                &mut block_err,
                &mut in_block,
            );
            continue;
        }
        in_block = true;
        if let Some(v) = l.strip_prefix("there:") {
            if cur_there.is_some() {
                block_err = Some("duplicate there: in one triad");
            }
            cur_there = Some(v.trim());
        } else if let Some(v) = l.strip_prefix("that:") {
            if cur_that.is_some() {
                block_err = Some("multiple that: lines under one there: (each item needs its own triad)");
            }
            cur_that = Some(v.trim());
        } else if let Some(v) = l.strip_prefix("result:") {
            if cur_res.is_some() {
                block_err = Some("duplicate result: in one triad");
            }
            cur_res = Some(v.trim());
        } else if block_err.is_none() {
            block_err = Some("unexpected line outside there:/that:/result:");
        }
    }
    flush(
        &mut f,
        &mut cur_there,
        &mut cur_that,
        &mut cur_res,
        &mut block_err,
        &mut in_block,
    );

    // Second pass: duplicate names, inks, coordinate bounds, and `[ref]` resolution.
    let mut repeat_vars: [&'a str; CODEX_MAX] = [""; CODEX_MAX];
    let mut rep_count = 0usize;

    for i in 0..f.count {
        let name = f.triads[i].name;
        if !name.is_empty() && f.triads[..i].iter().any(|item| item.name.eq_ignore_ascii_case(name)) {
            f.triads[i].status = TriadStatus::Refused("duplicate result [name]");
        }
        if f.triads[i].atom == Some(AtomKind::Repeat) {
            if let Some(v) = f.triads[i].arg("as") {
                if is_ident(v) && rep_count < CODEX_MAX {
                    repeat_vars[rep_count] = v;
                    rep_count += 1;
                }
            }
        }
    }

    for i in 0..f.count {
        if !f.triads[i].held() {
            continue;
        }
        let mut reason: Option<&'static str> = None;
        // Validate inks and 0..100 coords on key=value args.
        for a in &f.triads[i].args[..f.triads[i].arg_count] {
            if matches!(a.key, "ink" | "fill" | "border") {
                if !a.val.starts_with('[') && crate::field::ink(a.val).is_none() {
                    reason = Some("unknown ink name");
                    break;
                }
            } else if matches!(a.key, "rect" | "at" | "to") {
                if let Err(e) = check_coord_bounds(a.val) {
                    reason = Some(e);
                    break;
                }
            }
        }
        if reason.is_none() {
            if let Err((why, reference)) =
                check_triad_refs(&f.triads[i], f.triads(), &repeat_vars[..rep_count])
            {
                reason = Some(why);
                f.triads[i].bad_ref = Some(reference);
            }
        }
        if let Some(e) = reason {
            f.triads[i].status = TriadStatus::Refused(e);
        }
    }

    if visuals {
        for line in trimmed.lines().map(str::trim).filter(|line| line.starts_with("visual:")) {
            if let Err(why) = attach_visual(&mut f, line) {
                f.header_err = Some(why);
                break;
            }
        }
    }
    f
}

fn attach_visual<'a>(field: &mut CodexField<'a>, line: &'a str) -> Result<(), &'static str> {
    let ring = ProgressRing::parse(line)?;
    for name in [ring.value, ring.maximum].into_iter().filter_map(bare_name) {
        let source = field.triads().iter().find(|item| item.held() && item.name == name);
        if !source.is_some_and(|item| {
            item.atom == Some(AtomKind::Expr)
                || (item.atom == Some(AtomKind::Cell) && item.arg("type").unwrap_or("num") == "num")
        }) {
            return Err("ring values must name numeric cells or expressions");
        }
    }
    let target = field.triads[..field.count].iter_mut()
        .find(|item| item.held() && item.name == ring.label && item.atom == Some(AtomKind::Label))
        .ok_or("ring target must name a label")?;
    if target.ring.is_some() {
        return Err("only one ring is allowed per label");
    }
    target.ring = Some(ring);
    Ok(())
}

/// Format an honest confession strip naming every refused triad and why.
pub fn write_confession(f: &CodexField<'_>, out: &mut impl Write) -> fmt::Result {
    if let Some(e) = f.header_err {
        return writeln!(out, "codex refused: {}", e);
    }
    writeln!(
        out,
        "codex field \"{}\": {} held, {} refused (capacity {})",
        f.name,
        f.held_count(),
        f.refused_count(),
        CODEX_MAX
    )?;
    if f.overflow {
        writeln!(out, "  overflow: field exceeds {} triads", CODEX_MAX)?;
    }
    for (idx, t) in f.triads().iter().enumerate() {
        if let TriadStatus::Refused(why) = t.status {
            if let Some(reference) = t.bad_ref {
                writeln!(out, "  refused [{}] at {}: {}", t.name, reference, why)?;
            } else if !t.name.is_empty() {
                writeln!(out, "  refused [{}]: {}", t.name, why)?;
            } else {
                writeln!(out, "  refused triad #{}: {}", idx + 1, why)?;
            }
        }
    }
    Ok(())
}
