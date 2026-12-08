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
    if u.port != 80 {
        let _ = write!(w, ":{}", u.port);
    }
    let _ = write!(
        w,
        "\r\nUser-Agent: trio-metal/0.2 (bare metal; text)\r\nAccept: text/html, text/plain;q=0.9\r\nAccept-Encoding: identity\r\nConnection: close\r\n\r\n"
    );
    w.len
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
