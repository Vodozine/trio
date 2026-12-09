//! http — addresses and HTTP/1.1 messages, as plain bytes. Pure safe `no_std` Rust, no heap.
//! Parses and resolves addresses, writes a GET request, and reads a response: status line,
//! the few headers that matter (type, length, chunking, location), and the body, de-chunked
//! in place. The wire itself is net.rs; nothing here touches the machine.

use core::fmt::{self, Write};

pub const MAX_URL: usize = 256;

/// An address held in fixed bytes.
#[derive(Clone, Copy)]
pub struct UrlBuf {
    bytes: [u8; MAX_URL],
    len: usize,
}

impl UrlBuf {
    pub const fn empty() -> Self {
        UrlBuf { bytes: [0; MAX_URL], len: 0 }
    }
    pub fn from(s: &str) -> Self {
        let mut u = UrlBuf::empty();
        u.set(s);
        u
    }
    pub fn set(&mut self, s: &str) {
        self.len = 0;
        let _ = self.write_str(s);
    }
    pub fn push(&mut self, b: u8) {
        if self.len < MAX_URL {
            self.bytes[self.len] = b;
            self.len += 1;
        }
    }
    pub fn pop(&mut self) {
        self.len = self.len.saturating_sub(1);
    }
    pub fn as_str(&self) -> &str {
        core::str::from_utf8(&self.bytes[..self.len]).unwrap_or("")
    }
}

impl Write for UrlBuf {
    fn write_str(&mut self, s: &str) -> fmt::Result {
        for &b in s.as_bytes() {
            if b > b' ' && b < 0x7F {
                self.push(b);
            }
        }
        Ok(())
    }
}

/// An address taken apart.
#[derive(Clone, Copy)]
pub struct Url<'a> {
    pub https: bool,
    pub host: &'a str,
    pub port: u16,
    /// Path and query, always starting with '/'; never the fragment.
    pub path: &'a str,
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum UrlFault {
    Scheme,
    Invalid,
}

fn strip_ci<'a>(s: &'a str, lead: &str) -> Option<&'a str> {
    if s.len() >= lead.len() && s.is_char_boundary(lead.len()) && s[..lead.len()].eq_ignore_ascii_case(lead) {
        Some(&s[lead.len()..])
    } else {
        None
    }
}

pub fn parse(s: &str) -> Result<Url<'_>, UrlFault> {
    let s = s.trim();
    let (https, rest) = if let Some(r) = strip_ci(s, "http://") {
        (false, r)
    } else if let Some(r) = strip_ci(s, "https://") {
        (true, r)
    } else if s.contains("://") || strip_ci(s, "mailto:").is_some() || strip_ci(s, "javascript:").is_some() {
        return Err(UrlFault::Scheme);
    } else {
        return Err(UrlFault::Invalid);
    };
    let end = rest.find(|c| c == '/' || c == '?' || c == '#').unwrap_or(rest.len());
    let authority = &rest[..end];
    let mut path = &rest[end..];
    if let Some(h) = path.find('#') {
        path = &path[..h];
    }
    if path.is_empty() || path.starts_with('?') {
        // "/" is supplied by the request writer when the path is bare
        path = if path.is_empty() { "/" } else { path };
    }
    let authority = authority.rsplit('@').next().unwrap_or(authority);
    let (host, port) = match authority.rfind(':') {
        Some(c) => {
            let p: u16 = authority[c + 1..].parse().map_err(|_| UrlFault::Invalid)?;
            (&authority[..c], p)
        }
        None => (authority, if https { 443 } else { 80 }),
    };
    if host.is_empty() || !host.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'.' || b == b'-') {
        return Err(UrlFault::Invalid);
    }
    Ok(Url { https, host, port, path })
}

/// A bare address typed by hand: "example.com" means http://example.com/.
pub fn normalize(typed: &str, out: &mut UrlBuf) {
    let t = typed.trim();
    out.len = 0;
    if !t.contains("://") && strip_ci(t, "mailto:").is_none() && strip_ci(t, "javascript:").is_none() {
        let _ = out.write_str("http://");
    }
    let _ = out.write_str(t);
}

