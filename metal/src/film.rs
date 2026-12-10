//! film — the lived cut grammar (fields/cut-turn.trio, substrate/CutProse.cs), read by metal's
//! reader so Mother holds the same words on bare metal and the desktop. No verbs:
//!   there: the workspace                        that: a film, 320 by 180, 10 frames a second
//!   there: the shelf                            that: a reel from "screen.mp4"
//!   there: inside [film], the picture lane      that: [opening], [rest], in turn
//!   there: inside [reels]                       that: [a] for 1 second
//!   there: inside [reels], 1 second into [a]    that: [a] for 2 seconds    (its in-point)
//!   there: inside [reels]                       that: black for 2 seconds
//!   there: the hand, over [reels]               that: a razor   /   an eraser
//! The razor and the eraser are things the hand carries; the hand over the pieces is their
//! place. A press with the razor leaves an edge, two pieces in turn where one was; a press
//! with the eraser leaves black of the same length. Either way the field's own words change.
//! Pure safe `no_std` Rust, no heap: every word is a slice of the field's own text.

use crate::field::{Field, Noun};

/// A turn holds at most this many pieces.
pub const TURN_MAX: usize = 16;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Film {
    pub width: u32,
    pub height: u32,
    pub fps: u32,
}

/// `[a], [b], in turn`, inside [film], the picture lane.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Turn<'a> {
    pub members: &'a str,
    pub film: &'a str,
}

impl<'a> Turn<'a> {
    pub fn names(&self) -> impl Iterator<Item = &'a str> {
        self.members.split(", ").map(|m| m.trim_start_matches('[').trim_end_matches(']'))
    }
}

/// `[reel] for N seconds` or `black for N seconds`, inside [turn], perhaps N seconds into [reel].
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Piece<'a> {
    /// The reel it shows; empty for black.
    pub material: &'a str,
    pub len_ms: u64,
    pub turn: &'a str,
    /// The reel its in-point names (`, N seconds into [x]`), or empty.
    pub into: &'a str,
    pub into_ms: u64,
}

impl Piece<'_> {
    pub fn black(&self) -> bool { self.material.is_empty() }
}

/// `a razor` or `an eraser`, at the hand, over [turn].
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Tool<'a> {
    pub razor: bool,
    pub over: &'a str,
}

impl Tool<'_> {
    pub fn word(&self) -> &'static str { if self.razor { "a razor" } else { "an eraser" } }
}

fn lead<'a>(s: &'a str, prefix: &str) -> Option<&'a str> {
    if s.len() >= prefix.len() && s.as_bytes()[..prefix.len()].eq_ignore_ascii_case(prefix.as_bytes()) { Some(&s[prefix.len()..]) } else { None }
}

fn tail<'a>(s: &'a str, suffix: &str) -> Option<&'a str> {
    if s.len() >= suffix.len() && s.as_bytes()[s.len() - suffix.len()..].eq_ignore_ascii_case(suffix.as_bytes()) { Some(&s[..s.len() - suffix.len()]) } else { None }
}

fn plain(n: &str) -> bool {
    !n.is_empty() && n.len() <= 32 && n.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_')
}

/// `[name]` and nothing else.
fn bracketed(s: &str) -> Option<&str> {
    s.strip_prefix('[')?.strip_suffix(']').filter(|n| plain(n))
}

/// A length of time, spoken: `3 seconds`, `1.5 seconds`, `1 second`, `a second`, `half a second`.
pub fn length(s: &str) -> Result<u64, &'static str> {
    let s = s.trim();
    if s.eq_ignore_ascii_case("a second") { return Ok(1000); }
    if s.eq_ignore_ascii_case("half a second") { return Ok(500); }
    if tail(s, " frames").or_else(|| tail(s, " frame")).map_or(false, |n| !n.is_empty() && n.bytes().all(|b| b.is_ascii_digit())) {
        return Err("a length in frames is not read here yet: say it in seconds");
    }
    let n = tail(s, " seconds").or_else(|| tail(s, " second")).ok_or("a length is N seconds, a second, or half a second")?;
    seconds(n).ok_or("a length is N seconds, a second, or half a second")
}

