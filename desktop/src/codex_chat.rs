//! codex_chat — Live Mother + Thanos (OpenAI-compatible LAN) desktop window for Trio Codex v1.
//!
//! Layout (1040 x 680):
//! - Left stage (0..700): live `CodexRuntime` executing & rendering at 60 FPS
//! - Right chat dock (700..1040): ask Mother in plain English -> background thread calls Thanos
//!   with the desktop capability prompt -> checks layout and dependencies -> 1 transparent confession-
//!   guided repair retry if needed -> hot-swaps the live stage immediately!
//!
//! Zero new crate dependencies, zero `unsafe`, non-blocking UI while the model thinks.

use std::io::{Read, Write};
use std::net::TcpStream;
use std::sync::mpsc::{self, Receiver, Sender};
use std::time::{Duration, Instant};

use chrono::{Datelike, Timelike};
use minifb::{Key, KeyRepeat, MouseButton, MouseMode, Window, WindowOptions};

use crate::codex;
use crate::codex_intent::{self, Intent};
use crate::codex_rt::{ClockSnapshot, CodexRuntime};
use crate::pixels::{Surface, GLYPH_H, GLYPH_W};

pub fn model_config() -> (String, String) {
    let url = std::env::var("TRIO_AI_URL").unwrap_or_else(|_| "http://127.0.0.1:8080/v1".into());
    let model = std::env::var("TRIO_MODEL").unwrap_or_else(|_| "local".into());
    (url, model)
}

const STARTER_FIELD: &str = r#"field: welcome

there: memory
that: cell type=num init=0
result: [clicks] check [clicks] >= 0

there: border
that: clock
result: [now]

there: field
that: text "[now.hour:02]:[now.min:02]:[now.sec:02]"
result: [clock_str]

there: field
that: text "Clicks: [clicks]"
result: [click_str]

there: workspace
that: box rect=2,2..98,98 layout=col gap=4 fill=midnight border=teal title="Trio Codex v1 — Live Stage"
result: [root]

there: inside [root]
that: label value=[clock_str] size=6 ink=white align=center
result: [time_lbl]

there: inside [root]
that: label value="Ask Mother for a field, or try the controls below." size=2 ink=gold align=center
result: [hint]

there: inside [root]
that: label value=[click_str] size=3 ink=teal align=center
result: [cnt_lbl]

there: inside [root]
that: button label="Test Click (Space)" key="space"
result: [btn]

there: field
that: on [btn] -> set [clicks] = [clicks] + 1
result: [inc_rule]
"#;

#[derive(Clone, Debug, PartialEq, Eq)]
pub enum ChatOutcome {
    VisualEdit {
        source: String,
        ring: codex::ProgressRing<String>,
    },
    FieldLoaded {
        source: String,
        name: String,
        triads: usize,
        repaired: bool,
    },
    RefusedByModel {
        text: String,
    },
    RefusedBySubstrate {
        source: String,
        confession: String,
    },
    NetworkError {
        why: String,
    },
}

#[derive(Clone, Copy, PartialEq, Eq)]
enum MsgRole {
    User,
    Mother,
    System,
    Error,
}

struct ChatEntry {
    role: MsgRole,
    text: String,
}

enum Undo {
    Field(String),
    Visual {
        source: String,
        label: String,
        ring: Option<codex::ProgressRing<String>>,
    },
}

impl Undo {
    fn restore(&self, runtime: &mut CodexRuntime) -> Result<String, &'static str> {
        match self {
            Self::Field(source) => {
                *runtime = CodexRuntime::new(source);
                Ok(source.clone())
            }
            Self::Visual { source, label, ring } => {
                runtime.replace_ring(label, ring.clone())?;
                Ok(source.clone())
            }
        }
    }
}

fn visual_reply(current: &str, line: &str) -> Result<ChatOutcome, String> {
    let ring = codex::ProgressRing::parse(line)?;
    let mut source = String::new();
    for old in current.lines() {
        if !old.trim_start().starts_with("visual:")
            || codex::ProgressRing::parse(old)?.label != ring.label
        {
            source.push_str(old);
            source.push('\n');
        }
    }
    source.push_str(line);
    source.push('\n');
    let parsed = codex::read(&source);
    if !parsed.ok() {
        let mut why = String::new();
        let _ = codex::write_confession(&parsed, &mut why);
        return Err(why);
    }
    Ok(ChatOutcome::VisualEdit { source, ring: ring.owned() })
}

fn ask_visual_sync(
    ai_url: &str,
    model: &str,
    request: &str,
    context: &str,
    current: &str,
) -> ChatOutcome {
    let prompt = format!(
        "Style an existing display. Return ONE line in this exact form, substituting real names:\n{}\n\
         Use a label for position and a numeric cell or expression for value. Use its full scale, not the current reading, as maximum. \
         Example: visual: a thin gold ring around [reading] showing [level] of 100\n\
         Inks: gold teal white blue purple coral yellow pink gray green red black midnight. \
         If unsupported or ambiguous say why in one sentence. Never output a field or change behavior.",
        codex::VISUAL_RULE
    );
    let message = format!("Available bindings:\n{context}\nRequest: {request}");
    let mut messages = vec![("system", prompt.as_str()), ("user", message.as_str())];
    let first = match post_chat_completion(ai_url, model, &messages) {
        Ok(reply) => strip_optional_fence(&reply),
        Err(why) => return ChatOutcome::NetworkError { why },
    };
    if !first.starts_with("visual:") && !first.starts_with("field:") {
        return ChatOutcome::RefusedByModel { text: first };
    }
    let repair = match visual_reply(current, &first) {
        Ok(outcome) => return outcome,
        Err(why) => format!("Refused: {why}. Return only a corrected visual: line."),
    };
    messages.extend([("assistant", first.as_str()), ("user", repair.as_str())]);
    match post_chat_completion(ai_url, model, &messages) {
        Ok(reply) => visual_reply(current, &strip_optional_fence(&reply))
            .unwrap_or_else(|confession| ChatOutcome::RefusedBySubstrate { source: reply, confession }),
        Err(why) => ChatOutcome::NetworkError { why },
    }
}