/// Resolves `href` against the page at `base`, as a browser would. False when it names no
/// crossable place (mailto:, javascript:, other schemes, or nothing).
pub fn resolve(base: &str, href: &str, out: &mut UrlBuf) -> bool {
    let href = href.trim();
    out.len = 0;
    if href.is_empty() {
        return false;
    }
    if strip_ci(href, "http://").is_some() || strip_ci(href, "https://").is_some() {
        let _ = out.write_str(href);
        return parse(out.as_str()).is_ok();
    }
    if let Some(c) = href.find(':') {
        let scheme = &href[..c];
        if c > 0 && scheme.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'+' || b == b'-' || b == b'.') {
            return false; // mailto:, javascript:, tel:, data:, ftp:, ...
        }
    }
    let b = match parse(base) {
        Ok(b) => b,
        Err(_) => return false,
    };
    let scheme = if b.https { "https://" } else { "http://" };
    let default_port = if b.https { 443 } else { 80 };
    let mut origin = UrlBuf::empty();
    let _ = write!(origin, "{}{}", scheme, b.host);
    if b.port != default_port {
        let _ = write!(origin, ":{}", b.port);
    }
    if let Some(rest) = href.strip_prefix("//") {
        let _ = write!(out, "{}{}", scheme, rest);
    } else if href.starts_with('#') {
        let _ = write!(out, "{}{}", origin.as_str(), b.path);
    } else if href.starts_with('/') {
        let _ = write!(out, "{}{}", origin.as_str(), href);
    } else {
        let base_path = b.path.split('?').next().unwrap_or("/");
        let dir = &base_path[..base_path.rfind('/').map(|i| i + 1).unwrap_or(1)];
        let mut joined = UrlBuf::empty();
        if href.starts_with('?') {
            let _ = write!(joined, "{}{}", base_path, href);
        } else {
            let _ = write!(joined, "{}{}", dir, href);
        }
        let _ = out.write_str(origin.as_str());
        dot_segments(joined.as_str(), out);
    }
    parse(out.as_str()).is_ok()
}

/// Writes `path` with "." and ".." segments taken out.
fn dot_segments(path: &str, out: &mut UrlBuf) {
    let (path, query) = match path.find('?') {
        Some(q) => (&path[..q], &path[q..]),
        None => (path, ""),
    };
    let mut segs: [&str; 32] = [""; 32];
    let mut n: usize = 0;
    let trailing = path.ends_with('/') || path.ends_with("/.") || path.ends_with("/..");
    for seg in path.split('/') {
        match seg {
            "" | "." => {}
            ".." => n = n.saturating_sub(1),
            s => {
                if n < segs.len() {
                    segs[n] = s;
                    n += 1;
                }
            }
        }
    }
    for s in &segs[..n] {
        let _ = write!(out, "/{}", s);
    }
    if n == 0 || trailing {
        out.push(b'/');
    }
    let _ = out.write_str(query);
}

/// Writes the GET request for `u` into `out`; its length.
pub fn request(u: &Url, out: &mut [u8]) -> usize {
    let mut w = Cursor { buf: out, len: 0 };
    let _ = write!(w, "GET {} HTTP/1.1\r\nHost: {}", u.path, u.host);
    if u.port != if u.https { 443 } else { 80 } {
        let _ = write!(w, ":{}", u.port);
    }
    let _ = write!(
        w,
        "\r\nUser-Agent: trio-metal/0.2 (bare metal; text)\r\nAccept: text/html, text/plain;q=0.9\r\nAccept-Encoding: identity\r\nConnection: close\r\n\r\n"
    );
    w.len
}

/// Writes a plain-text HTTP/1.1 POST request into `out`; returns its byte length.
pub fn post_request(host: &str, port: u16, path: &str, offers: &str, body: &str, out: &mut [u8]) -> usize {
    let mut w = Cursor { buf: out, len: 0 };
    let _ = write!(w, "POST {} HTTP/1.1\r\nHost: {}", path, host);
    if port != 80 {
        let _ = write!(w, ":{}", port);
    }
    let _ = write!(
        w,
        "\r\nUser-Agent: trio-metal/0.3 (bare metal; mother)\r\nContent-Type: text/plain; charset=utf-8\r\nX-Trio-Offers: {}\r\nContent-Length: {}\r\nAccept-Encoding: identity\r\nConnection: close\r\n\r\n{}",
        offers,
        body.len(),
        body
    );
    w.len
}