/// `1.5` as milliseconds; at most three decimals.
pub fn seconds(s: &str) -> Option<u64> {
    let (whole, frac) = s.split_once('.').unwrap_or((s, ""));
    if whole.is_empty() || whole.len() > 6 || frac.len() > 3 || !whole.bytes().all(|b| b.is_ascii_digit()) || !frac.bytes().all(|b| b.is_ascii_digit()) {
        return None;
    }
    if s.contains('.') && frac.is_empty() { return None; }
    let mut ms = whole.parse::<u64>().ok()? * 1000;
    let mut scale = 100;
    for b in frac.bytes() { ms += (b - b'0') as u64 * scale; scale /= 10; }
    Some(ms)
}

/// Milliseconds spoken back: `1 second`, `2 seconds`, `1.5 seconds`, `0.1 seconds`.
pub fn write_length(w: &mut impl core::fmt::Write, ms: u64) -> core::fmt::Result {
    write!(w, "{}", ms / 1000)?;
    let mut frac = ms % 1000;
    if frac != 0 {
        let mut digits = 3;
        while frac % 10 == 0 { frac /= 10; digits -= 1; }
        write!(w, ".{:0width$}", frac, width = digits)?;
    }
    w.write_str(if ms == 1000 { " second" } else { " seconds" })
}

pub fn claims_film(that: &str) -> bool { lead(that.trim(), "a film").is_some() }
pub fn claims_reel(that: &str) -> bool { lead(that.trim(), "a reel").is_some() }
pub fn claims_turn(that: &str) -> bool { let t = that.trim(); t.starts_with('[') && tail(t, ", in turn").is_some() }
pub fn claims_piece(that: &str) -> bool {
    let t = that.trim();
    lead(t, "black for ").is_some() || (t.starts_with('[') && t.contains("] for "))
}
pub fn claims_tool(that: &str) -> bool {
    let t = that.trim();
    t.eq_ignore_ascii_case("a razor") || t.eq_ignore_ascii_case("an eraser")
}

/// `a film, W by H, N frames a second[, sound at N a second]`, standing in the workspace.
pub fn film(there: &str, that: &str) -> Result<Film, &'static str> {
    if !there.trim().eq_ignore_ascii_case("the workspace") { return Err("a film stands in the workspace"); }
    let mut parts = that.trim().split(", ");
    if !parts.next().map_or(false, |p| p.eq_ignore_ascii_case("a film")) { return Err("a film is a film, W by H, N frames a second"); }
    let (mut size, mut rate, mut sound) = (None, None, false);
    for p in parts {
        let num = |n: &str| -> Option<u32> { if n.is_empty() || n.len() > 5 || !n.bytes().all(|b| b.is_ascii_digit()) { None } else { n.parse().ok() } };
        if let Some(n) = tail(p, " frames a second") {
            if rate.is_some() { return Err("a film says its frames a second once"); }
            rate = Some(num(n).filter(|&n| n > 0 && n <= 120).ok_or("a film shows 1 to 120 frames a second")?);
        } else if let Some(hz) = lead(p, "sound at ").and_then(|r| tail(r, " a second")) {
            if sound { return Err("a film says its sound once"); }
            num(hz).filter(|&n| n > 0).ok_or("unread words in the film")?;
            sound = true;
        } else if let Some((w, h)) = p.split_once(" by ") {
            if size.is_some() { return Err("a film says its size once"); }
            let (w, h) = (num(w).ok_or("unread words in the film")?, num(h).ok_or("unread words in the film")?);
            if w == 0 || h == 0 { return Err("a film is wider and taller than nothing"); }
            size = Some((w, h));
        } else {
            return Err("unread words in the film");
        }
    }
    let (width, height) = size.unwrap_or((0, 0));
    Ok(Film { width, height, fps: rate.unwrap_or(30) })
}

/// `a reel from "screen.mp4"`, waiting on the shelf; the name is an entry in the store.
pub fn reel<'a>(there: &str, that: &'a str) -> Result<&'a str, &'static str> {
    if !there.trim().eq_ignore_ascii_case("the shelf") { return Err("a reel waits on the shelf"); }
    let file = lead(that.trim(), "a reel from \"").and_then(|r| r.strip_suffix('"')).ok_or("a reel is a reel from \"<file>\"")?;
    let b = file.as_bytes();
    if b.is_empty() || b.len() > 31 || !(b[0].is_ascii_lowercase() || b[0].is_ascii_digit())
        || !b.iter().all(|c| c.is_ascii_lowercase() || c.is_ascii_digit() || matches!(c, b'.' | b'_' | b'-')) {
        return Err("a reel's file is a name in the store: a-z, 0-9, dot, dash, underscore");
    }
    Ok(file)
}

