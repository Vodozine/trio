//! Play and Stop: a playhead over a clip and the buttons that move it. The field owns the
//! layout (whole percentages of a window's body); no editor names live here.
use crate::field::{Field, Noun};
use crate::pixels::Surface;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Action {
    Play,
    Stop,
    /// `removing the chosen piece of [track]`: the piece becomes black of its own length.
    Remove,
    /// The razor's own button: the pointer takes it up or puts it down.
    Razor,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Button<'a> {
    pub label: &'a str,
    pub action: Action,
    pub target: &'a str,
    pub window: &'a str,
    pub bounds: [u8; 4],
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Playhead<'a> {
    pub clip: &'a str,
    pub space: bool,
    pub window: &'a str,
    pub bounds: [u8; 4],
}

/// `a list of [a], [b], the pointer choosing one`: clips by name, one of them chosen.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct List<'a> {
    /// The members as written: `[a], [b]`.
    pub members: &'a str,
    pub window: &'a str,
    pub bounds: [u8; 4],
}

/// `a track of [a], [b], in turn, the pointer choosing a piece`: pieces one after another.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Track<'a> {
    pub members: &'a str,
    pub window: &'a str,
    pub bounds: [u8; 4],
}

impl<'a> Track<'a> {
    pub fn names(&self) -> impl Iterator<Item = &'a str> {
        self.members.split(", ").filter_map(|m| m.strip_prefix('[')?.strip_suffix(']'))
    }
}

/// Inside a track: `[clip] from 4.2 to 9.1 seconds` (a span of a clip) or `black for 2
/// seconds` (a gap). Times are whole milliseconds.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Piece<'a> {
    pub track: &'a str,
    /// The clip it plays; empty for black.
    pub material: &'a str,
    pub from_ms: u64,
    pub to_ms: u64,
}

impl Piece<'_> {
    pub fn black(&self) -> bool { self.material.is_empty() }
    pub fn len_ms(&self) -> u64 { self.to_ms - self.from_ms }
}

/// `a razor cutting [track], carried by the pointer`, inside a window.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Razor<'a> {
    pub target: &'a str,
    pub window: &'a str,
    pub bounds: [u8; 4],
}

pub const LIST_MAX: usize = 8;
pub const TRACK_MAX: usize = 16;
pub const ROW_H: usize = 20;

impl<'a> List<'a> {
    pub fn names(&self) -> impl Iterator<Item = &'a str> {
        self.members.split(", ").filter_map(|m| m.strip_prefix('[')?.strip_suffix(']'))
    }
}

fn lead<'a>(s: &'a str, prefix: &str) -> Option<&'a str> {
    s.get(..prefix.len()).filter(|s| s.eq_ignore_ascii_case(prefix))?;
    Some(&s[prefix.len()..])
}

fn name(s: &str) -> bool {
    !s.is_empty() && s.len() <= 32 && s.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_' || b == b'.')
}

/// `[name]` at the start of s, and what follows.
fn bracket(s: &str) -> Option<(&str, &str)> {
    let r = s.strip_prefix('[')?;
    let close = r.find(']')?;
    let n = &r[..close];
    if !name(n) { return None; }
    Some((n, &r[close + 1..]))
}

/// `inside [window], from x,y to x,y`: whole percentages of the window's body.
pub fn place(there: &str) -> Result<(&str, [u8; 4]), &'static str> {
    const NEED: &str = "a control stands inside [a window], from x,y to x,y";
    let rest = lead(there.trim(), "inside ").ok_or(NEED)?;
    let (window, rest) = bracket(rest).ok_or(NEED)?;
    let rest = lead(rest, ", from ").ok_or(NEED)?;
    let split = rest.as_bytes().windows(4).position(|s| s.eq_ignore_ascii_case(b" to ")).ok_or(NEED)?;
    let (x1, y1) = point(&rest[..split])?;
    let (x2, y2) = point(&rest[split + 4..])?;
    if x1 >= x2 || y1 >= y2 { return Err("control corners must have positive width and height"); }
    Ok((window, [x1, y1, x2, y2]))
}

