//! mother — a bare-metal field shelf and realtime LAN AI harness on VBE 800 x 600 x 32.
//! Zero OS, zero heap, zero TLS, zero JSON, and zero `unsafe`: it composes the five
//! already-proved hands (VBE pixels + BIOS font, PS/2 keys, CMOS clock, e1000 LAN HTTP,
//! and ide0 TRIOSTOR) into one live field machine.

use core::fmt::{self, Write};

use crate::browser::{Key, Keyboard};
use crate::bindings::{self, Definitions, Scope};
use crate::chat::{self, ChatLog, ReplyKind, Role, DOCK_HDR_H, DOCK_W};
use crate::days::{self, ControlHit, DaysSpec, DaysState, StageControls};
use crate::field::{self, Machine, Noun, Place, Room};
use crate::hands::{self, Disk, Screen, Time};
use crate::html::{self, Doc};
use crate::http::{self, Kind, UrlBuf};
use crate::net::{Lease, Net};
use crate::pixels::{self, Surface, GLYPH_H};
use crate::png;
use crate::pointer::{self, Pointer};
use crate::store::{self, Entry, OpenState, FLAG_CONFIG, FLAG_FIELD, FLAG_PNG, MAX_ENTRIES};
use crate::web::{BarAction, WebFocus, WebOutcome, WebView, BROWSER_BAR_H, PAGE_PAD_X, PAGE_PAD_Y};

const MAX_FIELD_BYTES: usize = 8192;
const MAX_REPLY_BYTES: usize = 16384;
const BAR_H: usize = 34;
const STATUS_H: usize = 22;
const STAGE_TOP: usize = BAR_H + STATUS_H;

/// Buffer size for the AI system prompt assembled from what Mother holds.
const AI_PROMPT_MAX: usize = 5120;

struct SmallText<const N: usize> {
    bytes: [u8; N],
    len: usize,
}

impl<const N: usize> SmallText<N> {
    const fn new() -> Self {
        SmallText { bytes: [0; N], len: 0 }
    }
    fn clear(&mut self) {
        self.len = 0;
    }
    fn set(&mut self, s: &str) {
        self.len = 0;
        let _ = self.write_str(s);
    }
    fn push(&mut self, b: u8) {
        if self.len < N {
            self.bytes[self.len] = b;
            self.len += 1;
        }
    }
    fn pop(&mut self) {
        self.len = self.len.saturating_sub(1);
    }
    fn is_empty(&self) -> bool {
        self.len == 0
    }
    fn as_str(&self) -> &str {
        match core::str::from_utf8(&self.bytes[..self.len]) {
            Ok(s) => s,
            Err(e) => core::str::from_utf8(&self.bytes[..e.valid_up_to()]).unwrap_or(""),
        }
    }
}

impl<const N: usize> Write for SmallText<N> {
    fn write_str(&mut self, s: &str) -> fmt::Result {
        for &b in s.as_bytes() {
            if self.len < N {
                self.bytes[self.len] = b;
                self.len += 1;
            }
        }
        Ok(())
    }
}

impl<const N: usize> Room for SmallText<N> {
    fn room(&self) -> usize {
        N - self.len
    }
}

enum DiskHealth {
    None(&'static str),
    Blank,
    Ready,
    Foreign(&'static str),
}

/// One door Mother's field names, copied out of the field's text.
struct DoorSlot {
    name: SmallText<32>,
    address: SmallText<96>,
    model: SmallText<64>,
    /// The name its key is kept under; empty when the door needs none.
    key: SmallText<32>,
}

impl DoorSlot {
    fn new() -> Self {
        DoorSlot { name: SmallText::new(), address: SmallText::new(), model: SmallText::new(), key: SmallText::new() }
    }
}

/// The longest key the hand may type.
const KEY_MAX: usize = 200;

/// Step of the in-app door setup flow (`F8` or `/door set`).
#[derive(Clone, Copy, PartialEq, Eq)]
enum DoorEdit {
    Off,
    Address,
    Model,
    Key,
}

struct ChildSlot {
    asked: SmallText<32>,
    buf: [u8; MAX_FIELD_BYTES],
    len: usize,
    err: SmallText<96>,
}

impl ChildSlot {
    const fn empty() -> Self {
        ChildSlot {
            asked: SmallText::new(),
            buf: [0; MAX_FIELD_BYTES],
            len: 0,
            err: SmallText::new(),
        }
    }
    fn clear(&mut self) {
        self.asked.clear();
        self.len = 0;
        self.err.clear();
    }
    fn as_str(&self) -> &str {
        core::str::from_utf8(&self.buf[..self.len]).unwrap_or("")
    }
}

struct State<'n, 's, 'w> {
    machine: Machine,
    witness: bool,
    net: Option<Net<'n>>,
    disk: Option<Disk>,
    disk_health: DiskHealth,
    ai_addr: SmallText<96>,
    doors: [DoorSlot; crate::door::CHOICE_MAX],
    door_count: usize,
    door_sel: usize,
    /// The hand is typing a door's key; the ask waits in `pending_ask`.
    key_wait: bool,
    pending_ask: SmallText<160>,
    /// A key the store could not keep, held in RAM until Trio closes.
    key_ram: [SmallText<KEY_MAX>; crate::door::CHOICE_MAX],
    door_edit: DoorEdit,
    door_draft_addr: SmallText<96>,
    door_draft_model: SmallText<64>,
    door_configured: bool,
    last_ask: SmallText<160>,
    lesson_dir: SmallText<256>,
    lesson_topic: SmallText<120>,
    prompt: SmallText<160>,
    banner: SmallText<160>,
    live_buf: [u8; MAX_FIELD_BYTES],
    live_len: usize,
    live_kept: bool,
    live_saved_name: SmallText<32>,
    definitions: Definitions,
    child_left: ChildSlot,
    child_right: ChildSlot,
    focus_right: bool,
    web: WebView,
    doc: &'w mut Doc,
    web_reply: &'w mut [u8],
    web_body: (usize, usize),
    frame_body: (usize, usize),
    frame_error: Option<&'static str>,
    /// The field's ship outcome: None only after it ran, was checked, and its grants were released.
    ship_error: Option<&'static str>,
    /// The clips the field names that the disk does not hold, a space between them.
    clip_missing: SmallText<256>,
    /// A held list of clips: the row the ship reads, and which rows the disk holds (bit k).
    list_on: bool,
    chosen: usize,
    list_here: u8,
    /// Mother's own room for a frame a ship decodes (one canonical BMP).
    ship_frame: &'w mut [u8],
    ship_frame_len: usize,
    frame_from_ship: bool,
    /// Play and Stop: where the playhead stands and the ship it moves.
    play: crate::transport::State,
    play_on: bool,
    play_room: SmallText<32>,
    play_ship: SmallText<32>,
    play_clip: SmallText<32>,
    play_started: u64,
    play_from: u64,
    play_shown: u64,
    play_drawn: u64,
    sail_ms: [u64; 4],
    /// What the last clip sailing left in the receive room: cargo length, clip length, the
    /// Keep's hash and the grant. None as soon as anything else writes that room.
    play_held: Option<(usize, usize, [u8; 32], u64)>,
    /// The reel whose bytes the receive room holds while play_held is Some.
    held_clip: SmallText<32>,
    /// A held turn: the playhead runs over its pieces; the hand holds a razor or an eraser.
    turn_on: bool,
    hand_tool: usize,
    /// The size of the last frame a ship decoded: black is shown at that size.
    frame_dims: (usize, usize),
    /// The live stage as last drawn, for clicks on the field's own controls.
    stage_area: core::cell::Cell<(usize, usize, usize, usize)>,
    web_kind: Kind,
    web_latin1: bool,
    web_base: UrlBuf,
    days: Option<DaysState>,
    days_focused: bool,
    days_date_err: bool,
    chat: ChatLog,
    pointer: Pointer,
    pointer_active: bool,
    shelf_mode: bool,
    shelf: [Entry; MAX_ENTRIES],
    shelf_count: usize,
    shelf_sel: usize,
    awake: u32,
    last_clock: Option<Time>,
    mother_field_name: SmallText<32>,
    mother_strip: SmallText<1024>,
    req_buf: [u8; 8192],
    reply_buf: [u8; MAX_REPLY_BYTES],
    _screen_marker: core::marker::PhantomData<&'s ()>,
}

impl<'n, 's, 'w> State<'n, 's, 'w> {
    fn stage_width(&self, s: &Screen) -> usize {
        if self.chat.open {
            s.width.saturating_sub(DOCK_W + 2)
        } else {
            s.width
        }
    }

    fn web_cols(&self, s: &Screen) -> usize {
        let sw = self.stage_width(s);
        html::W.min(sw.saturating_sub(PAGE_PAD_X * 2) / 8).max(16)
    }

    fn reflow_web(&mut self, s: &Screen) {
        if !self.web.active {
            return;
        }
        let (a, b) = self.web_body;
        if b <= a || b > self.web_reply.len() {
            return;
        }
        let cols = self.web_cols(s);
        let body = &self.web_reply[a..b];
        match self.web_kind {
            Kind::Html => html::read_width(body, self.web_latin1, self.web_base.as_str(), cols, self.doc),
            Kind::Text => html::read_text_width(body, self.web_latin1, cols, self.doc),
            _ => {}
        }
        let vis = self.web_visible_rows(s).max(1);
        let max_scroll = self.doc.lines.saturating_sub(vis);
        if self.web.scroll > max_scroll {
            self.web.scroll = max_scroll;
        }
        if self.web.selected_link >= self.doc.link_count {
            self.web.selected_link = 0;
        }
    }

    fn toggle_chat(&mut self, s: &Screen) {
        self.chat.open = !self.chat.open;
        if !self.chat.open {
            self.chat.focused = false;
        }
        self.reflow_web(s);
        self.banner.clear();
        let _ = write!(
            self.banner,
            "ai chat dock {} (F4 to toggle)",
            if self.chat.open { "opened" } else { "closed" }
        );
        if self.witness {
            let mut line = SmallText::<96>::new();
            let _ = write!(
                line,
                "mother: chat dock -> {}\r\n",
                if self.chat.open { "open" } else { "closed" }
            );
            hands::send(line.as_str());
        }
    }
    fn web_visible_rows(&self, s: &Screen) -> usize {
        s.height
            .saturating_sub(STAGE_TOP + BROWSER_BAR_H + PAGE_PAD_Y * 2 + 44)
            / GLYPH_H
    }

    fn web_cross(&mut self, url: &str, push: bool, s: &Screen, back: &mut [u32], font: &[u8; 4096]) {
        self.frame_body=(0,0);
        self.frame_error=Some("frame receive storage now belongs to a browser crossing");
        self.banner.clear();
        let _ = write!(self.banner, "fetching {}...", url);
        self.draw(s, back, font);

        self.doc.lines = 0;
        self.doc.link_count = 0;
        self.doc.unheld = html::Unheld::default();
        self.web_body = (0, 0);
        self.web.scroll = 0;
        self.web.selected_link = 0;

        let mut target = UrlBuf::empty();
        http::normalize(url, &mut target);
        self.web.url_input = target;

        let mut req_buf = [0u8; 512];
        let mut redirects: u8 = 0;

        if self.net.is_none() {
            self.web.outcome = WebOutcome::Refused {
                tag: "no-network",
                why: "no Intel e1000 network card was found on this machine",
            };
            if self.witness {
                hands::send("web: border closed [no-network]\r\n");
            }
            self.banner.set("browser border closed [no-network]: no Intel e1000 network card");
            return;
        }

        if let Some(ref mut net) = self.net {
            if net.lease == Lease::Asking {
                let start = hands::millis();
                while net.lease == Lease::Asking && hands::millis().saturating_sub(start) < 12_000 {
                    if let Some(lease) = net.poll() {
                        if self.witness {
                            let mut line = SmallText::<160>::new();
                            let _ = write!(line, "wire: {}\r\n", lease);
                            hands::send(line.as_str());
                        }
                    }
                    core::hint::spin_loop();
                }
            }
        }

        loop {
            let u = match http::parse(target.as_str()) {
                Ok(u) => u,
                Err(http::UrlFault::Scheme) => {
                    self.web.outcome = WebOutcome::Refused {
                        tag: "scheme",
                        why: "only http:// crossings are held by this bare substrate",
                    };
                    if self.witness {
                        hands::send("web: border closed [scheme]\r\n");
                    }
                    break;
                }
                Err(http::UrlFault::Invalid) => {
                    self.web.outcome = WebOutcome::Refused {
                        tag: "bad-url",
                        why: "that address could not be parsed as http://host/path",
                    };
                    if self.witness {
                        hands::send("web: border closed [bad-url]\r\n");
                    }
                    break;
                }
            };

            let req_len = http::request(&u, &mut req_buf);
            self.play_held = None;
            let got = {
                let Some(ref mut net) = self.net else { break };
                match net.cross(u.host, u.port, u.https, &req_buf[..req_len], self.web_reply) {
                    Ok(g) => g,
                    Err(closed) => {
                        self.web.outcome = WebOutcome::Refused {
                            tag: closed.tag(),
                            why: closed.why(),
                        };
                        if self.witness {
                            let mut line = SmallText::<200>::new();
                            let _ = write!(line, "web: border closed [{}]: {}\r\n", closed.tag(), closed.why());
                            hands::send(line.as_str());
                        }
                        break;
                    }
                }
            };

            let Some(resp) = http::read(self.web_reply, got.len) else {
                self.web.outcome = WebOutcome::Refused {
                    tag: "bad-http",
                    why: "the remote reply did not start with an HTTP status line",
                };
                break;
            };

            if matches!(resp.status, 301 | 302 | 303 | 307 | 308) {
                if let Some((ls, le)) = resp.location {
                    if redirects < 4 {
                        if let Ok(loc) = core::str::from_utf8(&self.web_reply[ls..le]) {
                            let mut next = UrlBuf::empty();
                            if http::resolve(target.as_str(), loc, &mut next) {
                                target = next;
                                self.web.url_input = target;
                                redirects += 1;
                                continue;
                            }
                        }
                    }
                }
            }

            let cols = self.web_cols(s);
            let body = &self.web_reply[resp.body.0..resp.body.1];
            match resp.kind {
                Kind::Encoded => {
                    self.web.outcome = WebOutcome::Refused {
                        tag: "encoded",
                        why: "the server compressed the page anyway (gzip/br is not held)",
                    };
                    break;
                }
                Kind::Other => {
                    self.web.outcome = WebOutcome::Refused {
                        tag: "non-text",
                        why: "the remote sent binary content rather than HTML or plain text",
                    };
                    break;
                }
                Kind::Html => {
                    html::read_width(body, resp.latin1, target.as_str(), cols, self.doc);
                }
                Kind::Text => {
                    html::read_text_width(body, resp.latin1, cols, self.doc);
                }
            }
            self.web_body = resp.body;
            self.web_kind = resp.kind;
            self.web_latin1 = resp.latin1;
            self.web_base = target;

            let mut ctype = [0u8; 32];
            let ct_raw = resp.ctype().split(';').next().unwrap_or("").trim().as_bytes();
            let ct_n = ct_raw.len().min(32);
            ctype[..ct_n].copy_from_slice(&ct_raw[..ct_n]);

            self.web.url_input = target;
            if push {
                self.web.push_trail(target.as_str());
            }
            self.web.outcome = WebOutcome::Loaded {
                status: resp.status,
                bytes: body.len(),
                ms: got.ms,
                redirects,
                ctype,
                ctype_len: ct_n,
            };

            if self.witness {
                let mut line = SmallText::<240>::new();
                let _ = write!(
                    line,
                    "web: {} {} ({} bytes, {} ms, {} lines, {} links)\r\n",
                    resp.status,
                    target.as_str(),
                    body.len(),
                    got.ms,
                    self.doc.lines,
                    self.doc.link_count
                );
                hands::send(line.as_str());
                if self.doc.unheld.any() {
                    let mut uline = SmallText::<200>::new();
                    let _ = uline.write_str("web: unheld:");
                    self.web.confess_strip(self.doc, &mut uline);
                    let _ = uline.write_str("\r\n");
                    hands::send(uline.as_str());
                }
            }
            break;
        }

        self.banner.clear();
        match self.web.outcome {
            WebOutcome::Loaded { status, bytes, ms, .. } => {
                let _ = write!(
                    self.banner,
                    "browser: HTTP {} ({} B in {} ms, {} links) — click links or Ctrl+L URL",
                    status, bytes, ms, self.doc.link_count
                );
            }
            WebOutcome::Refused { tag, why } => {
                let _ = write!(self.banner, "browser border closed [{}]: {}", tag, why);
            }
            WebOutcome::Idle => {
                self.banner.set("browser ready");
            }
        }
    }
    fn live_str(&self) -> &str {
        core::str::from_utf8(&self.live_buf[..self.live_len]).unwrap_or("")
    }

    fn disk_usable(&self) -> bool {
        matches!(self.disk_health, DiskHealth::Blank | DiskHealth::Ready)
    }

    fn offers_header(&self) -> SmallText<64> {
        let mut t = SmallText::<64>::new();
        let mut any = false;
        for (ok, name) in [
            (self.machine.canvas, "pixels"),
            (self.machine.clock, "clock"),
            (self.machine.keys, "keys"),
            (self.machine.network, "network"),
            (self.disk_usable(), "disk"),
        ] {
            if ok {
                if any {
                    let _ = t.write_char(',');
                }
                let _ = t.write_str(name);
                any = true;
            }
        }
        t
    }

    fn refresh_shelf(&mut self) {
        self.shelf_count = 0;
        let Some(ref mut d) = self.disk else {
            return;
        };
        if !matches!(self.disk_health, DiskHealth::Ready) {
            return;
        }
        let mut all = [Entry::EMPTY; MAX_ENTRIES];
        if let Ok(n) = store::list_entries(d, &mut all) {
            for e in &all[..n] {
                if e.flags & FLAG_FIELD != 0 && self.shelf_count < MAX_ENTRIES {
                    self.shelf[self.shelf_count] = *e;
                    self.shelf_count += 1;
                }
            }
        }
        if self.shelf_sel >= self.shelf_count {
            self.shelf_sel = self.shelf_count.saturating_sub(1);
        }
    }

    fn load_ai_cfg(&mut self) {
        if self.door_count > 0 {
            return; // the field names its doors; an address kept from before does not override them
        }
        let Some(ref mut d) = self.disk else {
            return;
        };
        if !matches!(self.disk_health, DiskHealth::Ready) {
            return;
        }
        if let Ok(Some((_, e))) = store::find_entry(d, "ai.cfg") {
            let mut buf = [0u8; 96];
            if let Ok(n) = store::read_bytes(d, &e, &mut buf) {
                if let Ok(s) = core::str::from_utf8(&buf[..n]) {
                    let s = s.trim();
                    if http::parse_ai_endpoint(s).is_some() {
                        self.ai_addr.set(s);
                    }
                }
            }
        }
    }