/// `[a], [b], in turn`, inside [film], the picture lane.
pub fn turn<'a>(there: &'a str, that: &'a str) -> Result<Turn<'a>, &'static str> {
    const SHAPE: &str = "a turn is [a], [b], in turn";
    let members = tail(that.trim(), ", in turn").ok_or(SHAPE)?;
    let mut count = 0;
    for m in members.split(", ") {
        let n = bracketed(m).ok_or(SHAPE)?;
        count += 1;
        if count > TURN_MAX { return Err("a turn holds at most 16 pieces"); }
        if members.split(", ").take(count - 1).any(|o| bracketed(o).map_or(false, |o| o.eq_ignore_ascii_case(n))) {
            return Err("a turn names each piece once");
        }
    }
    let p = there.trim();
    let rest = lead(p, "inside [").ok_or("a turn stands inside [a film], in the picture lane")?;
    let (film, lane) = rest.split_once(']').ok_or("a turn stands inside [a film], in the picture lane")?;
    if !plain(film) { return Err("a turn stands inside [a film], in the picture lane"); }
    if lane.eq_ignore_ascii_case(", the sound lane") { return Err("the sound lane is not held here yet"); }
    if !lane.eq_ignore_ascii_case(", the picture lane") { return Err("a turn stands inside [a film], in the picture lane"); }
    Ok(Turn { members, film })
}

/// `[reel] for N seconds` or `black for N seconds`; there: `inside [turn]`, perhaps
/// `, N seconds into [reel]`.
pub fn piece<'a>(there: &'a str, that: &'a str) -> Result<Piece<'a>, &'static str> {
    const SHAPE: &str = "a piece is [reel] for N seconds, or black for N seconds";
    let t = that.trim();
    let (material, len) = if let Some(len) = lead(t, "black for ") {
        ("", len)
    } else {
        let (m, len) = t.split_once(" for ").ok_or(SHAPE)?;
        (bracketed(m).ok_or(SHAPE)?, len)
    };
    let len_ms = length(len)?;
    if len_ms == 0 { return Err("a piece lasts longer than no time"); }
    const PLACE: &str = "a piece stands inside [a turn], perhaps N seconds into [its reel]";
    let p = there.trim();
    let rest = lead(p, "inside [").ok_or(PLACE)?;
    let (turn, after) = rest.split_once(']').ok_or(PLACE)?;
    if !plain(turn) { return Err(PLACE); }
    let (mut into, mut into_ms) = ("", 0);
    if !after.is_empty() {
        let at = after.strip_prefix(", ").ok_or(PLACE)?;
        let (len, x) = at.rsplit_once(" into ").ok_or(PLACE)?;
        into = bracketed(x).ok_or(PLACE)?;
        into_ms = length(len)?;
        if !material.is_empty() && !into.eq_ignore_ascii_case(material) {
            return Err("a piece's in-point names its own reel: [a] for …, inside [turn], N seconds into [a]");
        }
    }
    Ok(Piece { material, len_ms, turn, into, into_ms })
}

/// `a razor` or `an eraser`, at `the hand, over [turn]`.
pub fn tool<'a>(there: &'a str, that: &'a str) -> Result<Tool<'a>, &'static str> {
    let razor = that.trim().eq_ignore_ascii_case("a razor");
    let over = lead(there.trim(), "the hand, over ").and_then(bracketed)
        .ok_or(if razor { "a razor stands at the hand, over [a turn]" } else { "an eraser stands at the hand, over [a turn]" })?;
    Ok(Tool { razor, over })
}

/// The held turn of a field and its name.
pub fn turn_of<'a>(f: &Field<'a>) -> Option<(&'a str, Turn<'a>)> {
    f.intentions().iter().find_map(|i| match i.noun {
        Some(Noun::Turn(t)) if i.held() => Some((i.name(), t)),
        _ => None,
    })
}