fn point(s: &str) -> Result<(u8, u8), &'static str> {
    const BAD: &str = "control coordinates are whole percentages 0..100";
    let (x, y) = s.split_once(',').ok_or(BAD)?;
    let n = |s: &str| -> Result<u8, &'static str> {
        if s.is_empty() || s.len() > 3 || !s.bytes().all(|b| b.is_ascii_digit()) { return Err(BAD); }
        s.parse::<u8>().ok().filter(|n| *n <= 100).ok_or(BAD)
    };
    Ok((n(x)?, n(y)?))
}

pub fn claims_button(that: &str) -> bool { lead(that.trim(), "a button").is_some() }
pub fn claims_playhead(that: &str) -> bool { lead(that.trim(), "a playhead").is_some() }
pub fn claims_list(that: &str) -> bool { lead(that.trim(), "a list of [").is_some() }
pub fn claims_track(that: &str) -> bool { lead(that.trim(), "a track of ").is_some() }
pub fn claims_razor(that: &str) -> bool { lead(that.trim(), "a razor").is_some() }
/// A piece names its clip and a span; black names only a length.
pub fn claims_piece(that: &str) -> bool {
    let t = that.trim();
    lead(t, "black for ").is_some() || bracket(t).map_or(false, |(_, rest)| lead(rest, " from ").is_some())
}

/// `4.2` → 4200: whole seconds and up to three decimals, as milliseconds.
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

/// 4200 → `4.2`, 4000 → `4`: as a field writes seconds.
pub fn write_seconds(w: &mut impl core::fmt::Write, ms: u64) -> core::fmt::Result {
    write!(w, "{}", ms / 1000)?;
    let mut frac = ms % 1000;
    if frac == 0 { return Ok(()); }
    let mut digits = 3;
    while frac % 10 == 0 { frac /= 10; digits -= 1; }
    write!(w, ".{:0width$}", frac, width = digits)
}

/// `a track of [a], [b], in turn, the pointer choosing a piece`, inside a window.
pub fn track<'a>(there: &'a str, that: &'a str) -> Result<Track<'a>, &'static str> {
    const SHAPE: &str = "a track is a track of [piece], [piece], in turn, the pointer choosing a piece";
    let rest = lead(that.trim(), "a track of ").ok_or(SHAPE)?;
    const TAIL: &str = ", in turn, the pointer choosing a piece";
    let cut = rest.len().checked_sub(TAIL.len()).ok_or(SHAPE)?;
    if !rest.is_char_boundary(cut) || !rest[cut..].eq_ignore_ascii_case(TAIL) { return Err(SHAPE); }
    let members = &rest[..cut];
    let mut count = 0;
    for m in members.split(", ") {
        let (n, after) = bracket(m).ok_or(SHAPE)?;
        if !after.is_empty() { return Err(SHAPE); }
        count += 1;
        if count > TRACK_MAX { return Err("a track holds at most 16 pieces"); }
        if members.split(", ").take(count - 1).any(|o| bracket(o).map_or(false, |(o, _)| o.eq_ignore_ascii_case(n))) {
            return Err("a track names each piece once");
        }
    }
    let (window, bounds) = place(there)?;
    Ok(Track { members, window, bounds })
}

/// Inside [track]: `[clip] from A to B seconds` or `black for N seconds`.
pub fn piece<'a>(there: &'a str, that: &'a str) -> Result<Piece<'a>, &'static str> {
    const PLACE: &str = "a piece stands inside [a track]";
    let rest = lead(there.trim(), "inside ").ok_or(PLACE)?;
    let (track, after) = bracket(rest).ok_or(PLACE)?;
    if !after.is_empty() { return Err(PLACE); }
    let t = that.trim();
    if let Some(r) = lead(t, "black for ") {
        let n = r.len().checked_sub(" seconds".len()).filter(|n| r.is_char_boundary(*n) && r[*n..].eq_ignore_ascii_case(" seconds"))
            .ok_or("black is black for N seconds")?;
        let ms = seconds(&r[..n]).ok_or("seconds are whole, or with up to three decimals")?;
        if ms == 0 { return Err("black lasts longer than no time"); }
        return Ok(Piece { track, material: "", from_ms: 0, to_ms: ms });
    }
    const SHAPE: &str = "a piece is [clip] from A to B seconds";
    let (material, r) = bracket(t).ok_or(SHAPE)?;
    let r = lead(r, " from ").ok_or(SHAPE)?;
    let split = r.as_bytes().windows(4).position(|w| w.eq_ignore_ascii_case(b" to ")).ok_or(SHAPE)?;
    let tail = &r[split + 4..];
    let n = tail.len().checked_sub(" seconds".len()).filter(|n| tail.is_char_boundary(*n) && tail[*n..].eq_ignore_ascii_case(" seconds")).ok_or(SHAPE)?;
    let from_ms = seconds(&r[..split]).ok_or("seconds are whole, or with up to three decimals")?;
    let to_ms = seconds(&tail[..n]).ok_or("seconds are whole, or with up to three decimals")?;
    if to_ms <= from_ms { return Err("a piece ends after it begins"); }
    Ok(Piece { track, material, from_ms, to_ms })
}

