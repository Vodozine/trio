//! harbour — environments held by Mother and ships named by the Keep (metal reader).
//! Pure `no_std` Rust: zero `unsafe`, zero heap, zero hardware. Same clauses and refusal
//! words as substrate/Harbour.cs on Windows:
//!   there: the harbour              that: an environment with N bytes of working memory
//!   there: inside [mother.room]     that: [harbour.ship] reading "literal"
//!                                          or [harbour.ship] reading [clip] at N ms
//!   there: the store                 that: a clip "sample.avi"
//!   there: inside [a window]         that: [frame]        (a ship's result, shown)
//! The reader holds the shape; whether the ship actually ran is applied afterwards by
//! Mother (like the video frame), so parsing alone is never a claim that native code ran.

use crate::field::{Field, Noun, Why};

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Input<'a> {
    Literal(&'a str),
    /// A named result in the same field (a clip), read from `at_ms` milliseconds.
    Named { name: &'a str, at_ms: u64, playhead: Option<&'a str> },
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct Ship<'a> {
    pub environment: &'a str,
    pub ship: &'a str,
    pub input: Input<'a>,
}

fn starts_ci(s: &str, p: &str) -> bool {
    s.len() >= p.len() && s.as_bytes()[..p.len()].eq_ignore_ascii_case(p.as_bytes())
}

fn plain_name(s: &str) -> bool {
    !s.is_empty() && s.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-')
}

pub fn claims_environment(that: &str) -> bool {
    starts_ci(that.trim(), "an environment")
}

pub fn claims_ship(that: &str) -> bool {
    starts_ci(that.trim(), "[harbour.")
}

/// `an environment with N bytes of working memory`, standing in the harbour.
pub fn environment(there: &str, that: &str) -> Result<u64, &'static str> {
    if !there.trim().eq_ignore_ascii_case("the harbour") {
        return Err("an environment stands in the harbour");
    }
    let t = that.trim();
    let head = "an environment with ";
    let tail = " bytes of working memory";
    if !starts_ci(t, head) || t.len() <= head.len() + tail.len() || !t[t.len() - tail.len()..].eq_ignore_ascii_case(tail) {
        return Err("unread words in the environment");
    }
    let digits = &t[head.len()..t.len() - tail.len()];
    if digits.is_empty() || digits.len() > 10 || !digits.bytes().all(|b| b.is_ascii_digit()) {
        return Err("unread words in the environment");
    }
    let n: u64 = digits.parse().map_err(|_| "unread words in the environment")?;
    if n == 0 {
        return Err("working memory must be at least one byte");
    }
    Ok(n)
}

/// `[harbour.ship] reading "text"` or `reading [name]`, standing inside [mother.room].
pub fn ship<'a>(there: &'a str, that: &'a str) -> Result<Ship<'a>, &'static str> {
    let t = that.trim();
    let rest = &t["[harbour.".len()..];
    let end = rest.find(']').ok_or("unread words after the ship")?;
    let name = &rest[..end];
    let after = rest[end + 1..].strip_prefix(" reading ").ok_or("unread words after the ship")?;
    if !plain_name(name) {
        return Err("unread words after the ship");
    }
    let input = if let Some(q) = after.strip_prefix('"') {
        let lit = q.strip_suffix('"').ok_or("unread words after the ship")?;
        if lit.contains('"') || !lit.bytes().all(|b| (32..=126).contains(&b)) {
            return Err("unread words after the ship");
        }
        Input::Literal(lit)
    } else if let Some(r) = after.strip_prefix('[') {
        let close = r.find(']').ok_or("unread words after the ship")?;
        let (name, rest) = (&r[..close], &r[close + 1..]);
        if name.is_empty() || !name.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'.') {
            return Err("unread words after the ship");
        }
        let mut playhead = None;
        let at_ms = if rest.is_empty() {
            0
        } else if let Some(p) = rest.strip_prefix(" at [").and_then(|p| p.strip_suffix(']')) {
            if p.is_empty() || !p.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_') {
                return Err("unread words after the ship");
            }
            playhead = Some(p);
            0
        } else {
            let ms = rest.strip_prefix(" at ").and_then(|m| m.strip_suffix(" ms")).ok_or("unread words after the ship")?;
            if ms.is_empty() || ms.len() > 10 || !ms.bytes().all(|b| b.is_ascii_digit()) {
                return Err("unread words after the ship");
            }
            ms.parse().map_err(|_| "unread words after the ship")?
        };
        Input::Named { name, at_ms, playhead }
    } else {
        return Err("unread words after the ship");
    };
    let p = there.trim();
    // Inside [mother.room] from a field Mother holds, or inside [room] in Mother's own field.
    let room = if starts_ci(p, "inside [mother.") && p.ends_with(']') { &p["inside [mother.".len()..p.len() - 1] }
        else if starts_ci(p, "inside [") && p.ends_with(']') { &p["inside [".len()..p.len() - 1] }
        else { "" };
    if !plain_name(room) {
        return Err("a ship stands inside an environment Mother holds: inside [mother.name], or inside [name] in Mother's own field");
    }
    Ok(Ship { environment: room, ship: name, input })
}

pub fn claims_clip(that: &str) -> bool {
    starts_ci(that.trim(), "a clip")
}