/// Ask an OpenAI-compatible HTTP endpoint to compose or edit a Codex v1 field, validate it
/// strictly, and perform up to 1 transparent confession-guided repair retry if any triad is refused.
pub fn ask_codex_sync(
    ai_url: &str,
    model: &str,
    user_ask: &str,
    current_field: Option<&str>,
) -> ChatOutcome {
    let mut sys_prompt = codex_intent::prompt();
    if current_field.is_some_and(|source| !source.trim_start().starts_with("field: welcome")) {
        sys_prompt.push_str("\nException for a progress ring on an existing label: return just one line, not a field. ");
        sys_prompt.push_str(codex::VISUAL_RULE);
    }

    let full_user_msg = compose_user_message(user_ask, current_field);

    let first = match post_chat_completion(
        ai_url,
        model,
        &[("system", &sys_prompt), ("user", &full_user_msg)],
    ) {
        Ok(s) => s,
        Err(why) => return ChatOutcome::NetworkError { why },
    };

    let cleaned = strip_optional_fence(&first);
    if let Some(current) = current_field.filter(|_| cleaned.starts_with("visual:")) {
        return visual_reply(current, &cleaned)
            .unwrap_or_else(|confession| ChatOutcome::RefusedBySubstrate { source: cleaned, confession });
    }
    if !is_candidate(&cleaned) {
        return ChatOutcome::RefusedByModel {
            text: first.trim().to_string(),
        };
    }

    match check_candidate(&cleaned, None) {
        Ok(outcome) => outcome,
        Err(confession) => repair_codex_reply(ai_url, model, &sys_prompt, &full_user_msg, cleaned, confession),
    }
}

fn is_candidate(reply: &str) -> bool {
    reply.starts_with("intent:") || reply.starts_with("field:")
}

fn check_candidate(reply: &str, original: Option<&str>) -> Result<ChatOutcome, String> {
    let (header, source) = reply.split_once('\n').ok_or("Expected intent: then field:")?;
    let intent = Intent::parse(header)?;
    if let Some(first) = original.and_then(|text| text.lines().next()) {
        if Intent::parse(first).is_ok_and(|required| required != intent) {
            return Err("Repair changed the original intent. Previous app retained.".into());
        }
    }
    let source = source.trim();
    let parsed = codex::read(source);
    let mut confession = String::new();
    if !parsed.ok() {
        let _ = codex::write_confession(&parsed, &mut confession);
        return Err(confession);
    }
    let mut runtime = CodexRuntime::from_parsed(&parsed);
    if let Err(why) = intent.check(&parsed, &mut runtime) {
        confession.push_str(&why);
        confession.push('\n');
    }
    for (name, error) in runtime.errors.iter().chain(runtime.broken_checks.iter()) {
        confession.push_str(&format!("Runtime refused [{}]: {}\n", name, error));
    }
    if !confession.is_empty() {
        return Err(confession);
    }
    Ok(ChatOutcome::FieldLoaded {
        source: source.to_owned(),
        name: parsed.name.to_owned(),
        triads: parsed.count,
        repaired: original.is_some(),
    })
}

fn compose_user_message(user_ask: &str, current_field: Option<&str>) -> String {
    match current_field {
        Some(cur) if !cur.trim().is_empty() && !cur.trim_start().starts_with("field: welcome") => {
            format!(
                "CURRENT LIVE FIELD ON STAGE:\n{}\n\nUSER REQUEST:\n{}\n\nWhen editing, keep ALL existing working state, ticks, formulas, and controls unless asked to remove them. If the user asks for a completely different app, replace it cleanly.",
                cur.trim(),
                user_ask
            )
        }
        _ => user_ask.to_string(),
    }
}

fn repair_codex_reply(
    ai_url: &str,
    model: &str,
    sys_prompt: &str,
    full_user_msg: &str,
    cleaned: String,
    confession: String,
) -> ChatOutcome {

    // One honest, confession-guided repair pass so a single typo (like [p.click]) self-heals!
    let contract = if cleaned.lines().next().is_some_and(|header| Intent::parse(header).is_ok()) {
        "Keep the original intent line."
    } else {
        "Correct the first line to match the intent format."
    };
    let repair_msg = format!(
        "Trio refused:\n{confession}\nIf unsupported reply ONLY 'Unavailable: <reason>'. Otherwise {contract} Return the intent line and corrected field, nothing else."
    );

    let second = match post_chat_completion(
        ai_url,
        model,
        &[
            ("system", &sys_prompt),
            ("user", &full_user_msg),
            ("assistant", &cleaned),
            ("user", &repair_msg),
        ],
    ) {
        Ok(s) => s,
        Err(_) => {
            return ChatOutcome::RefusedBySubstrate {
                source: cleaned,
                confession,
            };
        }
    };

    let cleaned2 = strip_optional_fence(&second);
    if !is_candidate(&cleaned2) {
        return ChatOutcome::RefusedByModel { text: cleaned2 };
    }
    check_candidate(&cleaned2, Some(&cleaned)).unwrap_or_else(|confession| {
        ChatOutcome::RefusedBySubstrate { source: cleaned2, confession }
    })
}

fn strip_optional_fence(s: &str) -> String {
    let t = s.trim();
    if let Some(rest) = t.strip_prefix("```") {
        let body = rest.split_once('\n').map(|(_, b)| b).unwrap_or(rest);
        body.trim_end_matches("```").trim().replace("\r\n", "\n")
    } else {
        t.replace("\r\n", "\n")
    }
}

fn parse_http_url(url: &str) -> Result<(String, u16, String), String> {
    let rest = url
        .trim()
        .strip_prefix("http://")
        .ok_or_else(|| "codex_chat expects an http:// endpoint (e.g. http://127.0.0.1:8080/v1)".to_string())?;
    let (host_port, path) = match rest.find('/') {
        Some(idx) => (&rest[..idx], &rest[idx..]),
        None => (rest, ""),
    };
    let (host, port) = match host_port.rsplit_once(':') {
        Some((h, p)) => (
            h.to_string(),
            p.parse::<u16>()
                .map_err(|_| format!("invalid port in '{}'", host_port))?,
        ),
        None => (host_port.to_string(), 80),
    };
    Ok((host, port, path.trim_end_matches('/').to_string()))
}

fn json_escape(s: &str) -> String {
    let mut out = String::with_capacity(s.len() + 16);
    for ch in s.chars() {
        match ch {
            '"' => out.push_str("\\\""),
            '\\' => out.push_str("\\\\"),
            '\n' => out.push_str("\\n"),
            '\r' => out.push_str("\\r"),
            '\t' => out.push_str("\\t"),
            c if (c as u32) < 0x20 => out.push_str(&format!("\\u{:04x}", c as u32)),
            c => out.push(c),
        }
    }
    out
}