/// The piece intention a member names.
pub fn piece_named<'a>(f: &Field<'a>, name: &str) -> Option<Piece<'a>> {
    f.intentions().iter().find_map(|i| match i.noun {
        Some(Noun::Piece(p)) if !i.outside && i.name().eq_ignore_ascii_case(name) => Some(p),
        _ => None,
    })
}

/// The store file a reel names.
pub fn reel_file<'a>(f: &Field<'a>, name: &str) -> Option<&'a str> {
    f.intentions().iter().find_map(|i| match i.noun {
        Some(Noun::Reel { file }) if !i.outside && i.name().eq_ignore_ascii_case(name) => Some(file),
        _ => None,
    })
}

/// The held turn's pieces in turn: where each starts, its name, the piece.
pub fn pieces<'a>(f: &'a Field<'a>) -> impl Iterator<Item = (u64, &'a str, Piece<'a>)> + 'a {
    let names = turn_of(f).map(|(_, t)| t.names());
    let mut at = 0u64;
    names.into_iter().flatten().filter_map(move |n| {
        let p = piece_named(f, n)?;
        let start = at;
        at += p.len_ms;
        Some((start, n, p))
    })
}

/// How long the held turn lasts.
pub fn turn_ms(f: &Field<'_>) -> u64 { pieces(f).map(|(_, _, p)| p.len_ms).sum() }

/// The piece standing at `ms`: its index, where it starts, its name, the piece.
pub fn piece_at<'a>(f: &'a Field<'a>, ms: u64) -> Option<(usize, u64, &'a str, Piece<'a>)> {
    pieces(f).enumerate().find(|(_, (s, _, p))| ms >= *s && ms < *s + p.len_ms).map(|(k, (s, n, p))| (k, s, n, p))
}

/// The held tools at the hand, in the order written.
pub fn tools<'a>(f: &'a Field<'a>) -> impl Iterator<Item = Tool<'a>> + 'a {
    f.intentions().iter().filter_map(|i| match i.noun {
        Some(Noun::Tool(t)) if i.held() => Some(t),
        _ => None,
    })
}

/// The rectangle of the held playhead over the held turn: where the pieces are drawn and
/// where the hand presses on them.
pub fn turn_rect(f: &Field<'_>, area: (usize, usize, usize, usize)) -> Option<(usize, usize, usize, usize)> {
    let (name, _) = turn_of(f)?;
    f.intentions().iter().find_map(|i| match i.noun {
        Some(Noun::Playhead(p)) if i.held() && p.clip.eq_ignore_ascii_case(name) => {
            let w = f.intentions().iter().find_map(|j| match j.noun {
                Some(Noun::Window(w)) if j.held() && j.name().eq_ignore_ascii_case(p.window) => Some(w.bounds),
                _ => None,
            })?;
            Some(crate::transport::rect(area, w, p.bounds))
        }
        _ => None,
    })
}

/// Where in the turn the hand presses, in milliseconds.
pub fn turn_hit(f: &Field<'_>, area: (usize, usize, usize, usize), x: usize, y: usize) -> Option<u64> {
    let (tx, ty, tw, th) = turn_rect(f, area)?;
    if tw == 0 || x < tx || x >= tx + tw || y < ty || y >= ty + th { return None; }
    Some((x - tx) as u64 * turn_ms(f) / tw as u64)
}