/// `a razor cutting [track], carried by the pointer`, inside a window.
pub fn razor<'a>(there: &'a str, that: &'a str) -> Result<Razor<'a>, &'static str> {
    const SHAPE: &str = "a razor is a razor cutting [track], carried by the pointer";
    let rest = lead(that.trim(), "a razor cutting ").ok_or(SHAPE)?;
    let (target, rest) = bracket(rest).ok_or(SHAPE)?;
    if !rest.eq_ignore_ascii_case(", carried by the pointer") { return Err(SHAPE); }
    let (window, bounds) = place(there)?;
    Ok(Razor { target, window, bounds })
}

/// `a list of [a], [b], the pointer choosing one`, inside a window.
pub fn list<'a>(there: &'a str, that: &'a str) -> Result<List<'a>, &'static str> {
    const SHAPE: &str = "a list is a list of [clip], [clip], the pointer choosing one";
    let rest = lead(that.trim(), "a list of ").ok_or(SHAPE)?;
    const TAIL: &str = ", the pointer choosing one";
    let cut = rest.len().checked_sub(TAIL.len()).ok_or(SHAPE)?;
    if !rest.is_char_boundary(cut) || !rest[cut..].eq_ignore_ascii_case(TAIL) { return Err(SHAPE); }
    let members = &rest[..cut];
    let mut count = 0;
    for m in members.split(", ") {
        let (n, after) = bracket(m).ok_or(SHAPE)?;
        if !after.is_empty() { return Err(SHAPE); }
        count += 1;
        if count > LIST_MAX { return Err("a list holds at most 8 clips"); }
        if members.split(", ").take(count - 1).any(|o| bracket(o).map_or(false, |(o, _)| o.eq_ignore_ascii_case(n))) {
            return Err("a list names each clip once");
        }
    }
    let (window, bounds) = place(there)?;
    Ok(List { members, window, bounds })
}

/// `a button "Play" playing [playhead]` or `a button "Stop" stopping [playhead]`.
pub fn button<'a>(there: &'a str, that: &'a str) -> Result<Button<'a>, &'static str> {
    const SHAPE: &str = "a button is a button \"label\" playing [playhead], stopping [playhead] or removing the chosen piece of [track]";
    let rest = lead(that.trim(), "a button \"").ok_or(SHAPE)?;
    let end = rest.find('"').ok_or(SHAPE)?;
    let label = &rest[..end];
    if label.is_empty() || label.len() > 16 || !label.bytes().all(|b| (32..=126).contains(&b)) {
        return Err("a button label is 1 to 16 printable characters");
    }
    let rest = &rest[end + 1..];
    let (action, rest) = if let Some(r) = lead(rest, " playing ") { (Action::Play, r) }
        else if let Some(r) = lead(rest, " stopping ") { (Action::Stop, r) }
        else if let Some(r) = lead(rest, " removing the chosen piece of ") { (Action::Remove, r) }
        else { return Err(SHAPE) };
    let (target, rest) = bracket(rest).ok_or(SHAPE)?;
    if !rest.is_empty() { return Err("unread words after the button"); }
    let (window, bounds) = place(there)?;
    Ok(Button { label, action, target, window, bounds })
}