/// Minimal, zero-dependency HTTP/1.1 POST to `<ai_url>/chat/completions`.
pub fn post_chat_completion(
    ai_url: &str,
    model: &str,
    messages: &[(&str, &str)],
) -> Result<String, String> {
    let (host, port, base_path) = parse_http_url(ai_url)?;
    let path = format!("{}/chat/completions", base_path);

    let mut msgs_json = String::from("[");
    for (i, (role, content)) in messages.iter().enumerate() {
        if i > 0 {
            msgs_json.push(',');
        }
        msgs_json.push_str("{\"role\":\"");
        msgs_json.push_str(&json_escape(role));
        msgs_json.push_str("\",\"content\":\"");
        msgs_json.push_str(&json_escape(content));
        msgs_json.push_str("\"}");
    }
    msgs_json.push(']');

    let body = format!(
        "{{\"model\":\"{}\",\"messages\":{},\"temperature\":0.2,\"max_tokens\":4096}}",
        json_escape(model),
        msgs_json
    );

    let req = format!(
        "POST {} HTTP/1.1\r\nHost: {}:{}\r\nContent-Type: application/json\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{}",
        path,
        host,
        port,
        body.len(),
        body
    );

    let addr = format!("{}:{}", host, port);
    let mut stream = TcpStream::connect(&addr)
        .map_err(|e| format!("cannot connect to {}: {}", addr, e))?;
    let _ = stream.set_read_timeout(Some(Duration::from_secs(180)));
    let _ = stream.set_write_timeout(Some(Duration::from_secs(15)));
    stream
        .write_all(req.as_bytes())
        .map_err(|e| format!("write failed: {}", e))?;

    let mut raw = Vec::new();
    stream
        .read_to_end(&mut raw)
        .map_err(|e| format!("read failed: {}", e))?;

    let text = String::from_utf8_lossy(&raw);
    let (hdr, resp_body) = text
        .split_once("\r\n\r\n")
        .ok_or_else(|| "malformed HTTP response".to_string())?;
    let status_line = hdr.lines().next().unwrap_or("");
    if !status_line.contains(" 200 ") {
        return Err(format!("HTTP error: {}", status_line));
    }
    let decoded_body = if hdr.to_ascii_lowercase().contains("transfer-encoding: chunked") {
        decode_chunked(resp_body)?
    } else {
        resp_body.to_string()
    };

    extract_completion_content(&decoded_body)
        .ok_or_else(|| "could not extract choices[0].message.content from LLM reply".to_string())
}

fn decode_chunked(body: &str) -> Result<String, String> {
    let mut out = String::new();
    let mut rest = body;
    loop {
        let Some((size_line, after)) = rest.split_once("\r\n") else {
            break;
        };
        let size_hex = size_line.split(';').next().unwrap_or("").trim();
        let n = usize::from_str_radix(size_hex, 16)
            .map_err(|_| format!("invalid chunk size '{}'", size_hex))?;
        if n == 0 {
            break;
        }
        if after.len() < n {
            out.push_str(after);
            break;
        }
        out.push_str(&after[..n]);
        rest = after[n..].strip_prefix("\r\n").unwrap_or(&after[n..]);
    }
    Ok(out)
}

/// Extract `"content": "..."` inside the `"message"` object of an OpenAI completion reply,
/// ignoring `"reasoning_content"` / `"reasoning"` fields cleanly.
pub fn extract_completion_content(json: &str) -> Option<String> {
    // Narrow to `"message"` block if present so we don't hit an unrelated key.
    let search = match json.find("\"message\"") {
        Some(idx) => &json[idx..],
        None => json,
    };
    let bytes = search.as_bytes();
    let mut i = 0usize;
    while i < bytes.len() {
        if bytes[i] == b'"' {
            let (key, next_i) = parse_json_string(search, i)?;
            i = next_i;
            // Skip whitespace
            while i < bytes.len() && bytes[i].is_ascii_whitespace() {
                i += 1;
            }
            if i < bytes.len() && bytes[i] == b':' {
                i += 1;
                while i < bytes.len() && bytes[i].is_ascii_whitespace() {
                    i += 1;
                }
                if key == "content" && i < bytes.len() && bytes[i] == b'"' {
                    let (val, _) = parse_json_string(search, i)?;
                    return Some(val);
                }
            }
        } else {
            i += 1;
        }
    }
    None
}

fn parse_json_string(s: &str, quote_pos: usize) -> Option<(String, usize)> {
    let bytes = s.as_bytes();
    if bytes.get(quote_pos) != Some(&b'"') {
        return None;
    }
    let mut out = String::new();
    let mut i = quote_pos + 1;
    while i < bytes.len() {
        let b = bytes[i];
        if b == b'"' {
            return Some((out, i + 1));
        }
        if b == b'\\' {
            i += 1;
            let esc = *bytes.get(i)?;
            match esc {
                b'"' => out.push('"'),
                b'\\' => out.push('\\'),
                b'/' => out.push('/'),
                b'n' => out.push('\n'),
                b'r' => out.push('\r'),
                b't' => out.push('\t'),
                b'b' => out.push('\x08'),
                b'f' => out.push('\x0C'),
                b'u' => {
                    let hex = s.get(i + 1..i + 5)?;
                    if let Ok(code) = u32::from_str_radix(hex, 16) {
                        if let Some(ch) = char::from_u32(code) {
                            out.push(ch);
                        }
                    }
                    i += 4;
                }
                other => out.push(other as char),
            }
            i += 1;
        } else {
            let ch = s[i..].chars().next()?;
            out.push(ch);
            i += ch.len_utf8();
        }
    }
    None
}