/// `a clip "sample.avi"`, standing in the store. The file name is a TRIOSTOR entry name.
pub fn clip<'a>(there: &str, that: &'a str) -> Result<&'a str, &'static str> {
    let t = that.trim();
    let name = t.get(6..).and_then(|r| r.strip_prefix(" \"")).and_then(|r| r.strip_suffix('"'))
        .ok_or("a clip is named by its file in the store: a clip \"name.avi\"")?;
    let first = name.bytes().next().map_or(false, |b| b.is_ascii_alphanumeric());
    if !first || name.len() > 31 || !name.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'.' || b == b'_' || b == b'-') {
        return Err("a clip is named by its file in the store: a clip \"name.avi\"");
    }
    if !there.trim().eq_ignore_ascii_case("the store") {
        return Err("a clip stands in the store");
    }
    Ok(name)
}

/// `[name]` alone, standing inside [a window]: a ship's result shown there.
pub fn shown<'a>(there: &'a str, that: &'a str) -> Option<(&'a str, &'a str)> {
    let t = that.trim();
    let ship = t.strip_prefix('[')?.strip_suffix(']')?;
    if !plain_name(ship) {
        return None;
    }
    let target = there.trim().strip_prefix("inside [").or_else(|| there.trim().strip_prefix("Inside ["))?.strip_suffix(']')?;
    Some((ship, target))
}

/// Mother's runtime outcome: `None` means it ran and was checked. A clip that could not
/// be read refuses the clip; a ship that did not run refuses the ship. `missing_clip` is
/// the missing file names, a space between them.
pub fn apply(f: &mut Field<'_>, ship_error: Option<&'static str>, missing_clip: Option<&str>) {
    for it in &mut f.all[..f.count] {
        if !it.held() {
            continue;
        }
        match it.noun {
            Some(Noun::Ship(_)) => {
                if let Some(reason) = ship_error {
                    it.why = Some(Why::Harbour(reason));
                }
            }
            Some(Noun::Clip { file }) if missing_clip.map_or(false, |m| m.split(' ').any(|m| m.eq_ignore_ascii_case(file))) => {
                it.why = Some(Why::Harbour("no such clip in the store"));
            }
            _ => {}
        }
    }
}

/// Mother's working-memory grant for `[mother.room]`, from her installed definitions.
pub fn granted(defs: &Field<'_>, room: &str) -> Option<u64> {
    defs.intentions().iter().find_map(|it| match it.noun {
        Some(Noun::Environment { bytes }) if it.held() && it.name().eq_ignore_ascii_case(room) => Some(bytes),
        _ => None,
    })
}

/// The Keep register: `name sha256` lines.
pub fn kept<'k>(register: &'k str, name: &str) -> Option<&'k str> {
    register.lines().find_map(|l| {
        let mut w = l.split_whitespace();
        let n = w.next()?;
        let h = w.next()?;
        if w.next().is_none() && n.eq_ignore_ascii_case(name) { Some(h) } else { None }
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn reads_environment_and_ship() {
        assert_eq!(environment("the harbour", "an environment with 4096 bytes of working memory"), Ok(4096));
        assert_eq!(environment("the store", "an environment with 4096 bytes of working memory"), Err("an environment stands in the harbour"));
        assert_eq!(environment("the harbour", "an environment with 0 bytes of working memory"), Err("working memory must be at least one byte"));
        assert_eq!(environment("the harbour", "an environment with lots of working memory"), Err("unread words in the environment"));
        let s = ship("inside [mother.crc-room]", "[harbour.crc32-le] reading \"123456789\"").unwrap();
        assert_eq!((s.environment, s.ship, s.input), ("crc-room", "crc32-le", Input::Literal("123456789")));
        assert_eq!(ship("inside [mother.crc-room]", "[harbour.crc32-le] reading [clip]").unwrap().input, Input::Named { name: "clip", at_ms: 0, playhead: None });
        assert_eq!(ship("inside [mother.v]", "[harbour.mjpeg] reading [clip] at 800 ms").unwrap().input, Input::Named { name: "clip", at_ms: 800, playhead: None });
        assert_eq!(ship("inside [mother.v]", "[harbour.mjpeg] reading [clip] at [playhead]").unwrap().input, Input::Named { name: "clip", at_ms: 0, playhead: Some("playhead") });
        assert_eq!(ship("inside [mother.v]", "[harbour.mjpeg] reading [clip] at soon").err(), Some("unread words after the ship"));
        assert_eq!(ship("inside [mother.v]", "[harbour.mjpeg] reading [clip] at 800 ms please").err(), Some("unread words after the ship"));
        assert_eq!(clip("the store", "a clip \"sample.avi\""), Ok("sample.avi"));
        assert_eq!(clip("the canvas", "a clip \"sample.avi\""), Err("a clip stands in the store"));
        assert_eq!(clip("the store", "a clip \"../x\"").is_err(), true);
        assert_eq!(clip("the store", "a clip \"sample.avi\" twice").is_err(), true);
        assert_eq!(shown("inside [preview-window]", "[frame]"), Some(("frame", "preview-window")));
        assert_eq!(shown("inside [preview-window]", "[frame], in white"), None);
        assert_eq!(ship("inside [crc-room]", "[harbour.crc32-le] reading \"1\"").unwrap().environment, "crc-room");
        assert_eq!(ship("the harbour", "[harbour.crc32-le] reading \"1\"").err(), Some("a ship stands inside an environment Mother holds: inside [mother.name], or inside [name] in Mother's own field"));
        assert_eq!(ship("inside [mother.r]", "[harbour.crc32-le] reading \"1\" twice").err(), Some("unread words after the ship"));
        assert_eq!(kept("crc32-le abc\ncrc32-be def\n", "crc32-be"), Some("def"));
        assert_eq!(kept("crc32-le abc\n", "crc32-liar"), None);
    }
}