    fn load_child_slot(&mut self, left: bool, name: &str) {
        let side_label = if left { "left" } else { "right" };
        let usable = self.disk_usable();
        let m = Machine { disk: usable, ..self.machine };
        let witness = self.witness;
        let mut fname = SmallText::<32>::new();
        let _ = write!(fname, "{}.trio", name);
        let slot = if left { &mut self.child_left } else { &mut self.child_right };
        slot.clear();
        slot.asked.set(name);

        if !usable {
            slot.err.set("no usable disk on ide0");
            return;
        }
        let Some(ref mut d) = self.disk else {
            slot.err.set("no disk on ide0");
            return;
        };
        let entry = match store::find_entry(d, fname.as_str()) {
            Ok(Some((_, e))) => e,
            Ok(None) => {
                slot.err.clear();
                let _ = write!(slot.err, "{} not found on ide0", fname.as_str());
                if witness {
                    let mut line = SmallText::<160>::new();
                    let _ = write!(line, "mother: workspace {} refused: {} not found on ide0\r\n", side_label, fname.as_str());
                    hands::send(line.as_str());
                }
                return;
            }
            Err(e) => {
                slot.err.set(e.reason());
                return;
            }
        };
        let mut tmp = [0u8; MAX_FIELD_BYTES];
        let n = match store::read_bytes(d, &entry, &mut tmp) {
            Ok(n) => n,
            Err(e) => {
                slot.err.set(e.reason());
                if witness {
                    let mut line = SmallText::<160>::new();
                    let _ = write!(line, "mother: workspace {} refused: {}\r\n", side_label, e.reason());
                    hands::send(line.as_str());
                }
                return;
            }
        };
        let Ok(src) = core::str::from_utf8(&tmp[..n]) else {
            slot.err.set("stored field is not valid UTF-8");
            return;
        };
        let cf = field::read(src, m);
        if cf.intentions().iter().any(|i| matches!(i.noun,Some(Noun::Frame {..}))) {
            slot.err.set("child frame needs its own receive storage; open it as the live field");
            return;
        }
        if cf.has_workspace() || cf.has_mother() {
            slot.err.set("nested composition not held (one level only)");
            if witness {
                let mut line = SmallText::<160>::new();
                let _ = write!(
                    line,
                    "mother: workspace {} refused {}: nested composition not held\r\n",
                    side_label,
                    fname.as_str()
                );
                hands::send(line.as_str());
            }
            return;
        }
        slot.buf[..n].copy_from_slice(&tmp[..n]);
        slot.len = n;
        if witness {
            let mut line = SmallText::<200>::new();
            let _ = write!(
                line,
                "mother: workspace {} loaded {} ({} bytes, CRC32 {:#010X}, verified)\r\n",
                side_label,
                fname.as_str(),
                n,
                entry.crc32
            );
            hands::send(line.as_str());
        }
    }

    fn is_live_workspace(&self) -> bool {
        if self.live_len == 0 || self.shelf_mode {
            return false;
        }
        let m = Machine { disk: self.disk_usable(), ..self.machine };
        field::read(self.live_str(), m).holds_workspace()
    }

    fn witness_days(&self, action: &str) {
        if !self.witness {
            return;
        }
        if let Some(st) = self.days {
            let mut line = SmallText::<160>::new();
            let _ = write!(
                line,
                "mother: days {} -> {}-{:02} (today={}-{:02}-{:02} sun={} badge={} year={} today_line={} ret={})\r\n",
                action,
                st.view_year,
                st.view_month,
                st.today.year,
                st.today.month,
                st.today.day,
                st.spec.sunday_first as u8,
                st.spec.show_today_badge as u8,
                st.spec.has_year as u8,
                st.spec.has_today_line as u8,
                st.spec.has_returning as u8,
            );
            hands::send(line.as_str());
        }
    }

    fn settle_and_witness(&mut self, s: &Screen, back: &mut [u32], font: &[u8; 4096]) {
        self.frame_body=(0,0);
        self.frame_error=Some("frame has not crossed the border");
        self.ship_error=Some("the ship has not sailed");
        self.clip_missing.clear();
        self.list_on = false;
        self.chosen = 0;
        self.list_here = 0;
        self.ship_frame_len=0;
        self.frame_from_ship=false;
        self.play = crate::transport::State::new();
        self.play_on = false;
        self.play_held = None;
        self.turn_on = false;
        self.hand_tool = 0;
        self.child_left.clear();
        self.child_right.clear();
        self.focus_right = false;
        self.web.reset();
        self.web_body = (0, 0);
        self.doc.lines = 0;
        self.doc.link_count = 0;
        self.days = None;
        self.days_focused = false;
        self.days_date_err = false;
        if self.live_len == 0 {
            return;
        }
        let m = Machine {
            disk: self.disk_usable(),
            ..self.machine
        };
        let mut left_name = SmallText::<32>::new();
        let mut right_name = SmallText::<32>::new();
        let mut is_ws = false;
        let mut is_browser = false;
        let mut start_url = UrlBuf::empty();
        let mut next_days: Option<DaysState> = None;
        let mut next_date_err = false;
        let mut frame_url=UrlBuf::empty();
        let mut ship_room=SmallText::<32>::new();
        let mut ship_name=SmallText::<32>::new();
        let mut ship_input=SmallText::<256>::new();
        let mut ship_clip=SmallText::<32>::new();
        let mut ship_at=0u64;
        let mut ship_wanted=false;
        let mut play_wanted=false;
        let mut ship_room_err=false;
        let shown_wanted;
        let mut clips: [SmallText<32>; 8]=core::array::from_fn(|_| SmallText::new());
        let mut list_files: [SmallText<32>; 8]=core::array::from_fn(|_| SmallText::new());
        let mut list_count=0;
        let mut clip_count=0;
        let mut turn_total=0u64;
        let mut turn_black_at_0=false;
        let mut turn_seen=false;
        let mut film_us=0u64;
        {
            let defs = field::read(self.definitions.as_str(), m);
            let values = bindings::settle(&defs, self.last_clock.map(|t| [t.h, t.m, t.s]));
            let scope = Scope { field: &defs, settled: &values };
            let shared = if defs.count > 0 { Some(&scope) } else { None };
            let mut f = field::read_in(self.live_str(), m, shared);
            if f.holds_days() {
                if let Some(today) = hands::date() {
                    let spec = DaysSpec::from_field(&f);
                    next_days = Some(DaysState::open(spec, today));
                } else {
                    f.refuse_days_date("the clock chip did not offer a valid calendar date");
                    next_date_err = true;
                }
            }
            if let Some(Noun::Frame {url})=f.holds(|n| matches!(n,Noun::Frame {..})) {frame_url.set(url);}
            for it in f.intentions() {
                if let (true, Some(Noun::Clip {file} | Noun::Reel {file})) = (it.held(), it.noun) {
                    if clip_count < clips.len() { clips[clip_count].set(file); clip_count += 1; }
                }
            }
            if let Some(Noun::Ship(sh))=f.holds(|n| matches!(n,Noun::Ship(_))) {
                ship_room_err=sh.environment.len()>32 || sh.ship.len()>32;
                ship_room.set(sh.environment);
                ship_name.set(sh.ship);
                match sh.input {
                    crate::harbour::Input::Literal(lit) => {
                        ship_wanted=true;
                        ship_room_err |= lit.len()>256;
                        ship_input.set(lit);
                    }
                    crate::harbour::Input::Named {name, at_ms, playhead} => {
                        // The reader's cascade already proved [name] is exactly one held clip
                        // (and [playhead], if named, one held playhead over that clip).
                        let clip=f.intentions().iter().find(|i| i.held() && i.name().eq_ignore_ascii_case(name)).and_then(|i| i.noun);
                        if let Some(Noun::Clip {file})=clip {
                            ship_wanted=true;
                            ship_clip.set(file);
                            ship_at=at_ms;
                            play_wanted=playhead.is_some();
                        }
                        // A turn shows its pieces one after another: the ship first takes the
                        // first piece of a reel, where its in-point stands.
                        if let Some(Noun::Turn(_))=clip {
                            play_wanted=playhead.is_some();
                            turn_seen=true;
                            turn_total=crate::film::turn_ms(&f);
                            turn_black_at_0=crate::film::piece_at(&f, 0).map_or(false, |(_, _, _, p)| p.black());
                            if let Some((_, _, p))=crate::film::pieces(&f).find(|x| !x.2.black()) {
                                ship_wanted=true;
                                ship_clip.set(crate::film::reel_file(&f, p.material).unwrap_or(""));
                                ship_at=p.into_ms;
                            }
                            if let Some(Noun::Film(fm))=f.holds(|n| matches!(n, Noun::Film(_))) { film_us=1_000_000/fm.fps.max(1) as u64; }
                        }
                        // A list stands for the clip chosen in it; which one is settled below, on the disk.
                        if let Some(Noun::List(l))=clip {
                            ship_wanted=true;
                            ship_at=at_ms;
                            play_wanted=playhead.is_some();
                            for (k, member) in l.names().enumerate().take(list_files.len()) {
                                list_files[k].set(crate::transport::member_file(&f, member).unwrap_or(""));
                                list_count=k+1;
                            }
                        }
                    }
                }
            }
            shown_wanted=f.holds(|n| matches!(n,Noun::Shown {..})).is_some();
            if f.holds_workspace() {
                is_ws = true;
                if let Some(ln) = f.child_on(true) {
                    left_name.set(ln);
                }
                if let Some(rn) = f.child_on(false) {
                    right_name.set(rn);
                }
            } else if f.holds_browser() {
                is_browser = true;
                if let Some(Noun::Address { initial }) = f.holds(|n| matches!(n, Noun::Address { .. })) {
                    if !initial.is_empty() {
                        start_url.set(initial);
                    }
                }
                if start_url.as_str().is_empty() {
                    start_url.set("http://example.com");
                }
            }
        }
        self.days = next_days;
        self.turn_on = turn_seen;
        self.days_focused = next_days.is_some();
        self.days_date_err = next_date_err;
        if list_count>0 {
            // The list opens on its first clip the disk holds.
            let usable=self.disk_usable();
            for (k, file) in list_files.iter().enumerate().take(list_count) {
                let present=match self.disk.as_mut() {Some(d) if usable => matches!(store::find_entry(d, file.as_str()), Ok(Some(_))), _ => false};
                if present {self.list_here |= 1<<k;}
            }
            self.list_on=true;
            self.chosen=(0..list_count).find(|k| self.list_here>>k&1==1).unwrap_or(0);
            ship_clip.set(list_files[self.chosen].as_str());
        }
        if play_wanted {
            self.play_on=true;
            self.play_shown=0;
        }
        if play_wanted || list_count>0 {
            self.play_room.set(ship_room.as_str());
            self.play_ship.set(ship_name.as_str());
            self.play_clip.set(ship_clip.as_str());
        }
        // Clips are material on the disk; a missing one refuses only that clip.
        for c in clips.iter().take(clip_count) {
            let usable=self.disk_usable();
            let present=match self.disk.as_mut() {Some(d) if usable => matches!(store::find_entry(d, c.as_str()), Ok(Some(_))), _ => false};
            if !present {
                if !self.clip_missing.is_empty() {self.clip_missing.push(b' ');}
                for b in c.as_str().bytes() {self.clip_missing.push(b);}
            }
        }
        if ship_wanted {
            // The ship runs before any crossing: its cargo and clip are staged in the receive buffer.
            let input = if ship_clip.is_empty() { ShipIn::Literal(ship_input.as_str()) } else { ShipIn::Clip { file: ship_clip.as_str(), at_ms: ship_at } };
            let result = if ship_room_err { Err("ship names or input exceed this hand's room") }
                else if !ship_clip.is_empty() && self.clip_missing.as_str().split(' ').any(|c| c==ship_clip.as_str()) { Err("its material is not in the store") }
                else { self.ship_sail(ship_room.as_str(), ship_name.as_str(), input, m) };
            let mut line = SmallText::<256>::new();
            match result {
                Ok(sailed) => {
                    self.ship_error = None;
                    if ship_clip.is_empty() {
                        let _ = write!(line, "ship [{}] = ", ship_name.as_str());
                        for b in &self.ship_frame[..sailed.written.min(8)] { let _ = write!(line, "{:02x}", b); }
                        let _ = write!(line, " in {} bytes of working memory", sailed.bytes);
                    } else {
                        let _ = write!(line, "ship [{}] read \"{}\" at {} ms: {} bytes in {} bytes of working memory, {} calls", ship_name.as_str(), ship_clip.as_str(), ship_at, sailed.written, sailed.bytes, sailed.calls);
                    }
                    self.ship_frame_len = sailed.written;
                    if let Some((duration, us)) = sailed.timing {
                        self.play.duration_ms = duration;
                        self.play.frame_us = us;
                    }
                    // Over a turn the playhead runs the length of its pieces, on the film's frames.
                    if self.turn_on {
                        self.play.duration_ms = turn_total;
                        if film_us > 0 { self.play.frame_us = film_us; }
                    }
                    self.banner.set(line.as_str());
                    if self.witness {
                        let mut w = SmallText::<320>::new();
                        let _ = write!(w, "mother: {}, grants released (held {})\r\n", line.as_str(), crate::native::held());
                        hands::send(w.as_str());
                    }
                }
                Err(reason) => {
                    self.ship_error = Some(reason);
                    let _ = write!(line, "ship [{}] refused: {}", ship_name.as_str(), reason);
                    if reason == "module reported error" {
                        let _ = write!(line, " {:#010x}", crate::ship::LAST_ERROR.load(core::sync::atomic::Ordering::Relaxed));
                    }
                    self.banner.set(line.as_str());
                    if self.witness {
                        let mut w = SmallText::<320>::new();
                        let _ = write!(w, "mother: {} (held {})\r\n", line.as_str(), crate::native::held());
                        hands::send(w.as_str());
                    }
                }
            }
        }
        if shown_wanted {
            // The frame a ship produced passes the same canonical BMP check as an HTTP frame.
            self.frame_error = if self.ship_error.is_some() || self.ship_frame_len == 0 { Some("its ship did not run") } else {
                match crate::frame::decode(&self.ship_frame[..self.ship_frame_len]) {
                    Ok(bmp) => {
                        self.frame_dims = (bmp.width, bmp.height);
                        if self.witness {
                            let mut w = SmallText::<200>::new();
                            let _ = write!(w, "frame: decoded by a ship {}x{} BMP, {} bytes, CRC32 {:#010X}\r\n", bmp.width, bmp.height, self.ship_frame_len, crate::png::crc32(bmp.bytes));
                            hands::send(w.as_str());
                        }
                        None
                    }
                    Err(reason) => Some(reason),
                }
            };
            self.frame_from_ship = self.frame_error.is_none();
            if self.frame_from_ship {
                self.banner.set(if self.play_on { "Video decoded by a native ship from the disk - Play / Stop or space" } else { "Video frame decoded by a native ship from the disk - still frame only" });
            }
        }
        // A turn that opens on black shows black at 0, once the ship has told the frame size.
        if self.turn_on && turn_black_at_0 && self.frame_from_ship { self.play_frame(0); }
        if self.turn_on { self.hand_said(); }
        if self.days.is_some() {
            self.witness_days("open");
        }
        if is_ws {
            if !left_name.is_empty() {
                self.load_child_slot(true, left_name.as_str());
            }
            if !right_name.is_empty() {
                self.load_child_slot(false, right_name.as_str());
            }
        } else if is_browser {
            self.web.active = true;
            self.web.focus = WebFocus::Page;
            self.web_cross(start_url.as_str(), true, s, back, font);
        }
        if !frame_url.as_str().is_empty() {self.frame_cross(frame_url.as_str());}
        if self.witness {
            let defs=field::read(self.definitions.as_str(),m);
            let values=bindings::settle(&defs,self.last_clock.map(|t| [t.h,t.m,t.s]));
            let scope=Scope {field:&defs,settled:&values};
            let mut f=field::read_in(self.live_str(),m,if defs.count>0 {Some(&scope)} else {None});
            if self.days_date_err {f.refuse_days_date("the clock chip did not offer a valid calendar date");}
            crate::frame::apply(&mut f,self.frame_error);
            crate::harbour::apply(&mut f,self.ship_error,if self.clip_missing.is_empty() {None} else {Some(self.clip_missing.as_str())});
            let mut strip=SmallText::<1024>::new();
            let _=field::strip(&f,m,self.witness,&mut strip);
            let mut line=SmallText::<1200>::new();
            let _=write!(line,"mother: settled \"{}\": {}\r\n",if f.name.is_empty() {"unnamed"} else {f.name},strip.as_str());
            hands::send(line.as_str());
        }
    }

    /// Mother's grant for [mother.room], the Keep's hash for [harbour.name], the cargo from
    /// the disk (and the clip it reads), then one run through the native hand. Every grant
    /// is released before return; the output lands in Mother's own frame room.
    fn ship_sail(&mut self, room: &str, name: &str, input: ShipIn<'_>, m: Machine) -> Result<Sailed, &'static str> {
        const CARGO: usize = 64 * 1024;
        let bytes = {
            let defs = field::read(self.definitions.as_str(), m);
            crate::harbour::granted(&defs, room).ok_or("Mother holds no environment by that name")?
        };
        if !self.disk_usable() { return Err("no usable disk on ide0"); }
        self.play_held = None;
        let t0 = hands::millis();
        let mut ms = [0u64; 4];
        let d = self.disk.as_mut().ok_or("no disk on ide0")?;
        let mut keep_buf = [0u8; 1024];
        let keep_len = match store::find_entry(d, "keep.ships") {
            Ok(Some((_, e))) => store::read_bytes(d, &e, &mut keep_buf).map_err(|e| e.reason())?,
            Ok(None) => 0,
            Err(e) => return Err(e.reason()),
        };
        let keep = core::str::from_utf8(&keep_buf[..keep_len]).map_err(|_| "the Keep is not text")?;
        ms[0] = hands::millis() - t0;
        let kept = crate::harbour::kept(keep, name).and_then(crate::ship::hex32).ok_or("the Keep names no ship by that name")?;
        let mut file = SmallText::<48>::new();
        let _ = write!(file, "{}.trioshp", name);
        let entry = match store::find_entry(d, file.as_str()) {
            Ok(Some((_, e))) => e,
            Ok(None) => return Err("the ship's cargo is not docked"),
            Err(e) => return Err(e.reason()),
        };
        let n = store::read_bytes(d, &entry, &mut self.web_reply[..CARGO]).map_err(|_| "the ship's cargo exceeds Mother's room")?;
        ms[1] = hands::millis() - t0;
        let grant = crate::ship::Grant { scratch: bytes, stack: 65536, code: 1 << 20 };
        let mut timing = None;
        let o = match input {
            ShipIn::Literal(lit) => {
                let lit = lit.as_bytes();
                crate::native::run(&self.web_reply[..n], &kept, grant, lit.len() as u32, lit.len().max(1), 1 << 20, 4096, |i| lit[i as usize], self.ship_frame)?
            }
            ShipIn::Clip { file, at_ms } => {
                let clip = match store::find_entry(d, file) {
                    Ok(Some((_, e))) => e,
                    Ok(None) => return Err("its material is not in the store"),
                    Err(e) => return Err(e.reason()),
                };
                let (cargo, room_left) = self.web_reply.split_at_mut(CARGO);
                let c = store::read_bytes(d, &clip, room_left).map_err(|_| "the clip exceeds Mother's receive room")?;
                let mut req = [0u8; 16];
                req[..8].copy_from_slice(b"TRIOREQ1");
                req[8..].copy_from_slice(&at_ms.to_le_bytes());
                ms[2] = hands::millis() - t0;
                let clip_bytes = &room_left[..c];
                timing = crate::transport::clip_timing(clip_bytes);
                let size = 16 + c;
                let o = crate::native::run(&cargo[..n], &kept, grant, size as u32, 64 * 1024, 1 << 30, crate::frame::MAX_BYTES,
                    |i| { let i = i as usize; if i < 16 { req[i] } else { clip_bytes[i - 16] } }, self.ship_frame)?;
                self.play_held = Some((n, c, kept, bytes));
                self.held_clip.set(file);
                o
            }
        };
        ms[3] = hands::millis() - t0;
        self.sail_ms = ms;
        Ok(Sailed { bytes, written: o.written, calls: o.calls, timing })
    }

    /// The same ship over the cargo and clip the last sailing left in the receive room: no
    /// disk is read. The cargo is still checked against the Keep's hash on every run.
    fn sail_held(&mut self, held: (usize, usize, [u8; 32], u64), at_ms: u64) -> Result<Sailed, &'static str> {
        const CARGO: usize = 64 * 1024;
        let (n, c, kept, bytes) = held;
        let t0 = hands::millis();
        let grant = crate::ship::Grant { scratch: bytes, stack: 65536, code: 1 << 20 };
        let mut req = [0u8; 16];
        req[..8].copy_from_slice(b"TRIOREQ1");
        req[8..].copy_from_slice(&at_ms.to_le_bytes());
        let (cargo, rest) = self.web_reply.split_at(CARGO);
        let clip_bytes = &rest[..c];
        let o = crate::native::run(&cargo[..n], &kept, grant, (16 + c) as u32, 64 * 1024, 1 << 30, crate::frame::MAX_BYTES,
            |i| { let i = i as usize; if i < 16 { req[i] } else { clip_bytes[i - 16] } }, self.ship_frame)?;
        let ran = hands::millis() - t0;
        self.sail_ms = [0, 0, 0, ran];
        Ok(Sailed { bytes, written: o.written, calls: o.calls, timing: None })
    }