/// Interactive split-screen desktop window: Live Codex v1 Stage + Live Thanos Chat Dock.
pub fn run_codex_live_window(ai_url: &str, model: &str, initial_source: Option<&str>) {
    std::panic::set_hook(Box::new(|info| {
        let _ = std::fs::write("codex-crash.log", format!("panic: {}\n", info));
    }));
    const W: usize = 1040;
    const H: usize = codex_intent::STAGE.3;
    const STAGE_W: usize = codex_intent::STAGE.2;
    const DOCK_X: usize = STAGE_W;
    const DOCK_W: usize = W - STAGE_W;
    const FONT: &[u8; 4096] = include_bytes!("font16.bin");

    let mut current_source = initial_source.unwrap_or(STARTER_FIELD).to_string();
    let mut history: Vec<Undo> = Vec::new();
    let mut rt = CodexRuntime::new(&current_source);

    let title = format!("Trio Codex v1 — Live with {}", model);
    let mut win = Window::new(&title, W, H, WindowOptions::default())
        .expect("trio-desktop: failed to open Codex Live window");
    win.set_target_fps(60);

    let mut fb = vec![0u32; W * H];
    let mut chat_log: Vec<ChatEntry> = vec![
        ChatEntry {
            role: MsgRole::System,
            text: format!("Endpoint: {} ({})", ai_url, model),
        },
        ChatEntry {
            role: MsgRole::Mother,
            text: "Enter: compose or edit. Shift+Enter: visual only (progress ring). /undo, /new, /save <name>".into(),
        },
    ];
    let mut input_buf = String::new();
    let mut chat_focused = true;
    let mut thinking = false;
    let mut think_started = Instant::now();
    let (tx, rx): (Sender<ChatOutcome>, Receiver<ChatOutcome>) = mpsc::channel();

    let mut prev_down = false;
    let t0 = Instant::now();
    let mut last = t0;

    while win.is_open() && !win.is_key_down(Key::Escape) {
        let now_inst = Instant::now();
        let dt_ms = now_inst.duration_since(last).as_millis() as u64;
        last = now_inst;

        let local = chrono::Local::now();
        let clk = ClockSnapshot {
            year: local.year(),
            month: local.month() as u8,
            day: local.day() as u8,
            weekday: local.weekday().num_days_from_sunday() as u8,
            hour: local.hour() as u8,
            min: local.minute() as u8,
            sec: local.second() as u8,
            ms: now_inst.duration_since(t0).as_millis() as u64,
        };

        // Check for completed background LLM reply.
        if let Ok(outcome) = rx.try_recv() {
            thinking = false;
            match outcome {
                ChatOutcome::VisualEdit { source, ring } => {
                    let label = ring.label.clone();
                    match rt.replace_ring(&label, Some(ring)) {
                        Ok(previous) => {
                            chat_log.push(ChatEntry {
                                role: MsgRole::Mother,
                                text: format!("Ring applied to [{label}]. Live state kept."),
                            });
                            history.push(Undo::Visual { source: current_source, label, ring: previous });
                            current_source = source;
                            chat_focused = false;
                        }
                        Err(why) => chat_log.push(ChatEntry {
                            role: MsgRole::Error,
                            text: format!("Visual refused: {why}"),
                        }),
                    }
                }
                ChatOutcome::FieldLoaded {
                    source,
                    name,
                    triads,
                    repaired,
                } => {
                    history.push(Undo::Field(current_source));
                    current_source = source;
                    rt = CodexRuntime::new(&current_source);
                    let note = if repaired {
                        format!("Loaded \"{}\" ({} triads, repaired)", name, triads)
                    } else {
                        format!("Loaded \"{}\" ({} triads held)", name, triads)
                    };
                    chat_log.push(ChatEntry {
                        role: MsgRole::Mother,
                        text: note,
                    });
                    chat_focused = false; // Hand focus straight to the new live app!
                }
                ChatOutcome::RefusedByModel { text } => {
                    chat_log.push(ChatEntry {
                        role: MsgRole::Mother,
                        text,
                    });
                }
                ChatOutcome::RefusedBySubstrate { confession, .. } => {
                    chat_log.push(ChatEntry {
                        role: MsgRole::Error,
                        text: confession.trim().to_string(),
                    });
                }
                ChatOutcome::NetworkError { why } => {
                    chat_log.push(ChatEntry {
                        role: MsgRole::Error,
                        text: format!("Border closed: {}", why),
                    });
                }
            }
        }

        if dt_ms > 0 {
            rt.step_ms(dt_ms, clk);
        }

        // Mouse routing: left = live stage, right = chat dock focus.
        let down = win.get_mouse_down(MouseButton::Left);
        let just_pressed = down && !prev_down;
        if let Some((mx, my)) = win.get_mouse_pos(MouseMode::Clamp) {
            let (ux, uy) = (mx as usize, my as usize);
            if just_pressed {
                chat_focused = ux >= DOCK_X;
            }
            if ux < STAGE_W && (down || prev_down) {
                rt.pointer_event(ux, uy, down, just_pressed, clk);
            }
        }
        prev_down = down;

        // Keyboard handling.
        let shift = win.is_key_down(Key::LeftShift) || win.is_key_down(Key::RightShift);
        for k in win.get_keys_pressed(KeyRepeat::Yes) {
            if k == Key::Tab {
                chat_focused = !chat_focused;
                continue;
            }
            if chat_focused {
                match k {
                    Key::Backspace => {
                        input_buf.pop();
                    }
                    Key::Enter if !thinking => {
                        let ask = input_buf.trim().to_string();
                        input_buf.clear();
                        if ask.is_empty() {
                            continue;
                        }
                        if !shift && ask == "/undo" {
                            if let Some(prev) = history.last() {
                                match prev.restore(&mut rt) {
                                    Ok(source) => {
                                        current_source = source;
                                        history.pop();
                                    }
                                    Err(why) => {
                                        chat_log.push(ChatEntry { role: MsgRole::Error, text: why.into() });
                                        continue;
                                    }
                                }
                                chat_log.push(ChatEntry {
                                    role: MsgRole::System,
                                    text: "Re-held previous field.".into(),
                                });
                            } else {
                                chat_log.push(ChatEntry {
                                    role: MsgRole::Error,
                                    text: "Nothing earlier to undo.".into(),
                                });
                            }
                            continue;
                        }
                        if !shift && ask == "/new" {
                            history.push(Undo::Field(current_source));
                            current_source = STARTER_FIELD.to_string();
                            rt = CodexRuntime::new(&current_source);
                            chat_log.push(ChatEntry {
                                role: MsgRole::System,
                                text: "Cleared stage for a fresh app.".into(),
                            });
                            continue;
                        }
                        if let Some(save_name) = ask.strip_prefix("/save ") {
                            let clean: String = save_name
                                .trim()
                                .chars()
                                .filter(|c| c.is_ascii_alphanumeric() || *c == '-' || *c == '_')
                                .collect();
                            if clean.is_empty() {
                                chat_log.push(ChatEntry {
                                    role: MsgRole::Error,
                                    text: "Usage: /save <name>".into(),
                                });
                            } else {
                                let path = format!("fields/codex-{}.trio", clean);
                                match std::fs::write(&path, &current_source) {
                                    Ok(_) => chat_log.push(ChatEntry {
                                        role: MsgRole::System,
                                        text: format!("Saved to {}", path),
                                    }),
                                    Err(e) => chat_log.push(ChatEntry {
                                        role: MsgRole::Error,
                                        text: format!("Save failed: {}", e),
                                    }),
                                }
                            }
                            continue;
                        }
                        chat_log.push(ChatEntry {
                            role: MsgRole::User,
                            text: ask.clone(),
                        });
                        thinking = true;
                        think_started = Instant::now();
                        let tx_bg = tx.clone();
                        let url_bg = ai_url.to_string();
                        let model_bg = model.to_string();
                        let cur_bg = current_source.clone();
                        let visual = shift.then(|| rt.visual_context());
                        let _ = std::thread::Builder::new()
                            .name("thanos-ask".into())
                            .stack_size(4 * 1024 * 1024)
                            .spawn(move || {
                                let res = match visual {
                                    Some(context) => ask_visual_sync(&url_bg, &model_bg, &ask, &context, &cur_bg),
                                    None => ask_codex_sync(&url_bg, &model_bg, &ask, Some(&cur_bg)),
                                };
                                let _ = tx_bg.send(res);
                            });
                    }
                    other => {
                        if let Some(ch) = key_to_char(other, shift) {
                            if input_buf.len() < 240 {
                                input_buf.push(ch);
                            }
                        }
                    }
                }
            } else {
                let (name, ch) = match k {
                    Key::Space => ("space", Some(' ')),
                    Key::Enter => ("enter", None),
                    Key::Backspace => ("backspace", None),
                    other => {
                        if let Some(c) = key_to_char(other, shift) {
                            // Single-char shortcut string via static lookup when possible
                            let mut s = [0u8; 4];
                            let key_str = c.to_ascii_lowercase().encode_utf8(&mut s);
                            rt.key_event(key_str, Some(c), clk);
                            continue;
                        } else {
                            continue;
                        }
                    }
                };
                rt.key_event(name, ch, clk);
            }
        }

        // Paint split screen: Stage (left) + Chat Dock (right).
        if let Some(mut surf) = Surface::new(&mut fb, W, H, (16, 8, 0)) {
            rt.paint(&mut surf, (0, 0, STAGE_W, H), FONT);
            paint_chat_dock(
                &mut surf,
                DOCK_X,
                DOCK_W,
                H,
                &chat_log,
                &input_buf,
                chat_focused,
                thinking,
                think_started.elapsed().as_secs(),
                FONT,
            );
        }
        let _ = win.update_with_buffer(&fb, W, H);
    }
}