/// Parses "host:port" (optional leading "http://"), returning (host, port).
#[allow(dead_code)]
pub fn parse_host_port(raw: &str) -> Option<(&str, u16)> {
    let (host, port, _) = parse_ai_endpoint(raw)?;
    Some((host, port))
}

/// Parses an AI endpoint: "host:port", "http://host:port", or "http://host:port/v1".
/// Returns `(host, port, is_openai_v1)`.
pub fn parse_ai_endpoint(raw: &str) -> Option<(&str, u16, bool)> {
    let s = raw.trim();
    let s = strip_ci(s, "http://").unwrap_or(s);
    let (authority, path) = match s.find('/') {
        Some(i) => (&s[..i], &s[i..]),
        None => (s, ""),
    };
    let (host, port) = match authority.rfind(':') {
        Some(c) => {
            let p: u16 = authority[c + 1..].parse().ok()?;
            (&authority[..c], p)
        }
        None => (authority, 80),
    };
    if host.is_empty() || !host.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'.' || b == b'-') {
        return None;
    }
    let is_v1 = strip_ci(path, "/v1").is_some();
    Some((host, port, is_v1))
}

fn write_json_escaped(w: &mut impl Write, s: &str) {
    for c in s.chars() {
        match c {
            '"' => {
                let _ = w.write_str("\\\"");
            }
            '\\' => {
                let _ = w.write_str("\\\\");
            }
            '\n' => {
                let _ = w.write_str("\\n");
            }
            '\r' => {
                let _ = w.write_str("\\r");
            }
            '\t' => {
                let _ = w.write_str("\\t");
            }
            c if (c as u32) < 0x20 => {
                let _ = write!(w, "\\u{:04x}", c as u32);
            }
            c => {
                let _ = w.write_char(c);
            }
        }
    }
}

struct LenCount(usize);

impl Write for LenCount {
    fn write_str(&mut self, s: &str) -> fmt::Result {
        self.0 += s.len();
        Ok(())
    }
}

fn write_openai_body(
    w: &mut impl Write,
    model: Option<&str>,
    system_prompt: &str,
    history: &[(&str, &str)],
    user_prompt: &str,
) {
    let _ = w.write_str("{");
    if let Some(m) = model {
        let _ = w.write_str("\"model\":\"");
        write_json_escaped(w, m);
        let _ = w.write_str("\",");
    }
    let _ = w.write_str("\"messages\":[{\"role\":\"system\",\"content\":\"");
    write_json_escaped(w, system_prompt);
    for &(role, content) in history {
        let _ = w.write_str("\"},{\"role\":\"");
        write_json_escaped(w, role);
        let _ = w.write_str("\",\"content\":\"");
        write_json_escaped(w, content);
    }
    let _ = w.write_str("\"},{\"role\":\"user\",\"content\":\"");
    write_json_escaped(w, user_prompt);
    let _ = w.write_str(
        "\"}],\"temperature\":0.2,\"max_tokens\":512,\"chat_template_kwargs\":{\"enable_thinking\":false}}",
    );
}

/// Writes an OpenAI-compatible HTTP/1.1 POST /v1/chat/completions request into `out`.
#[allow(dead_code)]
pub fn openai_chat_request(
    host: &str,
    port: u16,
    system_prompt: &str,
    user_prompt: &str,
    out: &mut [u8],
) -> usize {
    openai_chat_request_with_history(host, port, system_prompt, &[], user_prompt, out)
}