    /// The playhead moved to a new frame: the same ship reads the same clip there. Over a
    /// turn, the piece standing there says which reel and where in it; black is black.
    fn play_frame(&mut self, at_ms: u64) {
        if self.turn_on { self.turn_frame(at_ms); return; }
        let m = Machine { disk: self.disk_usable(), ..self.machine };
        let (mut room, mut ship, mut clip) = (SmallText::<32>::new(), SmallText::<32>::new(), SmallText::<32>::new());
        room.set(self.play_room.as_str());
        ship.set(self.play_ship.as_str());
        clip.set(self.play_clip.as_str());
        self.play_shown = at_ms;
        let t0 = hands::millis();
        let held = self.play_held;
        let sailed = match held {
            Some(h) => self.sail_held(h, at_ms),
            None => {
                // From the disk: the clip's own header says how long it is.
                let r = self.ship_sail(room.as_str(), ship.as_str(), ShipIn::Clip { file: clip.as_str(), at_ms }, m);
                let (duration, us) = r.as_ref().ok().and_then(|s| s.timing).unwrap_or((0, 0));
                self.play.duration_ms = duration;
                self.play.frame_us = us;
                r
            }
        };
        let result = sailed
            .and_then(|sailed| crate::frame::decode(&self.ship_frame[..sailed.written]).map(|b| (sailed.written, crate::png::crc32(b.bytes))));
        let mut w = SmallText::<200>::new();
        match result {
            Ok((written, crc)) => {
                self.ship_frame_len = written;
                self.ship_error = None;
                self.frame_error = None;
                self.frame_from_ship = true;
                let k = self.sail_ms;
                let _ = write!(w, "transport: frame at {} ms, CRC32 {:#010X} (held {})\r\ntransport: took keep {} ms, cargo {} ms, clip read {} ms, ship run {} ms, check {} ms ({})\r\n", at_ms, crc, crate::native::held(),
                    k[0], k[1] - k[0], k[2] - k[1], k[3] - k[2], hands::millis() - t0 - k[3], if held.is_some() { "from the receive room" } else { "from the disk" });
            }
            Err(reason) => {
                // A frame that cannot be decoded stops the playhead where it stands.
                self.play.playing = false;
                self.frame_error = Some(reason);
                self.frame_from_ship = false;
                let _ = write!(w, "transport: refused at {} ms: {} (held {})\r\n", at_ms, reason, crate::native::held());
            }
        }
        if self.witness { hands::send(w.as_str()); }
    }

    /// What the hand holds over the turn: the banner says it, and so does the witness.
    fn hand_said(&mut self) {
        let mut word = "";
        let mut next = "";
        let mut over = SmallText::<32>::new();
        let mut k = self.hand_tool;
        {
            let f = field::read(self.live_str(), self.machine);
            let n = crate::film::tools(&f).count();
            if n == 0 { return; }
            if k >= n { k = 0; }
            if let Some(t) = crate::film::tools(&f).nth(k) { word = t.word(); over.set(t.over); }
            if n > 1 { next = crate::film::tools(&f).nth((k + 1) % n).map_or("", |t| t.word()); }
        }
        self.hand_tool = k;
        self.banner.clear();
        let _ = write!(self.banner, "The hand holds {} over [{}]", word, over.as_str());
        if !next.is_empty() { let _ = write!(self.banner, " - F7 gives it {}", next); }
        if self.witness {
            let mut w = SmallText::<96>::new();
            let _ = write!(w, "mother: the hand holds {} over [{}]\r\n", word, over.as_str());
            hands::send(w.as_str());
        }
    }

    fn turn_frame(&mut self, at_ms: u64) {
        let m = Machine { disk: self.disk_usable(), ..self.machine };
        self.play_shown = at_ms;
        let (mut name, mut file) = (SmallText::<32>::new(), SmallText::<32>::new());
        let mut src = 0u64;
        let black;
        {
            let f = field::read(self.live_str(), m);
            match crate::film::piece_at(&f, at_ms) {
                Some((_, start, n, p)) => {
                    name.set(n);
                    black = p.black();
                    src = p.into_ms + at_ms.saturating_sub(start).min(p.len_ms.saturating_sub(1));
                    if !black { file.set(crate::film::reel_file(&f, p.material).unwrap_or("")); }
                }
                None => black = true,
            }
        }
        let mut w = SmallText::<256>::new();
        if black {
            self.ship_frame_len = black_bmp(self.ship_frame, self.frame_dims.0, self.frame_dims.1);
            self.frame_error = None;
            self.frame_from_ship = true;
            let _ = write!(w, "transport: black at {} ms [{}]\r\n", at_ms, name.as_str());
            if self.witness { hands::send(w.as_str()); }
            return;
        }
        let t0 = hands::millis();
        let held = self.play_held.filter(|_| self.held_clip.as_str() == file.as_str());
        let sailed = match held {
            Some(h) => self.sail_held(h, src),
            None => {
                let (mut room, mut ship) = (SmallText::<32>::new(), SmallText::<32>::new());
                room.set(self.play_room.as_str());
                ship.set(self.play_ship.as_str());
                self.play_clip.set(file.as_str());
                self.ship_sail(room.as_str(), ship.as_str(), ShipIn::Clip { file: file.as_str(), at_ms: src }, m)
            }
        };
        let result = sailed
            .and_then(|sailed| crate::frame::decode(&self.ship_frame[..sailed.written]).map(|b| (sailed.written, crate::png::crc32(b.bytes), b.width, b.height)));
        match result {
            Ok((written, crc, bw, bh)) => {
                self.ship_frame_len = written;
                self.frame_dims = (bw, bh);
                self.ship_error = None;
                self.frame_error = None;
                self.frame_from_ship = true;
                let _ = write!(w, "transport: frame at {} ms, CRC32 {:#010X} (held {}), [{}] is {} at {} ms, {} ms ({})\r\n", at_ms, crc, crate::native::held(),
                    name.as_str(), file.as_str(), src, hands::millis() - t0, if held.is_some() { "from the receive room" } else { "from the disk" });
            }
            Err(reason) => {
                self.play.playing = false;
                self.frame_error = Some(reason);
                self.frame_from_ship = false;
                let _ = write!(w, "transport: refused at {} ms: {} [{}] (held {})\r\n", at_ms, reason, name.as_str(), crate::native::held());
            }
        }
        if self.witness { hands::send(w.as_str()); }
    }

    /// Replaces live text [at, end) with `new`; the field stays within Mother's room.
    fn splice(&mut self, at: usize, end: usize, new: &[u8]) -> Result<(), &'static str> {
        let len = self.live_len - (end - at) + new.len();
        if len > MAX_FIELD_BYTES { return Err("the field would outgrow Mother's room"); }
        self.live_buf.copy_within(end..self.live_len, at + new.len());
        self.live_buf[at..at + new.len()].copy_from_slice(new);
        self.live_len = len;
        Ok(())
    }