/// `a playhead over [clip]`, optionally `, the space key playing and stopping it`.
pub fn playhead<'a>(there: &'a str, that: &'a str) -> Result<Playhead<'a>, &'static str> {
    const SHAPE: &str = "a playhead is a playhead over [clip] or over [track]";
    let rest = lead(that.trim(), "a playhead over ").ok_or(SHAPE)?;
    let (clip, rest) = bracket(rest).ok_or(SHAPE)?;
    let space = if rest.is_empty() { false }
        else if rest.eq_ignore_ascii_case(", the space key playing and stopping it") { true }
        else { return Err("unread words after the playhead") };
    let (window, bounds) = place(there)?;
    Ok(Playhead { clip, space, window, bounds })
}

/// Duration and frame interval read from an AVI's main header (`avih`) or an MP4's index,
/// the same numbers the decoder ships walk. None if the bytes carry no plain RIFF AVI header.
pub fn clip_timing(clip: &[u8]) -> Option<(u64, u64)> {
    if clip.get(4..8) == Some(&b"ftyp"[..]) { return mp4_timing(clip); }
    if clip.len() < 12 || &clip[..4] != b"RIFF" || &clip[8..12] != b"AVI " { return None; }
    let mut i = 12;
    while i + 8 <= clip.len() {
        let id = &clip[i..i + 4];
        let size = u32::from_le_bytes(clip[i + 4..i + 8].try_into().ok()?) as usize;
        if id == b"LIST" { i += 12; continue; }
        if id == b"avih" {
            let h = clip.get(i + 8..i + 8 + 20)?;
            let us = u32::from_le_bytes(h[..4].try_into().ok()?) as u64;
            let frames = u32::from_le_bytes(h[16..20].try_into().ok()?) as u64;
            if us == 0 || frames == 0 { return None; }
            return Some((frames * us / 1000, us));
        }
        i = i.checked_add(8 + size + (size & 1))?;
    }
    None
}

/// The box `kind` directly inside `b[at..to]`: its payload's start and end.
fn mp4_box(b: &[u8], mut at: usize, to: usize, kind: &[u8; 4]) -> Option<(usize, usize)> {
    let to = to.min(b.len());
    while at + 8 <= to {
        let s32 = u32::from_be_bytes(b.get(at..at + 4)?.try_into().ok()?) as usize;
        let (hdr, size) = match s32 {
            1 => (16, u64::from_be_bytes(b.get(at + 8..at + 16)?.try_into().ok()?) as usize),
            0 => (8, to - at),
            n => (8, n),
        };
        if size < hdr || size > to - at { return None; }
        if b.get(at + 4..at + 8)? == &kind[..] { return Some((at + hdr, at + size)); }
        at += size;
    }
    None
}

fn be32(b: &[u8], at: usize) -> Option<u64> {
    Some(u32::from_be_bytes(b.get(at..at + 4)?.try_into().ok()?) as u64)
}

/// MP4: the first video track's frame count and frame length (its first time-to-sample
/// entry), read from the index (`moov`).
fn mp4_timing(clip: &[u8]) -> Option<(u64, u64)> {
    let (ms, me) = mp4_box(clip, 0, clip.len(), b"moov")?;
    let mut at = ms;
    while let Some((ts, te)) = mp4_box(clip, at, me, b"trak") {
        at = te;
        let Some((ds, de)) = mp4_box(clip, ts, te, b"mdia") else { continue };
        let Some((hs, _)) = mp4_box(clip, ds, de, b"hdlr") else { continue };
        if clip.get(hs + 8..hs + 12) != Some(&b"vide"[..]) { continue; }
        let (hd, _) = mp4_box(clip, ds, de, b"mdhd")?;
        let scale = if clip.get(hd) == Some(&1) { be32(clip, hd + 20)? } else { be32(clip, hd + 12)? };
        let (ns, ne) = mp4_box(clip, ds, de, b"minf")?;
        let (bs, be) = mp4_box(clip, ns, ne, b"stbl")?;
        let (ss, _) = mp4_box(clip, bs, be, b"stts")?;
        let entries = be32(clip, ss + 4)?;
        let mut frames = 0u64;
        for i in 0..entries.min(1 << 20) as usize {
            frames += be32(clip, ss + 8 + 8 * i)?;
        }
        let delta = be32(clip, ss + 12)?;
        if scale == 0 || delta == 0 || frames == 0 { return None; }
        let us = delta * 1_000_000 / scale;
        if us == 0 { return None; }
        return Some((frames * us / 1000, us));
    }
    None
}

