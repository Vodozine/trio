//! Small, bounded value graph. No application names, allocation, hardware or recursion.
//! Named text compositions are definitions; a projection reuses their named result.
use crate::field::{Field, Noun, Place, Rgb, Why, MAX};

pub const TEXT_MAX: usize = 96;
/// Parts one text may join: its own limit, not the field's.
pub const JOIN_MAX: usize = 16;

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Part { Hour, Minute, Second }

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Binding<'a> {
    Clock(Part),
    Digits { source: &'a str, width: u8 },
    Join(&'a str),
    Show { source: &'a str, ink: Rgb },
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Text { bytes: [u8; TEXT_MAX], len: usize }
impl Text {
    pub const EMPTY: Self = Self { bytes: [0; TEXT_MAX], len: 0 };
    pub fn as_str(&self) -> &str { core::str::from_utf8(&self.bytes[..self.len]).unwrap_or("") }
    fn append(&mut self, s: &str) -> Result<(), &'static str> {
        if self.len + s.len() > TEXT_MAX { return Err("composed text exceeds 96 bytes"); }
        self.bytes[self.len..self.len + s.len()].copy_from_slice(s.as_bytes());
        self.len += s.len();
        Ok(())
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Value { Number(u8), Text(Text) }

fn reference(s: &str) -> Option<(&str, &str)> {
    let rest = s.strip_prefix('[')?;
    let end = rest.find(']')?;
    let name = &rest[..end];
    let local = name.strip_prefix("mother.").unwrap_or(name);
    if local.is_empty() || !local.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_') { return None; }
    Some((name, &rest[end + 1..]))
}

enum Token<'a> { Ref(&'a str), Literal(&'a str) }
fn token(s: &str) -> Result<(Token<'_>, &str), &'static str> {
    if s.starts_with('[') {
        let (name, rest) = reference(s).ok_or("invalid result reference")?;
        return Ok((Token::Ref(name), rest));
    }
    if let Some(rest) = s.strip_prefix('"') {
        let end = rest.find('"').ok_or("unclosed text literal")?;
        let literal = &rest[..end];
        if !literal.bytes().all(|b| (32..=126).contains(&b)) { return Err("text literals currently hold printable ASCII only"); }
        return Ok((Token::Literal(literal), &rest[end + 1..]));
    }
    Err("text joining needs quoted text or [named] values")
}

pub fn parse(s: &str) -> Result<Option<Binding<'_>>, &'static str> {
    for (words, part) in [("the hour of day", Part::Hour), ("the minute of hour", Part::Minute), ("the second of minute", Part::Second)] {
        if s.eq_ignore_ascii_case(words) { return Ok(Some(Binding::Clock(part))); }
    }
    if let Some(rest) = s.strip_prefix("text of ") {
        let (source, suffix) = reference(rest).ok_or("text of needs one [numeric result]")?;
        let width = if suffix.is_empty() { 0 } else {
            suffix.strip_prefix(", padded to ").and_then(|v| v.strip_suffix(" digits"))
                .and_then(|v| v.parse::<u8>().ok()).filter(|v| *v <= 8)
                .ok_or("digit padding must be 0 to 8 digits")?
        };
        return Ok(Some(Binding::Digits { source, width }));
    }
    if let Some(parts) = s.strip_prefix("text joining ") {
        let mut rest = parts.trim();
        if rest.is_empty() { return Err("text joining needs at least one part"); }
        let mut count = 0;
        while !rest.is_empty() {
            let (_, tail) = token(rest)?;
            count += 1;
            if count > JOIN_MAX { return Err("text joining exceeds 16 parts"); }
            if !tail.is_empty() && !tail.starts_with(char::is_whitespace) { return Err("text parts need whitespace between them"); }
            rest = tail.trim_start();
        }
        return Ok(Some(Binding::Join(parts)));
    }
    if s.starts_with('[') && s.contains(", in ") {
        let (source, suffix) = reference(s).ok_or("invalid displayed result reference")?;
        let ink = suffix.strip_prefix(", in ").and_then(crate::field::ink).ok_or("a displayed result needs ', in <named ink>'")?;
        return Ok(Some(Binding::Show { source, ink }));
    }
    Ok(None)
}

/// Position uses canvas hundredths; font size is an integer scale, and lives in there.
pub fn place<'a>(b: Binding<'a>, s: &'a str) -> Option<Place<'a>> {
    match b {
        Binding::Clock(_) => if s.eq_ignore_ascii_case("the clock") { Some(Place::Values) } else { None },
        Binding::Digits { .. } | Binding::Join(_) => if s.eq_ignore_ascii_case("the field itself") { Some(Place::Values) } else { None },
        Binding::Show { .. } => {
            let (xy, size) = s.strip_prefix("pixels, at ")?.split_once(", size ")?;
            let (x, y) = xy.split_once(',')?;
            let (x, y, scale) = (x.parse::<u8>().ok()?, y.parse::<u8>().ok()?, size.parse::<u8>().ok()?);
            if x > 100 || y > 100 || !(1..=8).contains(&scale) { return None; }
            Some(Place::TextAt { x, y, scale })
        }
    }
}

/// All nodes settle from one time snapshot, at most MAX passes. Forward references work.
pub struct Settled { pub values: [Option<Value>; MAX], pub errors: [Option<&'static str>; MAX] }

/// Borrowed view of Mother's definition graph and its evaluated snapshot.
/// A child never owns or expands this graph. Explicit `mother.` selects this scope.
pub struct Scope<'a> { pub field: &'a Field<'a>, pub settled: &'a Settled }

/// One canonical source owned by Mother, independently of any live/child field.
/// Capacity is an explicit prototype storage budget, not a language-level ceiling.
pub struct Definitions { bytes: [u8; 8192], len: usize, pub generation: u32 }
impl Definitions {
    pub const fn new() -> Self { Self { bytes: [0; 8192], len: 0, generation: 0 } }
    pub fn as_str(&self) -> &str { core::str::from_utf8(&self.bytes[..self.len]).unwrap_or("") }
    pub fn install(&mut self, text: &str, machine: crate::field::Machine) -> Result<usize, &'static str> {
        if text.len() > self.bytes.len() { return Err("Mother definition storage has no room for this text"); }
        let f = crate::field::read(text, machine);
        if f.overflow { return Err("Mother's current definition reader has no room for this many intentions"); }
        if f.count == 0 || f.held() != f.count { return Err("shared definitions contain unheld intentions; previous definitions retained"); }
        if f.intentions().iter().any(|it| !matches!(it.noun, Some(Noun::Binding(Binding::Clock(_) | Binding::Digits { .. } | Binding::Join(_)) | Noun::Environment { .. }))) {
            return Err("shared definitions must be numeric or text values, with no displays or app effects");
        }
        // Source ownership transfers into Mother only at installation, never into children.
        self.bytes[..text.len()].copy_from_slice(text.as_bytes());
        self.len = text.len();
        self.generation = self.generation.wrapping_add(1);
        Ok(f.count)
    }
}
impl Settled {
    pub fn text(&self, i: usize) -> Option<&str> {
        match self.values.get(i)?.as_ref()? { Value::Text(t) => Some(t.as_str()), _ => None }
    }
}

fn local_value<'v>(f: &Field<'_>, values: &'v [Option<Value>; MAX], name: &str) -> Result<Option<&'v Value>, &'static str> {
    let mut matches = f.intentions().iter().enumerate().filter(|(_, it)| it.name().eq_ignore_ascii_case(name));
    let (idx, it) = matches.next().ok_or("binding refers to a missing result")?;
    if matches.next().is_some() { return Err("binding refers to a duplicate result name"); }
    if !it.held() { return Err("binding depends on an unheld result"); }
    if !matches!(it.noun, Some(Noun::Binding(Binding::Clock(_) | Binding::Digits { .. } | Binding::Join(_)))) {
        return Err("binding needs a numeric or text result");
    }
    Ok(values[idx].as_ref())
}

pub fn resolve<'v>(f: &Field<'_>, values: &'v [Option<Value>; MAX], name: &str, shared: Option<&'v Scope<'_>>) -> Result<Option<&'v Value>, &'static str> {
    if let Some(name) = name.strip_prefix("mother.") {
        let scope = shared.ok_or("Mother has no shared definitions installed")?;
        return local_value(scope.field, &scope.settled.values, name)
            .map_err(|_| "Mother's named definition is missing or not held")?
            .map(Some).ok_or("Mother's named definition is not settled");
    }
    local_value(f, values, name)
}

fn evaluate(b: Binding<'_>, f: &Field<'_>, values: &[Option<Value>; MAX], time: Option<[u8; 3]>, shared: Option<&Scope<'_>>) -> Result<Option<Value>, &'static str> {
    let text = match b {
        Binding::Clock(part) => {
            let t = time.ok_or("the clock is unavailable")?;
            if t[0] > 23 || t[1] > 59 || t[2] > 59 { return Err("the clock returned an invalid time"); }
            return Ok(Some(Value::Number(t[match part { Part::Hour => 0, Part::Minute => 1, Part::Second => 2 }])));
        }
        Binding::Digits { source, width } => {
            let n = match resolve(f, values, source, shared)? {
                None => return Ok(None), Some(Value::Number(n)) => *n, _ => return Err("digit formatting needs a numeric result"),
            };
            let mut out = Text::EMPTY;
            let digits = if n >= 10 { 2 } else { 1 };
            for _ in digits..width { out.append("0")?; }
            if n >= 10 { out.append(core::str::from_utf8(&[b'0' + n / 10]).unwrap())?; }
            out.append(core::str::from_utf8(&[b'0' + n % 10]).unwrap())?;
            out
        }
        Binding::Join(parts) => {
            let mut out = Text::EMPTY;
            let mut rest = parts.trim();
            while !rest.is_empty() {
                let (part, tail) = token(rest)?;
                match part {
                    Token::Literal(s) => out.append(s)?,
                    Token::Ref(name) => match resolve(f, values, name, shared)? {
                        None => return Ok(None), Some(Value::Text(t)) => out.append(t.as_str())?,
                        _ => return Err("text joining needs text; format numeric results first"),
                    },
                }
                rest = tail.trim_start();
            }
            out
        }
        Binding::Show { source, .. } => match resolve(f, values, source, shared)? {
            None => return Ok(None), Some(Value::Text(t)) => *t, _ => return Err("display needs a text result"),
        },
    };
    Ok(Some(Value::Text(text)))
}

pub fn settle(f: &Field<'_>, time: Option<[u8; 3]>) -> Settled {
    settle_in(f, time, None)
}

pub fn settle_in(f: &Field<'_>, time: Option<[u8; 3]>, shared: Option<&Scope<'_>>) -> Settled {
    let mut out = Settled { values: [None; MAX], errors: [None; MAX] };
    for _ in 0..MAX {
        let mut changed = false;
        for (i, it) in f.intentions().iter().enumerate() {
            if !it.held() || out.values[i].is_some() || out.errors[i].is_some() { continue; }
            if let Some(Noun::Binding(b)) = it.noun {
                match evaluate(b, f, &out.values, time, shared) {
                    Ok(Some(value)) => { out.values[i] = Some(value); changed = true; }
                    Err(e) => { out.errors[i] = Some(e); changed = true; }
                    Ok(None) => {}
                }
            }
        }
        if !changed { break; }
    }
    for (i, it) in f.intentions().iter().enumerate() {
        if it.held() && matches!(it.noun, Some(Noun::Binding(_))) && out.values[i].is_none() && out.errors[i].is_none() {
            out.errors[i] = Some("binding is cyclic or depends on an unsettled result");
        }
    }
    out
}

pub fn validate_in(f: &mut Field<'_>, shared: Option<&Scope<'_>>) {
    for i in 0..f.count {
        if !matches!(f.all[i].noun, Some(Noun::Binding(_))) { continue; }
        let name = f.all[i].name();
        if name.starts_with("mother.") {
            f.all[i].why = Some(Why::Binding("mother. is reserved for shared references, not local result names"));
        } else if name.is_empty() {
            f.all[i].why = Some(Why::Binding("a binding needs a result name"));
        } else if f.intentions().iter().filter(|it| it.name().eq_ignore_ascii_case(name)).count() > 1 {
            f.all[i].why = Some(Why::Binding("duplicate result name"));
        }
    }
    // The largest possible clock components bound the text width for this subset.
    let out = settle_in(f, Some([23, 59, 59]), shared);
    for i in 0..f.count {
        if let Some(error) = out.errors[i] { f.all[i].why = Some(Why::Binding(error)); }
    }
    // Propagate specific failed dependencies after marking the first failures.
    let out = settle_in(f, Some([23, 59, 59]), shared);
    for i in 0..f.count {
        if let Some(error) = out.errors[i] { f.all[i].why = Some(Why::Binding(error)); }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{field::{self, Machine}, pixels::Surface};
    const CLOCK: &str = include_str!("../../fields/clock-defined.trio");
    const QUIET: &str = include_str!("../../fields/clock-quiet.trio");
    const SHARED: &str = include_str!("../../fields/mother-clock-definitions.trio");
    const LEFT: &str = include_str!("../../fields/shared-clock-left.trio");
    const RIGHT: &str = include_str!("../../fields/shared-clock-right.trio");
    fn machine() -> Machine {
        Machine { pixels: true, canvas: true, clock: true, keys: false, pointer: false, network: false, disk: false, sound: false }
    }
    fn text<'a>(f: &Field<'_>, s: &'a Settled, name: &str) -> &'a str {
        s.text(f.intentions().iter().position(|it| it.name() == name).unwrap()).unwrap()
    }
    #[test]
    fn clock_is_a_live_composition_and_reuses_one_named_definition() {
        let f = field::read(CLOCK, machine());
        assert_eq!((f.held(), f.count), (9, 9));
        assert!(!f.intentions().iter().any(|it| matches!(it.noun, Some(Noun::Face { .. }))));
        let a = settle(&f, Some([9, 7, 3]));
        assert_eq!(text(&f, &a, "clock-face"), "09:07:03");
        assert_eq!(text(&f, &a, "main-face"), text(&f, &a, "small-face"));
        let b = settle(&f, Some([0, 0, 0]));
        assert_eq!(text(&f, &b, "main-face"), "00:00:00");
        let c = settle(&f, Some([23, 59, 59]));
        assert_eq!(text(&f, &c, "main-face"), "23:59:59");
    }
    #[test]
    fn forward_references_reordering_and_result_prose_do_not_change_values() {
        let f = field::read(QUIET, machine());
        assert_eq!(f.held(), 6);
        assert_eq!(text(&f, &settle(&f, Some([4, 6, 8])), "main-face"), "Time 04.06");
        let chunks: Vec<_> = CLOCK.trim().split("\n\n").skip(1).collect();
        let reversed = format!("field: renamed\n\n{}", chunks.into_iter().rev().collect::<Vec<_>>().join("\n\n"));
        let reversed = reversed.replace("result: [clock-face]", "result: [clock-face] — this prose is not an instruction");
        let r = field::read(&reversed, machine());
        assert_eq!(r.held(), 9);
        assert_eq!(text(&r, &settle(&r, Some([4, 6, 8])), "main-face"), "04:06:08");
    }
    #[test]
    fn missing_duplicate_cyclic_wrong_type_and_capacity_fail_honestly() {
        for (src, expected) in [
            ("field: x\nthere: the field itself\nthat: text joining [absent]\nresult: [a]", "missing"),
            ("field: x\nthere: the field itself\nthat: text joining [b]\nresult: [a]\nthere: the field itself\nthat: text joining [a]\nresult: [b]", "cyclic"),
            ("field: x\nthere: the field itself\nthat: text joining \"a\"\nresult: [a]\nthere: the field itself\nthat: text joining \"b\"\nresult: [a]", "duplicate"),
            ("field: x\nthere: the clock\nthat: the hour of day\nresult: [h]\nthere: the field itself\nthat: text joining [h]\nresult: [t]", "format numeric"),
            ("field: x\nthere: the field itself\nthat: text joining \"a\"\nresult: [a]\nthere: the field itself\nthat: text of [a]\nresult: [b]", "numeric result"),
        ] {
            let f = field::read(src, machine());
            assert!(f.intentions().iter().any(|it| it.why.map(|w| w.to_string().contains(expected)).unwrap_or(false)), "{}", src);
        }
        let long = format!("field: long\nthere: the field itself\nthat: text joining \"{}\"\nresult: [wide]", "x".repeat(TEXT_MAX + 1));
        let f = field::read(&long, machine());
        assert_eq!(f.held(), 0);
        assert!(f.all[0].why.unwrap().to_string().contains("96 bytes"));
        let mut m = machine(); m.clock = false;
        assert_eq!(field::read(CLOCK, m).held(), 0);
        m = machine(); m.canvas = false;
        assert_eq!(field::read(CLOCK, m).held(), 7);
        assert!(settle(&field::read(CLOCK, machine()), None).errors.iter().any(Option::is_some));
        assert!(settle(&field::read(CLOCK, machine()), Some([24, 0, 0])).errors.iter().any(Option::is_some));
    }
    #[test]
    fn parser_refuses_suffixes_bad_places_and_excess_parts() {
        for s in ["text joining [a]junk", "text joining \"a\" junk", "text joining \"oops", "text of [h], padded to 9 digits", "[a], in imaginary"] {
            assert!(parse(s).is_err(), "{}", s);
        }
        let excessive = format!("text joining {}", "\"x\" ".repeat(17));
        assert!(parse(&excessive).is_err());
        let show = Binding::Show { source: "face", ink: Rgb(255, 255, 255) };
        for p in ["pixels, at 101,20, size 1", "pixels, at 0,0, size 0", "pixels, at 0,0, size 1 junk"] {
            assert!(place(show, p).is_none());
        }
    }
    #[test]
    fn shared_renderer_changes_pixels_and_refuses_a_place_too_small() {
        let f = field::read(CLOCK, machine());
        let mut font = [0; 4096];
        // Synthetic font makes glyph identity visible independently of a BIOS.
        for c in 32..127 { for row in 0..16 { font[c * 16 + row] = c as u8; } }
        let mut px = vec![0; 800 * 600];
        let mut surface = Surface::new(&mut px, 800, 600, (16, 8, 0)).unwrap();
        assert!(surface.paint_bindings(&f, Some([9, 7, 3]), (0, 0, 800, 600), &font).iter().all(Option::is_none));
        let first = surface.pixels().to_vec();
        surface.fill(0);
        surface.paint_bindings(&f, Some([9, 7, 4]), (0, 0, 800, 600), &font);
        assert!(surface.pixels() != first.as_slice(), "a changed second must change actual pixels");
        assert!(surface.paint_bindings(&f, Some([9, 7, 4]), (0, 0, 40, 40), &font).iter().any(Option::is_some));
    }
    #[test]
    fn two_children_borrow_one_shared_result_without_importing_its_intentions() {
        let defs = field::read(SHARED, machine());
        let values = settle(&defs, Some([9, 7, 3]));
        let scope = Scope { field: &defs, settled: &values };
        let left = field::read_in(LEFT, machine(), Some(&scope));
        let right = field::read_in(RIGHT, machine(), Some(&scope));
        assert_eq!((defs.count, left.count, right.count), (7, 2, 1));
        assert_eq!((left.held(), right.held()), (2, 1));
        let l = settle_in(&left, None, Some(&scope));
        let r = settle_in(&right, None, Some(&scope));
        assert_eq!(text(&left, &l, "main-face"), "09:07:03");
        assert_eq!(text(&right, &r, "main-face"), "09:07:03");
        let a = resolve(&left, &l.values, "mother.clock-face", Some(&scope)).unwrap().unwrap();
        let b = resolve(&right, &r.values, "mother.clock-face", Some(&scope)).unwrap().unwrap();
        let canonical = values.values[6].as_ref().unwrap();
        assert!(core::ptr::eq(a, b));
        assert!(core::ptr::eq(a, canonical));
        // Even a completely full local field still resolves Mother's graph without expansion.
        let mut full = String::from("field: full\n");
        for i in 0..MAX { full += &format!("\nthere: pixels, at 0,0, size 1\nthat: [mother.clock-face], in white\nresult: [view-{}]\n", i); }
        let full = field::read_in(&full, machine(), Some(&scope));
        assert_eq!((full.count, full.held(), full.overflow), (MAX, MAX, false));
    }
    #[test]
    fn explicit_mother_scope_is_not_shadowed_and_local_misses_do_not_fall_back() {
        let defs = field::read(SHARED, machine());
        let values = settle(&defs, Some([4, 6, 8]));
        let scope = Scope { field: &defs, settled: &values };
        let local = "field: x\nthere: the field itself\nthat: text joining \"local\"\nresult: [clock-face]\nthere: pixels, at 0,0, size 1\nthat: [mother.clock-face], in gold\nresult: [v]";
        let f = field::read_in(local, machine(), Some(&scope));
        assert_eq!(text(&f, &settle_in(&f, None, Some(&scope)), "v"), "04:06:08");
        assert_eq!(field::read(LEFT, machine()).held(), 0);
        let missing = LEFT.replace("mother.clock-face", "mother.absent");
        assert_eq!(field::read_in(&missing, machine(), Some(&scope)).held(), 0);
        let no_fallback = LEFT.replace("mother.clock-face", "clock-face");
        assert_eq!(field::read_in(&no_fallback, machine(), Some(&scope)).held(), 0);
        let reserved = "field: x\nthere: the field itself\nthat: text joining \"bad\"\nresult: [mother.clock-face]";
        assert_eq!(field::read(reserved, machine()).held(), 0);
    }
    #[test]
    fn definition_install_is_atomic_and_shared_changes_leave_child_sources_unchanged() {
        let mut store = Definitions::new();
        assert_eq!(store.install(SHARED, machine()), Ok(7));
        assert_eq!(store.generation, 1);
        for bad in [LEFT, "field: bad\nthere: the field itself\nthat: text joining [missing]\nresult: [bad]", ""] {
            assert!(store.install(bad, machine()).is_err());
            assert_eq!(store.as_str(), SHARED);
            assert_eq!(store.generation, 1);
        }
        let oversized = "x".repeat(8193);
        assert!(store.install(&oversized, machine()).is_err());
        assert_eq!(store.as_str(), SHARED);
        let updated = SHARED.replace("[hh] \":\" [mm] \":\" [ss]", "\"Now \" [hh] \":\" [mm]");
        assert_eq!(store.install(&updated, machine()), Ok(7));
        let defs = field::read(store.as_str(), machine());
        let values = settle(&defs, Some([4, 6, 8]));
        let scope = Scope { field: &defs, settled: &values };
        let left = field::read_in(LEFT, machine(), Some(&scope));
        let right = field::read_in(RIGHT, machine(), Some(&scope));
        assert_eq!(text(&left, &settle_in(&left, None, Some(&scope)), "main-face"), "Now 04:06");
        assert_eq!(text(&right, &settle_in(&right, None, Some(&scope)), "main-face"), "Now 04:06");
        assert_eq!(store.generation, 2);
    }
    #[test]
    fn shared_runtime_failures_and_types_are_not_claimed_held() {
        let defs = field::read(SHARED, machine());
        let unavailable = settle(&defs, None);
        let scope = Scope { field: &defs, settled: &unavailable };
        assert_eq!(field::read_in(LEFT, machine(), Some(&scope)).held(), 0);
        let values = settle(&defs, Some([12, 34, 56]));
        let scope = Scope { field: &defs, settled: &values };
        let wrong = LEFT.replace("mother.clock-face", "mother.hour");
        assert_eq!(field::read_in(&wrong, machine(), Some(&scope)).held(), 0);
        // Local definitions may compose shared material; Mother's own graph never reads children.
        let local = "field: decorated\nthere: the field itself\nthat: text joining \"Time \" [mother.clock-face]\nresult: [decorated]";
        let f = field::read_in(local, machine(), Some(&scope));
        assert_eq!(text(&f, &settle_in(&f, None, Some(&scope)), "decorated"), "Time 12:34:56");
    }
}