    /// The hand presses on the pieces at `at`: with the razor, an edge (two pieces in turn
    /// where one was); with the eraser, black of the same length. The field's own words are
    /// rewritten and read again; the playhead keeps its place.
    fn turn_edit(&mut self, at: u64, razor: bool, s: &Screen, back: &mut [u32], font: &[u8; 4096]) {
        use crate::film::write_length;
        let base = self.live_buf.as_ptr() as usize;
        let mut edits: [(usize, usize, SmallText<200>); 3] = core::array::from_fn(|_| (0, 0, SmallText::new()));
        let mut count = 0;
        let mut said = SmallText::<160>::new();
        let result: Result<(), &'static str> = (|| {
            let f = field::read(self.live_str(), self.machine);
            let (_, t) = crate::film::turn_of(&f).ok_or("no turn is held")?;
            let off = |x: &str| -> Result<usize, &'static str> {
                let p = x.as_ptr() as usize;
                if p < base || p + x.len() > base + self.live_len { Err("this field's words are not where they were read") } else { Ok(p - base) }
            };
            let (_, start, name, p) = crate::film::piece_at(&f, at).ok_or("the hand stands on no piece")?;
            let it = f.intentions().iter().find(|i| i.held() && i.name().eq_ignore_ascii_case(name)).ok_or("the piece is not held")?;
            let that_at = off(it.that.trim())?;
            let that_end = that_at + it.that.trim().len();
            let mut first = SmallText::<200>::new();
            if !razor {
                if p.black() { return Err("the eraser stands on black already"); }
                let _ = first.write_str("black for ");
                let _ = write_length(&mut first, p.len_ms);
                edits[0] = (that_at, that_end, first);
                count = 1;
                let _ = write!(said, "the eraser: [{}] is black for ", name);
                let _ = write_length(&mut said, p.len_ms);
                return Ok(());
            }
            let into = at - start;
            if into == 0 || into >= p.len_ms { return Err("the razor stands on an edge between pieces"); }
            // A name for the second piece: the stem and the first free number.
            let stem = match name.rsplit_once('-') { Some((a, b)) if !a.is_empty() && !b.is_empty() && b.bytes().all(|c| c.is_ascii_digit()) => a, _ => name };
            let mut fresh = SmallText::<32>::new();
            let mut n = 2;
            loop {
                fresh.clear();
                let _ = write!(fresh, "{}-{}", stem, n);
                if !f.intentions().iter().any(|i| i.name().eq_ignore_ascii_case(fresh.as_str())) { break; }
                n += 1;
                if n > 999 || fresh.as_str().len() > 32 { return Err("no free name for the second piece"); }
            }
            // The first piece keeps its place and is shorter; the second stands after the edge.
            let mut second = SmallText::<200>::new();
            if p.black() {
                let _ = first.write_str("black for ");
                let _ = second.write_str("black for ");
            } else {
                let _ = write!(first, "[{}] for ", p.material);
                let _ = write!(second, "[{}] for ", p.material);
            }
            let _ = write_length(&mut first, into);
            let _ = write_length(&mut second, p.len_ms - into);
            let mut there = SmallText::<96>::new();
            let _ = write!(there, "inside [{}]", p.turn);
            let reel = if p.black() { p.into } else { p.material };
            if !reel.is_empty() {
                let _ = there.write_str(", ");
                let _ = write_length(&mut there, p.into_ms + into);
                let _ = write!(there, " into [{}]", reel);
            }
            // After the piece's result line: the second piece, standing in the same turn.
            let r_at = off(it.result)?;
            let line_end = self.live_str()[r_at..].find('\n').map_or(self.live_len, |e| r_at + e);
            let mut block = SmallText::<200>::new();
            let _ = write!(block, "\n\nthere: {}\nthat: {}\nresult: [{}]", there.as_str(), second.as_str(), fresh.as_str());
            // In the turn, the second piece follows the first.
            let member = t.names().find(|m| m.eq_ignore_ascii_case(name)).ok_or("the turn does not name the piece")?;
            let m_end = off(member)? + member.len() + 1;
            let mut follow = SmallText::<200>::new();
            let _ = write!(follow, ", [{}]", fresh.as_str());
            let _ = write!(said, "the razor: an edge in [{}] at {} ms: [{}] then [{}]", name, at, name, fresh.as_str());
            edits[0] = (that_at, that_end, first);
            edits[1] = (line_end, line_end, block);
            edits[2] = (m_end, m_end, follow);
            count = 3;
            Ok(())
        })();
        let mut w = SmallText::<400>::new();
        if let Err(why) = result {
            self.banner.clear();
            let _ = write!(self.banner, "{}", why);
            let _ = write!(w, "transport: refused: {}\r\n", why);
            if self.witness { hands::send(w.as_str()); }
            return;
        }
        // From the back of the text to the front, so each edit's place still holds.
        let mut order = [0usize, 1, 2];
        order[..count].sort_unstable_by(|a, b| edits[*b].0.cmp(&edits[*a].0));
        let grown: usize = edits[..count].iter().map(|e| e.2.as_str().len()).sum::<usize>() + self.live_len;
        if grown > MAX_FIELD_BYTES {
            self.banner.set("the field would outgrow Mother's room");
            if self.witness { hands::send("transport: refused: the field would outgrow Mother's room\r\n"); }
            return;
        }
        for &e in &order[..count] {
            let (a, b) = (edits[e].0, edits[e].1);
            let new = edits[e].2.as_str().as_bytes();
            let mut tmp = [0u8; 200];
            tmp[..new.len()].copy_from_slice(new);
            let _ = self.splice(a, b, &tmp[..new.len()]);
        }
        let _ = write!(w, "transport: {}\r\n", said.as_str());
        if self.witness { hands::send(w.as_str()); }
        let (pos, tool) = (self.play.position_ms, self.hand_tool);
        self.live_kept = false;
        self.settle_and_witness(s, back, font);
        self.hand_tool = tool;
        if self.play_on {
            self.play.position_ms = pos.min(self.play.last_ms());
            let fr = self.play.frame_ms(self.play.position_ms);
            self.play_frame(fr);
        }
        self.banner.clear();
        let _ = write!(self.banner, "{} - F2 keeps the field", said.as_str());
    }

    /// A row of the list was pressed: the playhead stops and stands at the start of that clip.
    /// A clip the disk does not hold is not chosen; what was chosen stays.
    fn choose(&mut self, k: usize, file: &str) {
        let usable = self.disk_usable();
        let present = match self.disk.as_mut() { Some(d) if usable => matches!(store::find_entry(d, file), Ok(Some(_))), _ => false };
        let mut w = SmallText::<128>::new();
        if !present {
            let _ = write!(w, "transport: refused \"{}\": no such clip in the store\r\n", file);
            if self.witness { hands::send(w.as_str()); }
            return;
        }
        self.play_stop();
        self.chosen = k;
        self.play_clip.set(file);
        self.play.position_ms = 0;
        self.play_held = None;
        let _ = write!(w, "transport: chose \"{}\"\r\n", file);
        if self.witness { hands::send(w.as_str()); }
        self.play_frame(0);
    }

    fn play_witness(&self, what: &str) {
        if self.witness {
            let mut w = SmallText::<96>::new();
            let _ = write!(w, "transport: {} at {} ms\r\n", what, self.play.position_ms);
            hands::send(w.as_str());
        }
    }

    /// Play from where the playhead stands (from the start once it has reached the end).
    fn play_start(&mut self) {
        if !self.play_on || self.play.playing || self.play.frame_us == 0 { return; }
        if self.play.position_ms >= self.play.last_ms() { self.play.position_ms = 0; }
        self.play.playing = true;
        self.play_from = self.play.position_ms;
        self.play_started = hands::millis();
        self.play_witness("play");
    }

    fn play_stop(&mut self) {
        if !self.play.playing { return; }
        self.play.playing = false;
        self.play_witness("stop");
    }

    /// Advances a playing playhead by the wall clock; true when the screen should change.
    fn play_tick(&mut self) -> bool {
        if !self.play.playing { return false; }
        let now = hands::millis();
        let mut pos = self.play_from + now.saturating_sub(self.play_started);
        let end = pos >= self.play.last_ms();
        if end { pos = self.play.last_ms(); }
        self.play.position_ms = pos;
        let frame = self.play.frame_ms(pos);
        if frame != self.play_shown { self.play_frame(frame); }
        if end && self.play.playing { self.play.playing = false; self.play_witness("end"); }
        let redraw = end || now.saturating_sub(self.play_drawn) >= 50 || frame == self.play_shown;
        if redraw { self.play_drawn = now; }
        redraw
    }

    fn frame_cross(&mut self,url:&str) {
        // The browser and frame are mutually exclusive in this receive-buffer prototype.
        self.frame_body=(0,0);
        self.frame_error=Some("frame ship is unavailable");
        let result=(|| -> Result<(usize,usize), &'static str> {
            let u=http::parse(url).map_err(|_| "invalid frame URL")?;
            if u.https {return Err("frame gangway requires plain HTTP");}
            let net=self.net.as_mut().ok_or("frame needs a network")?;
            let start=hands::millis();
            while net.lease==Lease::Asking && hands::millis().saturating_sub(start)<12_000 {net.poll();core::hint::spin_loop();}
            let mut req=SmallText::<512>::new();
            write!(req,"GET {}{} HTTP/1.1\r\nHost: {}:{}\r\nAccept: image/bmp\r\nAccept-Encoding: identity\r\nConnection: close\r\n\r\n",if u.path.starts_with('?') {"/"} else {""},u.path,u.host,u.port).map_err(|_| "frame request exceeds budget")?;
            self.play_held=None;
            let got=net.fetch(u.host,u.port,req.as_str().as_bytes(),self.web_reply).map_err(|e| e.why())?;
            let body=crate::frame::body(&self.web_reply[..got.len],got.cut)?;
            let bmp=crate::frame::decode(&self.web_reply[body.0..body.1])?;
            if self.witness {
                let mut line=SmallText::<256>::new();
                let _=write!(line,"frame: received {}x{} BMP, {} bytes, CRC32 {:#010X}, {} ms\r\n",bmp.width,bmp.height,body.1-body.0,crate::png::crc32(bmp.bytes),got.ms);
                hands::send(line.as_str());
            }
            Ok(body)
        })();
        match result {
            Ok(body)=>{self.frame_body=body;self.frame_error=None;self.banner.set("Video frame received over HTTP - still frame only");}
            Err(reason)=>{
                self.frame_error=Some(reason);
                self.banner.clear();let _=write!(self.banner,"Frame border closed: {}",reason);
                if self.witness {hands::send("frame: refused: ");hands::send(reason);hands::send("\r\n");}
            }
        }
    }

    /// Load any saved per-door overrides (`door-<name>.cfg`) from the store.
    fn load_door_overrides(&mut self) {
        if !self.disk_usable() {
            return;
        }
        for k in 0..self.door_count {
            let mut entry_name = SmallText::<48>::new();
            let _ = write!(entry_name, "door-{}.cfg", self.doors[k].name.as_str());
            let mut buf = [0u8; 256];
            let n = {
                let Some(ref mut d) = self.disk else { return };
                let Ok(Some((_, e))) = store::find_entry(d, entry_name.as_str()) else { continue };
                let Ok(n) = store::read_bytes(d, &e, &mut buf) else { continue };
                n
            };
            let text = core::str::from_utf8(&buf[..n]).unwrap_or("");
            let mut lines = text.lines();
            let addr = lines.next().unwrap_or("").trim();
            let model = lines.next().unwrap_or("").trim();
            let key_name = lines.next().unwrap_or("").trim();
            let Ok(https) = crate::door::check_address(addr) else { continue };
            if crate::door::check_model(model).is_err() {
                continue;
            }
            if !key_name.is_empty() && !https {
                continue;
            }
            self.doors[k].address.set(addr);
            self.doors[k].model.set(model);
            self.doors[k].key.set(key_name);
            self.door_configured = true;
        }
    }

    /// The door the hand chose last time, kept in the store as `door.cfg`; else the first.
    fn load_door_choice(&mut self) -> usize {
        let mut chosen = 0;
        if self.disk_usable() {
            if let Some(ref mut d) = self.disk {
                if let Ok(Some((_, e))) = store::find_entry(d, "door.cfg") {
                    let mut buf = [0u8; 32];
                    if let Ok(n) = store::read_bytes(d, &e, &mut buf) {
                        let name = core::str::from_utf8(&buf[..n]).unwrap_or("").trim();
                        if let Some(k) = self.doors[..self.door_count].iter().position(|x| x.name.as_str().eq_ignore_ascii_case(name)) {
                            chosen = k;
                            self.door_configured = true;
                        }
                    }
                }
            }
        }
        chosen
    }

    /// The hand chooses a door: Mother asks through it until the hand chooses another.
    fn choose_door(&mut self, k: usize, keep: bool) {
        if self.door_count == 0 {
            return;
        }
        self.door_sel = k % self.door_count;
        self.key_wait = false;
        let d = &self.doors[self.door_sel];
        self.ai_addr.clear();
        let _ = write!(self.ai_addr, "[{}] {}", d.name.as_str(), d.model.as_str());
        self.banner.clear();
        let _ = write!(self.banner, "door [{}]: {} at {}", d.name.as_str(), d.model.as_str(), d.address.as_str());
        if self.door_count > 1 {
            let _ = self.banner.write_str("  (F6: next door)");
        }
        if self.witness {
            let mut line = SmallText::<256>::new();
            let _ = write!(line, "mother: door [{}] chosen: {}, the model {}{}\r\n", d.name.as_str(), d.address.as_str(), d.model.as_str(),
                if d.key.is_empty() { "" } else { ", opened with a key" });
            hands::send(line.as_str());
        }
        if keep && self.disk_usable() {
            self.door_configured = true;
            let mut name = SmallText::<32>::new();
            name.set(d.name.as_str());
            if let Some(ref mut disk) = self.disk {
                let b = name.as_str().as_bytes();
                let _ = store::put_stream(disk, "door.cfg", b.len() as u64, FLAG_CONFIG, |sink| sink.write(b));
            }
        }
    }

    /// The key door k opens with: from RAM if typed this time, else from the store.
    fn door_key(&mut self, k: usize) -> Option<SmallText<KEY_MAX>> {
        if !self.key_ram[k].is_empty() {
            let mut out = SmallText::new();
            out.set(self.key_ram[k].as_str());
            return Some(out);
        }
        if !self.disk_usable() {
            return None;
        }
        let mut entry = SmallText::<32>::new();
        let _ = write!(entry, "key-{}", self.doors[k].key.as_str());
        let d = self.disk.as_mut()?;
        let (_, e) = store::find_entry(d, entry.as_str()).ok()??;
        let mut buf = [0u8; KEY_MAX];
        let n = store::read_bytes(d, &e, &mut buf).ok()?;
        let found = core::str::from_utf8(&buf[..n]).ok()?.trim();
        if found.is_empty() {
            return None;
        }
        let mut out = SmallText::new();
        out.set(found);
        Some(out)
    }

    /// The hand typed the chosen door's key: keep it in the store, then ask what waited.
    fn take_key(&mut self, s: &Screen, back: &mut [u32], font: &[u8; 4096]) {
        let mut typed = SmallText::<KEY_MAX>::new();
        typed.set(self.prompt.as_str().trim());
        self.prompt.clear();
        self.key_wait = false;
        let k = self.door_sel;
        if typed.is_empty() || !typed.as_str().bytes().all(|b| (33..=126).contains(&b)) {
            self.pending_ask.clear();
            self.banner.set("a key is printable characters without spaces; nothing kept, nothing asked");
            return;
        }
        let mut entry = SmallText::<32>::new();
        let _ = write!(entry, "key-{}", self.doors[k].key.as_str());
        let mut kept = false;
        if self.disk_usable() {
            if let Some(ref mut d) = self.disk {
                let b = typed.as_str().as_bytes();
                kept = store::put_stream(d, entry.as_str(), b.len() as u64, FLAG_CONFIG, |sink| sink.write(b)).is_ok();
            }
        }
        if !kept {
            self.key_ram[k].set(typed.as_str());
        }
        if self.witness {
            let mut line = SmallText::<160>::new();
            let _ = write!(line, "mother: the key \"{}\" {} ({} characters, never shown)\r\n", self.doors[k].key.as_str(),
                if kept { "kept in the store" } else { "held in RAM only: the store is not usable" }, typed.as_str().len());
            hands::send(line.as_str());
        }
        let mut ask = SmallText::<160>::new();
        ask.set(self.pending_ask.as_str());
        self.pending_ask.clear();
        if !ask.is_empty() {
            self.ask_ai(ask.as_str(), s, back, font);
        }
    }

    /// Begin in-app setup for the currently chosen door (address, model, optional key).
    fn begin_door_edit(&mut self) {
        if self.door_count == 0 {
            self.banner.set("no doors in this field");
            return;
        }
        let k = self.door_sel;
        self.key_wait = false;
        self.pending_ask.clear();
        self.chat.focused = false;
        self.prompt.clear();
        self.door_draft_addr.clear();
        self.door_draft_model.clear();
        self.door_edit = DoorEdit::Address;
        self.banner.clear();
        let _ = write!(
            self.banner,
            "door [{}] address (Enter keeps {}, Esc cancels)",
            self.doors[k].name.as_str(),
            self.doors[k].address.as_str()
        );
    }

    /// Advance the in-app door setup flow when the hand presses Enter.
    fn step_door_edit(&mut self) {
        let k = self.door_sel;
        let mut typed = SmallText::<160>::new();
        typed.set(self.prompt.as_str().trim());
        self.prompt.clear();

        match self.door_edit {
            DoorEdit::Off => {}
            DoorEdit::Address => {
                let mut candidate = SmallText::<96>::new();
                if typed.is_empty() {
                    candidate.set(self.doors[k].address.as_str());
                } else {
                    candidate.set(typed.as_str());
                }
                if let Err(reason) = crate::door::check_address(candidate.as_str()) {
                    self.banner.clear();
                    let _ = write!(self.banner, "{} (Esc cancels)", reason);
                    return;
                }
                self.door_draft_addr.set(candidate.as_str());
                self.door_edit = DoorEdit::Model;
                self.banner.clear();
                let _ = write!(
                    self.banner,
                    "door [{}] model (Enter keeps {}, Esc cancels)",
                    self.doors[k].name.as_str(),
                    self.doors[k].model.as_str()
                );
            }
            DoorEdit::Model => {
                let mut candidate = SmallText::<64>::new();
                if typed.is_empty() {
                    candidate.set(self.doors[k].model.as_str());
                } else {
                    candidate.set(typed.as_str());
                }
                if let Err(reason) = crate::door::check_model(candidate.as_str()) {
                    self.banner.clear();
                    let _ = write!(self.banner, "{} (Esc cancels)", reason);
                    return;
                }
                self.door_draft_model.set(candidate.as_str());
                let is_https = crate::door::check_address(self.door_draft_addr.as_str()).unwrap_or(false);
                if !is_https {
                    // Keys never cross http:// in the clear; save immediately without a key.
                    self.key_ram[k].clear();
                    self.finish_door_edit("");
                    return;
                }
                let has_key = !self.doors[k].key.is_empty() && self.door_key(k).is_some();
                self.door_edit = DoorEdit::Key;
                self.banner.clear();
                if has_key {
                    let _ = write!(
                        self.banner,
                        "door [{}] key (Enter keeps saved key, \"-\" clears, Esc cancels)",
                        self.doors[k].name.as_str()
                    );
                } else {
                    let _ = write!(
                        self.banner,
                        "door [{}] key (Enter = no key, Esc cancels)",
                        self.doors[k].name.as_str()
                    );
                }
            }
            DoorEdit::Key => {
                let mut key_name = SmallText::<32>::new();
                if typed.is_empty() {
                    key_name.set(self.doors[k].key.as_str());
                } else if typed.as_str() == "-" {
                    self.key_ram[k].clear();
                } else {
                    if !typed.as_str().bytes().all(|b| (33..=126).contains(&b)) {
                        self.banner.set("a key is printable characters without spaces (Esc cancels)");
                        return;
                    }
                    if self.doors[k].key.is_empty() {
                        key_name.set(self.doors[k].name.as_str());
                    } else {
                        key_name.set(self.doors[k].key.as_str());
                    }
                    let mut entry = SmallText::<40>::new();
                    let _ = write!(entry, "key-{}", key_name.as_str());
                    let mut kept = false;
                    if self.disk_usable() {
                        if let Some(ref mut d) = self.disk {
                            let b = typed.as_str().as_bytes();
                            kept = store::put_stream(d, entry.as_str(), b.len() as u64, FLAG_CONFIG, |sink| sink.write(b)).is_ok();
                        }
                    }
                    if kept {
                        self.key_ram[k].clear();
                    } else {
                        self.key_ram[k].set(typed.as_str());
                    }
                    if self.witness {
                        let mut line = SmallText::<160>::new();
                        let _ = write!(
                            line,
                            "mother: the key \"{}\" {} ({} characters, never shown)\r\n",
                            key_name.as_str(),
                            if kept { "kept in the store" } else { "held in RAM only: the store is not usable" },
                            typed.as_str().len()
                        );
                        hands::send(line.as_str());
                    }
                }
                self.finish_door_edit(key_name.as_str());
            }
        }
    }

    /// Commit the drafted address, model, and key name to the chosen door and the store.
    fn finish_door_edit(&mut self, key_name: &str) {
        let k = self.door_sel;
        self.doors[k].address.set(self.door_draft_addr.as_str());
        self.doors[k].model.set(self.door_draft_model.as_str());
        self.doors[k].key.set(key_name);
        self.door_edit = DoorEdit::Off;
        self.door_configured = true;

        if self.disk_usable() {
            let mut entry_name = SmallText::<48>::new();
            let _ = write!(entry_name, "door-{}.cfg", self.doors[k].name.as_str());
            let mut payload = SmallText::<224>::new();
            let _ = write!(
                payload,
                "{}\n{}\n{}\n",
                self.doors[k].address.as_str(),
                self.doors[k].model.as_str(),
                self.doors[k].key.as_str()
            );
            if let Some(ref mut d) = self.disk {
                let b = payload.as_str().as_bytes();
                let _ = store::put_stream(d, entry_name.as_str(), b.len() as u64, FLAG_CONFIG, |sink| sink.write(b));
            }
        }
        if self.witness {
            let mut line = SmallText::<256>::new();
            let _ = write!(
                line,
                "mother: door [{}] saved: {}, the model {}{}\r\n",
                self.doors[k].name.as_str(),
                self.doors[k].address.as_str(),
                self.doors[k].model.as_str(),
                if self.doors[k].key.is_empty() { "" } else { ", opened with a key" }
            );
            hands::send(line.as_str());
        }
        self.choose_door(k, true);
    }

    /// Build Mother's AI instructions dynamically from what she actually holds right now:
    /// her field, host, machine offers, reader vocabulary, shelf, and installed definitions.
    fn build_ai_prompt(&self) -> SmallText<AI_PROMPT_MAX> {
        let mut p = SmallText::<AI_PROMPT_MAX>::new();
        let host = crate::field::host();
        let desktop = matches!(host, crate::field::Host::Desktop);
        let offers = self.offers_header();

        let _ = write!(
            p,
            "You answer for Trio Mother (field \"{}\", host {}, offers: {}).\n\
There are no apps: compose what the user asks for from what Mother holds below.\n\
Two honest modes:\n\
1) When the ask can be composed from what Mother holds below, output ONLY raw Trio field text starting with 'field: <one_word_name>' (no markdown, no fences, no prose). Every intention is three lines (there:, that:, result:) separated by a blank line.\n\
2) When the user chats, asks a question, or asks for something Mother does not hold below, NEVER fake it as colored rectangles — reply in 2 to 4 short plain-English sentences saying honestly what is not held yet and what can be composed instead.\n",
            self.mother_field_name.as_str(),
            host.name(),
            if offers.is_empty() { "none" } else { offers.as_str() },
        );

        if self.machine.canvas {
            let _ = p.write_str(
                "\nCanvas shapes (coords 0..100, x then y; 4 to 10 shapes back to front):\n\
First shape: there: the canvas, beneath all / that: a rounded tile of <ink>, from 2,2 to 98,98 / result: the sky\n\
Subsequent shapes (there: the canvas):\n\
- a rounded tile of <ink>, from <x1>,<y1> to <x2>,<y2>\n\
- a rounded bar of <ink>, from <x1>,<y1> to <x2>,<y2>\n\
- a disc of <ink> at <cx>,<cy>, spanning <diameter>\n\
- a wedge of <ink>, at <x1>,<y1> and <x2>,<y2> and <x3>,<y3>\n\
Allowed <ink> ONLY: midnight, purple, gold, teal, coral, pink, blue, white, black, gray, green, yellow, red. Keep x2 > x1, y2 > y1, inside 0..100.\n",
            );
        }

        if self.machine.clock && self.machine.canvas {
            let _ = p.write_str(
                "\nClock & bounded text (each item its own triad, results use [names]):\n\
- there: the clock -> that: the hour of day | the minute of hour | the second of minute\n\
- there: the field itself -> that: text of [name], padded to 2 digits | text joining [hh] \":\" [mm] \":\" [ss]\n\
- there: pixels, at <x>,<y>, size <1..8> -> that: [name], in <ink>\n\
\nCalendar (Days, runs offline from the clock; omit 'Sunday first' for Monday-first):\n\
field: calendar\n\
there: above the month, at the left / that: a hand-hold returning to today, and hand-holds stepping the months / result: the returning\n\
there: beside the returning / that: the month's name, large / result: [heading]\n\
there: inside [heading], after the name / that: the year, glowing / result: [year]\n\
there: inside [heading], beneath the name / that: today, written plainly / result: [today-line]\n\
there: the wide remain of the workspace / that: the month, weeks as rows, Sunday first, days ruled by faint lines, today wearing its badge / result: the month\n",
            );
        }

        if self.disk_usable() {
            let _ = p.write_str(
                "\nComposing two saved fields side by side:\n\
field: desk\n\
there: the left half / that: the field <left_name> / result: the left view\n\
there: the right half / that: the field <right_name> / result: the right view\n",
            );
            if self.shelf_count > 0 {
                let _ = p.write_str("Saved fields currently on Mother's shelf:");
                for i in 0..self.shelf_count {
                    let _ = write!(p, " {}", self.shelf[i].name_str());
                }
                let _ = p.write_str("\n");
            }
        }

        if self.machine.network {
            let proto = if desktop { "http:// or https://" } else { "plain http://" };
            let _ = write!(
                p,
                "\nWeb browser (NEVER fake with shapes; replace URL with {}):\n\
field: browser\n\
there: above the page, at the left / that: hand-holds stepping back and forward through visited pages, and reloading [crossing] / result: [trail]\n\
there: above the page, beside [trail] / that: an address bar open to the hand, starting at http://example.com / result: [address]\n\
there: the border — the network door / that: an HTTP crossing for [address], carrying back status, final address, content type, and document / result: [crossing]\n\
there: outside — the remote host at [address] / that: the server answering beyond our machine / result: the remote\n\
there: the wide remain of the workspace / that: the document of [crossing], laid out as headings, paragraphs, lists, and links, scrollable / result: [page]\n\
there: each link inside [page] / that: open to the hand — a tap names its target as [address] / result: [follow]\n\
there: beneath [page] / that: an honest report of [crossing] and every page feature this substrate cannot yet hold / result: [confession]\n",
                proto
            );
        }

        if !self.definitions.as_str().is_empty() {
            let defs = field::read(self.definitions.as_str(), self.machine);
            if defs.count > 0 {
                let _ = p.write_str("\nDefinitions currently held by Mother (reference as [mother.<name>]):\n");
                for it in defs.intentions() {
                    let r = it.result.trim();
                    let name = r
                        .strip_prefix('[')
                        .and_then(|s| s.split(']').next())
                        .unwrap_or(r);
                    let _ = write!(p, "- [mother.{}]: {}\n", name, it.that.trim());
                }
            }
        }

        if self.live_len > 0 {
            let live = field::read(self.live_str(), self.machine);
            if !live.name.is_empty() {
                let _ = write!(p, "\nCurrently open on stage: field \"{}\".\n", live.name);
            }
        }

        p
    }

    /// Create a Teach Mother lesson folder for `topic` (or the last ask if empty).
    fn teach_mother(&mut self, topic: &str) {
        let mut t = SmallText::<120>::new();
        let trimmed = topic.trim();
        if !trimmed.is_empty() {
            t.set(trimmed);
        } else if !self.last_ask.is_empty() {
            t.set(self.last_ask.as_str());
        } else {
            self.banner.set("type /teach <what to teach Mother>, or ask first then press F9");
            return;
        }
        let prompt_snap = self.build_ai_prompt();
        let live = if self.live_len > 0 { self.live_str() } else { "" };
        let mut path_buf = [0u8; 256];
        match hands::create_lesson(t.as_str(), prompt_snap.as_str(), live, self.definitions.as_str(), &mut path_buf) {
            Ok(n) => {
                let path = core::str::from_utf8(&path_buf[..n]).unwrap_or("");
                self.lesson_dir.set(path);
                self.lesson_topic.set(t.as_str());
                self.banner.clear();
                let _ = write!(self.banner, "lesson ready: {} (type /pr to submit)", path);
                if self.witness {
                    let mut line = SmallText::<384>::new();
                    let _ = write!(line, "mother: lesson created: {} (topic: {})\r\n", path, t.as_str());
                    hands::send(line.as_str());
                }
            }
            Err(reason) => {
                self.banner.clear();
                let _ = write!(self.banner, "teach refused: {}", reason);
                if self.witness {
                    let mut line = SmallText::<160>::new();
                    let _ = write!(line, "mother: teach refused: {}\r\n", reason);
                    hands::send(line.as_str());
                }
            }
        }
    }

    /// Open a pre-filled GitHub Pull Request handoff for the active Teach Mother lesson.
    fn open_lesson_pr(&mut self) {
        if self.lesson_dir.is_empty() {
            self.banner.set("no active lesson yet — use /teach <topic> or F9 first");
            return;
        }
        let mut url_buf = [0u8; 4096];
        match hands::open_lesson_pr(self.lesson_dir.as_str(), self.lesson_topic.as_str(), &mut url_buf) {
            Ok(n) => {
                let url = core::str::from_utf8(&url_buf[..n]).unwrap_or("");
                self.banner.clear();
                let _ = write!(self.banner, "GitHub PR handoff opened for \"{}\"", self.lesson_topic.as_str());
                if self.witness {
                    hands::send("mother: pr handoff: ");
                    hands::send(url);
                    hands::send("\r\n");
                }
            }
            Err(reason) => {
                self.banner.clear();
                let _ = write!(self.banner, "PR handoff refused: {}", reason);
                if self.witness {
                    let mut line = SmallText::<160>::new();
                    let _ = write!(line, "mother: pr handoff refused: {}\r\n", reason);
                    hands::send(line.as_str());
                }
            }
        }
    }

    fn ask_ai(&mut self, prompt_text: &str, s: &Screen, back: &mut [u32], font: &[u8; 4096]) {
        self.last_ask.set(prompt_text.trim());
        let door = self.door_count > 0;
        let mut addr_copy = SmallText::<96>::new();
        let mut model = SmallText::<64>::new();
        let mut key = SmallText::<KEY_MAX>::new();
        let mut keyed = false;
        if door {
            let k = self.door_sel;
            addr_copy.set(self.doors[k].address.as_str());
            model.set(self.doors[k].model.as_str());
            if !self.doors[k].key.is_empty() {
                match self.door_key(k) {
                    Some(found) => {
                        key.set(found.as_str());
                        keyed = true;
                    }
                    None => {
                        self.key_wait = true;
                        self.pending_ask.set(prompt_text);
                        self.banner.clear();
                        let _ = write!(self.banner, "door [{}] needs the key \"{}\": type it, Enter keeps it in the store, Esc: not now",
                            self.doors[k].name.as_str(), self.doors[k].key.as_str());
                        if self.witness {
                            let mut line = SmallText::<160>::new();
                            let _ = write!(line, "mother: the door [{}] waits for the key \"{}\"\r\n", self.doors[k].name.as_str(), self.doors[k].key.as_str());
                            hands::send(line.as_str());
                        }
                        return;
                    }
                }
            }
        } else {
            addr_copy.set(self.ai_addr.as_str());
        }
        let door_url = if door { http::parse(addr_copy.as_str()).ok() } else { None };
        let (host, port, tls, is_openai_v1) = match door_url {
            Some(u) => (u.host, u.port, u.https, true),
            None => {
                let Some((host, port, v1)) = http::parse_ai_endpoint(addr_copy.as_str()) else {
                    self.banner.set("ai address is invalid (use /ai host:port or /ai host:port/v1)");
                    return;
                };
                (host, port, false, v1)
            }
        };
        if self.witness {
            let mut line = SmallText::<256>::new();
            match door_url {
                Some(u) => {
                    let _ = write!(line, "mother: ask \"{}\" -> door [{}] {}://{}:{}{}/chat/completions (the model {})\r\n", prompt_text,
                        self.doors[self.door_sel].name.as_str(), if tls { "https" } else { "http" }, host, port, u.path.trim_end_matches('/'), model.as_str());
                }
                None => {
                    let mode = if is_openai_v1 { "/v1/chat/completions" } else { "/field" };
                    let _ = write!(line, "mother: ask \"{}\" -> {}:{}{}\r\n", prompt_text, host, port, mode);
                }
            }
            hands::send(line.as_str());
        }
        self.banner.clear();
        if door {
            let _ = write!(self.banner, "asking [{}]...", self.doors[self.door_sel].name.as_str());
        } else if is_openai_v1 {
            let _ = write!(self.banner, "asking {}:{}/v1...", host, port);
        } else {
            let _ = write!(self.banner, "asking {}:{}...", host, port);
        }
        self.draw(s, back, font);

        let sys_prompt = self.build_ai_prompt();
        let req_len = if let Some(u) = door_url {
            let mut hist = [("", ""); 4];
            let hn = self.chat.recent_wire_history(&mut hist);
            http::door_chat_request(
                &u,
                model.as_str(),
                if keyed { Some(key.as_str()) } else { None },
                crate::field::host().name(),
                sys_prompt.as_str(),
                &hist[..hn],
                prompt_text,
                &mut self.req_buf,
            )
        } else if is_openai_v1 {
            let mut hist = [("", ""); 4];
            let hn = self.chat.recent_wire_history(&mut hist);
            http::openai_chat_request_with_history(
                host,
                port,
                sys_prompt.as_str(),
                &hist[..hn],
                prompt_text,
                &mut self.req_buf,
            )
        } else {
            let offers = self.offers_header();
            http::post_request(host, port, "/field", offers.as_str(), prompt_text, &mut self.req_buf)
        };
        self.chat.push(Role::User, prompt_text);

        let Some(ref mut net) = self.net else {
            self.banner.set("ai border closed: no Intel e1000 network card");
            if self.witness {
                hands::send("mother: ai border closed [no-network]\r\n");
            }
            return;
        };

        // Wait briefly for DHCP lease if the prompt arrived right after boot.
        if net.lease == Lease::Asking {
            let start = hands::millis();
            while net.lease == Lease::Asking && hands::millis().saturating_sub(start) < 12_000 {
                if let Some(lease) = net.poll() {
                    if self.witness {
                        let mut line = SmallText::<160>::new();
                        let _ = write!(line, "wire: {}\r\n", lease);
                        hands::send(line.as_str());
                    }
                }
                core::hint::spin_loop();
            }
        }

        let got = match net.cross(host, port, tls, &self.req_buf[..req_len], &mut self.reply_buf) {
            Ok(g) => g,
            Err(closed) => {
                self.banner.clear();
                let _ = write!(self.banner, "ai border closed [{}]: {}", closed.tag(), closed.why());
                if self.witness {
                    let mut line = SmallText::<200>::new();
                    let _ = write!(line, "mother: ai border closed [{}]: {}\r\n", closed.tag(), closed.why());
                    hands::send(line.as_str());
                }
                return;
            }
        };

        let Some(resp) = http::read(&mut self.reply_buf, got.len) else {
            self.banner.set("ai reply was not valid HTTP");
            if self.witness {
                hands::send("mother: ai error: invalid HTTP reply\r\n");
            }
            return;
        };
        if resp.status != 200 {
            self.banner.clear();
            let _ = write!(self.banner, "ai replied HTTP {} (not settled)", resp.status);
            if self.witness {
                let mut line = SmallText::<128>::new();
                let _ = write!(line, "mother: ai error: HTTP {}\r\n", resp.status);
                hands::send(line.as_str());
            }
            return;
        }
        let body = &self.reply_buf[resp.body.0..resp.body.1];
        let mut tmp = [0u8; MAX_FIELD_BYTES];
        let extracted_len = if is_openai_v1 {
            match http::extract_openai_content(body, &mut tmp) {
                Some(n) => n,
                None => {
                    self.banner.set("ai JSON reply missing choices[0].message.content — refused");
                    if self.witness {
                        hands::send("mother: ai error: invalid OpenAI JSON reply\r\n");
                    }
                    return;
                }
            }
        } else {
            if body.is_empty() || body.len() > MAX_FIELD_BYTES {
                self.banner.set("ai reply empty or over 8 KB cap — refused");
                if self.witness {
                    hands::send("mother: ai error: body empty or > 8 KB\r\n");
                }
                return;
            }
            tmp[..body.len()].copy_from_slice(body);
            body.len()
        };
        let Ok(reply_str) = core::str::from_utf8(&tmp[..extracted_len]) else {
            self.banner.set("ai reply was not valid UTF-8 — refused");
            if self.witness {
                hands::send("mother: ai error: non-UTF-8 body\r\n");
            }
            return;
        };

        let field_src = match chat::classify_reply(reply_str) {
            ReplyKind::Prose(prose) => {
                let was_open = self.chat.open;
                self.chat.push(Role::Assistant, prose);
                self.chat.open = true;
                self.chat.focused = false;
                if !was_open {
                    self.reflow_web(s);
                }
                self.banner.clear();
                let _ = write!(
                    self.banner,
                    "ai replied in chat ({} B in {} ms) — F4 toggle dock",
                    prose.len(),
                    got.ms
                );
                if self.witness {
                    let mut line = SmallText::<240>::new();
                    let preview_len = prose.len().min(140);
                    let mut cut = preview_len;
                    while cut > 0 && !prose.is_char_boundary(cut) {
                        cut -= 1;
                    }
                    let _ = write!(line, "mother: chat prose (dock open): {}\r\n", &prose[..cut]);
                    hands::send(line.as_str());
                }
                return;
            }
            ReplyKind::Both { prose, field } => {
                self.chat.push(Role::Assistant, prose);
                self.chat.open = true;
                field
            }
            ReplyKind::Field(field) => field,
        };

        let fb = field_src.as_bytes();
        self.live_buf[..fb.len()].copy_from_slice(fb);
        self.live_len = fb.len();
        self.live_kept = false;
        self.live_saved_name.clear();
        self.shelf_mode = false;
        self.banner.clear();
        let _ = write!(
            self.banner,
            "settled in RAM ({} B in {} ms) — F2 to keep on ide0, Esc to toss",
            fb.len(),
            got.ms
        );
        {
            let m = Machine { disk: self.disk_usable(), ..self.machine };
            let f = field::read(self.live_str(), m);
            let mut note = SmallText::<128>::new();
            let nm = if f.name.is_empty() { "unnamed" } else { f.name };
            let _ = write!(note, "settled \"{}\" ({} of {} held)", nm, f.held(), f.holdable());
            self.chat.push(Role::System, note.as_str());
        }
        self.settle_and_witness(s, back, font);
    }

    fn keep_live(&mut self, s: &Screen, back: &mut [u32]) {
        if self.live_len == 0 {
            self.banner.set("nothing live in RAM to keep");
            return;
        }
        if !self.disk_usable() {
            let why = match self.disk_health {
                DiskHealth::None(w) | DiskHealth::Foreign(w) => w,
                _ => "no usable disk on ide0",
            };
            self.banner.clear();
            let _ = write!(self.banner, "cannot keep: {}", why);
            if self.witness {
                let mut line = SmallText::<160>::new();
                let _ = write!(line, "mother: keep refused ({})\r\n", why);
                hands::send(line.as_str());
            }
            return;
        }

        let m = Machine { disk: true, ..self.machine };
        let (entry_name, png_name, should_keep_png) = {
            let f = field::read(self.live_str(), m);
            let base = if f.name.is_empty() { "field" } else { f.name };
            let mut ename = SmallText::<32>::new();
            let mut pname = SmallText::<32>::new();
            for b in base.bytes().take(26) {
                let c = if b.is_ascii_alphanumeric() || b == b'-' || b == b'_' { b as char } else { '_' };
                let _ = ename.write_char(c);
                let _ = pname.write_char(c);
            }
            let _ = ename.write_str(".trio");
            let _ = pname.write_str(".png");
            let keep_png = f.holds(|n| n == Noun::Store).is_some() && f.held() == f.holdable();
            (ename, pname, keep_png)
        };

        let data_len = self.live_len;
        let payload_copy_slice = &self.live_buf[..data_len];
        let Some(ref mut d) = self.disk else {
            return;
        };

        match store::put_stream(d, entry_name.as_str(), data_len as u64, FLAG_FIELD, |sink| {
            sink.write(payload_copy_slice)
        }) {
            Ok(kept) => {
                self.disk_health = DiskHealth::Ready;
                self.live_kept = true;
                self.live_saved_name.set(entry_name.as_str());
                self.banner.clear();
                let _ = write!(
                    self.banner,
                    "kept {} ({} B at LBA {}, CRC32 {:#010X}, verified)",
                    entry_name.as_str(),
                    kept.byte_len,
                    kept.start_lba,
                    kept.crc32
                );
                if self.witness {
                    let mut line = SmallText::<256>::new();
                    let _ = write!(
                        line,
                        "mother: kept {} ({} bytes at LBA {}, CRC32 {:#010X}, gen {}, verified)\r\n",
                        entry_name.as_str(),
                        kept.byte_len,
                        kept.start_lba,
                        kept.crc32,
                        kept.generation
                    );
                    hands::send(line.as_str());
                }

                if should_keep_png {
                    const KEEP_SIDE: usize = 256;
                    if let Some(mut surf) = Surface::new(back, KEEP_SIDE, KEEP_SIDE, s.shift) {
                        let live_txt = core::str::from_utf8(&self.live_buf[..data_len]).unwrap_or("");
                        let f = field::read(live_txt, m);
                        let ground = surf.rgb(0, 0, 0);
                        surf.fill(ground);
                        surf.paint_field(&f, 0, 0, KEEP_SIDE);
                        let expected = png::rgb24_len(KEEP_SIDE, KEEP_SIDE) as u64;
                        let px = surf.pixels();
                        if let Ok(pk) = store::put_stream(d, png_name.as_str(), expected, FLAG_PNG, |sink| {
                            png::encode_rgb24(KEEP_SIDE, KEEP_SIDE, px, s.shift, sink)
                        }) {
                            if self.witness {
                                let mut line = SmallText::<256>::new();
                                let _ = write!(
                                    line,
                                    "mother: kept {} ({} bytes at LBA {}, CRC32 {:#010X}, gen {}, verified)\r\n",
                                    png_name.as_str(),
                                    pk.byte_len,
                                    pk.start_lba,
                                    pk.crc32,
                                    pk.generation
                                );
                                hands::send(line.as_str());
                            }
                        }
                    }
                }
                self.refresh_shelf();
            }
            Err(e) => {
                self.banner.clear();
                let _ = write!(self.banner, "keep failed: {}", e.reason());
                if self.witness {
                    let mut line = SmallText::<160>::new();
                    let _ = write!(line, "mother: keep failed ({})\r\n", e.reason());
                    hands::send(line.as_str());
                }
            }
        }
    }

    fn toss_live(&mut self) {
        self.frame_body=(0,0);
        self.frame_from_ship=false;
        self.ship_frame_len=0;
        self.frame_error=Some("frame has not crossed the border");
        if self.live_len == 0 {
            return;
        }
        let mut old_name = SmallText::<32>::new();
        {
            let f = field::read(self.live_str(), self.machine);
            old_name.set(if f.name.is_empty() { "unnamed" } else { f.name });
        }
        self.live_len = 0;
        self.live_kept = false;
        self.live_saved_name.clear();
        self.child_left.clear();
        self.child_right.clear();
        self.focus_right = false;
        self.web.reset();
        self.web_body = (0, 0);
        self.doc.lines = 0;
        self.doc.link_count = 0;
        self.days = None;
        self.days_focused = false;
        self.days_date_err = false;
        self.banner.clear();
        let _ = write!(self.banner, "tossed \"{}\" from RAM (disk untouched)", old_name.as_str());
        if self.witness {
            let mut line = SmallText::<160>::new();
            let _ = write!(line, "mother: tossed \"{}\"\r\n", old_name.as_str());
            hands::send(line.as_str());
        }
    }

    fn open_shelf(&mut self) {
        self.refresh_shelf();
        self.shelf_mode = true;
        self.days_focused = false;
        self.banner.clear();
        let _ = write!(self.banner, "shelf on ide0: {} saved field(s) — Enter open, Del toss, Esc back", self.shelf_count);
        if self.witness {
            let mut line = SmallText::<256>::new();
            let _ = write!(line, "mother: shelf ({} fields):", self.shelf_count);
            for i in 0..self.shelf_count {
                let _ = write!(line, " {}", self.shelf[i].name_str());
            }
            let _ = line.write_str("\r\n");
            hands::send(line.as_str());
        }
    }

    fn load_selected_shelf(&mut self, s: &Screen, back: &mut [u32], font: &[u8; 4096]) {
        if self.shelf_count == 0 || self.shelf_sel >= self.shelf_count {
            return;
        }
        let entry = self.shelf[self.shelf_sel];
        let mut name = SmallText::<32>::new();
        name.set(entry.name_str());
        let Some(ref mut d) = self.disk else {
            return;
        };
        match store::read_bytes(d, &entry, &mut self.live_buf) {
            Ok(n) => {
                if core::str::from_utf8(&self.live_buf[..n]).is_err() {
                    self.banner.set("stored field is not valid UTF-8 — refused");
                    return;
                }
                self.live_len = n;
                self.live_kept = true;
                self.live_saved_name.set(name.as_str());
                self.shelf_mode = false;
                self.banner.clear();
                let _ = write!(self.banner, "loaded {} ({} B, CRC32 verified)", name.as_str(), n);
                if self.witness {
                    let mut line = SmallText::<200>::new();
                    let _ = write!(
                        line,
                        "mother: loaded {} ({} bytes, CRC32 {:#010X}, verified)\r\n",
                        name.as_str(),
                        n,
                        entry.crc32
                    );
                    hands::send(line.as_str());
                }
                self.settle_and_witness(s, back, font);
            }
            Err(e) => {
                self.banner.clear();
                let _ = write!(self.banner, "stored field refused: {}", e.reason());
                if self.witness {
                    let mut line = SmallText::<160>::new();
                    let _ = write!(line, "mother: load failed {} ({})\r\n", name.as_str(), e.reason());
                    hands::send(line.as_str());
                }
            }
        }
    }

    fn delete_named(&mut self, name: &str) {
        let Some(ref mut d) = self.disk else {
            self.banner.set("no disk on ide0");
            return;
        };
        match store::remove_entry(d, name) {
            Ok(true) => {
                if self.live_saved_name.as_str() == name {
                    self.live_kept = false;
                    self.live_saved_name.clear();
                }
                self.refresh_shelf();
                self.banner.clear();
                let _ = write!(self.banner, "deleted {} from ide0 ({} left)", name, self.shelf_count);
                if self.witness {
                    let mut line = SmallText::<160>::new();
                    let _ = write!(line, "mother: deleted {}\r\n", name);
                    hands::send(line.as_str());
                }
            }
            Ok(false) => {
                self.banner.clear();
                let _ = write!(self.banner, "not found on shelf: {}", name);
            }
            Err(e) => {
                self.banner.clear();
                let _ = write!(self.banner, "delete failed: {}", e.reason());
            }
        }
    }

    fn toggle_focus(&mut self, to_right: bool) {
        self.focus_right = to_right;
        let side = if self.focus_right { "right half" } else { "left half" };
        self.banner.clear();
        let _ = write!(self.banner, "focus switched to {} (Tab or click)", side);
        if self.witness {
            let mut line = SmallText::<96>::new();
            let _ = write!(line, "mother: focus -> {}\r\n", side);
            hands::send(line.as_str());
        }
    }

    fn handle_click(&mut self, x: usize, y: usize, s: &Screen, back: &mut [u32], font: &[u8; 4096]) {
        if self.witness {
            let mut line = SmallText::<96>::new();
            let _ = write!(line, "mother: click ({}, {})\r\n", x, y);
            hands::send(line.as_str());
        }
        if (self.play_on || self.list_on) && !self.shelf_mode && y >= STAGE_TOP {
            let f = field::read(self.live_str(), self.machine);
            let mut file = SmallText::<32>::new();
            let row = crate::transport::row_hit(&f, self.stage_area.get(), x, y);
            if let Some(k) = row {
                let member = crate::transport::list_of(&f).and_then(|l| l.names().nth(k));
                file.set(member.and_then(|m| crate::transport::member_file(&f, m)).unwrap_or(""));
            }
            // The hand over the pieces, holding a razor or an eraser.
            let on_turn = if self.turn_on { crate::film::turn_hit(&f, self.stage_area.get(), x, y) } else { None };
            let razor = crate::film::tools(&f).nth(self.hand_tool).or_else(|| crate::film::tools(&f).next()).map(|t| t.razor);
            match crate::transport::hit(&f, self.stage_area.get(), x, y) {
                Some(crate::transport::Action::Play) => { self.play_start(); return; }
                Some(crate::transport::Action::Stop) => { self.play_stop(); return; }
                Some(crate::transport::Action::PlayAndStop) => {
                    if self.play.playing { self.play_stop(); } else { self.play_start(); }
                    return;
                }
                None => {}
            }
            if let (Some(at), Some(razor)) = (on_turn, razor) {
                self.play_stop();
                // The razor leaves its edge where a frame of the film begins.
                let at = if razor { self.play.frame_ms(at) } else { at };
                self.turn_edit(at, razor, s, back, font);
                return;
            }
            if let Some(k) = row { self.choose(k, file.as_str()); return; }
        }
        let w = s.width;
        // 1. Top bar clickable buttons (matching exact draw() positions)
        if y < BAR_H {
            if self.shelf_mode {
                // "[Enter] [Del] [Esc]" -> right-aligned with 10 px margin (19 chars = 152 px)
                let start = w.saturating_sub(152 + 10);
                if x >= start && x < start + 56 {
                    self.load_selected_shelf(s, back, font);
                } else if x >= start + 64 && x < start + 104 {
                    if self.shelf_sel < self.shelf_count {
                        let mut nm = SmallText::<32>::new();
                        nm.set(self.shelf[self.shelf_sel].name_str());
                        self.delete_named(nm.as_str());
                    }
                } else if x >= start + 112 && x <= w.saturating_sub(8) {
                    self.shelf_mode = false;
                }
            } else {
                let ws_live = self.is_live_workspace();
                // "[F2 Keep] [F3 Shelf] [F4 Chat]" = 30 chars = 240 px; with "[Tab Focus] " = 42 chars = 336 px
                // With more than one door, " [F6 Door]" (80 px) stands last, as the bar draws it.
                let doors = !ws_live && self.door_count > 1;
                let door_x = w.saturating_sub(72 + 10);
                let chat_x = if doors { door_x.saturating_sub(80) } else { door_x };
                let chat_end = if doors { door_x } else { w.saturating_sub(7) };
                let shelf_x = chat_x.saturating_sub(88);
                let keep_x = shelf_x.saturating_sub(80);
                let tab_x = keep_x.saturating_sub(96);
                if doors && x >= door_x && x <= w.saturating_sub(8) {
                    let next = self.door_sel + 1;
                    self.choose_door(next, true);
                } else if x >= chat_x && x < chat_end {
                    self.toggle_chat(s);
                } else if x >= shelf_x && x < chat_x {
                    self.open_shelf();
                } else if x >= keep_x && x < shelf_x {
                    self.keep_live(s, back);
                } else if ws_live && x >= tab_x && x < keep_x {
                    self.toggle_focus(!self.focus_right);
                } else {
                    self.chat.focused = false;
                    self.days_focused = false;
                    if self.web.active {
                        self.web.focus = WebFocus::Prompt;
                    }
                }
            }
            return;
        }

        let stage_w = self.stage_width(s);

        // 1b. Right-hand AI conversation dock click -> focus dock scroll (or click [F4] header to hide)
        if self.chat.open && x >= stage_w + 2 && y >= STAGE_TOP && y < s.height.saturating_sub(36) {
            if y < STAGE_TOP + DOCK_HDR_H && x >= w.saturating_sub(48) {
                self.toggle_chat(s);
            } else {
                self.chat.focused = true;
                self.days_focused = false;
            }
            return;
        }
        self.chat.focused = false;

        // 2. Shelf row click -> select and open immediately
        if self.shelf_mode {
            if x >= 24 && x < stage_w.saturating_sub(24) && y >= STAGE_TOP + 49 {
                let row = (y - (STAGE_TOP + 49)) / 24;
                if row < self.shelf_count {
                    self.shelf_sel = row;
                    self.load_selected_shelf(s, back, font);
                }
            }
            return;
        }

        // 3. Live pixel browser bar & link clicks
        if self.web.active {
            if y >= STAGE_TOP && y < STAGE_TOP + BROWSER_BAR_H {
                match self.web.bar_action(0, stage_w, x) {
                    Some(BarAction::Back) => {
                        if self.web.can_back() {
                            self.web.trail_pos -= 1;
                            let u = self.web.trail[self.web.trail_pos];
                            self.web.focus = WebFocus::Page;
                            self.web_cross(u.as_str(), false, s, back, font);
                        }
                    }
                    Some(BarAction::Forward) => {
                        if self.web.can_forward() {
                            self.web.trail_pos += 1;
                            let u = self.web.trail[self.web.trail_pos];
                            self.web.focus = WebFocus::Page;
                            self.web_cross(u.as_str(), false, s, back, font);
                        }
                    }
                    Some(BarAction::Reload) => {
                        let u = UrlBuf::from(self.web.current_url());
                        self.web.focus = WebFocus::Page;
                        self.web_cross(u.as_str(), false, s, back, font);
                    }
                    Some(BarAction::UrlBox) => {
                        self.web.focus = WebFocus::UrlBar;
                    }
                    Some(BarAction::Go) => {
                        let u = self.web.url_input;
                        self.web.focus = WebFocus::Page;
                        self.web_cross(u.as_str(), true, s, back, font);
                    }
                    None => {}
                }
                return;
            }
            let page_y = STAGE_TOP + BROWSER_BAR_H + PAGE_PAD_Y;
            if y >= page_y && y < s.height.saturating_sub(36) {
                let visible_rows = self.web_visible_rows(s);
                if let Some(idx) = WebView::hit_link(self.doc, self.web.scroll, PAGE_PAD_X, page_y, x, y, visible_rows) {
                    let target = self.doc.links[idx];
                    self.web.focus = WebFocus::Page;
                    self.web_cross(target.as_str(), true, s, back, font);
                } else {
                    self.web.focus = WebFocus::Page;
                }
                return;
            }
        }

        // 3b. Live Days stage click -> focus calendar and hit-test returning controls
        if let Some(mut st) = self.days {
            if y >= STAGE_TOP && y < s.height.saturating_sub(36) && x < stage_w {
                self.days_focused = true;
                let ctrls = StageControls::for_stage(
                    0,
                    STAGE_TOP,
                    stage_w,
                    s.height.saturating_sub(STAGE_TOP + 36),
                    st.spec.has_returning,
                );
                if let Some(hit) = ctrls.hit(x, y) {
                    let act = match hit {
                        ControlHit::Today => {
                            st.return_today();
                            "click-today"
                        }
                        ControlHit::Prev => {
                            st.step_prev();
                            "click-prev"
                        }
                        ControlHit::Next => {
                            st.step_next();
                            "click-next"
                        }
                    };
                    self.days = Some(st);
                    self.witness_days(act);
                }
                return;
            }
        }

        // 4. Composed M3 workspace pane click -> switch focus directly to clicked half
        if self.is_live_workspace() && y >= STAGE_TOP && y < s.height.saturating_sub(36) {
            self.toggle_focus(x >= stage_w / 2);
        }
    }

    fn handle_submit(&mut self, s: &Screen, back: &mut [u32], font: &[u8; 4096]) {
        let mut cmd = SmallText::<160>::new();
        cmd.set(self.prompt.as_str().trim());
        self.prompt.clear();
        let text = cmd.as_str();
        if text.is_empty() {
            return;
        }
        if text.eq_ignore_ascii_case("/define") {
            let source = core::str::from_utf8(&self.live_buf[..self.live_len]).unwrap_or("");
            let m = Machine { disk: self.disk_usable(), ..self.machine };
            self.banner.clear();
            match self.definitions.install(source, m) {
                Ok(count) => {
                    let _ = write!(self.banner, "Mother holds {} shared definitions in RAM (generation {})", count, self.definitions.generation);
                    if self.witness {
                        let mut line = SmallText::<200>::new();
                        let _ = write!(line, "mother: definitions installed: {} intentions, {} bytes, generation {}\r\n", count, self.definitions.as_str().len(), self.definitions.generation);
                        hands::send(line.as_str());
                    }
                }
                Err(reason) => {
                    let _ = write!(self.banner, "definitions refused: {}", reason);
                    if self.witness {
                        let mut line = SmallText::<240>::new();
                        let _ = write!(line, "mother: definitions refused: {}\r\n", reason);
                        hands::send(line.as_str());
                    }
                }
            }
            return;
        }
        if text.eq_ignore_ascii_case("/pr") || text.eq_ignore_ascii_case("/teach pr") {
            self.open_lesson_pr();
            return;
        }
        if text.eq_ignore_ascii_case("/teach") {
            self.teach_mother("");
            return;
        }
        if let Some(rest) = text.strip_prefix("/teach ") {
            self.teach_mother(rest);
            return;
        }
        if let Some(rest) = text.strip_prefix("/door ") {
            let want = rest.trim().trim_start_matches('[').trim_end_matches(']');
            if want.eq_ignore_ascii_case("set") || want.eq_ignore_ascii_case("setup") {
                self.begin_door_edit();
                return;
            }
            match self.doors[..self.door_count].iter().position(|d| d.name.as_str().eq_ignore_ascii_case(want)) {
                Some(k) => self.choose_door(k, true),
                None => {
                    self.banner.clear();
                    let _ = write!(self.banner, "no door [{}] in this field", want);
                }
            }
            return;
        }
        if let Some(rest) = text.strip_prefix("/ai ") {
            let rest = rest.trim();
            if http::parse_ai_endpoint(rest).is_some() {
                self.ai_addr.set(rest);
                if self.disk_usable() {
                    if let Some(ref mut d) = self.disk {
                        let b = rest.as_bytes();
                        if store::put_stream(d, "ai.cfg", b.len() as u64, FLAG_CONFIG, |sink| sink.write(b)).is_ok() {
                            self.disk_health = DiskHealth::Ready;
                        }
                    }
                }
                self.banner.clear();
                let _ = write!(self.banner, "ai endpoint set to {}", rest);
                if self.witness {
                    let mut line = SmallText::<160>::new();
                    let _ = write!(line, "mother: ai endpoint {}\r\n", rest);
                    hands::send(line.as_str());
                }
            } else {
                self.banner.set("invalid /ai address (use /ai host:port)");
            }
            return;
        }
        if text.eq_ignore_ascii_case("/keep") {
            self.keep_live(s, back);
            return;
        }
        if text.eq_ignore_ascii_case("/shelf") {
            self.open_shelf();
            return;
        }
        if text.eq_ignore_ascii_case("/toss") {
            self.toss_live();
            return;
        }
        if text.eq_ignore_ascii_case("/clear") {
            self.chat.clear();
            self.banner.set("ai conversation cleared");
            return;
        }
        if let Some(rest) = text.strip_prefix("/del ") {
            self.delete_named(rest.trim());
            return;
        }
        if let Some(rest) = text.strip_prefix("/pair ") {
            let mut parts = rest.split_whitespace();
            let (Some(left), Some(right)) = (parts.next(), parts.next()) else {
                self.banner.set("usage: /pair <left_field> <right_field>");
                return;
            };
            let mut ws = SmallText::<512>::new();
            let _ = write!(
                ws,
                "field: {}_{}\n\nthere:   the left half\nthat:    the field {}\nresult:  the left pane\n\nthere:   the right half\nthat:    the field {}\nresult:  the right pane\n",
                left, right, left, right
            );
            let bytes = ws.as_str().as_bytes();
            self.live_buf[..bytes.len()].copy_from_slice(bytes);
            self.live_len = bytes.len();
            self.live_kept = false;
            self.live_saved_name.clear();
            self.shelf_mode = false;
            self.banner.clear();
            let _ = write!(self.banner, "paired {} + {} in RAM — Tab focus, F2 keep, Esc toss", left, right);
            self.settle_and_witness(s, back, font);
            return;
        }
        if text.eq_ignore_ascii_case("/web") || text.starts_with("/web ") {
            let start = text.strip_prefix("/web").unwrap_or("").trim();
            let url = if start.is_empty() { "http://example.com" } else { start };
            let mut bf = SmallText::<2048>::new();
            let _ = write!(
                bf,
                "field: browser\n\n\
there:   above the page, at the left\n\
that:    hand-holds stepping back and forward through visited pages, and reloading [crossing]\n\
result:  [trail] — where you have been stays one touch away\n\n\
there:   above the page, beside [trail]\n\
that:    an address bar open to the hand, starting at {}\n\
result:  [address] — the place being asked for\n\n\
there:   the border — the network door\n\
that:    an HTTP crossing for [address], carrying back status, final address, content type, and document\n\
result:  [crossing] — what actually crossed the wire, or why the door stayed closed\n\n\
there:   outside — the remote host at [address]\n\
that:    the server answering beyond our machine\n\
result:  the remote — witnessed from our side of the border, never held\n\n\
there:   the wide remain of the workspace\n\
that:    the document of [crossing], laid out as headings, paragraphs, lists, and links, scrollable\n\
result:  [page] — readable text flowing to the window's width\n\n\
there:   each link inside [page]\n\
that:    open to the hand — a tap names its target as [address]\n\
result:  [follow] — moving across the web by changing the held address\n\n\
there:   beneath [page]\n\
that:    an honest report of [crossing] and every page feature this substrate cannot yet hold\n\
result:  [confession] — broken borders, scripts, styles, and media named plainly\n",
                url
            );
            let bytes = bf.as_str().as_bytes();
            self.live_buf[..bytes.len()].copy_from_slice(bytes);
            self.live_len = bytes.len();
            self.live_kept = false;
            self.live_saved_name.clear();
            self.shelf_mode = false;
            self.settle_and_witness(s, back, font);
            return;
        }
        self.ask_ai(text, s, back, font);
    }

    fn draw(&self, s: &Screen, back: &mut [u32], font: &[u8; 4096]) {
        // One canonical graph and one live snapshot, borrowed by every child this frame.
        let defs = field::read(self.definitions.as_str(), self.machine);
        let shared_values = bindings::settle(&defs, self.last_clock.map(|t| [t.h, t.m, t.s]));
        let scope = Scope { field: &defs, settled: &shared_values };
        let shared = if defs.count > 0 { Some(&scope) } else { None };
        let Some(mut surface) = Surface::new(back, s.width, s.height, s.shift) else {
            return;
        };
        let black = surface.rgb(0, 0, 0);
        let bar_bg = surface.rgb(20, 22, 30);
        let bar_line = surface.rgb(58, 64, 82);
        let status_bg = surface.rgb(12, 14, 20);
        let white = surface.rgb(245, 245, 250);
        let soft = surface.rgb(170, 176, 192);
        let dim = surface.rgb(115, 122, 138);
        let accent = surface.rgb(232, 180, 74); // gold
        let teal = surface.rgb(79, 209, 197);
        let sel_bg = surface.rgb(38, 44, 62);

        surface.fill(black);

        // 1. Top mother bar (34 px)
        surface.rect(0, 0, s.width, BAR_H, bar_bg);
        surface.rect(0, BAR_H - 1, s.width, 1, bar_line);
        let prompt_focused = !self.chat.focused && (!self.web.active || self.web.focus == WebFocus::Prompt);
        let mut pdisplay = SmallText::<180>::new();
        if self.key_wait || self.door_edit == DoorEdit::Key {
            let _ = pdisplay.write_str("key> ");
            for _ in 0..self.prompt.as_str().len().min(160) {
                let _ = pdisplay.write_str("*");
            }
            let _ = pdisplay.write_str("_");
        } else if self.door_edit == DoorEdit::Address {
            let _ = write!(pdisplay, "addr> {}_", self.prompt.as_str());
        } else if self.door_edit == DoorEdit::Model {
            let _ = write!(pdisplay, "model> {}_", self.prompt.as_str());
        } else if prompt_focused {
            let _ = write!(pdisplay, "ask> {}_", self.prompt.as_str());
        } else {
            let _ = write!(pdisplay, "ask> {}", self.prompt.as_str());
        }
        let ws_live = self.is_live_workspace();
        let hints = if self.door_edit != DoorEdit::Off || self.key_wait {
            "[Enter] [Esc]"
        } else if self.shelf_mode {
            "[Enter] [Del] [Esc]"
        } else if ws_live {
            "[Tab Focus] [F2 Keep] [F3 Shelf] [F4 Chat]"
        } else if self.door_count > 1 {
            "[F2 Keep] [F3 Shelf] [F4 Chat] [F6 Door]"
        } else {
            "[F2 Keep] [F3 Shelf] [F4 Chat]"
        };
        let hints_w = hints.len() * 8 + 18;
        surface.text(
            10,
            9,
            pdisplay.as_str(),
            if prompt_focused { white } else { soft },
            s.width.saturating_sub(hints_w + 14),
            font,
        );
        surface.text(s.width.saturating_sub(hints.len() * 8 + 10), 9, hints, dim, hints.len() * 8 + 4, font);

        // 2. Status banner (22 px)
        surface.rect(0, BAR_H, s.width, STATUS_H, status_bg);
        if !self.banner.is_empty() {
            surface.text(10, BAR_H + 3, self.banner.as_str(), accent, s.width - 20, font);
        } else {
            let mut info = SmallText::<160>::new();
            let _ = write!(info, "ai: {}  ·  ", self.ai_addr.as_str());
            match self.net.as_ref().map(|n| n.lease) {
                Some(Lease::Held { address, .. }) => {
                    let _ = write!(info, "lan {}", address.address());
                }
                Some(Lease::Asking) => {
                    let _ = info.write_str("lan dhcp...");
                }
                _ => {
                    let _ = info.write_str("no lan");
                }
            }
            let _ = write!(info, "  ·  shelf: {} field(s)", self.shelf_count);
            surface.text(10, BAR_H + 3, info.as_str(), dim, s.width - 20, font);
        }

        // 3. Bottom honesty strip
        let mut strip_text = SmallText::<1200>::new();
        let all_held;
        if self.live_len > 0 && !self.shelf_mode {
            let m = Machine { disk: self.disk_usable(), ..self.machine };
            let mut f = field::read_in(self.live_str(), m, shared);
            crate::frame::apply(&mut f,self.frame_error);
            crate::harbour::apply(&mut f,self.ship_error,if self.clip_missing.is_empty() {None} else {Some(self.clip_missing.as_str())});
            let mut children_held = true;
            if self.days_date_err {
                f.refuse_days_date("the clock chip did not offer a valid calendar date");
            }
            let _ = field::strip(&f, m, false, &mut strip_text);
            if f.holds_workspace() {
                let _ = write!(
                    strip_text,
                    "  ·  focus: {} (Tab)",
                    if self.focus_right { "right half" } else { "left half" }
                );
                if !self.child_left.err.is_empty() {
                    let _ = write!(strip_text, "  ·  left: {}", self.child_left.err.as_str());
                }
                if !self.child_right.err.is_empty() {
                    let _ = write!(strip_text, "  ·  right: {}", self.child_right.err.as_str());
                }
                for (side, slot) in [("left", &self.child_left), ("right", &self.child_right)] {
                    if slot.len > 0 {
                        let cf = field::read_in(slot.as_str(), m, shared);
                        let _ = write!(strip_text, "  ·  {}: {} of {} local intentions held", side, cf.held(), cf.holdable());
                        children_held &= cf.held() == cf.holdable() && !cf.overflow;
                        for it in cf.intentions().iter().filter(|it| !it.held()) {
                            if let Some(why) = it.why { let _ = write!(strip_text, "  {} ({})", it.short(), why); }
                        }
                    }
                }
            }
            if self.web.active {
                self.web.confess_strip(self.doc, &mut strip_text);
            }
            if defs.count > 0 {
                let _ = write!(strip_text, "  ·  Mother: {} shared definitions, generation {}", defs.count, self.definitions.generation);
            }
            let _ = strip_text.write_str(if self.live_kept {
                "  ·  kept on ide0"
            } else {
                "  ·  ephemeral in RAM (F2 keep, Esc toss)"
            });
            all_held = f.held() == f.holdable()
                && f.holdable() > 0
                && self.child_left.err.is_empty()
                && self.child_right.err.is_empty()
                && children_held;
        } else {
            let _ = strip_text.write_str(self.mother_strip.as_str());
            all_held = true;
        }
        let strip_fg = if all_held { soft } else { dim };
        let strip_top = surface.strip(strip_text.as_str(), strip_fg, status_bg, 6, font);
        surface.rect(0, strip_top.saturating_sub(1), s.width, 1, bar_line);

        // 4. Live stage (x = 0 .. stage_w, y = STAGE_TOP .. strip_top)
        let stage_w = self.stage_width(s);
        let stage_h = strip_top.saturating_sub(STAGE_TOP);
        if self.shelf_mode {
            surface.text(32, STAGE_TOP + 20, "TRIOSTOR SHELF ON IDE0", accent, stage_w.saturating_sub(64), font);
            if self.shelf_count == 0 {
                surface.text(
                    32,
                    STAGE_TOP + 54,
                    "No saved fields on disk yet. Type a prompt above and press F2 to keep it.",
                    soft,
                    stage_w.saturating_sub(64),
                    font,
                );
            } else {
                let max_rows = (stage_h.saturating_sub(70) / 24).min(self.shelf_count);
                for i in 0..max_rows {
                    let y = STAGE_TOP + 52 + i * 24;
                    if i == self.shelf_sel {
                        surface.rect(24, y - 3, stage_w.saturating_sub(48), 22, sel_bg);
                    }
                    let e = &self.shelf[i];
                    let mut row = SmallText::<100>::new();
                    let _ = write!(
                        row,
                        "{} {:<26}  {:>6} B   LBA {:<5}  CRC {:#010X}",
                        if i == self.shelf_sel { ">" } else { " " },
                        e.name_str(),
                        e.byte_len,
                        e.start_lba,
                        e.crc32
                    );
                    surface.text(32, y, row.as_str(), if i == self.shelf_sel { white } else { soft }, stage_w.saturating_sub(64), font);
                }
            }
        } else if self.live_len > 0 {
            let m = Machine { disk: self.disk_usable(), ..self.machine };
            let mut f = field::read_in(self.live_str(), m, shared);
            crate::frame::apply(&mut f,self.frame_error);
            crate::harbour::apply(&mut f,self.ship_error,if self.clip_missing.is_empty() {None} else {Some(self.clip_missing.as_str())});
            if f.holds_workspace() {
                let pane_y = STAGE_TOP + 6;
                let pane_h = stage_h.saturating_sub(12);
                let mid = stage_w / 2;
                let lx = 8usize;
                let lw = mid.saturating_sub(14);
                let rx = mid + 6;
                let rw = stage_w.saturating_sub(rx + 8);
                surface.rect(mid.saturating_sub(1), pane_y, 2, pane_h, bar_line);

                for (is_left, px, pw, slot) in [
                    (true, lx, lw, &self.child_left),
                    (false, rx, rw, &self.child_right),
                ] {
                    let focused = (is_left && !self.focus_right) || (!is_left && self.focus_right);
                    let border = if focused { accent } else { bar_line };
                    // Outer pane border
                    surface.rect(px, pane_y, pw, if focused { 2 } else { 1 }, border);
                    surface.rect(px, pane_y + pane_h.saturating_sub(1), pw, 1, border);
                    surface.rect(px, pane_y, 1, pane_h, border);
                    surface.rect(px + pw.saturating_sub(1), pane_y, 1, pane_h, border);

                    // Pane header bar (22 px)
                    let hdr_h = 22usize;
                    surface.rect(px + 1, pane_y + if focused { 2 } else { 1 }, pw.saturating_sub(2), hdr_h, bar_bg);
                    let mut hdr = SmallText::<64>::new();
                    let side_tag = if is_left { "LEFT" } else { "RIGHT" };
                    let cname = if slot.asked.is_empty() { "empty" } else { slot.asked.as_str() };
                    let _ = write!(
                        hdr,
                        "{}: {}{}",
                        side_tag,
                        cname,
                        if focused { " [FOCUS]" } else { "" }
                    );
                    surface.text(
                        px + 8,
                        pane_y + 5,
                        hdr.as_str(),
                        if focused { accent } else { soft },
                        pw.saturating_sub(16),
                        font,
                    );

                    let body_y = pane_y + hdr_h + 2;
                    let body_h = pane_h.saturating_sub(hdr_h + 4);
                    if slot.len > 0 {
                        let cf = field::read_in(slot.as_str(), m, shared);
                        paint_field_in_rect(
                            &mut surface,
                            &cf,
                            px + 2,
                            body_y,
                            pw.saturating_sub(4),
                            body_h,
                            self.last_clock,
                            self.awake,
                            white,
                            teal,
                            accent,
                            font,
                            true,
                            shared,
                        );
                    } else if !slot.err.is_empty() {
                        surface.text(
                            px + 14,
                            body_y + body_h / 2 - 8,
                            slot.err.as_str(),
                            accent,
                            pw.saturating_sub(28),
                            font,
                        );
                    } else {
                        surface.text(
                            px + 14,
                            body_y + body_h / 2 - 8,
                            "empty half",
                            dim,
                            pw.saturating_sub(28),
                            font,
                        );
                    }
                }
            } else if let Some(st) = self.days {
                days::paint(&st, &mut surface, 0, STAGE_TOP, stage_w, stage_h, font, self.days_focused);
            } else if self.web.active {
                self.web.paint(&mut surface, self.doc, 0, STAGE_TOP, stage_w, stage_h, font);
            } else {
                paint_field_in_rect(
                    &mut surface,
                    &f,
                    0,
                    STAGE_TOP,
                    stage_w,
                    stage_h,
                    self.last_clock,
                    self.awake,
                    white,
                    teal,
                    accent,
                    font,
                    false,
                    shared,
                );
                let frame_bytes: &[u8] = if self.frame_from_ship { &self.ship_frame[..self.ship_frame_len] } else { &self.web_reply[self.frame_body.0..self.frame_body.1] };
                crate::frame::paint(&mut surface,&f,frame_bytes,(0,STAGE_TOP,stage_w,stage_h),self.frame_error,font);
                crate::transport::paint(&mut surface,&f,(0,STAGE_TOP,stage_w,stage_h),&self.play,self.chosen,self.list_here,font);
                let hand=crate::film::tools(&f).nth(self.hand_tool);
                crate::film::paint(&mut surface,&f,(0,STAGE_TOP,stage_w,stage_h),hand,font);
                self.stage_area.set((0,STAGE_TOP,stage_w,stage_h));
            }
        } else {
            // Welcome / Mother inventory stage
            let y0 = STAGE_TOP + 70;
            let tx = if self.chat.open { 24 } else { 64 };
            let tw = stage_w.saturating_sub(tx * 2);
            let metal = crate::field::host() == crate::field::Host::Metal;
            if metal {
                surface.text(tx, y0, "TRIO BARE-METAL MOTHER", accent, tw, font);
                surface.text(tx, y0 + 28, "Zero OS. Zero heap. Fields live in RAM until kept.", soft, tw, font);
            } else {
                surface.text(tx, y0, "TRIO DESKTOP MOTHER", accent, tw, font);
                surface.text(tx, y0 + 28, "Ask for anything. Fields live in RAM until kept.", soft, tw, font);
            }

            let mut inv = SmallText::<120>::new();
            if metal {
                let _ = write!(inv, "Screen:  {} x {} x 32 VBE (BIOS font)", s.width, s.height);
            } else {
                let _ = write!(inv, "Screen:  {} x {} x 32, a window", s.width, s.height);
            }
            surface.text(tx, y0 + 76, inv.as_str(), white, tw, font);

            inv.clear();
            match &self.disk {
                Some(d) if metal => {
                    let _ = write!(inv, "Disk:    ide0 {} ({} MiB) — {} field(s)", d.model(), d.sectors / 2048, self.shelf_count);
                }
                Some(d) => {
                    let _ = write!(inv, "Store:   {} ({} MiB) — {} field(s)", d.model(), d.sectors / 2048, self.shelf_count);
                }
                None if metal => {
                    let _ = inv.write_str("Disk:    none on ide0 (RAM-only mode)");
                }
                None => {
                    let _ = inv.write_str("Store:   none (RAM-only mode)");
                }
            }
            surface.text(tx, y0 + 102, inv.as_str(), white, tw, font);

            inv.clear();
            let _ = write!(inv, "{} {}", if self.door_count > 0 { "AI door:" } else { "AI wire:" }, self.ai_addr.as_str());
            surface.text(tx, y0 + 128, inv.as_str(), teal, tw, font);

            if self.door_count > 0 {
                inv.clear();
                let _ = write!(inv, "Address: {}", self.doors[self.door_sel].address.as_str());
                surface.text(tx, y0 + 150, inv.as_str(), soft, tw, font);
            }

            if self.door_count > 0 && !self.door_configured {
                surface.text(
                    tx,
                    y0 + 178,
                    "First start: F6 switches doors, F8 sets your address, model, and key.",
                    accent,
                    tw,
                    font,
                );
            } else {
                surface.text(tx, y0 + 184, "Type a request or question above and press Enter.", soft, tw, font);
            }
            let keys = if self.door_count > 1 {
                "F2 Keep · F3 Shelf · F4 Chat · F6 Door · F8 Setup · F9 Teach"
            } else if self.door_count == 1 {
                "F2 Keep · F3 Shelf · F4 Chat · F8 Setup · F9 Teach"
            } else {
                "F2 Keep · F3 Shelf · F4 Chat · F9 Teach · /web url · /pair a b"
            };
            surface.text(tx, y0 + 208, keys, dim, tw, font);
        }

        // 5. Optional right-hand AI conversation dock (F4 toggle)
        if self.chat.open {
            surface.rect(stage_w, STAGE_TOP, 2, stage_h, bar_line);
            self.chat.paint(&mut surface, stage_w + 2, STAGE_TOP, DOCK_W, stage_h, font);
        }

        if self.pointer_active {
            pointer::paint_cursor(&mut surface, self.pointer.x, self.pointer.y);
        }
        hands::present(s, surface.pixels());
    }
}