/// Where a play position stands: what is shown, whether it plays.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct State {
    pub playing: bool,
    pub position_ms: u64,
    pub duration_ms: u64,
    pub frame_us: u64,
}

impl State {
    pub const fn new() -> Self { State { playing: false, position_ms: 0, duration_ms: 0, frame_us: 0 } }
    /// The start of the frame a position falls in.
    pub fn frame_ms(&self, position_ms: u64) -> u64 {
        if self.frame_us == 0 { return 0; }
        position_ms * 1000 / self.frame_us * self.frame_us / 1000
    }
    /// The last frame's start: where playing ends.
    pub fn last_ms(&self) -> u64 {
        if self.frame_us == 0 || self.duration_ms == 0 { return 0; }
        self.frame_ms((self.duration_ms * 1000).saturating_sub(1) / 1000)
    }
}

pub fn rect(area: (usize, usize, usize, usize), window: [u8; 4], bounds: [u8; 4]) -> (usize, usize, usize, usize) {
    let (rx, ry, rw, rh) = area;
    let [x1, y1, x2, y2] = window;
    let x = rx + rw * x1 as usize / 100 + 2;
    let y = ry + rh * y1 as usize / 100 + 30;
    let w = (rw * x2 as usize / 100).saturating_sub(rw * x1 as usize / 100 + 4);
    let h = (rh * y2 as usize / 100).saturating_sub(rh * y1 as usize / 100 + 32);
    let [a, b, c, d] = bounds;
    (x + w * a as usize / 100, y + h * b as usize / 100, w * c as usize / 100 - w * a as usize / 100, h * d as usize / 100 - h * b as usize / 100)
}

fn window_of(f: &Field<'_>, name: &str) -> Option<[u8; 4]> {
    f.intentions().iter().find_map(|i| match i.noun {
        Some(Noun::Window(w)) if i.held() && i.name().eq_ignore_ascii_case(name) => Some(w.bounds),
        _ => None,
    })
}

/// The held button (or the razor's button) under a point, if any.
pub fn hit(f: &Field<'_>, area: (usize, usize, usize, usize), x: usize, y: usize) -> Option<Action> {
    for it in f.intentions().iter().filter(|i| i.held()) {
        let (window, bounds, action) = match it.noun {
            Some(Noun::Button(b)) => (b.window, b.bounds, b.action),
            Some(Noun::Razor(r)) => (r.window, r.bounds, Action::Razor),
            _ => continue,
        };
        let Some(w) = window_of(f, window) else { continue };
        let (bx, by, bw, bh) = rect(area, w, bounds);
        if x >= bx && x < bx + bw && y >= by && y < by + bh { return Some(action); }
    }
    None
}

/// The held track of a field, if it has one.
pub fn track_of<'a>(f: &Field<'a>) -> Option<Track<'a>> {
    f.intentions().iter().find_map(|i| match i.noun {
        Some(Noun::Track(t)) if i.held() => Some(t),
        _ => None,
    })
}

/// The held piece a track member names: its result name and the piece.
pub fn piece_of<'a>(f: &Field<'a>, member: &str) -> Option<(&'a str, Piece<'a>)> {
    f.intentions().iter().find_map(|i| match i.noun {
        Some(Noun::Piece(p)) if i.held() && i.name().eq_ignore_ascii_case(member) => Some((i.name(), p)),
        _ => None,
    })
}

/// The track's pieces in turn, each with where it starts on the track.
pub fn pieces<'a>(f: &'a Field<'a>) -> impl Iterator<Item = (u64, &'a str, Piece<'a>)> + 'a {
    let t = track_of(f);
    let mut at = 0u64;
    t.into_iter().flat_map(|t| t.names()).filter_map(move |m| piece_of(f, m)).map(move |(n, p)| {
        let start = at;
        at += p.len_ms();
        (start, n, p)
    })
}

/// How long the track plays: its pieces end to end.
pub fn track_ms(f: &Field<'_>) -> u64 {
    pieces(f).map(|(_, _, p)| p.len_ms()).sum()
}

