//! door — where Mother's AI answers. A door stands in the border: an address that speaks
//! the OpenAI chat protocol, the model asked for there, and the name of the key it opens
//! with. The key itself is never in a field; it is typed once by the hand and kept in the
//! store. The hand holds one door of a choice: `one of [a], [b]`.
//! Pure safe `no_std` Rust, no heap: every word is a slice of the field's own text.

use crate::http;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Door<'a> {
    /// As written, e.g. `https://openrouter.ai/api/v1`.
    pub address: &'a str,
    pub model: &'a str,
    /// The name the key is kept under in the store, when the door needs one.
    pub key: Option<&'a str>,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Choice<'a> {
    /// The members as written: `[a], [b]`.
    pub members: &'a str,
    /// The intention the choice stands inside: Mother.
    pub inside: &'a str,
}

pub const CHOICE_MAX: usize = 4;
pub const KEY_NAME_MAX: usize = 24;

impl<'a> Choice<'a> {
    pub fn names(&self) -> impl Iterator<Item = &'a str> {
        self.members.split(", ").filter_map(|m| m.strip_prefix('[')?.strip_suffix(']'))
    }
}

fn lead<'a>(s: &'a str, prefix: &str) -> Option<&'a str> {
    s.get(..prefix.len()).filter(|s| s.eq_ignore_ascii_case(prefix))?;
    Some(&s[prefix.len()..])
}

fn name(s: &str, max: usize) -> bool {
    !s.is_empty() && s.len() <= max && s.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_' || b == b'.')
}

/// `"text"` at the start of s, and what follows.
fn quoted(s: &str) -> Option<(&str, &str)> {
    let rest = s.strip_prefix('"')?;
    let end = rest.find('"')?;
    Some((&rest[..end], &rest[end + 1..]))
}

pub fn claims_door(that: &str) -> bool {
    lead(that.trim(), "a door to ").is_some()
}

pub fn claims_choice(that: &str) -> bool {
    lead(that.trim(), "one of [").is_some()
}

/// The base path of a door's address, without a trailing slash: `/v1`, `/api/v1`.
pub fn base_path(address: &str) -> &str {
    match http::parse(address) {
        Ok(u) => u.path.trim_end_matches('/'),
        Err(_) => "",
    }
}

/// Check a door's address: `http://` or `https://`, ending in `/v1`, with no query string.
/// Returns `Ok(true)` when the address is `https://`.
pub fn check_address(address: &str) -> Result<bool, &'static str> {
    let u = http::parse(address).map_err(|_| "a door's address is an http:// or https:// address")?;
    if u.path.contains('?') || !u.path.trim_end_matches('/').ends_with("/v1") {
        return Err("a door's address ends in /v1, where a model answers");
    }
    Ok(u.https)
}

/// Check a door's model name: 1 to 64 printable ASCII characters without spaces or backslashes.
pub fn check_model(model: &str) -> Result<(), &'static str> {
    if model.is_empty() || model.len() > 64 || !model.bytes().all(|b| (33..=126).contains(&b) && b != b'\\') {
        return Err("a model's name is 1 to 64 printable characters without spaces");
    }
    Ok(())
}

/// `a door to "<address>", the model "<name>"[, opened with the key "<name>"]`, in the border.
pub fn door<'a>(there: &'a str, that: &'a str) -> Result<Door<'a>, &'static str> {
    const SHAPE: &str = "a door is a door to \"<address>\", the model \"<name>\", and may be opened with the key \"<name>\"";
    let t = there.trim();
    if !t.eq_ignore_ascii_case("the border") {
        return Err("a door stands in the border");
    }
    let rest = lead(that.trim().trim_end_matches('.'), "a door to ").ok_or(SHAPE)?;
    let (address, rest) = quoted(rest).ok_or(SHAPE)?;
    let https = check_address(address)?;
    let rest = lead(rest, ", the model ").ok_or("a door names the model it asks for: , the model \"<name>\"")?;
    let (model, rest) = quoted(rest).ok_or(SHAPE)?;
    check_model(model)?;
    if rest.is_empty() {
        return Ok(Door { address, model, key: None });
    }
    let rest = lead(rest, ", opened with the key ").ok_or("unread words after the door")?;
    let (key, rest) = quoted(rest).ok_or(SHAPE)?;
    if !name(key, KEY_NAME_MAX) {
        return Err("a key's name is 1 to 24 letters, digits, '-', '_' or '.'");
    }
    if !rest.is_empty() {
        return Err("unread words after the door");
    }
    if !https {
        return Err("a door opened with a key is an https:// address: a key never crosses in the clear");
    }
    Ok(Door { address, model, key: Some(key) })
}

/// `one of [a], [b]`, inside [mother]: the door the hand last held is its result.
pub fn choice<'a>(there: &'a str, that: &'a str) -> Result<Choice<'a>, &'static str> {
    const SHAPE: &str = "a choice is one of [door], [door]";
    let inside = lead(there.trim(), "inside [")
        .and_then(|r| r.strip_suffix(']'))
        .filter(|n| name(n, 32))
        .ok_or("a choice of doors stands inside [mother]")?;
    let rest = lead(that.trim().trim_end_matches('.'), "one of ").ok_or(SHAPE)?;
    let members = rest;
    let mut count = 0;
    for m in members.split(", ") {
        let n = m.strip_prefix('[').and_then(|r| r.strip_suffix(']')).filter(|n| name(n, 32)).ok_or(SHAPE)?;
        count += 1;
        if count > CHOICE_MAX {
            return Err("a choice holds at most 4 doors");
        }
        if members.split(", ").take(count - 1).any(|o| o.eq_ignore_ascii_case(m)) {
            let _ = n;
            return Err("a choice names each door once");
        }
    }
    Ok(Choice { members, inside })
}