#[allow(clippy::too_many_arguments)]
fn paint_field_in_rect(
    surface: &mut Surface<'_>,
    f: &field::Field<'_>,
    rx: usize,
    ry: usize,
    rw: usize,
    rh: usize,
    last_clock: Option<Time>,
    awake: u32,
    white: u32,
    teal: u32,
    accent: u32,
    font: &[u8; 4096],
    is_half: bool,
    shared: Option<&Scope<'_>>,
) {
    let has_bindings = f.intentions().iter().any(|it| matches!(it.noun, Some(Noun::Binding(_))));
    let has_windows = f.intentions().iter().any(|it| it.held() && matches!(it.noun, Some(Noun::Window(_))));
    let has_shapes = f.intentions().iter().any(|i| i.held() && matches!(i.noun, Some(Noun::Shape(_))));
    let face = f.holds(|n| matches!(n, Noun::Face { .. }));
    let timer = f.holds(|n| n == Noun::Timer).is_some();

    if has_shapes {
        let (ox, oy, side) = pixels::canvas_box_in(rx, ry, rw, rh);
        surface.paint_field(f, ox, oy, side);
    } else if face.is_some() || timer {
        let seconds = matches!(face, Some(Noun::Face { seconds: true }));
        let cx = rx + rw / 2;
        let cy = ry + rh / 2;
        if let Some(t) = last_clock {
            if face.is_some() {
                let mut clk = SmallText::<16>::new();
                let _ = if seconds {
                    write!(clk, "{:02}:{:02}:{:02}", t.h, t.m, t.s)
                } else {
                    write!(clk, "{:02}:{:02}", t.h, t.m)
                };
                let y_face = if timer && matches!(f.place_of(|n| n == Noun::Timer), Place::Under(_)) {
                    cy.saturating_sub(28)
                } else {
                    cy
                };
                let scale = if is_half { 10 } else { 14 };
                surface.big_digits(cx, y_face, clk.as_str(), scale, white);
            }
            if timer {
                let mut up = SmallText::<32>::new();
                let (h, mm, ss) = (awake / 3600, awake / 60 % 60, awake % 60);
                let _ = if h > 0 {
                    write!(up, "{}:{:02}:{:02} awake", h, mm, ss)
                } else {
                    write!(up, "{}:{:02} awake", mm, ss)
                };
                let x = rx + rw.saturating_sub(up.as_str().len() * 8) / 2;
                surface.text(x, cy + 40, up.as_str(), teal, rw, font);
            }
        }
    } else if !has_bindings && !has_windows {
        let mut msg = SmallText::<120>::new();
        let name = if f.name.is_empty() { "unnamed field" } else { f.name };
        let _ = write!(
            msg,
            "field \"{}\" settled with {} of {} held",
            name,
            f.held(),
            f.holdable()
        );
        surface.text(rx + 14, ry + rh / 2 - 8, msg.as_str(), accent, rw.saturating_sub(28), font);
    }
    crate::window::paint(surface, f, (rx, ry, rw, rh), font);
    // Text is projected after existing shapes, so a canvas background cannot erase it.
    if has_bindings {
        let time = last_clock.map(|t| [t.h, t.m, t.s]);
        let errors = surface.paint_bindings_in(f, time, (rx, ry, rw, rh), font, shared);
        let mut line = SmallText::<180>::new();
        for it in f.intentions().iter().filter(|it| !it.held()) {
            if let Some(why) = it.why {
                let _ = write!(line, "{}: {}", it.short(), why);
                surface.text(rx + 8, ry + rh.saturating_sub(40), line.as_str(), accent, rw.saturating_sub(16), font);
                break;
            }
        }
        for (i, error) in errors.iter().enumerate().take(f.count) {
            if let Some(reason) = error {
                line.clear();
                let _ = write!(line, "{}: {}", f.all[i].short(), reason);
                surface.text(rx + 8, ry + rh.saturating_sub(20), line.as_str(), accent, rw.saturating_sub(16), font);
                break;
            }
        }
    }
}