/// Writes an OpenAI-compatible HTTP/1.1 POST /v1/chat/completions request with prior turns into `out`.
pub fn openai_chat_request_with_history(
    host: &str,
    port: u16,
    system_prompt: &str,
    history: &[(&str, &str)],
    user_prompt: &str,
    out: &mut [u8],
) -> usize {
    let mut counter = LenCount(0);
    write_openai_body(&mut counter, None, system_prompt, history, user_prompt);
    let body_len = counter.0;

    let mut w = Cursor { buf: out, len: 0 };
    let _ = write!(w, "POST /v1/chat/completions HTTP/1.1\r\nHost: {}", host);
    if port != 80 {
        let _ = write!(w, ":{}", port);
    }
    let _ = write!(
        w,
        "\r\nUser-Agent: trio-metal/0.3 (bare metal; mother)\r\nContent-Type: application/json\r\nContent-Length: {}\r\nAccept-Encoding: identity\r\nConnection: close\r\n\r\n",
        body_len
    );
    write_openai_body(&mut w, None, system_prompt, history, user_prompt);
    w.len
}

/// A door's request: POST <base>/chat/completions with the model it names, and the key
/// as a Bearer token when the door opens with one. `agent` names the host asking.
pub fn door_chat_request(
    u: &Url<'_>,
    model: &str,
    key: Option<&str>,
    agent: &str,
    system_prompt: &str,
    history: &[(&str, &str)],
    user_prompt: &str,
    out: &mut [u8],
) -> usize {
    let mut counter = LenCount(0);
    write_openai_body(&mut counter, Some(model), system_prompt, history, user_prompt);
    let body_len = counter.0;

    let mut w = Cursor { buf: out, len: 0 };
    let _ = write!(w, "POST {}/chat/completions HTTP/1.1\r\nHost: {}", u.path.trim_end_matches('/'), u.host);
    if u.port != if u.https { 443 } else { 80 } {
        let _ = write!(w, ":{}", u.port);
    }
    let _ = write!(w, "\r\nUser-Agent: {}/0.3 (mother)", agent);
    if let Some(k) = key {
        let _ = write!(w, "\r\nAuthorization: Bearer {}", k);
    }
    let _ = write!(
        w,
        "\r\nContent-Type: application/json\r\nContent-Length: {}\r\nAccept-Encoding: identity\r\nConnection: close\r\n\r\n",
        body_len
    );
    write_openai_body(&mut w, Some(model), system_prompt, history, user_prompt);
    w.len
}

fn hex_val(b: u8) -> Option<u32> {
    match b {
        b'0'..=b'9' => Some((b - b'0') as u32),
        b'a'..=b'f' => Some((b - b'a' + 10) as u32),
        b'A'..=b'F' => Some((b - b'A' + 10) as u32),
        _ => None,
    }
}