#[allow(clippy::too_many_arguments)]
fn paint_chat_dock(
    surf: &mut Surface<'_>,
    dx: usize,
    dw: usize,
    h: usize,
    log: &[ChatEntry],
    input: &str,
    focused: bool,
    thinking: bool,
    think_secs: u64,
    font: &[u8; 4096],
) {
    // Dock background + divider
    surf.rect(dx, 0, dw, h, surf.rgb(22, 24, 32));
    surf.rect(dx, 0, 2, h, surf.rgb(60, 72, 92));

    // Header
    surf.rect(dx + 2, 0, dw - 2, 34, surf.rgb(30, 34, 46));
    let hdr = if thinking {
        format!("MOTHER · thinking ({}s)...", think_secs)
    } else {
        "MOTHER · CODEX v1".to_string()
    };
    let hdr_c = if thinking {
        surf.rgb(232, 180, 74)
    } else {
        surf.rgb(79, 209, 197)
    };
    surf.text(dx + 10, 9, &hdr, hdr_c, dw - 20, font);

    // Wrapped chat history
    let input_box_h = 68usize;
    let footer_h = 22usize;
    let log_top = 42usize;
    let log_bot = h.saturating_sub(input_box_h + footer_h + 8);
    let cols = (dw.saturating_sub(24) / GLYPH_W).max(10);

    let mut lines: Vec<(u32, String)> = Vec::new();
    for entry in log {
        let (prefix, col) = match entry.role {
            MsgRole::User => ("You: ", surf.rgb(232, 180, 74)),
            MsgRole::Mother => ("Mother: ", surf.rgb(220, 236, 244)),
            MsgRole::System => ("* ", surf.rgb(130, 148, 170)),
            MsgRole::Error => ("! ", surf.rgb(242, 125, 114)),
        };
        let full = format!("{}{}", prefix, entry.text);
        for raw_line in full.lines() {
            for wrapped in wrap_text(raw_line, cols) {
                lines.push((col, wrapped));
            }
        }
        lines.push((col, String::new()));
    }

    let line_h = GLYPH_H + 2;
    let max_vis = log_bot.saturating_sub(log_top) / line_h;
    let start = lines.len().saturating_sub(max_vis);
    for (idx, (col, txt)) in lines[start..].iter().enumerate() {
        if !txt.is_empty() {
            surf.text(dx + 12, log_top + idx * line_h, txt, *col, dw - 24, font);
        }
    }

    // Input box
    let iy = log_bot + 4;
    let ix = dx + 10;
    let iw = dw - 20;
    surf.rect(ix, iy, iw, input_box_h, surf.rgb(16, 18, 24));
    let edge = if focused {
        surf.rgb(79, 209, 197)
    } else {
        surf.rgb(70, 76, 92)
    };
    surf.rect(ix, iy, iw, 1, edge);
    surf.rect(ix, iy + input_box_h - 1, iw, 1, edge);
    surf.rect(ix, iy, 1, input_box_h, edge);
    surf.rect(ix + iw - 1, iy, 1, input_box_h, edge);

    let show = if input.is_empty() {
        if focused {
            "Ask for an app..._"
        } else {
            "Click here or press Tab to ask..."
        }
    } else {
        input
    };
    let inp_c = if input.is_empty() {
        surf.rgb(115, 122, 138)
    } else {
        surf.rgb(255, 255, 255)
    };
    let inp_cols = (iw.saturating_sub(14) / GLYPH_W).max(8);
    let inp_lines = wrap_text(show, inp_cols);
    for (k, l) in inp_lines.iter().take(3).enumerate() {
        surf.text(ix + 7, iy + 8 + k * (GLYPH_H + 2), l, inp_c, iw - 14, font);
    }

    // Footer hint
    let fy = h - footer_h + 2;
    surf.text(
        dx + 10,
        fy,
        "Tab: focus  Shift+Enter: visual only",
        surf.rgb(110, 118, 134),
        dw - 20,
        font,
    );
}

fn wrap_text(s: &str, max_cols: usize) -> Vec<String> {
    let mut out = Vec::new();
    let mut cur = String::new();
    let mut cur_len = 0usize;
    for word in s.split_whitespace() {
        let wlen = word.chars().count();
        if cur.is_empty() {
            if wlen <= max_cols {
                cur.push_str(word);
                cur_len = wlen;
            } else {
                let mut chunk = String::new();
                let mut clen = 0usize;
                for ch in word.chars() {
                    chunk.push(ch);
                    clen += 1;
                    if clen >= max_cols {
                        out.push(core::mem::take(&mut chunk));
                        clen = 0;
                    }
                }
                if !chunk.is_empty() {
                    cur = chunk;
                    cur_len = clen;
                }
            }
        } else if cur_len + 1 + wlen <= max_cols {
            cur.push(' ');
            cur.push_str(word);
            cur_len += 1 + wlen;
        } else {
            out.push(core::mem::take(&mut cur));
            cur = word.to_string();
            cur_len = wlen;
        }
    }
    if !cur.is_empty() || out.is_empty() {
        out.push(cur);
    }
    out
}