/// What a field's ship reads: literal text, or a clip from the disk at a time.
enum ShipIn<'a> {
    Literal(&'a str),
    Clip { file: &'a str, at_ms: u64 },
}
struct Sailed {
    bytes: u64,
    written: usize,
    calls: u32,
    /// A clip's duration and frame interval from its AVI header, for the playhead.
    timing: Option<(u64, u64)>,
}

pub fn run(
    mother_field: &field::Field<'_>,
    machine: Machine,
    s: &Screen,
    default_ai: &str,
    mut net: Option<Net<'_>>,
    mut disk: Option<Disk>,
    doc: &mut Doc,
    web_reply: &mut [u8],
    ship_frame: &mut [u8],
    witness: bool,
    initial_source: Option<&str>,
) -> ! {
    let disk_health = match disk.as_mut() {
        None => DiskHealth::None("no drive on primary IDE master (ide0)"),
        Some(d) => match store::probe(d) {
            Ok(OpenState::Blank) => DiskHealth::Blank,
            Ok(OpenState::Existing(_)) => DiskHealth::Ready,
            Err(e) => DiskHealth::Foreign(e.reason()),
        },
    };

    let mut mother_strip = SmallText::<1024>::new();
    let _ = field::strip(mother_field, machine, witness, &mut mother_strip);

    let mut ai_addr = SmallText::<96>::new();
    ai_addr.set(default_ai);

    // Poll network briefly on boot so DHCP lease prints right away when fast.
    if let Some(ref mut n) = net {
        for _ in 0..40 {
            if let Some(lease) = n.poll() {
                if witness {
                    let mut line = SmallText::<160>::new();
                    let _ = write!(line, "wire: {}\r\n", lease);
                    hands::send(line.as_str());
                }
            }
            core::hint::spin_loop();
        }
    }

    let mut mother_field_name = SmallText::<32>::new();
    mother_field_name.set(if mother_field.name.is_empty() { "mother" } else { mother_field.name });
    let mut state = State {
        machine,
        witness,
        net,
        disk,
        disk_health,
        ai_addr,
        doors: core::array::from_fn(|_| DoorSlot::new()),
        door_count: 0,
        door_sel: 0,
        key_wait: false,
        pending_ask: SmallText::new(),
        key_ram: core::array::from_fn(|_| SmallText::new()),
        door_edit: DoorEdit::Off,
        door_draft_addr: SmallText::new(),
        door_draft_model: SmallText::new(),
        door_configured: false,
        last_ask: SmallText::new(),
        lesson_dir: SmallText::new(),
        lesson_topic: SmallText::new(),
        prompt: SmallText::new(),
        banner: SmallText::new(),
        live_buf: [0; MAX_FIELD_BYTES],
        live_len: 0,
        live_kept: false,
        live_saved_name: SmallText::new(),
        definitions: Definitions::new(),
        child_left: ChildSlot::empty(),
        child_right: ChildSlot::empty(),
        focus_right: false,
        web: WebView::new(),
        doc,
        web_reply,
        web_body: (0, 0),
        frame_body: (0,0),
        frame_error: Some("frame has not crossed the border"),
        ship_error: Some("the ship has not sailed"),
        clip_missing: SmallText::new(),
        list_on: false,
        chosen: 0,
        list_here: 0,
        ship_frame,
        ship_frame_len: 0,
        frame_from_ship: false,
        play: crate::transport::State::new(),
        play_on: false,
        play_room: SmallText::new(),
        play_ship: SmallText::new(),
        play_clip: SmallText::new(),
        play_started: 0,
        play_from: 0,
        play_shown: 0,
        play_drawn: 0,
        sail_ms: [0; 4],
        play_held: None,
        held_clip: SmallText::new(),
        turn_on: false,
        hand_tool: 0,
        frame_dims: (320, 180),
        stage_area: core::cell::Cell::new((0, 0, 0, 0)),
        web_kind: Kind::Html,
        web_latin1: false,
        web_base: UrlBuf::empty(),
        days: None,
        days_focused: false,
        days_date_err: false,
        chat: ChatLog::new(),
        pointer: Pointer::new(s.width, s.height),
        pointer_active: machine.pointer,
        shelf_mode: false,
        shelf: [Entry::EMPTY; MAX_ENTRIES],
        shelf_count: 0,
        shelf_sel: 0,
        awake: 0,
        last_clock: hands::clock(),
        mother_field_name,
        mother_strip,
        req_buf: [0; 8192],
        reply_buf: [0; MAX_REPLY_BYTES],
        _screen_marker: core::marker::PhantomData,
    };

    state.refresh_shelf();
    if default_ai.starts_with('[') {
        let mut found = [("", crate::door::Door { address: "", model: "", key: None }); crate::door::CHOICE_MAX];
        let n = mother_field.doors(default_ai, &mut found);
        for (k, (name, d)) in found[..n].iter().enumerate() {
            let slot = &mut state.doors[k];
            slot.name.set(name);
            slot.address.set(d.address);
            slot.model.set(d.model);
            slot.key.set(d.key.unwrap_or(""));
        }
        state.door_count = n;
        state.load_door_overrides();
        let chosen = state.load_door_choice();
        state.choose_door(chosen, false);
    }
    state.load_ai_cfg();

    if witness {
        let mut line = SmallText::<512>::new();
        let host = crate::field::host();
        let _ = write!(line, "\r\n{}: mother: {}\r\nscreen: {} x {}, 32 bits, ", host.name(), state.mother_strip.as_str(), s.width, s.height);
        let _ = match host {
            crate::field::Host::Metal => write!(line, "at {:#010X}, switched on by the BIOS (VBE)", s.base),
            crate::field::Host::Desktop => write!(line, "a window from the operating system"),
        };
        let _ = write!(line, "\r\nmother: ready (ai {}, shelf {} fields)\r\n", state.ai_addr.as_str(), state.shelf_count);
        hands::send(line.as_str());
    }

    let font = hands::font(s);
    let Some(back) = hands::back() else {
        if witness {
            hands::send("screen: no room to make a picture\r\n");
        }
        loop {
            core::hint::spin_loop();
        }
    };

    if let Some(source)=initial_source {
        if source.len()<=MAX_FIELD_BYTES {
            state.live_buf[..source.len()].copy_from_slice(source.as_bytes());
            state.live_len=source.len();
            state.settle_and_witness(s,back,font);
        } else {state.banner.set("initial frame field exceeds source receive budget");}
    }
    state.draw(s, back, font);

    let mut kbd = Keyboard::new();
    let mut dirty = false;

    loop {
        if let Some(ref mut n) = state.net {
            if let Some(lease) = n.poll() {
                if state.witness {
                    let mut line = SmallText::<160>::new();
                    let _ = write!(line, "wire: {}\r\n", lease);
                    hands::send(line.as_str());
                }
                dirty = true;
            }
        }

        if let Some(t) = hands::clock() {
            if Some(t) != state.last_clock {
                if let Some(l) = state.last_clock {
                    state.awake += (t.seconds_of_day() + 86_400 - l.seconds_of_day()) % 86_400;
                }
                state.last_clock = Some(t);
                if state.live_len > 0 && !state.shelf_mode {
                    let f = field::read(state.live_str(), state.machine);
                    let mut needs_tick = f.holds(|n| matches!(n, Noun::Face { .. } | Noun::Timer | Noun::Binding(crate::bindings::Binding::Clock(_)))).is_some();
                    if !needs_tick && state.child_left.len > 0 {
                        let cf = field::read(state.child_left.as_str(), state.machine);
                        needs_tick = cf.holds(|n| matches!(n, Noun::Face { .. } | Noun::Timer | Noun::Binding(crate::bindings::Binding::Clock(_)))).is_some();
                    }
                    if !needs_tick && state.child_right.len > 0 {
                        let cf = field::read(state.child_right.as_str(), state.machine);
                        needs_tick = cf.holds(|n| matches!(n, Noun::Face { .. } | Noun::Timer | Noun::Binding(crate::bindings::Binding::Clock(_)))).is_some();
                    }
                    // Shared clock sources may drive displays which contain no local clock noun.
                    let defs = field::read(state.definitions.as_str(), state.machine);
                    needs_tick |= defs.holds(|n| matches!(n, Noun::Binding(bindings::Binding::Clock(_)))).is_some();
                    if needs_tick {
                        dirty = true;
                    }
                }
            }
        }

        if state.play_tick() {
            dirty = true;
        }

        while let Some(mb) = hands::poll_mouse_byte() {
            if let Some(ev) = state.pointer.feed(mb) {
                if ev.moved {
                    dirty = true;
                }
                if ev.left_pressed {
                    state.handle_click(ev.x, ev.y, s, back, font);
                    dirty = true;
                }
            }
        }

        while let Some(sc) = hands::poll_scancode() {
            let Some(k) = kbd.feed(sc) else { continue };
            if state.door_edit != DoorEdit::Off {
                match k {
                    Key::Char(b) => { state.prompt.push(b); }
                    Key::Backspace => { state.prompt.pop(); }
                    Key::Enter => { state.step_door_edit(); }
                    Key::Escape => {
                        state.door_edit = DoorEdit::Off;
                        state.prompt.clear();
                        state.banner.set("door setup cancelled");
                    }
                    _ => {}
                }
                dirty = true;
                continue;
            }
            if state.key_wait {
                match k {
                    Key::Char(b) => { state.prompt.push(b); }
                    Key::Backspace => { state.prompt.pop(); }
                    Key::Enter => { state.take_key(s, back, font); }
                    Key::Escape => {
                        state.key_wait = false;
                        state.prompt.clear();
                        state.pending_ask.clear();
                        state.banner.set("no key typed; nothing asked");
                    }
                    _ => {}
                }
                dirty = true;
                continue;
            }
            // F7 gives the hand the next tool the field puts at the hand.
            if matches!(k, Key::F7) && state.turn_on && !state.shelf_mode {
                let n = crate::film::tools(&field::read(state.live_str(), state.machine)).count();
                if n > 1 {
                    state.hand_tool = (state.hand_tool + 1) % n;
                    state.hand_said();
                    dirty = true;
                }
                continue;
            }
            if matches!(k, Key::F6) && state.door_count > 1 && !state.shelf_mode {
                let next = state.door_sel + 1;
                state.choose_door(next, true);
                dirty = true;
                continue;
            }
            if matches!(k, Key::F8) && state.door_count > 0 && !state.shelf_mode {
                state.begin_door_edit();
                dirty = true;
                continue;
            }
            if matches!(k, Key::F9) && !state.shelf_mode {
                let mut draft = SmallText::<120>::new();
                draft.set(state.prompt.as_str().trim());
                if !draft.is_empty() {
                    state.prompt.clear();
                }
                state.teach_mother(draft.as_str());
                dirty = true;
                continue;
            }
            if state.shelf_mode {
                match k {
                    Key::Up => {
                        state.shelf_sel = state.shelf_sel.saturating_sub(1);
                        dirty = true;
                    }
                    Key::Down => {
                        if state.shelf_sel + 1 < state.shelf_count {
                            state.shelf_sel += 1;
                            dirty = true;
                        }
                    }
                    Key::Enter => {
                        state.load_selected_shelf(s, back, font);
                        dirty = true;
                    }
                    Key::Delete => {
                        if state.shelf_sel < state.shelf_count {
                            let mut nm = SmallText::<32>::new();
                            nm.set(state.shelf[state.shelf_sel].name_str());
                            state.delete_named(nm.as_str());
                            dirty = true;
                        }
                    }
                    Key::Escape | Key::F3 => {
                        state.shelf_mode = false;
                        dirty = true;
                    }
                    _ => {}
                }
            } else if state.web.active && state.web.focus == WebFocus::UrlBar {
                match k {
                    Key::Char(b) => {
                        state.web.url_input.push(b);
                        dirty = true;
                    }
                    Key::Backspace => {
                        state.web.url_input.pop();
                        dirty = true;
                    }
                    Key::Enter => {
                        let u = state.web.url_input;
                        state.web.focus = WebFocus::Page;
                        state.web_cross(u.as_str(), true, s, back, font);
                        dirty = true;
                    }
                    Key::Escape => {
                        state.web.focus = WebFocus::Page;
                        dirty = true;
                    }
                    Key::F2 => {
                        state.keep_live(s, back);
                        dirty = true;
                    }
                    Key::F3 => {
                        state.open_shelf();
                        dirty = true;
                    }
                    Key::F4 => {
                        state.toggle_chat(s);
                        dirty = true;
                    }
                    _ => {}
                }
            } else if state.chat.open && state.chat.focused {
                let vis_rows = s.height.saturating_sub(STAGE_TOP + DOCK_HDR_H + 56) / GLYPH_H;
                let total = state.chat.visual_line_count((DOCK_W.saturating_sub(20)) / 8);
                let max_scroll = total.saturating_sub(vis_rows);
                match k {
                    Key::Up => {
                        state.chat.scroll_up(1, max_scroll);
                        dirty = true;
                    }
                    Key::Down => {
                        state.chat.scroll_down(1);
                        dirty = true;
                    }
                    Key::PageUp => {
                        state.chat.scroll_up(vis_rows.saturating_sub(2).max(1), max_scroll);
                        dirty = true;
                    }
                    Key::PageDown => {
                        state.chat.scroll_down(vis_rows.saturating_sub(2).max(1));
                        dirty = true;
                    }
                    Key::F4 => {
                        state.toggle_chat(s);
                        dirty = true;
                    }
                    Key::F2 => {
                        state.keep_live(s, back);
                        dirty = true;
                    }
                    Key::F3 => {
                        state.open_shelf();
                        dirty = true;
                    }
                    Key::Escape => {
                        state.chat.focused = false;
                        dirty = true;
                    }
                    Key::Char(b) => {
                        state.chat.focused = false;
                        state.prompt.push(b);
                        dirty = true;
                    }
                    Key::Backspace => {
                        state.chat.focused = false;
                        state.prompt.pop();
                        dirty = true;
                    }
                    _ => {}
                }
            } else if state.web.active && state.web.focus == WebFocus::Page {
                match k {
                    Key::CtrlL => {
                        state.web.focus = WebFocus::UrlBar;
                        dirty = true;
                    }
                    Key::Up => {
                        let vis = state.web_visible_rows(s);
                        state.web.scroll_by(-1, state.doc, vis);
                        dirty = true;
                    }
                    Key::Down => {
                        let vis = state.web_visible_rows(s);
                        state.web.scroll_by(1, state.doc, vis);
                        dirty = true;
                    }
                    Key::PageUp => {
                        let vis = state.web_visible_rows(s);
                        state.web.scroll_by(-(vis.saturating_sub(2) as isize), state.doc, vis);
                        dirty = true;
                    }
                    Key::PageDown => {
                        let vis = state.web_visible_rows(s);
                        state.web.scroll_by(vis.saturating_sub(2) as isize, state.doc, vis);
                        dirty = true;
                    }
                    Key::Home => {
                        state.web.scroll = 0;
                        dirty = true;
                    }
                    Key::Tab => {
                        if state.doc.link_count > 0 {
                            state.web.selected_link = (state.web.selected_link + 1) % state.doc.link_count;
                            let ln = state.doc.link_line[state.web.selected_link] as usize;
                            let vis = state.web_visible_rows(s);
                            if ln < state.web.scroll {
                                state.web.scroll = ln;
                            } else if ln >= state.web.scroll + vis {
                                state.web.scroll = ln.saturating_sub(vis.saturating_sub(1));
                            }
                            dirty = true;
                        }
                    }
                    Key::BackTab => {
                        if state.doc.link_count > 0 {
                            state.web.selected_link = (state.web.selected_link + state.doc.link_count - 1) % state.doc.link_count;
                            let ln = state.doc.link_line[state.web.selected_link] as usize;
                            let vis = state.web_visible_rows(s);
                            if ln < state.web.scroll {
                                state.web.scroll = ln;
                            } else if ln >= state.web.scroll + vis {
                                state.web.scroll = ln.saturating_sub(vis.saturating_sub(1));
                            }
                            dirty = true;
                        }
                    }
                    Key::Enter => {
                        if state.web.selected_link < state.doc.link_count {
                            let target = state.doc.links[state.web.selected_link];
                            state.web_cross(target.as_str(), true, s, back, font);
                            dirty = true;
                        }
                    }
                    Key::AltLeft => {
                        if state.web.can_back() {
                            state.web.trail_pos -= 1;
                            let u = state.web.trail[state.web.trail_pos];
                            state.web_cross(u.as_str(), false, s, back, font);
                            dirty = true;
                        }
                    }
                    Key::AltRight => {
                        if state.web.can_forward() {
                            state.web.trail_pos += 1;
                            let u = state.web.trail[state.web.trail_pos];
                            state.web_cross(u.as_str(), false, s, back, font);
                            dirty = true;
                        }
                    }
                    Key::F5 => {
                        let u = UrlBuf::from(state.web.current_url());
                        state.web_cross(u.as_str(), false, s, back, font);
                        dirty = true;
                    }
                    Key::Char(b) => {
                        state.web.focus = WebFocus::Prompt;
                        state.prompt.push(b);
                        dirty = true;
                    }
                    Key::Backspace => {
                        state.web.focus = WebFocus::Prompt;
                        state.prompt.pop();
                        dirty = true;
                    }
                    Key::F2 => {
                        state.keep_live(s, back);
                        dirty = true;
                    }
                    Key::F3 => {
                        state.open_shelf();
                        dirty = true;
                    }
                    Key::F4 => {
                        state.toggle_chat(s);
                        dirty = true;
                    }
                    Key::Escape => {
                        if !state.prompt.is_empty() {
                            state.prompt.clear();
                        } else {
                            state.toss_live();
                        }
                        dirty = true;
                    }
                    _ => {}
                }
            } else if state.days.is_some() && state.days_focused {
                match k {
                    Key::Left | Key::PageUp => {
                        if let Some(ref mut st) = state.days {
                            if st.step_prev() {
                                state.witness_days("key-prev");
                                dirty = true;
                            }
                        }
                    }
                    Key::Right | Key::PageDown => {
                        if let Some(ref mut st) = state.days {
                            if st.step_next() {
                                state.witness_days("key-next");
                                dirty = true;
                            }
                        }
                    }
                    Key::Home => {
                        if let Some(ref mut st) = state.days {
                            if st.return_today() {
                                state.witness_days("key-today");
                                dirty = true;
                            }
                        }
                    }
                    Key::Char(b) => {
                        state.days_focused = false;
                        state.prompt.push(b);
                        dirty = true;
                    }
                    Key::Backspace => {
                        state.days_focused = false;
                        state.prompt.pop();
                        dirty = true;
                    }
                    Key::Enter => {
                        if !state.prompt.is_empty() {
                            state.days_focused = false;
                            state.handle_submit(s, back, font);
                            dirty = true;
                        }
                    }
                    Key::F2 => {
                        state.keep_live(s, back);
                        dirty = true;
                    }
                    Key::F3 => {
                        state.open_shelf();
                        dirty = true;
                    }
                    Key::F4 => {
                        state.toggle_chat(s);
                        dirty = true;
                    }
                    Key::Escape => {
                        if !state.prompt.is_empty() {
                            state.prompt.clear();
                        } else {
                            state.toss_live();
                        }
                        dirty = true;
                    }
                    _ => {}
                }
            } else {
                match k {
                    Key::F4 => {
                        state.toggle_chat(s);
                        dirty = true;
                    }
                    Key::CtrlL => {
                        if state.web.active {
                            state.web.focus = WebFocus::UrlBar;
                            dirty = true;
                        }
                    }
                    // The space key, when a held hand-hold stands on it and nothing is typed.
                    Key::Char(b' ') if state.play_on && state.prompt.is_empty()
                        && crate::transport::space_key(&field::read(state.live_str(), state.machine)).is_some() => {
                        match crate::transport::space_key(&field::read(state.live_str(), state.machine)) {
                            Some(crate::transport::Action::Play) => state.play_start(),
                            Some(crate::transport::Action::Stop) => state.play_stop(),
                            _ => if state.play.playing { state.play_stop(); } else { state.play_start(); },
                        }
                        dirty = true;
                    }
                    Key::Char(b) => {
                        state.prompt.push(b);
                        dirty = true;
                    }
                    Key::Backspace => {
                        state.prompt.pop();
                        dirty = true;
                    }
                    Key::Enter => {
                        state.handle_submit(s, back, font);
                        dirty = true;
                    }
                    Key::F2 => {
                        state.keep_live(s, back);
                        dirty = true;
                    }
                    Key::F3 => {
                        state.open_shelf();
                        dirty = true;
                    }
                    Key::Tab | Key::BackTab => {
                        if state.is_live_workspace() {
                            state.toggle_focus(!state.focus_right);
                            dirty = true;
                        }
                    }
                    Key::Escape => {
                        if !state.prompt.is_empty() {
                            state.prompt.clear();
                        } else {
                            state.toss_live();
                        }
                        dirty = true;
                    }
                    _ => {}
                }
            }
        }

        if dirty {
            let t0 = hands::millis();
            state.draw(s, back, font);
            if state.play.playing && state.witness {
                let mut w = SmallText::<64>::new();
                let _ = write!(w, "transport: drew in {} ms\r\n", hands::millis() - t0);
                hands::send(w.as_str());
            }
            dirty = false;
        }
        core::hint::spin_loop();
    }
}

/// A black frame of the given size, as the canonical BMP a ship writes.
fn black_bmp(out: &mut [u8], w: usize, h: usize) -> usize {
    let stride = (w * 3 + 3) & !3;
    let n = 54 + stride * h;
    if n > out.len() { return 0; }
    out[..n].fill(0);
    out[0] = b'B';
    out[1] = b'M';
    out[2..6].copy_from_slice(&(n as u32).to_le_bytes());
    out[10..14].copy_from_slice(&54u32.to_le_bytes());
    out[14..18].copy_from_slice(&40u32.to_le_bytes());
    out[18..22].copy_from_slice(&(w as u32).to_le_bytes());
    out[22..26].copy_from_slice(&(h as u32).to_le_bytes());
    out[26..28].copy_from_slice(&1u16.to_le_bytes());
    out[28..30].copy_from_slice(&24u16.to_le_bytes());
    out[34..38].copy_from_slice(&((stride * h) as u32).to_le_bytes());
    n
}