/// Extracts `choices[0].message.content` from an OpenAI-compatible JSON reply into `out`.
/// Unescapes JSON strings, strips any `<think>...</think>` prefix and optional markdown fences.
pub fn extract_openai_content(json: &[u8], out: &mut [u8]) -> Option<usize> {
    let choices_pos = find(json, b"\"choices\"")?;
    let after_choices = &json[choices_pos..];
    let msg_pos = find(after_choices, b"\"message\"")?;
    let after_msg = &after_choices[msg_pos..];
    let key_pos = find(after_msg, b"\"content\"")?;
    let mut i = key_pos + b"\"content\"".len();
    while i < after_msg.len() && (after_msg[i].is_ascii_whitespace() || after_msg[i] == b':') {
        i += 1;
    }
    if i >= after_msg.len() || after_msg[i] != b'"' {
        return None;
    }
    i += 1;

    let mut len = 0usize;
    let mut closed = false;
    while i < after_msg.len() {
        let b = after_msg[i];
        if b == b'"' {
            closed = true;
            break;
        }
        if b == b'\\' {
            i += 1;
            if i >= after_msg.len() {
                return None;
            }
            let esc = after_msg[i];
            match esc {
                b'"' | b'\\' | b'/' => {
                    if len >= out.len() {
                        return None;
                    }
                    out[len] = esc;
                    len += 1;
                    i += 1;
                }
                b'n' => {
                    if len >= out.len() {
                        return None;
                    }
                    out[len] = b'\n';
                    len += 1;
                    i += 1;
                }
                b'r' => {
                    if len >= out.len() {
                        return None;
                    }
                    out[len] = b'\r';
                    len += 1;
                    i += 1;
                }
                b't' => {
                    if len >= out.len() {
                        return None;
                    }
                    out[len] = b'\t';
                    len += 1;
                    i += 1;
                }
                b'u' => {
                    if i + 4 >= after_msg.len() {
                        return None;
                    }
                    let cp = (hex_val(after_msg[i + 1])? << 12)
                        | (hex_val(after_msg[i + 2])? << 8)
                        | (hex_val(after_msg[i + 3])? << 4)
                        | hex_val(after_msg[i + 4])?;
                    let ch = char::from_u32(cp).unwrap_or(' ');
                    let mut enc = [0u8; 4];
                    let s = ch.encode_utf8(&mut enc);
                    if len + s.len() > out.len() {
                        return None;
                    }
                    out[len..len + s.len()].copy_from_slice(s.as_bytes());
                    len += s.len();
                    i += 5;
                }
                _ => {
                    if len >= out.len() {
                        return None;
                    }
                    out[len] = esc;
                    len += 1;
                    i += 1;
                }
            }
        } else {
            if len >= out.len() {
                return None;
            }
            out[len] = b;
            len += 1;
            i += 1;
        }
    }
    if !closed {
        return None;
    }

    // Strip optional <think>...</think> block if a reasoning model emits one.
    let mut start = 0usize;
    let mut end = len;
    if let Some(t_end) = find(&out[start..end], b"</think>") {
        start += t_end + b"</think>".len();
    }
    while start < end && out[start].is_ascii_whitespace() {
        start += 1;
    }
    while end > start && out[end - 1].is_ascii_whitespace() {
        end -= 1;
    }
    // Strip optional ```... markdown code fences.
    if end - start >= 3 && &out[start..start + 3] == b"```" {
        if let Some(nl) = out[start..end].iter().position(|&c| c == b'\n') {
            start += nl + 1;
        }
        if end >= start + 3 && &out[end - 3..end] == b"```" {
            end -= 3;
        }
        while start < end && out[start].is_ascii_whitespace() {
            start += 1;
        }
        while end > start && out[end - 1].is_ascii_whitespace() {
            end -= 1;
        }
    }

    let final_len = end.saturating_sub(start);
    if final_len == 0 {
        return None;
    }
    if start > 0 {
        out.copy_within(start..end, 0);
    }
    Some(final_len)
}

struct Cursor<'a> {
    buf: &'a mut [u8],
    len: usize,
}

impl Write for Cursor<'_> {
    fn write_str(&mut self, s: &str) -> fmt::Result {
        for &b in s.as_bytes() {
            if self.len < self.buf.len() {
                self.buf[self.len] = b;
                self.len += 1;
            }
        }
        Ok(())
    }
}

#[derive(Clone, Copy, PartialEq, Eq)]
pub enum Kind {
    Html,
    Text,
    Encoded,
    Other,
}

/// A response read from the bytes that crossed.
pub struct Response {
    pub status: u16,
    pub kind: Kind,
    /// "text/html" etc., as far as it fits.
    pub ctype: [u8; 48],
    pub ctype_len: usize,
    /// Non-identity Content-Encoding (e.g. "gzip"), when the remote compressed anyway.
    pub encoding: [u8; 24],
    pub encoding_len: usize,
    pub latin1: bool,
    pub location: Option<(usize, usize)>,
    /// The body, after de-chunking, at raw[body.0..body.1].
    pub body: (usize, usize),
}

impl Response {
    pub fn ctype(&self) -> &str {
        core::str::from_utf8(&self.ctype[..self.ctype_len]).unwrap_or("")
    }
    pub fn encoding(&self) -> &str {
        core::str::from_utf8(&self.encoding[..self.encoding_len]).unwrap_or("")
    }
}

fn find(hay: &[u8], needle: &[u8]) -> Option<usize> {
    hay.windows(needle.len()).position(|w| w == needle)
}

fn trim(b: &[u8]) -> &[u8] {
    let s = b.iter().position(|c| !c.is_ascii_whitespace()).unwrap_or(b.len());
    let e = b.iter().rposition(|c| !c.is_ascii_whitespace()).map(|i| i + 1).unwrap_or(s);
    &b[s..e.max(s)]
}