fn key_to_char(k: Key, shift: bool) -> Option<char> {
    let c = match k {
        Key::A => if shift { 'A' } else { 'a' },
        Key::B => if shift { 'B' } else { 'b' },
        Key::C => if shift { 'C' } else { 'c' },
        Key::D => if shift { 'D' } else { 'd' },
        Key::E => if shift { 'E' } else { 'e' },
        Key::F => if shift { 'F' } else { 'f' },
        Key::G => if shift { 'G' } else { 'g' },
        Key::H => if shift { 'H' } else { 'h' },
        Key::I => if shift { 'I' } else { 'i' },
        Key::J => if shift { 'J' } else { 'j' },
        Key::K => if shift { 'K' } else { 'k' },
        Key::L => if shift { 'L' } else { 'l' },
        Key::M => if shift { 'M' } else { 'm' },
        Key::N => if shift { 'N' } else { 'n' },
        Key::O => if shift { 'O' } else { 'o' },
        Key::P => if shift { 'P' } else { 'p' },
        Key::Q => if shift { 'Q' } else { 'q' },
        Key::R => if shift { 'R' } else { 'r' },
        Key::S => if shift { 'S' } else { 's' },
        Key::T => if shift { 'T' } else { 't' },
        Key::U => if shift { 'U' } else { 'u' },
        Key::V => if shift { 'V' } else { 'v' },
        Key::W => if shift { 'W' } else { 'w' },
        Key::X => if shift { 'X' } else { 'x' },
        Key::Y => if shift { 'Y' } else { 'y' },
        Key::Z => if shift { 'Z' } else { 'z' },
        Key::Key0 => if shift { ')' } else { '0' },
        Key::Key1 => if shift { '!' } else { '1' },
        Key::Key2 => if shift { '@' } else { '2' },
        Key::Key3 => if shift { '#' } else { '3' },
        Key::Key4 => if shift { '$' } else { '4' },
        Key::Key5 => if shift { '%' } else { '5' },
        Key::Key6 => if shift { '^' } else { '6' },
        Key::Key7 => if shift { '&' } else { '7' },
        Key::Key8 => if shift { '*' } else { '8' },
        Key::Key9 => if shift { '(' } else { '9' },
        Key::Space => ' ',
        Key::Period => if shift { '>' } else { '.' },
        Key::Comma => if shift { '<' } else { ',' },
        Key::Minus => if shift { '_' } else { '-' },
        Key::Equal => if shift { '+' } else { '=' },
        Key::Slash => if shift { '?' } else { '/' },
        Key::Semicolon => if shift { ':' } else { ';' },
        Key::Apostrophe => if shift { '"' } else { '\'' },
        _ => return None,
    };
    Some(c)
}

#[cfg(test)]
mod codex_chat_tests {
    use super::*;
    use crate::codex_rt::Val;

    const COUNTDOWN: &str = include_str!("../../fields/codex-countdown.trio");
    const GOLD_RING: &str = "visual: a thin gold ring around [readout] showing [remaining] of [duration]";
    const LEVEL: &str = r#"field: level

there: memory
that: cell type=num init=25
result: [level]

there: workspace
that: label rect=10,5..90,75 value=[level] size=4 ink=white
result: [meter]

there: workspace
that: slider rect=10,80..90,90 bind=[level] min=0 max=100 step=1 label="Level"
result: [control]
"#;
    const STAGE: (usize, usize, usize, usize) = (0, 0, 700, 680);

    fn gold_pixels(runtime: &mut CodexRuntime) -> usize {
        let mut buffer = vec![0; STAGE.2 * STAGE.3];
        let mut surface = Surface::new(&mut buffer, STAGE.2, STAGE.3, (16, 8, 0)).unwrap();
        runtime.paint(&mut surface, STAGE, include_bytes!("font16.bin"));
        let gold = surface.rgb(232, 180, 74);
        surface.pixels().iter().filter(|pixel| **pixel == gold).count()
    }

    fn assert_live_edit(runtime: &mut CodexRuntime, outcome: ChatOutcome) {
        let ChatOutcome::VisualEdit { source, ring } = outcome else {
            panic!("expected one visual declaration, got {outcome:?}");
        };
        assert_eq!(ring.label, "readout");
        assert_eq!(ring.value, "[remaining]");
        assert!(source.starts_with(COUNTDOWN.trim_end()));
        let clock = ClockSnapshot::default();
        let prior = runtime.replace_ring("readout", Some(ring)).unwrap();
        assert_eq!(runtime.get("digits").unwrap().as_text(), "02:30");
        let half = gold_pixels(runtime);
        let mut reopened = CodexRuntime::new(&source);
        assert!(reopened.parse_ok, "{}", reopened.parse_confession);
        let full = gold_pixels(&mut reopened);
        assert!(full > 1000 && (half * 2).abs_diff(full) < 20, "half={half}, full={full}");
        runtime.step_ms(249, clock);
        assert_eq!(runtime.get("digits").unwrap().as_text(), "02:30");
        runtime.step_ms(1, clock);
        assert_eq!(runtime.get("digits").unwrap().as_text(), "02:29");
        let pause = runtime.rects["pause"];
        runtime.pointer_event(pause.x + 2, pause.y + 2, true, true, clock);
        runtime.step_ms(1000, clock);
        assert_eq!(runtime.get("remaining"), Some(&Val::Num(149.0)));
        runtime.key_event("r", Some('r'), clock);
        assert_eq!(gold_pixels(runtime), full);
        runtime.key_event("s", Some('s'), clock);
        runtime.step_ms(300_000, clock);
        assert_eq!(runtime.get("digits").unwrap().as_text(), "00:00");
        assert_eq!(gold_pixels(runtime), 0);
        assert!(runtime.errors.is_empty() && runtime.broken_checks.is_empty());
        runtime.key_event("r", Some('r'), clock);
        runtime.key_event("s", Some('s'), clock);
        runtime.step_ms(1750, clock);
        let undo = Undo::Visual { source: COUNTDOWN.into(), label: "readout".into(), ring: prior };
        assert_eq!(undo.restore(runtime).unwrap(), COUNTDOWN);
        assert_eq!(gold_pixels(runtime), 0);
        runtime.step_ms(250, clock);
        assert_eq!(runtime.get("digits").unwrap().as_text(), "04:58");
    }

    fn running_countdown() -> CodexRuntime {
        let mut runtime = CodexRuntime::new(COUNTDOWN);
        assert!(runtime.parse_ok, "{}", runtime.parse_confession);
        runtime.layout(STAGE);
        let clock = ClockSnapshot::default();
        runtime.key_event("s", Some('s'), clock);
        runtime.step_ms(150_750, clock);
        runtime
    }

