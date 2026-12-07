//! read — the field's words, read with no hardware at all. It knows exactly the nouns the
//! Windows substrate's Metal.cs knows, and says the same reasons when it cannot hold one:
//!   the time of day [, in large|small digits] [, hours and minutes | , hours, minutes and seconds]
//!   the seconds since the machine woke [, counting up]
//! each standing on pixels, at the middle, or under another shown result. Anything else
//! is not holdable by this substrate, and the strip says so; nothing is guessed.

use core::fmt::{self, Write};

pub const MAX: usize = 16;

#[derive(Clone, Copy, PartialEq, Eq)]
pub enum Noun {
    Face { seconds: bool },
    Timer,
}

impl Noun {
    fn name(self) -> &'static str {
        match self {
            Noun::Face { .. } => "face",
            Noun::Timer => "timer",
        }
    }
    fn place_why(self) -> &'static str {
        match self {
            Noun::Face { .. } => "the time of day is shown only on pixels, at the middle or under a shown result",
            Noun::Timer => "the seconds awake are shown only on pixels, at the middle or under a shown result",
        }
    }
}

#[derive(Clone, Copy, PartialEq, Eq)]
pub enum Place {
    Middle,
    Under(&'static str),
}

#[derive(Clone, Copy)]
pub enum RefWhy {
    Nobody,
    Twice,
    Itself,
    NotShown,
    NotHeld,
}

#[derive(Clone, Copy)]
pub enum Why {
    NoNoun(&'static str),
    Unread(Noun, &'static str, bool),
    Place(Noun),
    NotOffered(Noun, &'static str),
    Ref(Noun, RefWhy, &'static str),
    TooLong,
}

impl fmt::Display for Why {
    fn fmt(&self, f: &mut fmt::Formatter) -> fmt::Result {
        match *self {
            Why::NoNoun(p) => write!(f, "no noun begins with “{}”", p),
            Why::Unread(n, p, twice) => write!(f, "{}: unread — {}{}", n.name(), p, if twice { " (said twice)" } else { "" }),
            Why::Place(n) => write!(f, "{}: {}", n.name(), n.place_why()),
            Why::NotOffered(n, place) => write!(f, "{}: the machine does not offer {}", n.name(), place),
            Why::Ref(n, why, x) => match why {
                RefWhy::Nobody => write!(f, "{}: its place [{}] is named by no intention", n.name(), x),
                RefWhy::Twice => write!(f, "{}: its place [{}] is named twice", n.name(), x),
                RefWhy::Itself => write!(f, "{}: its place [{}] is itself", n.name(), x),
                RefWhy::NotShown => write!(f, "{}: its place must be a face or timer; [{}] is not one", n.name(), x),
                RefWhy::NotHeld => write!(f, "{}: its place [{}] is not held", n.name(), x),
            },
            Why::TooLong => write!(f, "more than this hand can read at once"),
        }
    }
}

#[derive(Clone, Copy)]
pub struct Intention {
    pub there: &'static str,
    pub that: &'static str,
    pub result: &'static str,
    pub outside: bool,
    pub noun: Option<Noun>,
    pub place: Place,
    pub why: Option<Why>,
}

impl Intention {
    const EMPTY: Intention = Intention { there: "", that: "", result: "", outside: false, noun: None, place: Place::Middle, why: None };

    pub fn held(&self) -> bool {
        !self.outside && self.noun.is_some() && self.why.is_none()
    }

    /// The name its result gives it: up to a dash, one bracket pair stripped.
    pub fn name(&self) -> &'static str {
        let r = cut_at_dash(self.result).trim();
        if r.len() > 1 && r.starts_with('[') && r.ends_with(']') { r[1..r.len() - 1].trim() } else { r }
    }

    /// How the strip names it: its result, up to a dash.
    pub fn short(&self) -> &'static str {
        cut_at_dash(self.result).trim()
    }
}

pub struct Field {
    pub name: &'static str,
    pub all: [Intention; MAX],
    pub count: usize,
    pub overflow: bool,
}

impl Field {
    pub fn intentions(&self) -> &[Intention] {
        &self.all[..self.count]
    }
    pub fn holds(&self, noun: fn(Noun) -> bool) -> Option<Noun> {
        self.intentions().iter().filter(|i| i.held()).filter_map(|i| i.noun).find(|n| noun(*n))
    }
    pub fn place_of(&self, noun: fn(Noun) -> bool) -> Place {
        self.intentions().iter().find(|i| i.held() && i.noun.map_or(false, noun)).map_or(Place::Middle, |i| i.place)
    }
    pub fn holdable(&self) -> usize {
        self.intentions().iter().filter(|i| !i.outside).count()
    }
    pub fn held(&self) -> usize {
        self.intentions().iter().filter(|i| i.held()).count()
    }
}

/// Reads the field's text against the machine as the hands found it.
pub fn read(text: &'static str, pixels: bool, clock: bool) -> Field {
    let mut f = Field { name: "", all: [Intention::EMPTY; MAX], count: 0, overflow: false };
    let mut current: Option<Intention> = None;
    for line in text.lines() {
        let line = line.trim();
        if let Some(v) = key(line, "field:") {
            f.name = v;
        } else if let Some(v) = key(line, "there:") {
            if let Some(it) = current.take() {
                push(&mut f, it);
            }
            current = Some(Intention { there: v, ..Intention::EMPTY });
        } else if let Some(v) = key(line, "that:") {
            if let Some(it) = current.as_mut() {
                it.that = v;
            }
        } else if let Some(v) = key(line, "result:") {
            if let Some(it) = current.as_mut() {
                it.result = v;
            }
        }
    }
    if let Some(it) = current.take() {
        push(&mut f, it);
    }
    for i in 0..f.count {
        let it = &mut f.all[i];
        if starts_with_ci(it.there.trim(), "outside") {
            it.outside = true;
            continue;
        }
        reading(it, pixels, clock);
    }
    cascade(&mut f);
    f
}

fn push(f: &mut Field, it: Intention) {
    if f.count < MAX {
        f.all[f.count] = it;
        f.count += 1;
    } else {
        f.overflow = true;
    }
}

fn key(line: &'static str, k: &str) -> Option<&'static str> {
    if starts_with_ci(line, k) { Some(line[k.len()..].trim()) } else { None }
}

/// One intention against the two nouns: its head, its pieces, its place, the machine.
fn reading(it: &mut Intention, pixels: bool, clock: bool) {
    let mut p = [""; 8];
    let n = match pieces(it.that, &mut p) {
        Some(n) => n,
        None => {
            it.why = Some(Why::TooLong);
            return;
        }
    };
    if n == 0 {
        it.why = Some(Why::NoNoun(""));
        return;
    }
    let p = &p[..n];

    let noun = if let Some(seconds) = face(p) {
        Noun::Face { seconds }
    } else if same(p[0], "the seconds since the machine woke") {
        let mut said = false;
        for piece in &p[1..] {
            if !same(piece, "counting up") {
                it.noun = Some(Noun::Timer);
                it.why = Some(Why::Unread(Noun::Timer, piece, false));
                return;
            }
            if said {
                it.noun = Some(Noun::Timer);
                it.why = Some(Why::Unread(Noun::Timer, piece, true));
                return;
            }
            said = true;
        }
        Noun::Timer
    } else {
        it.why = Some(Why::NoNoun(p[0]));
        return;
    };
    it.noun = Some(noun);

    match place(it.there) {
        Some(at) => it.place = at,
        None => {
            it.why = Some(Why::Place(noun));
            return;
        }
    }
    if !pixels {
        it.why = Some(Why::NotOffered(noun, "pixels"));
    } else if !clock {
        it.why = Some(Why::NotOffered(noun, "a clock"));
    }
}

/// The time of day, read across the whole that: Some(seconds shown) when it is one.
fn face(p: &[&str]) -> Option<bool> {
    if !same(p[0], "the time of day") {
        return None;
    }
    let rest = &p[1..];
    let mut i = 0;
    if i < rest.len() && (same(rest[i], "in large digits") || same(rest[i], "in small digits")) {
        i += 1;
    }
    let mut seconds = false;
    if i < rest.len() && same(rest[i], "hours and minutes") {
        i += 1;
    } else if i + 1 < rest.len() && same(rest[i], "hours") && same(rest[i + 1], "minutes and seconds") {
        seconds = true;
        i += 2;
    }
    if i == rest.len() { Some(seconds) } else { None }
}

/// pixels · pixels, at the middle · pixels, under [name]
fn place(there: &'static str) -> Option<Place> {
    let t = there.trim();
    if same(t, "pixels") || same(t, "pixels, at the middle") {
        return Some(Place::Middle);
    }
    let lead = "pixels, under [";
    if starts_with_ci(t, lead) && t.ends_with(']') {
        let name = &t[lead.len()..t.len() - 1];
        if !name.is_empty() && name.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'_' || b == b'-') {
            return Some(Place::Under(name));
        }
    }
    None
}

/// A reading that stands under a result which is missing, of the wrong kind or not held is
/// itself unheld; repeated until nothing changes, so a chain falls together.
fn cascade(f: &mut Field) {
    let mut changed = true;
    while changed {
        changed = false;
        for i in 0..f.count {
            let it = f.all[i];
            if !it.held() {
                continue;
            }
            let x = match it.place {
                Place::Under(x) => x,
                Place::Middle => continue,
            };
            let mut named = 0;
            let mut target = 0;
            for j in 0..f.count {
                if f.all[j].name().eq_ignore_ascii_case(x) {
                    named += 1;
                    target = j;
                }
            }
            let why = if named == 0 {
                Some(RefWhy::Nobody)
            } else if named > 1 {
                Some(RefWhy::Twice)
            } else if target == i {
                Some(RefWhy::Itself)
            } else if f.all[target].outside || f.all[target].noun.is_none() {
                Some(RefWhy::NotShown)
            } else if !f.all[target].held() {
                Some(RefWhy::NotHeld)
            } else {
                None
            };
            if let Some(w) = why {
                f.all[i].why = Some(Why::Ref(it.noun.unwrap(), w, x));
                changed = true;
            }
        }
    }
}

// ---- words ----

/// Pieces of a that-clause: split at commas and dashes; a leading "and" joins, it does not mean.
/// None when there are more pieces than this hand holds.
fn pieces(that: &'static str, out: &mut [&'static str; 8]) -> Option<usize> {
    let mut n = 0;
    let mut start = 0;
    let bytes = that.as_bytes();
    let mut add = |piece: &'static str, n: &mut usize| -> bool {
        let mut p = piece.trim().trim_end_matches('.').trim();
        if *n > 0 && starts_with_ci(p, "and ") {
            p = p[4..].trim();
        }
        if p.is_empty() {
            return true;
        }
        if *n == out.len() {
            return false;
        }
        out[*n] = p;
        *n += 1;
        true
    };
    for (i, c) in that.char_indices() {
        let cut = c == ',' || c == '—' || c == '–'
            || (c == '-' && i > 0 && bytes[i - 1] == b' ' && bytes.get(i + 1) == Some(&b' '));
        if cut {
            if !add(&that[start..i], &mut n) {
                return None;
            }
            start = i + c.len_utf8();
        }
    }
    if !add(&that[start..], &mut n) {
        return None;
    }
    Some(n)
}

fn cut_at_dash(r: &'static str) -> &'static str {
    if let Some(i) = r.find('—') {
        if i > 0 {
            return &r[..i];
        }
    }
    if let Some(i) = r.find(" - ") {
        if i > 0 {
            return &r[..i];
        }
    }
    r
}

/// Equal, ignoring ASCII case and runs of white space.
fn same(a: &str, b: &str) -> bool {
    let mut x = a.split_whitespace();
    let mut y = b.split_whitespace();
    loop {
        match (x.next(), y.next()) {
            (None, None) => return true,
            (Some(p), Some(q)) if p.eq_ignore_ascii_case(q) => continue,
            _ => return false,
        }
    }
}

fn starts_with_ci(s: &str, lead: &str) -> bool {
    s.len() >= lead.len() && s.is_char_boundary(lead.len()) && s[..lead.len()].eq_ignore_ascii_case(lead)
}

// ---- the strip ----

/// The honesty strip, worded as the Windows substrate words it.
pub fn strip(f: &Field, pixels: bool, clock: bool, witness: bool, out: &mut impl Write) -> fmt::Result {
    write!(out, "{} of {} intentions held", f.held(), f.holdable())?;
    for it in f.intentions().iter().filter(|i| i.outside) {
        write!(out, "  ·  outside, not ours to hold: “{}”", it.short())?;
    }
    let mut first = true;
    for it in f.intentions().iter().filter(|i| !i.outside && !i.held()) {
        write!(out, "{}“{}”", if first { "  ·  not holdable by this substrate: " } else { ", " }, it.short())?;
        if let Some(w) = it.why {
            write!(out, " ({})", w)?;
        }
        first = false;
    }
    if f.overflow {
        write!(out, "  ·  more than {} intentions: the rest were not read", MAX)?;
    }
    let metal_only = f.count > 0 && f.held() == f.count;
    if metal_only {
        write!(out, "  ·  of all the machine offers, this field uses pixels and a clock — nothing more")?;
    } else {
        write!(out, "  ·  this substrate asks the machine only for pixels and a clock: ")?;
        match (pixels, clock) {
            (true, true) => write!(out, "both offered")?,
            (true, false) => write!(out, "pixels offered — not a clock")?,
            (false, true) => write!(out, "a clock offered — not pixels")?,
            (false, false) => write!(out, "neither offered")?,
        }
    }
    if f.holds(|n| matches!(n, Noun::Face { .. })).is_some() {
        write!(out, "  ·  the time of day is the clock chip's own; it knows no time zone")?;
    }
    if witness {
        write!(out, "  ·  witness: this strip also goes out the serial line, for tests")?;
    }
    Ok(())
}