/// The pieces as a band along the bottom of the playhead: black pieces dark, an edge between
/// each two, and the hand's tool named at the right.
pub fn paint(surface: &mut crate::pixels::Surface<'_>, f: &Field<'_>, area: (usize, usize, usize, usize), hand: Option<Tool<'_>>, font: &[u8; 4096]) {
    let Some((x, y, w, h)) = turn_rect(f, area) else { return };
    let total = turn_ms(f);
    if total == 0 || w < 8 || h < 12 { return; }
    let (shown, black, edge, ink) = (surface.rgb(86, 120, 170), surface.rgb(8, 8, 12), surface.rgb(242, 180, 90), surface.rgb(230, 230, 240));
    let by = y + h - 8;
    for (start, _, p) in pieces(f) {
        let a = x + (w as u64 * start / total) as usize;
        let b = x + (w as u64 * (start + p.len_ms) / total) as usize;
        surface.rect(a, by, b.saturating_sub(a).max(1), 8, if p.black() { black } else { shown });
        if start > 0 { surface.rect(a, by.saturating_sub(4), 1, 12, edge); }
    }
    if let Some(t) = hand {
        let word = if t.razor { "the hand: a razor" } else { "the hand: an eraser" };
        if h >= 34 { surface.text(x + w.saturating_sub(word.len() * 8), y, word, ink, w, font); }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn lengths_are_spoken_in_seconds() {
        assert_eq!(length("3 seconds"), Ok(3000));
        assert_eq!(length("1 second"), Ok(1000));
        assert_eq!(length("a second"), Ok(1000));
        assert_eq!(length("half a second"), Ok(500));
        assert_eq!(length("15.3 seconds"), Ok(15300));
        assert_eq!(length("0.033 seconds"), Ok(33));
        assert!(length("12 frames").unwrap_err().contains("frames"));
        assert!(length("soon").is_err());
        assert!(length("1.2345 seconds").is_err());
        let mut s = String::new();
        for ms in [1000, 2000, 1500, 100, 15300, 33] { write_length(&mut s, ms).unwrap(); s.push('|'); }
        assert_eq!(s, "1 second|2 seconds|1.5 seconds|0.1 seconds|15.3 seconds|0.033 seconds|");
    }
    #[test]
    fn the_lived_cut_words_read_whole() {
        assert_eq!(film("the workspace", "a film, 320 by 180, 10 frames a second"), Ok(Film { width: 320, height: 180, fps: 10 }));
        assert!(film("the workspace", "a film, 1920 by 1080, 30 frames a second, sound at 48000 a second").is_ok());
        assert_eq!(film("the shelf", "a film"), Err("a film stands in the workspace"));
        assert_eq!(film("the workspace", "a film, playing"), Err("unread words in the film"));
        assert_eq!(reel("the shelf", "a reel from \"screen.mp4\""), Ok("screen.mp4"));
        assert_eq!(reel("the store", "a reel from \"screen.mp4\""), Err("a reel waits on the shelf"));
        assert!(reel("the shelf", "a reel from \"../a.mp4\"").is_err());
        let t = turn("inside [film], the picture lane", "[opening], [rest], in turn").unwrap();
        assert_eq!((t.film, t.names().collect::<Vec<_>>()), ("film", vec!["opening", "rest"]));
        assert_eq!(turn("inside [film], the sound lane", "[a], in turn"), Err("the sound lane is not held here yet"));
        assert_eq!(turn("inside [film], the picture lane", "[a], [A], in turn"), Err("a turn names each piece once"));
        assert!(turn("inside [film], the picture lane", "[a], [b], in turn, the hand choosing one").is_err());
        let p = piece("inside [reels]", "[a] for 1 second").unwrap();
        assert_eq!(p, Piece { material: "a", len_ms: 1000, turn: "reels", into: "", into_ms: 0 });
        let p = piece("inside [reels], 1 second into [a]", "[a] for 2 seconds").unwrap();
        assert_eq!((p.into, p.into_ms, p.len_ms), ("a", 1000, 2000));
        let b = piece("inside [reels], 1 second into [a]", "black for 2 seconds").unwrap();
        assert!(b.black() && b.into == "a");
        assert!(piece("inside [reels], 1 second into [b]", "[a] for 2 seconds").unwrap_err().contains("its own reel"));
        assert_eq!(piece("inside [reels]", "black for 0 seconds"), Err("a piece lasts longer than no time"));
        assert!(piece("inside [reels]", "[a] for 2 seconds, at 80 percent").is_err());
        assert_eq!(tool("the hand, over [reels]", "a razor"), Ok(Tool { razor: true, over: "reels" }));
        assert_eq!(tool("the hand, over [reels]", "an eraser"), Ok(Tool { razor: false, over: "reels" }));
        assert_eq!(tool("inside [reels]", "a razor"), Err("a razor stands at the hand, over [a turn]"));
        assert!(!claims_tool("a razor cutting [track], carried by the pointer"));
        assert!(claims_turn("[a], [b], in turn") && !claims_turn("a list of [a]"));
        assert!(claims_piece("black for 2 seconds") && claims_piece("[a] for 1 second") && !claims_piece("[frame]"));
    }
}