    #[test]
    fn compact_visual_preserves_live_state_and_round_trips() {
        let mut runtime = running_countdown();
        let outcome = visual_reply(COUNTDOWN, GOLD_RING).unwrap();
        assert_live_edit(&mut runtime, outcome);
    }

    fn assert_slider_ring(outcome: ChatOutcome) {
        let ChatOutcome::VisualEdit { ring, .. } = outcome else {
            panic!("expected a visual edit, got {outcome:?}");
        };
        let mut runtime = CodexRuntime::new(LEVEL);
        runtime.layout(STAGE);
        runtime.replace_ring("meter", Some(ring)).unwrap();
        let quarter = gold_pixels(&mut runtime);
        let slider = runtime.rects["control"];
        runtime.pointer_event(slider.x + slider.w / 2, slider.y + 2, true, true, ClockSnapshot::default());
        assert_eq!(runtime.get("level"), Some(&Val::Num(50.0)));
        let half = gold_pixels(&mut runtime);
        assert!(quarter > 100 && (quarter * 2).abs_diff(half) < 20);
    }

    #[test]
    fn slider_drives_a_ring_without_a_tick() {
        let line = "visual: a thin gold ring around [meter] showing [level] of 100";
        assert_slider_ring(visual_reply(LEVEL, line).unwrap());
    }

    #[test]
    #[ignore]
    fn live_thanos_compact_slider() {
        let (url, model) = model_config();
        let context = CodexRuntime::new(LEVEL).visual_context();
        let outcome = ask_visual_sync(
            &url, &model,
            "Surround the level readout with a thin gold ring showing how full it is.",
            &context, LEVEL,
        );
        if let ChatOutcome::VisualEdit { source, .. } = &outcome {
            println!("{} bytes of bindings; {}", context.len(), source.lines().last().unwrap());
        }
        assert_slider_ring(outcome);
    }

    #[test]
    fn visual_edits_are_bounded_and_refusal_is_atomic() {
        let mut runtime = running_countdown();
        for bad in [
            COUNTDOWN.to_owned(),
            format!("{GOLD_RING}\n\nthere: memory\nthat: cell type=num init=0\nresult: [added]"),
            GOLD_RING.replace("gold", "invisible"),
            GOLD_RING.replace("[readout]", "[pause]"),
            GOLD_RING.replace("[remaining]", "[second]"),
            GOLD_RING.replace("[remaining]", "[missing]"),
            GOLD_RING.replace("[duration]", "0"),
        ] {
            assert!(visual_reply(COUNTDOWN, &bad).is_err(), "{bad}");
        }
        let with_ring = format!("{COUNTDOWN}\n{GOLD_RING}\n");
        let edit = GOLD_RING.replace("[duration]", "300");
        let ChatOutcome::VisualEdit { source, ring } = visual_reply(&with_ring, &edit).unwrap() else {
            panic!("valid replacement refused");
        };
        assert_eq!(source.matches("visual:").count(), 1);
        runtime.layout((0, 0, 40, 40));
        assert!(runtime.replace_ring("readout", Some(ring)).is_err());
        assert_eq!(gold_pixels(&mut runtime), 0);
        runtime.step_ms(250, ClockSnapshot::default());
        assert_eq!(runtime.get("digits").unwrap().as_text(), "02:29");
    }

    #[test]
    #[ignore]
    fn live_thanos_compact_ring() {
        let (url, model) = model_config();
        let mut runtime = running_countdown();
        let context = runtime.visual_context();
        let outcome = ask_visual_sync(
            &url, &model,
            "Put a thin gold ring around the time that empties as the countdown runs.",
            &context, COUNTDOWN,
        );
        if let ChatOutcome::VisualEdit { source, .. } = &outcome {
            println!("{} bytes of bindings; {}", context.len(), source.lines().last().unwrap());
        }
        assert_live_edit(&mut runtime, outcome);
    }

    #[test]
    fn live_admission_rejects_valid_but_empty_fields() {
        let mut source = String::from("field: values\n");
        for index in 0..50 {
            source.push_str(&format!("\nthere: memory\nthat: cell type=num init=0\nresult: [value{index}]\n"));
        }
        assert!(codex::read(&source).ok());
        assert!(check_candidate(&source, None).is_err());
        let reply = format!("intent: [value1] edit compute\n{source}");
        assert!(check_candidate(&reply, None).unwrap_err().contains("visible output"));
    }

    #[test]
    fn live_admission_requires_connected_dimensions_even_after_repair() {
        let original = format!("intent: [meter] edit compute\n{LEVEL}\nthere: field\nthat: expr [level] * 2\nresult: [twice]");
        assert!(check_candidate(&original, None).unwrap_err().contains("no connected path for compute"));
        let weaker = original.replace("edit compute", "edit");
        assert!(check_candidate(&weaker, Some(&original)).unwrap_err().contains("changed"));
        let fixed = original.replace("value=[level]", "value=[twice]");
        let ChatOutcome::FieldLoaded { source, repaired, .. } = check_candidate(&fixed, Some(&original)).unwrap() else {
            panic!("expected a connected field");
        };
        assert!(repaired && source.starts_with("field:"));
        let unrelated = fixed.replace("expr [level] * 2", "expr 12 * 2");
        assert!(check_candidate(&unrelated, None).unwrap_err().contains("no connected path for edit"));
        let hidden = fixed.replace("10,80..90,90", "10,80..10,80");
        assert!(check_candidate(&hidden, None).is_err());
        let countdown = format!("intent: [readout] compute time act — remaining time\n{COUNTDOWN}");
        assert!(check_candidate(&countdown, None).is_ok());
        assert!(check_candidate(&countdown.replace("time act", "time"), Some(&countdown)).is_err());
        assert!(check_candidate(&countdown.replace("time act", "time unknown"), None).is_err());
    }

    #[test]
    fn time_output_advances_without_user_events() {
        let reply = format!("intent: [time_lbl] time\n{STARTER_FIELD}");
        assert!(check_candidate(&reply, None).is_ok());
        let mut runtime = CodexRuntime::new(STARTER_FIELD);
        let clock = ClockSnapshot { sec: 17, ..ClockSnapshot::default() };
        runtime.step_ms(1000, clock);
        assert!(runtime.get("clock_str").unwrap().as_text().ends_with(":17"));
    }