/// The piece standing at a time on the track: its index, start and the piece.
pub fn piece_at<'a>(f: &'a Field<'a>, ms: u64) -> Option<(usize, u64, &'a str, Piece<'a>)> {
    let mut last = None;
    for (k, (start, n, p)) in pieces(f).enumerate() {
        if ms < start + p.len_ms() { return Some((k, start, n, p)); }
        last = Some((k, start, n, p));
    }
    last
}

/// The track's rectangle on the stage.
pub fn track_rect(f: &Field<'_>, area: (usize, usize, usize, usize)) -> Option<(usize, usize, usize, usize)> {
    let t = track_of(f)?;
    let w = window_of(f, t.window)?;
    Some(rect(area, w, t.bounds))
}

/// The time on the track under a point, if the point is on the track.
pub fn track_hit(f: &Field<'_>, area: (usize, usize, usize, usize), x: usize, y: usize) -> Option<u64> {
    let (tx, ty, tw, th) = track_rect(f, area)?;
    if x < tx || x >= tx + tw || y < ty || y >= ty + th || tw == 0 { return None; }
    Some((x - tx) as u64 * track_ms(f) / tw as u64)
}

/// The clip file a list member names, when that member is one held-or-not clip intention.
pub fn member_file<'a>(f: &Field<'a>, member: &str) -> Option<&'a str> {
    f.intentions().iter().find_map(|i| match i.noun {
        Some(Noun::Clip { file }) if !i.outside && i.name().eq_ignore_ascii_case(member) => Some(file),
        _ => None,
    })
}

/// The held list of a field, if it has one.
pub fn list_of<'a>(f: &Field<'a>) -> Option<List<'a>> {
    f.intentions().iter().find_map(|i| match i.noun {
        Some(Noun::List(l)) if i.held() => Some(l),
        _ => None,
    })
}

/// The list row under a point: its index, when that row is drawn.
pub fn row_hit(f: &Field<'_>, area: (usize, usize, usize, usize), x: usize, y: usize) -> Option<usize> {
    let l = list_of(f)?;
    let w = window_of(f, l.window)?;
    let (lx, ly, lw, lh) = rect(area, w, l.bounds);
    if x < lx || x >= lx + lw || y < ly || y >= ly + lh { return None; }
    let k = (y - ly) / ROW_H;
    if k < l.names().count() && (k + 1) * ROW_H <= lh { Some(k) } else { None }
}

pub fn has_space_key(f: &Field<'_>) -> bool {
    f.intentions().iter().any(|i| i.held() && matches!(i.noun, Some(Noun::Playhead(p)) if p.space))
}

/// A short line of text without a heap.
pub struct Line { buf: [u8; 48], len: usize }
impl Line {
    pub const fn new() -> Self { Line { buf: [0; 48], len: 0 } }
    pub fn as_str(&self) -> &str { core::str::from_utf8(&self.buf[..self.len]).unwrap_or("") }
}
impl core::fmt::Write for Line {
    fn write_str(&mut self, s: &str) -> core::fmt::Result {
        let n = s.len().min(self.buf.len() - self.len);
        self.buf[self.len..self.len + n].copy_from_slice(&s.as_bytes()[..n]);
        self.len += n;
        Ok(())
    }
}

/// `0.400 s / 1.000 s`: where the playhead stands and how long the clip is.
pub fn label(st: &State) -> Line {
    use core::fmt::Write;
    let mut l = Line::new();
    let _ = write!(l, "{}.{:03} s / ", st.position_ms / 1000, st.position_ms % 1000);
    if st.duration_ms > 0 { let _ = write!(l, "{}.{:03} s", st.duration_ms / 1000, st.duration_ms % 1000); } else { let _ = l.write_str("-"); }
    l
}

/// What the hand holds in a track: the chosen piece (usize::MAX for none) and the razor.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Hand { pub piece: usize, pub razor: bool }