/// Reads a response out of `raw` (de-chunking the body in place). None if no status line.
pub fn read(raw: &mut [u8], len: usize) -> Option<Response> {
    let head_end = find(&raw[..len], b"\r\n\r\n").map(|i| (i, i + 4)).or_else(|| find(&raw[..len], b"\n\n").map(|i| (i, i + 2)))?;
    let head = &raw[..head_end.0];
    let mut lines = head.split(|&c| c == b'\n');
    let status_line = lines.next()?;
    if !status_line.starts_with(b"HTTP/") {
        return None;
    }
    let code = status_line.split(|&c| c == b' ').nth(1)?;
    let status: u16 = core::str::from_utf8(code).ok()?.trim().parse().ok()?;

    let mut r = Response {
        status,
        kind: Kind::Other,
        ctype: [0; 48],
        ctype_len: 0,
        encoding: [0; 24],
        encoding_len: 0,
        latin1: false,
        location: None,
        body: (head_end.1, len),
    };
    let mut chunked = false;
    let mut length: Option<usize> = None;
    let mut at = status_line.len() + 1;
    for line in lines {
        let line_at = at;
        at += line.len() + 1;
        let colon = match line.iter().position(|&c| c == b':') {
            Some(c) => c,
            None => continue,
        };
        let name = trim(&line[..colon]);
        let value = trim(&line[colon + 1..]);
        if name.eq_ignore_ascii_case(b"content-type") {
            let n = value.len().min(48);
            r.ctype[..n].copy_from_slice(&value[..n]);
            r.ctype_len = n;
            let mut lower = [0u8; 48];
            for (i, c) in value[..n].iter().enumerate() {
                lower[i] = c.to_ascii_lowercase();
            }
            let l = &lower[..n];
            r.kind = if l.starts_with(b"text/html") || l.starts_with(b"application/xhtml") {
                Kind::Html
            } else if l.starts_with(b"text/") {
                Kind::Text
            } else {
                Kind::Other
            };
            r.latin1 = find(l, b"iso-8859-1").is_some() || find(l, b"windows-1252").is_some() || find(l, b"latin1").is_some();
        } else if name.eq_ignore_ascii_case(b"content-encoding") {
            if !value.is_empty() && !value.eq_ignore_ascii_case(b"identity") {
                let n = value.len().min(24);
                r.encoding[..n].copy_from_slice(&value[..n]);
                r.encoding_len = n;
            }
        } else if name.eq_ignore_ascii_case(b"transfer-encoding") {
            chunked = find(value, b"chunked").is_some() || find(value, b"CHUNKED").is_some();
        } else if name.eq_ignore_ascii_case(b"content-length") {
            length = core::str::from_utf8(value).ok().and_then(|v| v.parse().ok());
        } else if name.eq_ignore_ascii_case(b"location") {
            let start = line_at + (value.as_ptr() as usize - line.as_ptr() as usize);
            r.location = Some((start, start + value.len()));
        }
    }
    if r.ctype_len == 0 {
        r.kind = Kind::Html; // no type named: read it as a document, the way browsers sniff it
    }
    if r.encoding_len > 0 {
        r.kind = Kind::Encoded;
    }
    if chunked {
        r.body.1 = head_end.1 + dechunk(&mut raw[head_end.1..len]);
    } else if let Some(n) = length {
        r.body.1 = (head_end.1 + n).min(len);
    }
    Some(r)
}

/// Joins chunked transfer coding in place; the length of the joined body.
fn dechunk(b: &mut [u8]) -> usize {
    let (mut read, mut write) = (0, 0);
    loop {
        let eol = match find(&b[read..], b"\n") {
            Some(e) => read + e,
            None => break,
        };
        let size_line = trim(&b[read..eol]);
        let hex = size_line.split(|&c| c == b';').next().unwrap_or(b"");
        let size = match core::str::from_utf8(hex).ok().and_then(|h| usize::from_str_radix(h, 16).ok()) {
            Some(s) => s,
            None => break,
        };
        if size == 0 {
            break;
        }
        let start = eol + 1;
        let end = (start + size).min(b.len());
        b.copy_within(start..end, write);
        write += end - start;
        if end >= b.len() {
            break;
        }
        read = end;
        if b.get(read) == Some(&b'\r') {
            read += 1;
        }
        if b.get(read) == Some(&b'\n') {
            read += 1;
        }
    }
    write
}