    #[test]
    fn intent_follows_only_writes_affecting_the_selected_output() {
        let source = format!("{LEVEL}\nthere: memory\nthat: cell type=num init=0\nresult: [other]\n\n\
            there: workspace\nthat: button label=\"Apply\"\nresult: [apply]\n\n\
            there: field\nthat: on [apply] -> set [other] = [level]; set [level] = 3\nresult: [rule]\n\n\
            there: workspace\nthat: label value=[other]\nresult: [out]");
        let original = format!("intent: [out] act edit\n{source}");
        assert!(check_candidate(&original, None).is_ok());
        let unrelated = original.replace("[other] = [level]", "[other] = 1");
        assert!(check_candidate(&unrelated, None).unwrap_err().contains("path for edit"));
    }

    #[test]
    fn live_profile_does_not_offer_unimplemented_storage() {
        let prompt = codex_intent::prompt();
        let mut full = String::new();
        codex::write_prompt(&mut full).unwrap();
        println!("Desktop {} bytes; full registry {} bytes", prompt.len(), full.len());
        assert!(prompt.len() < full.len());
        assert!(!prompt.contains("table cols="));
        let unsupported = format!("intent: [meter] edit\n{LEVEL}\nthere: memory\nthat: table cols=\"x:num\" max=2\nresult: [data]");
        assert!(check_candidate(&unsupported, None).unwrap_err().contains("unavailable"));
        assert!(check_candidate(&format!("intent: [meter] edit\n{}", LEVEL.replace("there: memory", "there: store")), None).is_err());
    }

    #[test]
    #[ignore]
    fn live_thanos_editable_formulas_are_unavailable() {
        let (url, model) = model_config();
        let outcome = ask_codex_sync(&url, &model,
            "Make a small spreadsheet where I can type and edit Excel-style formulas in cells, like =A1*B1 and =SUM(A1:A10), and have dependent cells recalculate automatically.",
            None);
        match outcome {
            ChatOutcome::RefusedByModel { text } => {
                println!("{text}");
                assert!(text.to_ascii_lowercase().contains("formula"));
            }
            other => panic!("expected an explanation, got {other:?}"),
        }
    }

    #[test]
    fn runtime_validation_refuses_broken_initial_check() {
        let source = "field: timer\n\nthere: memory\nthat: cell type=num init=-1\nresult: [left] check [left] >= 0";
        let confession = check_candidate(&format!("intent: [left]\n{source}"), None).unwrap_err();
        assert!(confession.contains("Runtime refused [left]: check failed"));
        assert!(check_candidate(&format!("intent: [cnt_lbl] act\n{STARTER_FIELD}"), None).is_ok());
    }

    #[test]
    fn follow_up_includes_complete_live_field_and_preservation_instruction() {
        let timer = "field: timer\n\nthere: memory\nthat: cell type=num init=0\nresult: [elapsed]\n\nthere: border\nthat: tick every=1000\nresult: [pulse]";
        let message = compose_user_message("Add a clock icon", Some(timer));
        assert!(message.contains(timer));
        assert!(message.contains("USER REQUEST:\nAdd a clock icon"));
        assert!(message.contains("keep ALL existing working state, ticks, formulas, and controls"));
        assert_eq!(compose_user_message("Make a timer", None), "Make a timer");
        assert_eq!(compose_user_message("Make a timer", Some(STARTER_FIELD)), "Make a timer");
    }

    #[test]
    fn starter_field_parses_and_executes_cleanly() {
        let rt = CodexRuntime::new(STARTER_FIELD);
        assert!(rt.parse_ok, "starter field failed: {}", rt.parse_confession);
        assert!(rt.broken_checks.is_empty());
    }

    #[test]
    fn extracts_content_past_reasoning_content_and_unescapes_json() {
        let sample = r#"{"choices":[{"message":{"role":"assistant","reasoning_content":"let me think about \"triads\"","content":"field: demo\n\nthere: memory\nthat: cell type=num init=1\nresult: [x]"}}]}"#;
        let got = extract_completion_content(sample).expect("should find content");
        assert!(got.starts_with("field: demo\n\n"));
        assert!(got.contains("result: [x]"));
    }

    #[test]
    fn decodes_chunked_http_bodies_cleanly() {
        let chunked = "5\r\nhello\r\n6\r\n world\r\n0\r\n\r\n";
        assert_eq!(decode_chunked(chunked).unwrap(), "hello world");
    }

    #[test]
    #[ignore]
    fn live_thanos_adds_icon_without_dropping_timer() {
        let (url, model) = model_config();
        let timer = "field: timer\n\nthere: memory\nthat: cell type=num init=0\nresult: [elapsed]\n\nthere: border\nthat: tick ms=1000\nresult: [pulse]\n\nthere: field\nthat: on [pulse.pulse] -> set [elapsed] = [elapsed] + 1\nresult: [advance]\n\nthere: workspace\nthat: box rect=2,2..98,98 layout=col fill=midnight\nresult: [root]\n\nthere: inside [root]\nthat: label value=[elapsed] size=4 ink=white\nresult: [readout]";
        let outcome = ask_codex_sync(
            &url,
            &model,
            "Add a clock icon beside the timer. Preserve the elapsed cell name and the ticking timer behavior.",
            Some(timer),
        );
        let ChatOutcome::FieldLoaded { source, .. } = outcome else {
            panic!("expected edited timer, got {:?}", outcome);
        };
        assert!(source.contains("that: shape"), "missing clock icon: {}", source);
        let mut runtime = CodexRuntime::new(&source);
        assert!(runtime.parse_ok, "{}", runtime.parse_confession);
        let before = runtime.get("elapsed").cloned().expect("timer state retained");
        runtime.step_ms(1000, ClockSnapshot::default());
        let after = runtime.get("elapsed").expect("timer state retained");
        assert_ne!(&before, after, "timer stopped after icon edit: {}", source);
        assert!(runtime.errors.is_empty(), "{:?}", runtime.errors);
        assert!(runtime.broken_checks.is_empty());
    }

    #[test]
    #[ignore]
    fn live_thanos_round_trip_generates_and_runs_field() {
        let (url, model) = model_config();
        let outcome = ask_codex_sync(
            &url,
            &model,
            "Make a simple Celsius to Fahrenheit temperature converter with a Celsius slider from -20 to 50 and a big Fahrenheit readout.",
            None,
        );
        match outcome {
            ChatOutcome::FieldLoaded {
                source,
                name,
                triads,
                repaired,
            } => {
                println!("LIVE PASS: field=\"{}\" triads={} repaired={}", name, triads, repaired);
                let rt = CodexRuntime::new(&source);
                assert!(rt.parse_ok, "loaded runtime should parse ok");
                assert!(rt.errors.is_empty(), "runtime errors: {:?}", rt.errors);
                assert!(rt.broken_checks.is_empty(), "broken checks: {:?}", rt.broken_checks);
            }
            other => panic!("expected FieldLoaded from Thanos, got {:?}", other),
        }
    }
}