/// `chosen` is the list row the playhead runs over; bit k of `here` says the store holds row k.
pub fn paint(surface: &mut Surface<'_>, f: &Field<'_>, area: (usize, usize, usize, usize), st: &State, chosen: usize, here: u8, hand: Hand, font: &[u8; 4096]) {
    let edge = surface.rgb(68, 68, 92);
    let face = surface.rgb(34, 34, 56);
    let lit = surface.rgb(70, 110, 190);
    let ink = surface.rgb(230, 230, 240);
    let track = surface.rgb(48, 48, 72);
    let done = surface.rgb(242, 180, 90);
    for it in f.intentions().iter().filter(|i| i.held()) {
        match it.noun {
            Some(Noun::Button(b)) => {
                let Some(w) = window_of(f, b.window) else { continue };
                let (x, y, bw, bh) = rect(area, w, b.bounds);
                if bw < 4 || bh < 4 { continue; }
                surface.rect(x, y, bw, bh, edge);
                let on = match b.action { Action::Play => st.playing, Action::Stop => !st.playing, _ => false };
                surface.rect(x + 1, y + 1, bw - 2, bh - 2, if on { lit } else { face });
                let tw = b.label.len() * 8;
                if bh >= 18 && bw > 8 {
                    surface.text(x + bw.saturating_sub(tw) / 2, y + (bh - 16) / 2, b.label, ink, bw - 4, font);
                }
            }
            Some(Noun::Razor(r)) => {
                let Some(w) = window_of(f, r.window) else { continue };
                let (x, y, bw, bh) = rect(area, w, r.bounds);
                if bw < 4 || bh < 4 { continue; }
                surface.rect(x, y, bw, bh, edge);
                surface.rect(x + 1, y + 1, bw - 2, bh - 2, if hand.razor { done } else { face });
                if bh >= 18 && bw > 8 {
                    surface.text(x + bw.saturating_sub(40) / 2, y + (bh - 16) / 2, "Razor", if hand.razor { surface.rgb(20, 20, 30) } else { ink }, bw - 4, font);
                }
            }
            Some(Noun::Track(t)) => {
                let Some(w) = window_of(f, t.window) else { continue };
                let (x, y, tw, th) = rect(area, w, t.bounds);
                let total = track_ms(f);
                if tw < 8 || th < 8 || total == 0 { continue; }
                let clip = surface.rgb(60, 92, 150);
                let gap = surface.rgb(8, 8, 10);
                let mut left = x;
                for (k, (start, name, p)) in pieces(f).enumerate() {
                    let right = x + ((start + p.len_ms()) * tw as u64 / total) as usize;
                    let pw = right.saturating_sub(left);
                    if pw >= 2 {
                        let sel = k == hand.piece;
                        surface.rect(left, y, pw, th, if sel { lit } else { edge });
                        let b = if sel { 2 } else { 1 };
                        if pw > 2 * b && th > 2 * b {
                            surface.rect(left + b, y + b, pw - 2 * b, th - 2 * b, if p.black() { gap } else { clip });
                        }
                        if th >= 20 && pw > 12 {
                            surface.text(left + 4, y + 3, if p.black() { "black" } else { name }, ink, pw - 6, font);
                        }
                    }
                    left = right;
                }
                if st.duration_ms > 0 {
                    let nx = x + (tw as u64 * st.position_ms.min(total) / total) as usize;
                    surface.rect(nx.min(x + tw - 2), y.saturating_sub(4), 2, th + 8, done);
                }
            }
            Some(Noun::List(l)) => {
                let Some(w) = window_of(f, l.window) else { continue };
                let (x, y, lw, lh) = rect(area, w, l.bounds);
                if lw < 16 { continue; }
                let gone = surface.rgb(240, 120, 110);
                for (k, member) in l.names().enumerate() {
                    if (k + 1) * ROW_H > lh { break; }
                    let ry = y + k * ROW_H;
                    if k == chosen && here >> k & 1 == 1 { surface.rect(x, ry, lw, ROW_H, lit); }
                    let text = member_file(f, member).unwrap_or(member);
                    surface.text(x + 6, ry + 2, text, if here >> k & 1 == 1 { ink } else { gone }, lw - 8, font);
                }
            }
            Some(Noun::Playhead(p)) => {
                let Some(w) = window_of(f, p.window) else { continue };
                let (x, y, pw, ph) = rect(area, w, p.bounds);
                if pw < 8 || ph < 8 { continue; }
                let label = label(st);
                if ph >= 34 { surface.text(x, y, label.as_str(), ink, pw, font); }
                let ty = y + ph / 2 + if ph >= 34 { 6 } else { 0 };
                let ty = ty.min(y + ph - 4);
                surface.rect(x, ty, pw, 4, track);
                if st.duration_ms > 0 {
                    let filled = (pw as u64 * st.position_ms.min(st.duration_ms) / st.duration_ms) as usize;
                    surface.rect(x, ty, filled, 4, done);
                    let mx = (x + filled).min(x + pw - 2);
                    surface.rect(mx, ty.saturating_sub(6), 2, 16, ink);
                }
            }
            _ => {}
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn controls_read_whole_and_refuse_unread_words() {
        let b = button("inside [timeline-window], from 2,10 to 14,90", "a button \"Play\" playing [playhead]").unwrap();
        assert_eq!((b.label, b.action, b.target, b.window, b.bounds), ("Play", Action::Play, "playhead", "timeline-window", [2, 10, 14, 90]));
        assert_eq!(button("inside [t], from 0,0 to 10,10", "a button \"Stop\" stopping [p]").unwrap().action, Action::Stop);
        assert!(button("inside [t], from 0,0 to 10,10", "a button \"Stop\" stopping [p] now").is_err());
        assert!(button("inside [t], from 0,0 to 10,10", "a button \"\" playing [p]").is_err());
        assert!(button("inside [t], from 0,0 to 10,10", "a button \"Go\" rewinding [p]").is_err());
        assert!(button("the canvas, from 0,0 to 10,10", "a button \"Go\" playing [p]").is_err());
        assert!(button("inside [t], from 10,0 to 10,10", "a button \"Go\" playing [p]").is_err());
        assert!(button("inside [t], from 0,0 to 101,10", "a button \"Go\" playing [p]").is_err());
        let p = playhead("inside [t], from 30,10 to 98,90", "a playhead over [clip], the space key playing and stopping it").unwrap();
        assert!(p.space && p.clip == "clip");
        assert!(!playhead("inside [t], from 30,10 to 98,90", "a playhead over [clip]").unwrap().space);
        assert!(playhead("inside [t], from 30,10 to 98,90", "a playhead over [clip], the enter key playing it").is_err());
    }
    #[test]
    fn list_reads_its_members_and_refuses_unread_words() {
        let l = list("inside [files-window], from 2,4 to 98,98", "a list of [first], [second], the pointer choosing one").unwrap();
        assert_eq!(l.names().collect::<Vec<_>>(), ["first", "second"]);
        assert_eq!((l.window, l.bounds), ("files-window", [2, 4, 98, 98]));
        assert_eq!(list("inside [w], from 0,0 to 9,9", "a list of [a], the pointer choosing one").unwrap().names().count(), 1);
        assert!(list("inside [w], from 0,0 to 9,9", "a list of [a], [b]").is_err());
        assert!(list("inside [w], from 0,0 to 9,9", "a list of [a] [b], the pointer choosing one").is_err());
        assert!(list("inside [w], from 0,0 to 9,9", "a list of [a], [b], the pointer choosing one, twice").is_err());
        assert_eq!(list("inside [w], from 0,0 to 9,9", "a list of [a], [A], the pointer choosing one").err(), Some("a list names each clip once"));
        assert_eq!(list("inside [w], from 0,0 to 9,9", "a list of [a], [b], [c], [d], [e], [f], [g], [h], [i], the pointer choosing one").err(), Some("a list holds at most 8 clips"));
        assert!(list("the canvas, from 0,0 to 9,9", "a list of [a], the pointer choosing one").is_err());
    }
    #[test]
    fn clip_timing_reads_the_sample_header() {
        let clip = include_bytes!("../../tests/native/clip/sample.avi");
        assert_eq!(clip_timing(clip), Some((1000, 200_000)));
        assert_eq!(clip_timing(&clip[..40]), None);
        let st = State { playing: false, position_ms: 0, duration_ms: 1000, frame_us: 200_000 };
        assert_eq!((st.frame_ms(0), st.frame_ms(199), st.frame_ms(200), st.frame_ms(999)), (0, 0, 200, 800));
        assert_eq!(st.last_ms(), 800);
    }

    #[test]
    fn clip_timing_reads_the_mp4_index() {
        let clip = include_bytes!("../../tests/native/clip/screen.mp4");
        assert_eq!(clip_timing(clip), Some((15300, 100_000)));
        assert_eq!(clip_timing(&clip[..40]), None);
    }
}
