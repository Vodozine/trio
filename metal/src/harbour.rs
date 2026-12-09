//! harbour — environments held by Mother and ships named by the Keep (metal reader).
//! Pure `no_std` Rust: zero `unsafe`, zero heap, zero hardware. Same clauses and refusal
//! words as substrate/Harbour.cs on Windows:
//!   there: the harbour              that: an environment with N bytes of working memory
//!   there: inside [mother.room]     that: [harbour.ship] reading "literal"   (or [name])
//! The reader holds the shape; whether the ship actually ran is applied afterwards by
//! Mother (like the video frame), so parsing alone is never a claim that native code ran.

use crate::field::{Field, Noun, Why};

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Input<'a> {
    Literal(&'a str),
    Named(&'a str),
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
    } else if let Some(r) = after.strip_prefix('[').and_then(|r| r.strip_suffix(']')) {
        if r.is_empty() || !r.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'.') {
            return Err("unread words after the ship");
        }
        Input::Named(r)
    } else {
        return Err("unread words after the ship");
    };
    let p = there.trim();
    let room = if starts_ci(p, "inside [mother.") && p.ends_with(']') { &p["inside [mother.".len()..p.len() - 1] } else { "" };
    if !plain_name(room) {
        return Err("a ship stands inside an environment Mother holds: inside [mother.name]");
    }
    Ok(Ship { environment: room, ship: name, input })
}

/// Mother's runtime outcome for the field's ship: `None` means it ran and was checked.
pub fn apply(f: &mut Field<'_>, error: Option<&'static str>) {
    if let Some(reason) = error {
        for it in &mut f.all[..f.count] {
            if it.held() && matches!(it.noun, Some(Noun::Ship(_))) {
                it.why = Some(Why::Harbour(reason));
            }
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
        assert_eq!(ship("inside [mother.crc-room]", "[harbour.crc32-le] reading [clip]").unwrap().input, Input::Named("clip"));
        assert_eq!(ship("inside [crc-room]", "[harbour.crc32-le] reading \"1\"").err(), Some("a ship stands inside an environment Mother holds: inside [mother.name]"));
        assert_eq!(ship("inside [mother.r]", "[harbour.crc32-le] reading \"1\" twice").err(), Some("unread words after the ship"));
        assert_eq!(kept("crc32-le abc\ncrc32-be def\n", "crc32-be"), Some("def"));
        assert_eq!(kept("crc32-le abc\n", "crc32-liar"), None);
    }
}
