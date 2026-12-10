//! read — the field's words, read with no hardware at all. It knows the nouns the Windows
//! substrate holds in Metal.cs (clock and timer) and Browser.cs (trail, address, crossing,
//! page, follow, confession), and says the same honest reasons when it cannot hold one.
//! Anything else is not holdable by this substrate, and the strip says so; nothing is guessed.

use core::fmt::{self, Write};

pub const MAX: usize = 24;

/// Which host holds the field. The reader and Mother are the same everywhere; only what
/// they say about the machine's own clock, screen and witness differs. Metal unless the
/// host says otherwise at start, so bare metal's words never change.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Host {
    Metal,
    Desktop,
}

static HOST: core::sync::atomic::AtomicU8 = core::sync::atomic::AtomicU8::new(0);

pub fn set_host(h: Host) {
    HOST.store(h as u8, core::sync::atomic::Ordering::Relaxed);
}

pub fn host() -> Host {
    match HOST.load(core::sync::atomic::Ordering::Relaxed) {
        1 => Host::Desktop,
        _ => Host::Metal,
    }
}

impl Host {
    pub fn name(self) -> &'static str {
        match self {
            Host::Metal => "trio-metal",
            Host::Desktop => "trio-desktop",
        }
    }
    fn time_of_day(self) -> &'static str {
        match self {
            Host::Metal => "the time of day is the clock chip's own; it knows no time zone",
            Host::Desktop => "the time of day is this computer's, in its own time zone",
        }
    }
    fn calendar_date(self) -> &'static str {
        match self {
            Host::Metal => "the calendar date is the clock chip's own (UTC); it knows no time zone",
            Host::Desktop => "the calendar date is this computer's, in its own time zone",
        }
    }
    fn witness(self) -> &'static str {
        match self {
            Host::Metal => "witness: this strip also goes out the serial line, for tests",
            Host::Desktop => "witness: this strip also goes to the terminal, for tests",
        }
    }
}

/// Somewhere the strip is written with a size: there is no heap, so it must say how much
/// room it has left, and the strip never runs out of room without saying so.
pub trait Room: Write {
    fn room(&self) -> usize;
}

/// Measures what a sentence would take, without writing it anywhere.
struct Count(usize);

impl Write for Count {
    fn write_str(&mut self, s: &str) -> fmt::Result {
        self.0 += s.len();
        Ok(())
    }
}

/// What the strip always keeps free for what it says after the unheld list.
const TAIL: usize = 420;

#[derive(Clone, Copy)]
pub struct Machine {
    pub pixels: bool,
    pub canvas: bool,
    pub clock: bool,
    pub keys: bool,
    pub pointer: bool,
    pub network: bool,
    pub disk: bool,
    pub sound: bool,
}

/// Canvas hundredths stored in milli-hundredths: 100.000 = 100_000.
pub const CANVAS_MAX: i32 = 100_000;

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct Rgb(pub u8, pub u8, pub u8);

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum ShapeKind {
    Tile { x1: i32, y1: i32, x2: i32, y2: i32, r: i32 },
    Bar { x1: i32, y1: i32, x2: i32, y2: i32, r: i32 },
    Disc { cx: i32, cy: i32, d: i32 },
    Wedge { x1: i32, y1: i32, x2: i32, y2: i32, x3: i32, y3: i32 },
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct Shape {
    pub color: Rgb,
    pub kind: ShapeKind,
}

/// Named inks, matching PictureWords / Inks.Of / ZoneColors.Of in the Windows substrate.
pub fn ink(name: &str) -> Option<Rgb> {
    if name.eq_ignore_ascii_case("midnight") {
        Some(Rgb(26, 26, 34))
    } else if name.eq_ignore_ascii_case("purple") {
        Some(Rgb(167, 139, 250))
    } else if name.eq_ignore_ascii_case("gold") {
        Some(Rgb(232, 180, 74))
    } else if name.eq_ignore_ascii_case("teal") {
        Some(Rgb(79, 209, 197))
    } else if name.eq_ignore_ascii_case("coral") {
        Some(Rgb(242, 125, 114))
    } else if name.eq_ignore_ascii_case("pink") {
        Some(Rgb(236, 106, 156))
    } else if name.eq_ignore_ascii_case("blue") {
        Some(Rgb(106, 155, 245))
    } else if name.eq_ignore_ascii_case("white") {
        Some(Rgb(255, 255, 255))
    } else if name.eq_ignore_ascii_case("black") {
        Some(Rgb(16, 16, 20))
    } else if name.eq_ignore_ascii_case("gray") || name.eq_ignore_ascii_case("grey") {
        Some(Rgb(120, 120, 130))
    } else if name.eq_ignore_ascii_case("green") {
        Some(Rgb(119, 181, 76))
    } else if name.eq_ignore_ascii_case("yellow") {
        Some(Rgb(240, 194, 47))
    } else if name.eq_ignore_ascii_case("red") {
        Some(Rgb(214, 74, 60))
    } else {
        None
    }
}

#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub enum Noun<'a> {
    Frame { url: &'a str },
    /// A ship's result shown inside a window: `[frame]` inside [preview].
    Shown { ship: &'a str },
    /// Material in the store: `a clip "sample.avi"`.
    Clip { file: &'a str },
    Environment { bytes: u64 },
    Ship(crate::harbour::Ship<'a>),
    Window(crate::window::Window<'a>),
    /// `a hand-hold for play`, `for stop` or `for play and stop`: inside a window, or the space key.
    Button(crate::transport::Button<'a>),
    /// `a playhead over [clip]` inside a window.
    Playhead(crate::transport::Playhead<'a>),
    /// `a list of [a], [b]` inside a window.
    List(crate::transport::List<'a>),
    /// The lived cut grammar (film.rs): `a film, …` in the workspace.
    Film(crate::film::Film),
    /// `a reel from "file"` on the shelf.
    Reel { file: &'a str },
    /// `[a], [b], in turn`, inside [film], the picture lane.
    Turn(crate::film::Turn<'a>),
    /// `[reel] for N seconds` or `black for N seconds`, inside [turn].
    Piece(crate::film::Piece<'a>),
    /// `a razor` or `an eraser`, at the hand, over [turn].
    Tool(crate::film::Tool<'a>),
    Binding(crate::bindings::Binding<'a>),
    Face { seconds: bool },
    Timer,
    Trail,
    Address { initial: &'a str },
    Crossing,
    Page,
    Follow,
    Confession,
    Store,
    Shape(Shape),
    /// `ai` is an address, or `[name]`: the AI through a door or a choice of doors.
    Mother { ai: &'a str },
    Door(crate::door::Door<'a>),
    Choice(crate::door::Choice<'a>),
    ChildField { name: &'a str },
    DaysMonth { sunday_first: bool, today_badge: bool },
    DaysHeading,
    DaysYear,
    DaysTodayLine,
    DaysReturning,
    Tone,
    Heard { material: &'a str },
}

impl<'a> Noun<'a> {
    fn name(self) -> &'static str {
        match self {
            Noun::Frame { .. } => "video frame",
            Noun::Shown { .. } => "shown frame",
            Noun::Clip { .. } => "clip",
            Noun::Environment { .. } => "environment",
            Noun::Ship(_) => "ship",
            Noun::Window(_) => "window",
            Noun::Button(_) => "hand-hold",
            Noun::Playhead(_) => "playhead",
            Noun::List(_) => "list",
            Noun::Film(_) => "film",
            Noun::Reel { .. } => "reel",
            Noun::Turn(_) => "turn",
            Noun::Piece(p) => if p.black() { "black" } else { "piece" },
            Noun::Tool(t) => if t.razor { "razor" } else { "eraser" },
            Noun::Binding(_) => "bound value or text",
            Noun::Face { .. } => "face",
            Noun::Timer => "timer",
            Noun::Trail => "trail",
            Noun::Address { .. } => "address",
            Noun::Crossing => "crossing",
            Noun::Page => "page",
            Noun::Follow => "follow",
            Noun::Confession => "confession",
            Noun::Store => "the store",
            Noun::Shape(s) => match s.kind {
                ShapeKind::Tile { .. } => "rounded tile",
                ShapeKind::Bar { .. } => "rounded bar",
                ShapeKind::Disc { .. } => "disc",
                ShapeKind::Wedge { .. } => "wedge",
            },
            Noun::Mother { .. } => "the mother",
            Noun::Door(_) => "door",
            Noun::Choice(_) => "choice of doors",
            Noun::ChildField { .. } => "child field",
            Noun::DaysMonth { .. } => "month",
            Noun::DaysHeading => "heading",
            Noun::DaysYear => "year",
            Noun::DaysTodayLine => "today-line",
            Noun::DaysReturning => "returning",
            Noun::Tone => "tone",
            Noun::Heard { .. } => "heard",
        }
    }

    /// A frame in a window, whether it crossed the HTTP border or a ship decoded it.
    pub fn is_frame(self) -> bool {
        matches!(self, Noun::Frame { .. } | Noun::Shown { .. })
    }

    pub fn is_sound(self) -> bool {
        matches!(self, Noun::Tone | Noun::Heard { .. })
    }

    pub fn is_days(self) -> bool {
        matches!(
            self,
            Noun::DaysMonth { .. }
                | Noun::DaysHeading
                | Noun::DaysYear
                | Noun::DaysTodayLine
                | Noun::DaysReturning
        )
    }

    pub fn is_browser(self) -> bool {
        matches!(
            self,
            Noun::Trail | Noun::Address { .. } | Noun::Crossing | Noun::Page | Noun::Follow | Noun::Confession
        )
    }

    pub fn is_picture(self) -> bool {
        matches!(self, Noun::Store | Noun::Shape(_) | Noun::Window(_))
    }

    pub fn is_mother(self) -> bool {
        matches!(self, Noun::Mother { .. })
    }

    pub fn is_workspace(self) -> bool {
        matches!(self, Noun::ChildField { .. })
    }

    fn place_why(self) -> &'static str {
        match self {
            Noun::Frame { .. } => "a video frame stands inside [a window]",
            Noun::Shown { .. } => "a shown frame stands inside [a window]",
            Noun::Clip { .. } => "a clip stands in the store",
            Noun::Environment { .. } => "an environment stands in the harbour",
            Noun::Ship(_) => "a ship stands inside an environment Mother holds: inside [mother.name]",
            Noun::Window(_) => "a window needs canvas bounds",
            Noun::Button(_) | Noun::Playhead(_) | Noun::List(_) => "a control stands inside [a window], from x,y to x,y",
            Noun::Film(_) => "a film stands in the workspace",
            Noun::Reel { .. } => "a reel waits on the shelf",
            Noun::Turn(_) => "a turn stands inside [a film], in the picture lane",
            Noun::Piece(_) => "a piece stands inside [a turn]",
            Noun::Tool(_) => "a razor or an eraser stands at the hand, over [a turn]",
            Noun::Binding(_) => "values stand at the clock or the field itself; text stands at pixels, at x,y, size 1..8",
            Noun::Face { .. } => "the time of day is shown only on pixels, at the middle or under a shown result",
            Noun::Timer => "the seconds awake are shown only on pixels, at the middle or under a shown result",
            Noun::Trail => "the trail stands above the page, at the left",
            Noun::Address { .. } => "the address bar stands above the page, beside [trail]",
            Noun::Crossing => "a crossing stands at the border",
            Noun::Page => "the page takes the wide remain of the workspace",
            Noun::Follow => "follow stands on each link inside [page]",
            Noun::Confession => "the confession stands beneath [page]",
            Noun::Store => "a kept picture stands on the canvas",
            Noun::Shape(_) => "explicit above ordering is not held by this bare substrate",
            Noun::Mother { .. } => "the mother stands on the canvas",
            Noun::Door(_) => "a door stands in the border",
            Noun::Choice(_) => "a choice of doors stands inside [mother]",
            Noun::ChildField { .. } => "a child field stands on the left half or the right half",
            Noun::DaysMonth { .. } => "the month needs a place in there",
            Noun::DaysHeading => "the heading needs a place in there",
            Noun::DaysYear => "the year stands inside [a heading], after the name",
            Noun::DaysTodayLine => "today's line stands inside [a heading], beneath the name",
            Noun::DaysReturning => "the returning controls need a place in there",
            Noun::Tone => "a built-in tone stands only in the image, inside Mother",
            Noun::Heard { .. } => "a tone plays only on sound out",
        }
    }
}

#[derive(Clone, Copy, PartialEq, Eq)]
pub enum Place<'a> {
    Values,
    TextAt { x: u8, y: u8, scale: u8 },
    Middle,
    Under(&'a str),
    AboveLeft,
    Beside(&'a str),
    Border,
    Remain,
    Inside(&'a str),
    Beneath(&'a str),
    Canvas,
    LeftHalf,
    RightHalf,
    DaysStage,
    InsideHeadingAfter(&'a str),
    InsideHeadingBeneath(&'a str),
    Image,
    SoundOut,
}

#[derive(Clone, Copy)]
pub enum RefWhy {
    Nobody,
    Twice,
    Itself,
    NotShown,
    NotHeld,
}

#[derive(Clone, Copy)]
pub enum Why<'a> {
    Frame(&'static str),
    Harbour(&'static str),
    Window(&'static str),
    Binding(&'static str),
    Door(&'static str),
    DoorRef(Noun<'a>, RefWhy, &'a str),
    NoNoun(&'a str),
    Unread(Noun<'a>, &'a str, bool),
    Place(Noun<'a>),
    NotOffered(Noun<'a>, &'static str),
    Ref(Noun<'a>, RefWhy, &'a str),
    MaterialRef(Noun<'a>, RefWhy, &'a str),
    StoreRefused(&'static str),
    DaysRefused(Noun<'a>, &'static str),
    SoundRefused(Noun<'a>, &'static str),
    /// A film word read but refused by its own rule.
    Cut(Noun<'a>, &'static str),
    /// A film word refused before it was read whole.
    CutWords(&'static str),
    TooLong,
}

impl fmt::Display for Why<'_> {
    fn fmt(&self, f: &mut fmt::Formatter) -> fmt::Result {
        match *self {
            Why::Frame(reason) => write!(f, "video frame: {}", reason),
            Why::Harbour(reason) => write!(f, "harbour: {}", reason),
            Why::Window(reason) => write!(f, "window: {}", reason),
            Why::Binding(reason) => write!(f, "binding: {}", reason),
            Why::Door(reason) => write!(f, "door: {}", reason),
            Why::DoorRef(n, why, x) => match why {
                RefWhy::Nobody => write!(f, "{}: its door [{}] is named by no intention", n.name(), x),
                RefWhy::Twice => write!(f, "{}: its door [{}] is named twice", n.name(), x),
                RefWhy::Itself => write!(f, "{}: its door [{}] is itself", n.name(), x),
                RefWhy::NotShown => write!(f, "{}: [{}] is not {}", n.name(), x, if matches!(n, Noun::Mother { .. }) { "a door or a choice of doors" } else { "a door" }),
                RefWhy::NotHeld => write!(f, "{}: its door [{}] is not held", n.name(), x),
            },
            Why::NoNoun(p) => write!(f, "no noun begins with “{}”", p),
            Why::Unread(n, p, twice) => write!(f, "{}: unread — {}{}", n.name(), p, if twice { " (said twice)" } else { "" }),
            Why::Place(n) => write!(f, "{}: {}", n.name(), n.place_why()),
            Why::NotOffered(n, place) => write!(f, "{}: the machine does not offer {}", n.name(), place),
            Why::Ref(n, why, x) => match why {
                RefWhy::Nobody => write!(f, "{}: its place [{}] is named by no intention", n.name(), x),
                RefWhy::Twice => write!(f, "{}: its place [{}] is named twice", n.name(), x),
                RefWhy::Itself => write!(f, "{}: its place [{}] is itself", n.name(), x),
                RefWhy::NotShown => write!(f, "{}: its place [{}] is not the right kind of intention", n.name(), x),
                RefWhy::NotHeld => write!(f, "{}: its place [{}] is not held", n.name(), x),
            },
            Why::MaterialRef(n, why, x) => match why {
                RefWhy::Nobody => write!(f, "{}: its material [{}] is named by no intention", n.name(), x),
                RefWhy::Twice => write!(f, "{}: its material [{}] is named twice", n.name(), x),
                RefWhy::Itself => write!(f, "{}: its material [{}] is itself", n.name(), x),
                RefWhy::NotShown => write!(f, "{}: its material [{}] is not {}", n.name(), x, match n {
                    Noun::Ship(_) | Noun::Playhead(_) | Noun::List(_) => "a clip",
                    Noun::Piece(_) => "a reel",
                    Noun::Turn(_) => "a piece standing inside this turn",
                    Noun::Button(_) => "a playhead",
                    Noun::Shown { .. } => "a ship",
                    _ => "a tone",
                }),
                RefWhy::NotHeld => write!(f, "{}: its material [{}] is not held", n.name(), x),
            },
            Why::StoreRefused(reason) => write!(f, "the store: {}", reason),
            Why::DaysRefused(n, reason) => write!(f, "{}: {}", n.name(), reason),
            Why::SoundRefused(n, reason) => write!(f, "{}: {}", n.name(), reason),
            Why::Cut(n, reason) => write!(f, "{}: {}", n.name(), reason),
            Why::CutWords(reason) => write!(f, "cut: {}", reason),
            Why::TooLong => write!(f, "more than this hand can read at once"),
        }
    }
}

#[derive(Clone, Copy)]
pub struct Intention<'a> {
    pub there: &'a str,
    pub that: &'a str,
    pub result: &'a str,
    pub outside: bool,
    pub noun: Option<Noun<'a>>,
    pub place: Place<'a>,
    pub why: Option<Why<'a>>,
}

impl<'a> Intention<'a> {
    const EMPTY: Intention<'a> = Intention {
        there: "",
        that: "",
        result: "",
        outside: false,
        noun: None,
        place: Place::Middle,
        why: None,
    };

    pub fn held(&self) -> bool {
        !self.outside && self.noun.is_some() && self.why.is_none()
    }

    /// The name its result gives it: up to a dash, one bracket pair stripped.
    pub fn name(&self) -> &'a str {
        let r = cut_at_dash(self.result).trim();
        if r.len() > 1 && r.starts_with('[') && r.ends_with(']') {
            r[1..r.len() - 1].trim()
        } else {
            r
        }
    }

    /// How the strip names it: its result, up to a dash.
    pub fn short(&self) -> &'a str {
        cut_at_dash(self.result).trim()
    }
}

pub struct Field<'a> {
    pub name: &'a str,
    pub all: [Intention<'a>; MAX],
    pub count: usize,
    pub overflow: bool,
}

impl<'a> Field<'a> {
    pub fn intentions(&self) -> &[Intention<'a>] {
        &self.all[..self.count]
    }
    pub fn holds(&self, noun: fn(Noun<'a>) -> bool) -> Option<Noun<'a>> {
        self.intentions().iter().filter(|i| i.held()).filter_map(|i| i.noun).find(|n| noun(*n))
    }
    pub fn place_of(&self, noun: fn(Noun<'a>) -> bool) -> Place<'a> {
        self.intentions()
            .iter()
            .find(|i| i.held() && i.noun.map_or(false, noun))
            .map_or(Place::Middle, |i| i.place)
    }
    pub fn holdable(&self) -> usize {
        self.intentions().iter().filter(|i| !i.outside).count()
    }
    pub fn held(&self) -> usize {
        self.intentions().iter().filter(|i| i.held()).count()
    }
    pub fn has_browser(&self) -> bool {
        self.intentions()
            .iter()
            .any(|i| i.noun.map_or(false, Noun::is_browser))
    }
    pub fn holds_browser(&self) -> bool {
        self.intentions()
            .iter()
            .any(|i| i.held() && i.noun.map_or(false, Noun::is_browser))
    }
    pub fn has_picture(&self) -> bool {
        self.intentions()
            .iter()
            .any(|i| i.noun.map_or(false, Noun::is_picture))
    }
    pub fn has_mother(&self) -> bool {
        self.intentions()
            .iter()
            .any(|i| i.noun.map_or(false, Noun::is_mother))
    }
    /// The held doors Mother's AI stands for, through `[name]`: one door, or each door of a
    /// choice, in the order written. Each comes with its own name.
    pub fn doors(&self, through: &str, out: &mut [(&'a str, crate::door::Door<'a>); crate::door::CHOICE_MAX]) -> usize {
        let x = through.trim().trim_start_matches('[').trim_end_matches(']');
        let find = |n: &str| self.intentions().iter().find(|i| i.held() && i.name().eq_ignore_ascii_case(n)).copied();
        let mut count = 0;
        match find(x).and_then(|i| i.noun) {
            Some(Noun::Door(d)) => {
                out[0] = (find(x).map_or("", |i| i.name()), d);
                count = 1;
            }
            Some(Noun::Choice(c)) => {
                for member in c.names() {
                    if let Some(i) = find(member) {
                        if let Some(Noun::Door(d)) = i.noun {
                            if count < out.len() {
                                out[count] = (i.name(), d);
                                count += 1;
                            }
                        }
                    }
                }
            }
            _ => {}
        }
        count
    }
    pub fn holds_mother(&self) -> Option<&'a str> {
        for it in self.intentions() {
            if it.held() {
                if let Some(Noun::Mother { ai }) = it.noun {
                    return Some(ai);
                }
            }
        }
        None
    }
    pub fn has_workspace(&self) -> bool {
        self.intentions()
            .iter()
            .any(|i| i.noun.map_or(false, Noun::is_workspace))
    }
    pub fn holds_workspace(&self) -> bool {
        self.intentions()
            .iter()
            .any(|i| i.held() && i.noun.map_or(false, Noun::is_workspace))
    }
    pub fn has_days(&self) -> bool {
        self.intentions()
            .iter()
            .any(|i| i.noun.map_or(false, Noun::is_days))
    }
    pub fn holds_days(&self) -> bool {
        self.intentions()
            .iter()
            .any(|i| i.held() && i.noun.map_or(false, Noun::is_days))
    }
    pub fn has_sound(&self) -> bool {
        self.intentions()
            .iter()
            .any(|i| i.noun.map_or(false, Noun::is_sound))
    }
    pub fn holds_sound(&self) -> bool {
        self.intentions()
            .iter()
            .any(|i| i.held() && matches!(i.noun, Some(Noun::Heard { .. })))
    }
    /// Marks any held Tone intention unheld with a concrete WAV refusal reason and cascades
    /// so dependent Heard intentions fall with it.
    pub fn refuse_tone(&mut self, reason: &'static str) {
        for it in &mut self.all[..self.count] {
            if it.held() && matches!(it.noun, Some(Noun::Tone)) {
                it.why = Some(Why::SoundRefused(Noun::Tone, reason));
            }
        }
        cascade(self);
    }
    /// Marks any held Heard intention unheld with a concrete hardware/playback failure reason.
    pub fn refuse_heard(&mut self, reason: &'static str) {
        for it in &mut self.all[..self.count] {
            if it.held() {
                if let Some(n @ Noun::Heard { .. }) = it.noun {
                    it.why = Some(Why::SoundRefused(n, reason));
                }
            }
        }
    }
    /// Marks every held Days intention unheld when the RTC failed to offer a valid civil date.
    pub fn refuse_days_date(&mut self, reason: &'static str) {
        for it in &mut self.all[..self.count] {
            if it.held() {
                if let Some(n) = it.noun {
                    if n.is_days() {
                        it.why = Some(Why::DaysRefused(n, reason));
                    }
                }
            }
        }
    }
    pub fn child_on(&self, left: bool) -> Option<&'a str> {
        let want = if left { Place::LeftHalf } else { Place::RightHalf };
        for it in self.intentions() {
            if it.held() && it.place == want {
                if let Some(Noun::ChildField { name }) = it.noun {
                    return Some(name);
                }
            }
        }
        None
    }
    pub fn asks_store(&self) -> bool {
        self.intentions()
            .iter()
            .any(|i| matches!(i.noun, Some(Noun::Store)))
    }
    /// Marks any held Store intention unheld with a concrete runtime reason (e.g. foreign
    /// disk refused, or write/read-back verification failed), before the strip is spoken.
    pub fn refuse_store(&mut self, reason: &'static str) {
        for it in &mut self.all[..self.count] {
            if it.held() && matches!(it.noun, Some(Noun::Store)) {
                it.why = Some(Why::StoreRefused(reason));
            }
        }
    }
    pub fn initial_address(&self) -> &'a str {
        for it in self.intentions() {
            if let Some(Noun::Address { initial }) = it.noun {
                if !initial.is_empty() {
                    return initial;
                }
            }
        }
        "https://example.com"
    }
}

/// Reads the field's text against the machine as the hands found it.
pub fn read<'a>(text: &'a str, m: Machine) -> Field<'a> {
    read_in(text, m, None)
}

/// Reads local intentions with a borrowed Mother scope; never imports its intentions.
pub fn read_in<'a>(text: &'a str, m: Machine, shared: Option<&crate::bindings::Scope<'_>>) -> Field<'a> {
    let mut f = Field { name: "", all: [Intention::EMPTY; MAX], count: 0, overflow: false };
    let mut current: Option<Intention<'a>> = None;
    for line in text.lines() {
        let line = line.trim();
        if let Some(v) = key(line, "field:") {
            f.name = v;
        } else if let Some(v) = key(line, "there:") {
            if let Some(it) = current.take() {
                push(&mut f, it);
            }
            current = Some(Intention { there: v, ..Intention::EMPTY });
        } else if let Some(v) = key(line, "that:") {
            if let Some(it) = current.as_mut() {
                it.that = v;
            }
        } else if let Some(v) = key(line, "result:") {
            if let Some(it) = current.as_mut() {
                it.result = v;
            }
        }
    }
    if let Some(it) = current.take() {
        push(&mut f, it);
    }
    for i in 0..f.count {
        let it = &mut f.all[i];
        if starts_with_ci(it.there.trim(), "outside") {
            it.outside = true;
            continue;
        }
        reading(it, m);
    }
    cascade(&mut f);
    crate::bindings::validate_in(&mut f, shared);
    f
}

fn push<'a>(f: &mut Field<'a>, it: Intention<'a>) {
    if f.count < MAX {
        f.all[f.count] = it;
        f.count += 1;
    } else {
        f.overflow = true;
    }
}

fn key<'a>(line: &'a str, k: &str) -> Option<&'a str> {
    if starts_with_ci(line, k) { Some(line[k.len()..].trim()) } else { None }
}

/// One intention against the known nouns: its head, its pieces, its place, the machine.
fn reading<'a>(it: &mut Intention<'a>, m: Machine) {
    if crate::harbour::claims_clip(it.that) {
        match crate::harbour::clip(it.there, it.that) {
            Ok(file) => {
                let noun = Noun::Clip { file };
                it.noun = Some(noun);
                it.place = Place::Values;
                if !m.disk { it.why = Some(Why::NotOffered(noun, "a disk")); }
            }
            Err(reason) => it.why = Some(Why::Harbour(reason)),
        }
        return;
    }
    if let Some((ship, target)) = crate::harbour::shown(it.there, it.that) {
        let noun = Noun::Shown { ship };
        it.noun = Some(noun);
        it.place = Place::Inside(target);
        if !m.canvas { it.why = Some(Why::NotOffered(noun, "a pixel canvas")); }
        return;
    }
    if crate::harbour::claims_environment(it.that) {
        match crate::harbour::environment(it.there, it.that) {
            Ok(bytes) => { it.noun = Some(Noun::Environment { bytes }); it.place = Place::Values; }
            Err(reason) => it.why = Some(Why::Harbour(reason)),
        }
        return;
    }
    if crate::harbour::claims_ship(it.that) {
        match crate::harbour::ship(it.there, it.that) {
            Ok(s) => {
                let noun = Noun::Ship(s);
                it.noun = Some(noun);
                it.place = Place::Values;
                if !m.disk {
                    it.why = Some(Why::NotOffered(noun, "a disk"));
                }
            }
            Err(reason) => it.why = Some(Why::Harbour(reason)),
        }
        return;
    }
    if crate::film::claims_film(it.that) || crate::film::claims_reel(it.that) || crate::film::claims_turn(it.that)
        || crate::film::claims_piece(it.that) || crate::film::claims_tool(it.that) {
        let read = if crate::film::claims_film(it.that) {
            crate::film::film(it.there, it.that).map(Noun::Film)
        } else if crate::film::claims_reel(it.that) {
            crate::film::reel(it.there, it.that).map(|file| Noun::Reel { file })
        } else if crate::film::claims_turn(it.that) {
            crate::film::turn(it.there, it.that).map(Noun::Turn)
        } else if crate::film::claims_piece(it.that) {
            crate::film::piece(it.there, it.that).map(Noun::Piece)
        } else {
            crate::film::tool(it.there, it.that).map(Noun::Tool)
        };
        match read {
            Ok(noun) => {
                it.noun = Some(noun);
                it.place = place_for(noun, it.there).unwrap_or(Place::Values);
                if matches!(noun, Noun::Reel { .. }) && !m.disk { it.why = Some(Why::NotOffered(noun, "a disk")); }
                else if matches!(noun, Noun::Tool(_)) && !m.pointer { it.why = Some(Why::NotOffered(noun, "a pointer")); }
            }
            Err(reason) => it.why = Some(Why::CutWords(reason)),
        }
        return;
    }
    if crate::frame::claims(it.that.trim()) {
        match crate::frame::parse(it.that) {
            Ok(url) => {
                let noun=Noun::Frame {url};
                it.noun=Some(noun);
                if let Some(target)=bracket_after(it.there.trim(),"inside [") { it.place=Place::Inside(target); }
                else {it.why=Some(Why::Place(noun));return;}
                if !m.canvas {it.why=Some(Why::NotOffered(noun,"a pixel canvas"));}
                else if !m.network {it.why=Some(Why::NotOffered(noun,"a network"));}
            }
            Err(reason)=>it.why=Some(Why::Frame(reason)),
        }
        return;
    }
    if crate::transport::claims_button(it.that) || crate::transport::claims_playhead(it.that) || crate::transport::claims_list(it.that) {
        let read = if crate::transport::claims_button(it.that) {
            crate::transport::button(it.there, it.that).map(Noun::Button)
        } else if crate::transport::claims_list(it.that) {
            crate::transport::list(it.there, it.that).map(Noun::List)
        } else {
            crate::transport::playhead(it.there, it.that).map(Noun::Playhead)
        };
        match read {
            Ok(noun) => {
                it.noun = Some(noun);
                it.place = place_for(noun, it.there).unwrap_or(Place::Canvas);
                if !m.canvas { it.why = Some(Why::NotOffered(noun, "a pixel canvas")); }
                else if !m.clock && !matches!(noun, Noun::List(_)) { it.why = Some(Why::NotOffered(noun, "a clock")); }
                else if matches!(noun, Noun::Button(b) if b.key) { if !m.keys { it.why = Some(Why::NotOffered(noun, "keys")); } }
                else if matches!(noun, Noun::Button(_) | Noun::List(_)) && !m.pointer { it.why = Some(Why::NotOffered(noun, "a pointer")); }
            }
            Err(reason) => it.why = Some(Why::Window(reason)),
        }
        return;
    }
    if crate::door::claims_door(it.that) || crate::door::claims_choice(it.that) {
        let read = if crate::door::claims_door(it.that) {
            crate::door::door(it.there, it.that).map(Noun::Door)
        } else {
            crate::door::choice(it.there, it.that).map(Noun::Choice)
        };
        match read {
            Ok(noun) => {
                it.noun = Some(noun);
                it.place = match noun {
                    Noun::Choice(c) => Place::Inside(c.inside),
                    _ => Place::Border,
                };
                if !m.network { it.why = Some(Why::NotOffered(noun, "a network")); }
            }
            Err(reason) => it.why = Some(Why::Door(reason)),
        }
        return;
    }
    if crate::window::claims(it.that) {
        match crate::window::parse(it.there, it.that) {
            Ok(w) => {
                let noun = Noun::Window(w);
                it.noun = Some(noun);
                it.place = Place::Canvas;
                if !m.canvas { it.why = Some(Why::NotOffered(noun, "a pixel canvas")); }
            }
            Err(reason) => it.why = Some(Why::Window(reason)),
        }
        return;
    }
    match crate::bindings::parse(it.that.trim()) {
        Ok(Some(b)) => {
            it.noun = Some(Noun::Binding(b));
            it.place = match crate::bindings::place(b, it.there.trim()) {
                Some(p) => p,
                None => { it.why = Some(Why::Place(Noun::Binding(b))); return; }
            };
            use crate::bindings::Binding;
            if matches!(b, Binding::Clock(_)) && !m.clock {
                it.why = Some(Why::NotOffered(Noun::Binding(b), "a clock"));
            } else if matches!(b, Binding::Show { .. }) && !m.canvas {
                it.why = Some(Why::NotOffered(Noun::Binding(b), "a pixel canvas"));
            }
            return;
        }
        Err(reason) => { it.why = Some(Why::Binding(reason)); return; }
        Ok(None) => {}
    }
    // Picture and mother clauses carry commas/addresses, so they are read from the raw that-clause.
    let noun = if let Some(n) = mother_noun(it.that.trim(), it) {
        n
    } else if it.why.is_some() {
        return;
    } else if let Some(n) = child_field_noun(it.that.trim(), it) {
        n
    } else if it.why.is_some() {
        return;
    } else if let Some(n) = picture_noun(it.that.trim(), it) {
        n
    } else if it.why.is_some() {
        return;
    } else {
        let mut p = [""; 8];
        let n = match pieces(it.that, &mut p) {
            Some(n) => n,
            None => {
                it.why = Some(Why::TooLong);
                return;
            }
        };
        if n == 0 {
            it.why = Some(Why::NoNoun(""));
            return;
        }
        let p = &p[..n];

        if let Some(seconds) = face(p) {
            Noun::Face { seconds }
        } else if same(p[0], "the seconds since the machine woke") {
            let mut said = false;
            for piece in &p[1..] {
                if !same(piece, "counting up") {
                    it.noun = Some(Noun::Timer);
                    it.why = Some(Why::Unread(Noun::Timer, piece, false));
                    return;
                }
                if said {
                    it.noun = Some(Noun::Timer);
                    it.why = Some(Why::Unread(Noun::Timer, piece, true));
                    return;
                }
                said = true;
            }
            Noun::Timer
        } else if let Some(n) = browser_noun(p, it) {
            n
        } else if let Some(n) = days_noun(p, it) {
            n
        } else if let Some(n) = sound_noun(p, it) {
            n
        } else {
            if it.why.is_none() {
                it.why = Some(Why::NoNoun(p[0]));
            }
            return;
        }
    };
    it.noun = Some(noun);

    match place_for(noun, it.there) {
        Some(at) => it.place = at,
        None => {
            it.why = Some(Why::Place(noun));
            return;
        }
    }

    match noun {
        Noun::Frame {..} | Noun::Shown { .. } | Noun::Clip { .. } | Noun::Environment { .. } | Noun::Ship(_) | Noun::Button(_) | Noun::Playhead(_) | Noun::List(_) | Noun::Door(_) | Noun::Choice(_) => {},
        Noun::Film(_) | Noun::Reel { .. } | Noun::Turn(_) | Noun::Piece(_) | Noun::Tool(_) => {},
        Noun::Binding(_) => {}
        Noun::Face { .. } | Noun::Timer => {
            if !m.pixels {
                it.why = Some(Why::NotOffered(noun, "pixels"));
            } else if !m.clock {
                it.why = Some(Why::NotOffered(noun, "a clock"));
            }
        }
        Noun::Trail | Noun::Address { .. } | Noun::Page | Noun::Follow => {
            if !m.pixels {
                it.why = Some(Why::NotOffered(noun, "pixels"));
            } else if !m.keys {
                it.why = Some(Why::NotOffered(noun, "keys"));
            }
        }
        Noun::Confession => {
            if !m.pixels {
                it.why = Some(Why::NotOffered(noun, "pixels"));
            }
        }
        Noun::Crossing => {
            if !m.network {
                it.why = Some(Why::NotOffered(noun, "a network"));
            }
        }
        Noun::Store => {
            if !m.disk {
                it.why = Some(Why::NotOffered(noun, "a disk"));
            }
        }
        Noun::Shape(_) | Noun::Window(_) => {
            if !m.canvas {
                it.why = Some(Why::NotOffered(noun, "pixels"));
            }
        }
        Noun::Mother { .. } => {
            if !m.canvas {
                it.why = Some(Why::NotOffered(noun, "pixels"));
            } else if !m.keys {
                it.why = Some(Why::NotOffered(noun, "keys"));
            }
        }
        Noun::ChildField { .. } => {
            if !m.canvas {
                it.why = Some(Why::NotOffered(noun, "pixels"));
            } else if !m.disk {
                it.why = Some(Why::NotOffered(noun, "a disk"));
            }
        }
        Noun::DaysMonth { .. } | Noun::DaysHeading | Noun::DaysYear | Noun::DaysTodayLine => {
            if !m.canvas {
                it.why = Some(Why::NotOffered(noun, "pixels"));
            } else if !m.clock {
                it.why = Some(Why::NotOffered(noun, "a clock"));
            }
        }
        Noun::DaysReturning => {
            if !m.canvas {
                it.why = Some(Why::NotOffered(noun, "pixels"));
            } else if !m.clock {
                it.why = Some(Why::NotOffered(noun, "a clock"));
            } else if !m.keys && !m.pointer {
                it.why = Some(Why::NotOffered(noun, "keys or a pointer"));
            }
        }
        Noun::Tone => {}
        Noun::Heard { .. } => {
            if !m.sound {
                it.why = Some(Why::NotOffered(noun, "sound out"));
            }
        }
    }
}

/// Built-in sound nouns (harbour rule 9 / METAL-SOUND-HANDS.md), matching substrate/Metal.cs.
fn sound_noun<'a>(p: &[&'a str], it: &mut Intention<'a>) -> Option<Noun<'a>> {
    if same(p[0], "one short wav") {
        if p.len() == 4
            && (same(p[1], "48 khz") || same(p[1], "48000 hz"))
            && same(p[2], "16-bit")
            && same(p[3], "stereo")
        {
            return Some(Noun::Tone);
        }
        it.noun = Some(Noun::Tone);
        it.why = Some(Why::SoundRefused(
            Noun::Tone,
            "only 48 kHz, 16-bit, stereo PCM is held; never converted",
        ));
        return None;
    }

    if let Some(mat) = bracket_after(p[0], "[") {
        let mut seen_once = false;
        let mut seen_full = false;
        let stub = Noun::Heard { material: mat };
        for piece in &p[1..] {
            if same(piece, "once") {
                if seen_once {
                    it.noun = Some(stub);
                    it.why = Some(Why::Unread(stub, piece, true));
                    return None;
                }
                seen_once = true;
            } else if same(piece, "from its first sample to its last") {
                if seen_full {
                    it.noun = Some(stub);
                    it.why = Some(Why::Unread(stub, piece, true));
                    return None;
                }
                seen_full = true;
            } else {
                it.noun = Some(stub);
                it.why = Some(Why::Unread(stub, piece, false));
                return None;
            }
        }
        return Some(stub);
    }

    None
}

/// The time of day, read across the whole that: Some(seconds shown) when it is one.
fn face(p: &[&str]) -> Option<bool> {
    if !same(p[0], "the time of day") {
        return None;
    }
    let rest = &p[1..];
    let mut i = 0;
    if i < rest.len() && (same(rest[i], "in large digits") || same(rest[i], "in small digits")) {
        i += 1;
    }
    let mut seconds = false;
    if i < rest.len() && same(rest[i], "hours and minutes") {
        i += 1;
    } else if i + 1 < rest.len() && same(rest[i], "hours") && same(rest[i + 1], "minutes and seconds") {
        seconds = true;
        i += 2;
    }
    if i == rest.len() { Some(seconds) } else { None }
}

/// Browser nouns, matching fields/browser.trio and substrate/Browser.cs.
fn browser_noun<'a>(p: &[&'a str], it: &mut Intention<'a>) -> Option<Noun<'a>> {
    if same(p[0], "hand-holds stepping back and forward through visited pages") {
        for piece in &p[1..] {
            if starts_with_ci(piece, "reloading [") && piece.ends_with(']') {
                continue;
            }
            it.noun = Some(Noun::Trail);
            it.why = Some(Why::Unread(Noun::Trail, piece, false));
            return None;
        }
        return Some(Noun::Trail);
    }

    if same(p[0], "an address bar open to the hand") {
        let mut initial = "https://example.com";
        for piece in &p[1..] {
            if starts_with_ci(piece, "starting at ") {
                let addr = piece[12..].trim();
                if !addr.is_empty() {
                    initial = addr;
                    continue;
                }
            }
            it.noun = Some(Noun::Address { initial });
            it.why = Some(Why::Unread(Noun::Address { initial }, piece, false));
            return None;
        }
        return Some(Noun::Address { initial });
    }

    if starts_with_ci(p[0], "an HTTP crossing for [") && p[0].ends_with(']') {
        for piece in &p[1..] {
            if same(piece, "carrying back status")
                || same(piece, "final address")
                || same(piece, "content type")
                || same(piece, "document")
            {
                continue;
            }
            it.noun = Some(Noun::Crossing);
            it.why = Some(Why::Unread(Noun::Crossing, piece, false));
            return None;
        }
        return Some(Noun::Crossing);
    }

    if starts_with_ci(p[0], "the document of [") && p[0].ends_with(']') {
        for piece in &p[1..] {
            if same(piece, "laid out as headings")
                || same(piece, "paragraphs")
                || same(piece, "lists")
                || same(piece, "links")
                || same(piece, "scrollable")
            {
                continue;
            }
            it.noun = Some(Noun::Page);
            it.why = Some(Why::Unread(Noun::Page, piece, false));
            return None;
        }
        return Some(Noun::Page);
    }

    if same(p[0], "open to the hand") {
        for piece in &p[1..] {
            if starts_with_ci(piece, "a tap names its target as [") && piece.ends_with(']') {
                continue;
            }
            it.noun = Some(Noun::Follow);
            it.why = Some(Why::Unread(Noun::Follow, piece, false));
            return None;
        }
        return Some(Noun::Follow);
    }

    if starts_with_ci(p[0], "an honest report of [") {
        for piece in &p[1..] {
            it.noun = Some(Noun::Confession);
            it.why = Some(Why::Unread(Noun::Confession, piece, false));
            return None;
        }
        return Some(Noun::Confession);
    }

    None
}

/// Days nouns (Slice 1), matching substrate/Days.cs on Windows.
/// Whole heads and owned modifiers only; duplicate modifiers are refused with `(said twice)`.
fn days_noun<'a>(p: &[&'a str], it: &mut Intention<'a>) -> Option<Noun<'a>> {
    if same(p[0], "the month") {
        let mut sunday_first = false;
        let mut today_badge = false;
        let mut seen_weeks = false;
        let mut seen_sunday = false;
        let mut seen_faint = false;
        let mut seen_today = false;
        let stub = Noun::DaysMonth { sunday_first: false, today_badge: false };
        for piece in &p[1..] {
            if same(piece, "weeks as rows") {
                if seen_weeks {
                    it.noun = Some(stub);
                    it.why = Some(Why::Unread(stub, piece, true));
                    return None;
                }
                seen_weeks = true;
            } else if same(piece, "sunday first") {
                if seen_sunday {
                    it.noun = Some(stub);
                    it.why = Some(Why::Unread(stub, piece, true));
                    return None;
                }
                seen_sunday = true;
                sunday_first = true;
            } else if same(piece, "days ruled by faint lines") {
                if seen_faint {
                    it.noun = Some(stub);
                    it.why = Some(Why::Unread(stub, piece, true));
                    return None;
                }
                seen_faint = true;
            } else if same(piece, "today wearing its badge") {
                if seen_today {
                    it.noun = Some(stub);
                    it.why = Some(Why::Unread(stub, piece, true));
                    return None;
                }
                seen_today = true;
                today_badge = true;
            } else {
                it.noun = Some(stub);
                it.why = Some(Why::Unread(stub, piece, false));
                return None;
            }
        }
        return Some(Noun::DaysMonth { sunday_first, today_badge });
    }

    let head_plain = same_apos(p[0], "the month's name");
    let head_large = same_apos(p[0], "the month's name large");
    if head_plain || head_large {
        let mut seen_large = head_large;
        for piece in &p[1..] {
            if same(piece, "large") {
                if seen_large {
                    it.noun = Some(Noun::DaysHeading);
                    it.why = Some(Why::Unread(Noun::DaysHeading, piece, true));
                    return None;
                }
                seen_large = true;
            } else {
                it.noun = Some(Noun::DaysHeading);
                it.why = Some(Why::Unread(Noun::DaysHeading, piece, false));
                return None;
            }
        }
        return Some(Noun::DaysHeading);
    }

    if same(p[0], "the year") {
        let mut seen_glowing = false;
        for piece in &p[1..] {
            if same(piece, "glowing") {
                if seen_glowing {
                    it.noun = Some(Noun::DaysYear);
                    it.why = Some(Why::Unread(Noun::DaysYear, piece, true));
                    return None;
                }
                seen_glowing = true;
            } else {
                it.noun = Some(Noun::DaysYear);
                it.why = Some(Why::Unread(Noun::DaysYear, piece, false));
                return None;
            }
        }
        return Some(Noun::DaysYear);
    }

    if same(p[0], "today") {
        let mut seen_plainly = false;
        for piece in &p[1..] {
            if same(piece, "written plainly") {
                if seen_plainly {
                    it.noun = Some(Noun::DaysTodayLine);
                    it.why = Some(Why::Unread(Noun::DaysTodayLine, piece, true));
                    return None;
                }
                seen_plainly = true;
            } else {
                it.noun = Some(Noun::DaysTodayLine);
                it.why = Some(Why::Unread(Noun::DaysTodayLine, piece, false));
                return None;
            }
        }
        return Some(Noun::DaysTodayLine);
    }

    if same(p[0], "a hand-hold returning to today") {
        let mut seen_step = false;
        for piece in &p[1..] {
            if same(piece, "hand-holds stepping the months") {
                if seen_step {
                    it.noun = Some(Noun::DaysReturning);
                    it.why = Some(Why::Unread(Noun::DaysReturning, piece, true));
                    return None;
                }
                seen_step = true;
            } else {
                it.noun = Some(Noun::DaysReturning);
                it.why = Some(Why::Unread(Noun::DaysReturning, piece, false));
                return None;
            }
        }
        return Some(Noun::DaysReturning);
    }

    None
}

fn place_for<'a>(noun: Noun<'a>, there: &'a str) -> Option<Place<'a>> {
    let t = there.trim();
    match noun {
        Noun::Frame {..} => bracket_after(there.trim(),"inside [").map(Place::Inside),
        Noun::Window(_) => Some(Place::Canvas),
        Noun::Environment { .. } | Noun::Ship(_) | Noun::Clip { .. } => Some(Place::Values),
        Noun::Door(_) => Some(Place::Border),
        Noun::Choice(c) => Some(Place::Inside(c.inside)),
        Noun::Shown { .. } => bracket_after(there.trim(), "inside [").map(Place::Inside),
        Noun::Button(b) if b.key => Some(Place::Values),
        Noun::Button(b) => Some(Place::Inside(b.window)),
        Noun::Playhead(p) => Some(Place::Inside(p.window)),
        Noun::List(l) => Some(Place::Inside(l.window)),
        Noun::Film(_) | Noun::Reel { .. } => Some(Place::Values),
        Noun::Turn(t) => Some(Place::Inside(t.film)),
        Noun::Piece(p) => Some(Place::Inside(p.turn)),
        Noun::Tool(t) => Some(Place::Inside(t.over)),
        Noun::Binding(b) => crate::bindings::place(b, there),
        Noun::Face { .. } | Noun::Timer => {
            if same(t, "pixels") || same(t, "pixels, at the middle") {
                return Some(Place::Middle);
            }
            bracket_after(t, "pixels, under [").map(Place::Under)
        }
        Noun::Trail => {
            if same(t, "above the page, at the left") {
                Some(Place::AboveLeft)
            } else {
                None
            }
        }
        Noun::Address { .. } => bracket_after(t, "above the page, beside [").map(Place::Beside),
        Noun::Crossing => {
            if same(t, "the border") || starts_with_ci(t, "the border") {
                Some(Place::Border)
            } else {
                None
            }
        }
        Noun::Page => {
            if same(t, "the wide remain of the workspace") {
                Some(Place::Remain)
            } else {
                None
            }
        }
        Noun::Follow => bracket_after(t, "each link inside [").map(Place::Inside),
        Noun::Confession => bracket_after(t, "beneath [").map(Place::Beneath),
        Noun::Store => {
            if same(t, "the canvas") {
                Some(Place::Canvas)
            } else {
                None
            }
        }
        Noun::Shape(_) => {
            if t.is_empty() || contains_word_ci(t, "above") {
                None
            } else {
                Some(Place::Canvas)
            }
        }
        Noun::Mother { .. } => {
            if same(t, "the canvas") {
                Some(Place::Canvas)
            } else {
                None
            }
        }
        Noun::ChildField { .. } => {
            if same(t, "the left half") || same(t, "left half") || same(t, "the left half of the canvas") {
                Some(Place::LeftHalf)
            } else if same(t, "the right half") || same(t, "right half") || same(t, "the right half of the canvas") {
                Some(Place::RightHalf)
            } else {
                None
            }
        }
        Noun::DaysMonth { .. } | Noun::DaysHeading | Noun::DaysReturning => {
            if t.is_empty() {
                None
            } else {
                Some(Place::DaysStage)
            }
        }
        Noun::DaysYear => inside_heading_place(t, "after the name").map(Place::InsideHeadingAfter),
        Noun::DaysTodayLine => inside_heading_place(t, "beneath the name").map(Place::InsideHeadingBeneath),
        Noun::Tone => {
            if same(t, "the image, inside mother") {
                Some(Place::Image)
            } else {
                None
            }
        }
        Noun::Heard { .. } => {
            if same(t, "sound out") {
                Some(Place::SoundOut)
            } else {
                None
            }
        }
    }
}

/// Parses `inside [<anchor>], <position>` with strict `[A-Za-z0-9_-]+` anchor name.
fn inside_heading_place<'a>(t: &'a str, position: &str) -> Option<&'a str> {
    let rest = strip_prefix_ci(t, "inside [")?;
    let end = rest.find(']')?;
    let name = &rest[..end];
    if name.is_empty() || !name.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'_' || b == b'-') {
        return None;
    }
    let after = rest[end + 1..].trim_start().strip_prefix(',')?.trim();
    if same(after, position) {
        Some(name)
    } else {
        None
    }
}

// ---- workspace child clause: the field <name> ----

fn child_field_noun<'a>(clause: &'a str, it: &mut Intention<'a>) -> Option<Noun<'a>> {
    let s = clause.trim().trim_end_matches('.').trim();
    let rest = strip_prefix_ci(s, "the field ")?;
    let mut name = rest.trim();
    if name.len() >= 2 && ((name.starts_with('[') && name.ends_with(']')) || (name.starts_with('"') && name.ends_with('"'))) {
        name = name[1..name.len() - 1].trim();
    }
    if name.len() > 5 && name[name.len() - 5..].eq_ignore_ascii_case(".trio") {
        name = &name[..name.len() - 5];
    }
    let valid = !name.is_empty()
        && name.len() <= 26
        && name.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_');
    if !valid {
        let stub = Noun::ChildField { name: "" };
        it.noun = Some(stub);
        it.why = Some(Why::Unread(stub, rest.trim(), false));
        return None;
    }
    Some(Noun::ChildField { name })
}

// ---- mother clause: a shelf of fields on the canvas ----

fn mother_noun<'a>(clause: &'a str, it: &mut Intention<'a>) -> Option<Noun<'a>> {
    let s = clause.trim().trim_end_matches('.').trim();
    let rest = strip_prefix_ci(s, "a shelf of fields")?;
    let rest = rest.trim();
    if rest.is_empty() {
        return Some(Noun::Mother { ai: "10.0.2.2:8787" });
    }
    let after_comma = match rest.strip_prefix(',') {
        Some(r) => r.trim_start(),
        None => {
            let stub = Noun::Mother { ai: "" };
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, rest, false));
            return None;
        }
    };
    let after_open = match strip_prefix_ci(after_comma, "open to the hand") {
        Some(r) => r.trim(),
        None => {
            let stub = Noun::Mother { ai: "" };
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, after_comma, false));
            return None;
        }
    };
    if after_open.is_empty() {
        return Some(Noun::Mother { ai: "10.0.2.2:8787" });
    }
    if let Some(r) = strip_prefix_ci(after_open, "and the ai through [") {
        if let Some(name) = r.trim().strip_suffix(']') {
            if !name.is_empty() && name.len() <= 32 && name.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_') {
                // The bracketed name itself, brackets kept, marks the AI as a door.
                let start = after_open.len() - r.len() - 1;
                return Some(Noun::Mother { ai: &after_open[start..start + name.len() + 2] });
            }
        }
    }
    if let Some(ai) = strip_prefix_ci(after_open, "and the ai at ") {
        let ai = ai.trim();
        if !ai.is_empty() {
            return Some(Noun::Mother { ai });
        }
    }
    let stub = Noun::Mother { ai: "" };
    it.noun = Some(stub);
    it.why = Some(Why::Unread(stub, after_open, false));
    None
}

// ---- picture clauses, matching PictureWords in substrate/Picture.cs ----

fn picture_noun<'a>(clause: &'a str, it: &mut Intention<'a>) -> Option<Noun<'a>> {
    let s = clause.trim().trim_end_matches('.').trim();
    if same(s, "a square, one hundred to a side, kept as a picture when it settles") {
        return Some(Noun::Store);
    }

    if let Some(rest) = strip_prefix_ci(s, "a rounded tile of ") {
        return parse_box_shape(rest, true, it);
    }
    if let Some(rest) = strip_prefix_ci(s, "a rounded bar of ") {
        return parse_box_shape(rest, false, it);
    }
    if let Some(rest) = strip_prefix_ci(s, "a disc of ") {
        return parse_disc(rest, it);
    }
    if let Some(rest) = strip_prefix_ci(s, "a wedge of ") {
        return parse_wedge(rest, it);
    }
    None
}

fn dummy_shape<'a>(kind: ShapeKind) -> Noun<'a> {
    Noun::Shape(Shape { color: Rgb(0, 0, 0), kind })
}

fn parse_box_shape<'a>(rest: &'a str, is_tile: bool, it: &mut Intention<'a>) -> Option<Noun<'a>> {
    let stub = dummy_shape(if is_tile {
        ShapeKind::Tile { x1: 0, y1: 0, x2: 0, y2: 0, r: 0 }
    } else {
        ShapeKind::Bar { x1: 0, y1: 0, x2: 0, y2: 0, r: 0 }
    });
    let (color_word, after_color) = take_word(rest)?;
    let color = match ink(color_word) {
        Some(c) => c,
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, color_word, false));
            return None;
        }
    };
    let after_comma = match after_color.trim_start().strip_prefix(',') {
        Some(r) => r.trim_start(),
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, after_color.trim(), false));
            return None;
        }
    };
    let after_from = match strip_prefix_ci(after_comma, "from ") {
        Some(r) => r.trim_start(),
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, after_comma, false));
            return None;
        }
    };
    let ((x1, y1), after_p1) = match parse_point(after_from) {
        Some(v) => v,
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, after_from, false));
            return None;
        }
    };
    let after_to = match strip_prefix_ci(after_p1.trim_start(), "to ") {
        Some(r) => r.trim_start(),
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, after_p1.trim(), false));
            return None;
        }
    };
    let ((x2, y2), tail) = match parse_point(after_to) {
        Some(v) => v,
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, after_to, false));
            return None;
        }
    };
    if x2 <= x1 || y2 <= y1 || x2 > CANVAS_MAX || y2 > CANVAS_MAX {
        it.noun = Some(stub);
        it.why = Some(Why::Unread(stub, after_comma, false));
        return None;
    }

    let w = x2 - x1;
    let h = y2 - y1;
    let max_r = w.min(h) / 2;
    let mut radius: Option<i32> = None;
    let mut rem = tail.trim();
    while !rem.is_empty() {
        let after_c = match rem.strip_prefix(',') {
            Some(r) => r.trim_start(),
            None => {
                it.noun = Some(stub);
                it.why = Some(Why::Unread(stub, rem, false));
                return None;
            }
        };
        if let Some(after_rad) = strip_prefix_ci(after_c, "with radius ") {
            if radius.is_some() {
                it.noun = Some(stub);
                it.why = Some(Why::Unread(stub, after_c, true));
                return None;
            }
            let (val, rest_after) = match parse_num(after_rad.trim_start()) {
                Some(v) => v,
                None => {
                    it.noun = Some(stub);
                    it.why = Some(Why::Unread(stub, after_c, false));
                    return None;
                }
            };
            if val > max_r {
                it.noun = Some(stub);
                it.why = Some(Why::Unread(stub, after_c, false));
                return None;
            }
            radius = Some(val);
            rem = rest_after.trim();
        } else {
            // Any other modifier (halo, wash, strength, etc.) is refused honestly, never guessed.
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, after_c, false));
            return None;
        }
    }

    let r = match radius {
        Some(v) => v,
        None if is_tile => ((w.min(h) as i64 * 22 + 50) / 100) as i32,
        None => max_r,
    };
    let kind = if is_tile {
        ShapeKind::Tile { x1, y1, x2, y2, r }
    } else {
        ShapeKind::Bar { x1, y1, x2, y2, r }
    };
    Some(Noun::Shape(Shape { color, kind }))
}

fn parse_disc<'a>(rest: &'a str, it: &mut Intention<'a>) -> Option<Noun<'a>> {
    let stub = dummy_shape(ShapeKind::Disc { cx: 0, cy: 0, d: 0 });
    let (color_word, after_color) = take_word(rest)?;
    let color = match ink(color_word) {
        Some(c) => c,
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, color_word, false));
            return None;
        }
    };
    let after_at = match strip_prefix_ci(after_color.trim_start(), "at ") {
        Some(r) => r.trim_start(),
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, after_color.trim(), false));
            return None;
        }
    };
    let ((cx, cy), after_p) = match parse_point(after_at) {
        Some(v) => v,
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, after_at, false));
            return None;
        }
    };
    let after_comma = match after_p.trim_start().strip_prefix(',') {
        Some(r) => r.trim_start(),
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, after_p.trim(), false));
            return None;
        }
    };
    let after_span = match strip_prefix_ci(after_comma, "spanning ") {
        Some(r) => r.trim_start(),
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, after_comma, false));
            return None;
        }
    };
    let (d, tail) = match parse_num(after_span) {
        Some(v) => v,
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, after_span, false));
            return None;
        }
    };
    let tail = tail.trim();
    if !tail.is_empty() {
        let shown = tail.strip_prefix(',').map(str::trim).unwrap_or(tail);
        it.noun = Some(stub);
        it.why = Some(Why::Unread(stub, shown, false));
        return None;
    }
    if d <= 0 || cx * 2 - d < 0 || cy * 2 - d < 0 || cx * 2 + d > CANVAS_MAX * 2 || cy * 2 + d > CANVAS_MAX * 2 {
        it.noun = Some(stub);
        it.why = Some(Why::Unread(stub, after_at, false));
        return None;
    }
    Some(Noun::Shape(Shape { color, kind: ShapeKind::Disc { cx, cy, d } }))
}

fn parse_wedge<'a>(rest: &'a str, it: &mut Intention<'a>) -> Option<Noun<'a>> {
    let stub = dummy_shape(ShapeKind::Wedge { x1: 0, y1: 0, x2: 0, y2: 0, x3: 0, y3: 0 });
    let (color_word, after_color) = take_word(rest)?;
    let color = match ink(color_word) {
        Some(c) => c,
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, color_word, false));
            return None;
        }
    };
    let after_comma = match after_color.trim_start().strip_prefix(',') {
        Some(r) => r.trim_start(),
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, after_color.trim(), false));
            return None;
        }
    };
    let after_at = match strip_prefix_ci(after_comma, "at ") {
        Some(r) => r.trim_start(),
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, after_comma, false));
            return None;
        }
    };
    let ((x1, y1), r1) = match parse_point(after_at) {
        Some(v) => v,
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, after_at, false));
            return None;
        }
    };
    let r1 = match strip_prefix_ci(r1.trim_start(), "and ") {
        Some(r) => r.trim_start(),
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, r1.trim(), false));
            return None;
        }
    };
    let ((x2, y2), r2) = match parse_point(r1) {
        Some(v) => v,
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, r1, false));
            return None;
        }
    };
    let r2 = match strip_prefix_ci(r2.trim_start(), "and ") {
        Some(r) => r.trim_start(),
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, r2.trim(), false));
            return None;
        }
    };
    let ((x3, y3), tail) = match parse_point(r2) {
        Some(v) => v,
        None => {
            it.noun = Some(stub);
            it.why = Some(Why::Unread(stub, r2, false));
            return None;
        }
    };
    let tail = tail.trim();
    if !tail.is_empty() {
        let shown = tail.strip_prefix(',').map(str::trim).unwrap_or(tail);
        it.noun = Some(stub);
        it.why = Some(Why::Unread(stub, shown, false));
        return None;
    }
    if x1 > CANVAS_MAX || y1 > CANVAS_MAX || x2 > CANVAS_MAX || y2 > CANVAS_MAX || x3 > CANVAS_MAX || y3 > CANVAS_MAX {
        it.noun = Some(stub);
        it.why = Some(Why::Unread(stub, after_comma, false));
        return None;
    }
    let area2 = (x2 - x1) as i64 * (y3 - y1) as i64 - (x3 - x1) as i64 * (y2 - y1) as i64;
    if area2 == 0 {
        it.noun = Some(stub);
        it.why = Some(Why::Unread(stub, after_comma, false));
        return None;
    }
    Some(Noun::Shape(Shape { color, kind: ShapeKind::Wedge { x1, y1, x2, y2, x3, y3 } }))
}

fn take_word<'a>(s: &'a str) -> Option<(&'a str, &'a str)> {
    let s = s.trim_start();
    let end = s.bytes().take_while(|b| b.is_ascii_alphanumeric() || *b == b'_').count();
    if end == 0 { None } else { Some((&s[..end], &s[end..])) }
}

/// Parses a non-negative decimal number (\d+(?:\.\d+)?) into milli-hundredths (x 1000).
fn parse_num<'a>(s: &'a str) -> Option<(i32, &'a str)> {
    let bytes = s.as_bytes();
    let mut i = 0;
    let mut whole: i64 = 0;
    let mut digits = 0;
    while i < bytes.len() && bytes[i].is_ascii_digit() {
        whole = whole.saturating_mul(10).saturating_add((bytes[i] - b'0') as i64);
        if whole > 1_000_000 {
            return None;
        }
        i += 1;
        digits += 1;
    }
    if digits == 0 {
        return None;
    }
    let mut frac: i64 = 0;
    if i < bytes.len() && bytes[i] == b'.' {
        i += 1;
        let mut fdigits = 0;
        let mut scale = 100;
        let mut round_up = false;
        while i < bytes.len() && bytes[i].is_ascii_digit() {
            let d = (bytes[i] - b'0') as i64;
            if scale > 0 {
                frac += d * scale;
                scale /= 10;
            } else if fdigits == 3 && d >= 5 {
                round_up = true;
            }
            fdigits += 1;
            i += 1;
        }
        if fdigits == 0 {
            return None;
        }
        if round_up {
            frac += 1;
        }
    }
    let total = whole * 1000 + frac;
    if total > i32::MAX as i64 { None } else { Some((total as i32, &s[i..])) }
}

fn parse_point<'a>(s: &'a str) -> Option<((i32, i32), &'a str)> {
    let (x, r) = parse_num(s.trim_start())?;
    let r = r.trim_start().strip_prefix(',')?.trim_start();
    let (y, r) = parse_num(r)?;
    Some(((x, y), r))
}

fn strip_prefix_ci<'a>(s: &'a str, lead: &str) -> Option<&'a str> {
    if starts_with_ci(s, lead) { Some(&s[lead.len()..]) } else { None }
}

fn contains_word_ci(s: &str, word: &str) -> bool {
    s.split(|c: char| !c.is_ascii_alphanumeric())
        .any(|w| w.eq_ignore_ascii_case(word))
}

fn bracket_after<'a>(t: &'a str, lead: &str) -> Option<&'a str> {
    if starts_with_ci(t, lead) && t.ends_with(']') {
        let name = &t[lead.len()..t.len() - 1];
        if !name.is_empty() && name.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'_' || b == b'-') {
            return Some(name);
        }
    }
    None
}

/// A reading that stands relative to a result which is missing, wrong kind, or not held is
/// itself unheld; repeated until nothing changes, so a chain falls together.
/// Why the door named x does not answer for intention i (a choice may also stand for Mother).
fn door_ref(f: &Field<'_>, i: usize, x: &str, choice_too: bool) -> Option<RefWhy> {
    let mut named = 0;
    let mut target = 0;
    for j in 0..f.count {
        if f.all[j].name().eq_ignore_ascii_case(x) { named += 1; target = j; }
    }
    let t = &f.all[target];
    // A door refused by its own words is still a door: it is simply not held.
    let kind_ok = matches!(t.noun, Some(Noun::Door(_))) || matches!(t.why, Some(Why::Door(_)))
        || (choice_too && matches!(t.noun, Some(Noun::Choice(_))));
    if named == 0 { Some(RefWhy::Nobody) }
    else if named > 1 { Some(RefWhy::Twice) }
    else if target == i { Some(RefWhy::Itself) }
    else if t.outside || !kind_ok { Some(RefWhy::NotShown) }
    else if !t.held() { Some(RefWhy::NotHeld) }
    else { None }
}

fn cascade(f: &mut Field<'_>) {
    let mut changed = true;
    while changed {
        changed = false;
        for i in 0..f.count {
            let it = f.all[i];
            if !it.held() {
                continue;
            }
            let (x, expect_kind, is_material) = match (it.place, it.noun) {
                (Place::Inside(x), Some(Noun::Frame {..} | Noun::Shown { .. } | Noun::Button(_) | Noun::Playhead(_) | Noun::List(_))) => (x,5u8,false),
                (Place::Inside(x), Some(Noun::Choice(_))) => (x, 7u8, false),
                (Place::Inside(x), Some(Noun::Turn(_))) => (x, 8u8, false),
                (Place::Inside(x), Some(Noun::Piece(_) | Noun::Tool(_))) => (x, 9u8, false),
                (_, Some(Noun::Ship(crate::harbour::Ship { input: crate::harbour::Input::Named { name, .. }, .. }))) => (name, 6u8, true),
                (Place::Under(x), _) => (x, 0u8, false),
                (Place::Beside(x), _) => (x, 1u8, false),
                (Place::Inside(x), _) => (x, 2u8, false),
                (Place::Beneath(x), _) => (x, 2u8, false),
                (Place::InsideHeadingAfter(x), _) | (Place::InsideHeadingBeneath(x), _) => (x, 3u8, false),
                (_, Some(Noun::Heard { material })) => (material, 4u8, true),
                (
                    Place::Middle
                    | Place::AboveLeft
                    | Place::Border
                    | Place::Remain
                    | Place::Canvas
                    | Place::LeftHalf
                    | Place::RightHalf
                    | Place::DaysStage
                    | Place::Image
                    | Place::SoundOut,
                    _,
                ) => continue,
                (Place::Values | Place::TextAt { .. }, _) => continue,
            };
            let mut named = 0;
            let mut target = 0;
            for j in 0..f.count {
                if f.all[j].name().eq_ignore_ascii_case(x) {
                    named += 1;
                    target = j;
                }
            }
            let kind_ok = if named == 1 {
                match (expect_kind, f.all[target].noun) {
                    (0, Some(Noun::Face { .. }) | Some(Noun::Timer)) => true,
                    (1, Some(Noun::Trail)) => true,
                    (2, Some(Noun::Page)) => true,
                    (3, Some(Noun::DaysHeading)) => true,
                    (4, Some(Noun::Tone)) => true,
                    (5, Some(Noun::Window(_))) => true,
                    (6, Some(Noun::Clip { .. } | Noun::List(_) | Noun::Turn(_))) => true,
                    (8, Some(Noun::Film(_))) => true,
                    (9, Some(Noun::Turn(_))) => true,
                    (7, Some(Noun::Mother { .. })) => true,
                    _ => false,
                }
            } else {
                false
            };
            let why = if named == 0 {
                Some(RefWhy::Nobody)
            } else if named > 1 {
                Some(RefWhy::Twice)
            } else if target == i {
                Some(RefWhy::Itself)
            } else if f.all[target].outside || !kind_ok {
                Some(RefWhy::NotShown)
            } else if !f.all[target].held() {
                Some(RefWhy::NotHeld)
            } else {
                None
            };
            if let Some(w) = why {
                f.all[i].why = Some(if is_material {
                    Why::MaterialRef(it.noun.unwrap(), w, x)
                } else {
                    Why::Ref(it.noun.unwrap(), w, x)
                });
                changed = true;
            }
        }
    }
    // A piece stands inside a turn that names it.
    for i in 0..f.count {
        let Some(Noun::Piece(p)) = f.all[i].noun else { continue };
        if !f.all[i].held() { continue; }
        let me = f.all[i].name();
        let listed = f.all[..f.count].iter().any(|t| matches!(t.noun, Some(Noun::Turn(tn)) if t.name().eq_ignore_ascii_case(p.turn) && tn.names().any(|n| n.eq_ignore_ascii_case(me))));
        if !listed { f.all[i].why = Some(Why::Cut(Noun::Piece(p), "it stands inside its turn but is not one of its pieces")); }
    }
    // Material named beyond the place: a shown frame's ship, a playhead's clip, a ship's
    // playhead; a hand-hold needs the field's playhead. Settled after the cascade, until nothing changes.
    let mut changed = true;
    while changed {
        changed = false;
        for i in 0..f.count {
            if !f.all[i].held() { continue; }
            let Some(noun) = f.all[i].noun else { continue };
            let (x, fits): (&str, fn(Option<Noun<'_>>) -> bool) = match noun {
                Noun::Shown { ship } => (ship, |n| matches!(n, Some(Noun::Ship(_)))),
                Noun::Button(_) => {
                    // A hand-hold holds the field's one playhead.
                    let any = f.all[..f.count].iter().any(|o| o.held() && matches!(o.noun, Some(Noun::Playhead(_))));
                    if !any { f.all[i].why = Some(Why::Window("a hand-hold for play or stop holds the field's playhead, and no playhead is held")); changed = true; }
                    continue;
                }
                Noun::Playhead(p) => (p.clip, |n| matches!(n, Some(Noun::Clip { .. } | Noun::List(_) | Noun::Turn(_)))),
                Noun::Piece(p) if !p.black() => (p.material, |n| matches!(n, Some(Noun::Reel { .. }))),
                Noun::Piece(p) if !p.into.is_empty() => (p.into, |n| matches!(n, Some(Noun::Reel { .. }))),
                Noun::Tool(t) => (t.over, |n| matches!(n, Some(Noun::Turn(_)))),
                Noun::Turn(t) => {
                    // Each member is one piece standing inside this turn, held.
                    let me = f.all[i].name();
                    let mut bad = None;
                    for member in t.names() {
                        let mut named = 0;
                        let mut target = 0;
                        for j in 0..f.count {
                            if f.all[j].name().eq_ignore_ascii_case(member) { named += 1; target = j; }
                        }
                        let w = if named == 0 { Some(RefWhy::Nobody) }
                            else if named > 1 { Some(RefWhy::Twice) }
                            else if target == i { Some(RefWhy::Itself) }
                            else if f.all[target].outside || !matches!(f.all[target].noun, Some(Noun::Piece(p)) if p.turn.eq_ignore_ascii_case(me)) { Some(RefWhy::NotShown) }
                            else if !f.all[target].held() { Some(RefWhy::NotHeld) }
                            else { None };
                        if let Some(w) = w { bad = Some((w, member)); break; }
                    }
                    if let Some((w, member)) = bad { f.all[i].why = Some(Why::MaterialRef(noun, w, member)); changed = true; continue; }
                    // One ship takes every piece: a turn holds reels of one kind (one file ending).
                    let mut kind: Option<&str> = None;
                    let mut mixed = false;
                    for member in t.names() {
                        let Some(p) = crate::film::piece_named(f, member) else { continue };
                        if p.black() { continue; }
                        let Some(file) = crate::film::reel_file(f, p.material) else { continue };
                        let ext = file.rsplit_once('.').map(|(_, e)| e).unwrap_or("");
                        match kind { None => kind = Some(ext), Some(k) => if !k.eq_ignore_ascii_case(ext) { mixed = true; } }
                    }
                    if mixed { f.all[i].why = Some(Why::Cut(noun, "a turn holds reels of one kind")); changed = true; }
                    continue;
                }
                Noun::Choice(c) => {
                    // Each member is one held door.
                    let mut bad = None;
                    for member in c.names() {
                        if let Some(w) = door_ref(f, i, member, false) { bad = Some((w, member)); break; }
                    }
                    if let Some((w, member)) = bad { f.all[i].why = Some(Why::DoorRef(noun, w, member)); changed = true; }
                    continue;
                }
                Noun::Mother { ai } if ai.starts_with('[') => {
                    let x = &ai[1..ai.len() - 1];
                    if let Some(w) = door_ref(f, i, x, true) { f.all[i].why = Some(Why::DoorRef(noun, w, x)); changed = true; }
                    continue;
                }
                Noun::List(l) => {
                    // Each member is one clip intention; a clip the store lacks stays a row.
                    let mut bad = None;
                    for member in l.names() {
                        let mut named = 0;
                        let mut target = 0;
                        for j in 0..f.count {
                            if f.all[j].name().eq_ignore_ascii_case(member) { named += 1; target = j; }
                        }
                        let w = if named == 0 { Some(RefWhy::Nobody) }
                            else if named > 1 { Some(RefWhy::Twice) }
                            else if target == i { Some(RefWhy::Itself) }
                            else if f.all[target].outside || !matches!(f.all[target].noun, Some(Noun::Clip { .. })) { Some(RefWhy::NotShown) }
                            else { None };
                        if let Some(w) = w { bad = Some((w, member)); break; }
                    }
                    if let Some((w, member)) = bad { f.all[i].why = Some(Why::MaterialRef(noun, w, member)); changed = true; continue; }
                    // One ship reads every member: a list holds clips of one kind (one file ending).
                    let mut kind: Option<&str> = None;
                    let mut mixed = false;
                    for member in l.names() {
                        for j in 0..f.count {
                            if !f.all[j].name().eq_ignore_ascii_case(member) { continue; }
                            if let Some(Noun::Clip { file }) = f.all[j].noun {
                                let ext = file.rsplit_once('.').map(|(_, e)| e).unwrap_or("");
                                match kind { None => kind = Some(ext), Some(k) => if !k.eq_ignore_ascii_case(ext) { mixed = true; } }
                            }
                        }
                    }
                    if mixed { f.all[i].why = Some(Why::Window("a list holds clips of one kind")); changed = true; }
                    continue;
                }
                Noun::Ship(crate::harbour::Ship { input: crate::harbour::Input::Named { playhead: Some(p), .. }, .. }) => (p, |n| matches!(n, Some(Noun::Playhead(_)))),
                _ => continue,
            };
            let mut named = 0;
            let mut target = 0;
            for j in 0..f.count {
                if f.all[j].name().eq_ignore_ascii_case(x) { named += 1; target = j; }
            }
            let why = if named == 0 { Some(RefWhy::Nobody) }
                else if named > 1 { Some(RefWhy::Twice) }
                else if target == i { Some(RefWhy::Itself) }
                else if f.all[target].outside || !fits(f.all[target].noun) { Some(RefWhy::NotShown) }
                else if !f.all[target].held() { Some(RefWhy::NotHeld) }
                else { None };
            if let Some(w) = why { f.all[i].why = Some(if matches!(noun, Noun::Tool(_)) { Why::Ref(noun, w, x) } else { Why::MaterialRef(noun, w, x) }); changed = true; continue; }
            // A ship reads its clip where the playhead over that same clip stands.
            if let Noun::Ship(crate::harbour::Ship { input: crate::harbour::Input::Named { name, .. }, .. }) = noun {
                if let Some(Noun::Playhead(p)) = f.all[target].noun {
                    if !p.clip.eq_ignore_ascii_case(name) {
                        f.all[i].why = Some(Why::Harbour("its playhead runs over another clip"));
                        changed = true;
                    }
                }
            }
        }
    }
    // One playhead per field: one position, one shown frame.
    let heads = f.intentions().iter().filter(|i| !i.outside && matches!(i.noun, Some(Noun::Playhead(_)))).count();
    if heads > 1 {
        for it in &mut f.all[..f.count] {
            if it.held() && matches!(it.noun, Some(Noun::Playhead(_))) { it.why = Some(Why::Window("one playhead per field")); }
        }
    }
    // One film, one turn in the picture lane.
    for film in [true, false] {
        let is = |n: Option<Noun<'_>>| if film { matches!(n, Some(Noun::Film(_))) } else { matches!(n, Some(Noun::Turn(_))) };
        let why = if film { "the room holds one film" } else { "the picture lane holds one turn" };
        if f.intentions().iter().filter(|i| !i.outside && is(i.noun)).count() > 1 {
            for it in &mut f.all[..f.count] {
                if it.held() && is(it.noun) { it.why = Some(Why::Cut(it.noun.unwrap(), why)); }
            }
        }
    }
    // One list per field: one chosen clip.
    let lists = f.intentions().iter().filter(|i| !i.outside && matches!(i.noun, Some(Noun::List(_)))).count();
    if lists > 1 {
        for it in &mut f.all[..f.count] {
            if it.held() && matches!(it.noun, Some(Noun::List(_))) { it.why = Some(Why::Window("one list per field")); }
        }
    }
    let frames=f.intentions().iter().filter(|i| !i.outside && i.noun.map_or(false, Noun::is_frame)).count();
    let incompatible=f.has_browser() || f.has_workspace();
    for it in &mut f.all[..f.count] {
        if it.held() && it.noun.map_or(false, Noun::is_frame) {
            if frames>1 {it.why=Some(Why::Frame("prototype has receive room for one frame at a time"));}
            else if incompatible {it.why=Some(Why::Frame("frame and browser or child composition need separate receive storage"));}
        }
    }
    // At most one child field on the left half and one on the right half; duplicates refused honestly.
    let (mut saw_left, mut saw_right) = (false, false);
    for i in 0..f.count {
        if !f.all[i].held() {
            continue;
        }
        if matches!(f.all[i].noun, Some(Noun::ChildField { .. })) {
            match f.all[i].place {
                Place::LeftHalf => {
                    if saw_left {
                        f.all[i].why = Some(Why::StoreRefused("the left half is already held by another field"));
                    } else {
                        saw_left = true;
                    }
                }
                Place::RightHalf => {
                    if saw_right {
                        f.all[i].why = Some(Why::StoreRefused("the right half is already held by another field"));
                    } else {
                        saw_right = true;
                    }
                }
                _ => {}
            }
        }
    }
}

// ---- words ----

/// Pieces of a that-clause: split at commas and dashes; a leading "and" joins, it does not mean.
/// None when there are more pieces than this hand holds.
fn pieces<'a>(that: &'a str, out: &mut [&'a str; 8]) -> Option<usize> {
    let mut n = 0;
    let mut start = 0;
    let bytes = that.as_bytes();
    let mut add = |piece: &'a str, n: &mut usize| -> bool {
        let mut p = piece.trim().trim_end_matches('.').trim();
        if *n > 0 && starts_with_ci(p, "and ") {
            p = p[4..].trim();
        }
        if p.is_empty() {
            return true;
        }
        if *n == out.len() {
            return false;
        }
        out[*n] = p;
        *n += 1;
        true
    };
    for (i, c) in that.char_indices() {
        let cut = c == ',' || c == '—' || c == '–'
            || (c == '-' && i > 0 && bytes[i - 1] == b' ' && bytes.get(i + 1) == Some(&b' '));
        if cut {
            if !add(&that[start..i], &mut n) {
                return None;
            }
            start = i + c.len_utf8();
        }
    }
    if !add(&that[start..], &mut n) {
        return None;
    }
    Some(n)
}

fn cut_at_dash<'a>(r: &'a str) -> &'a str {
    if let Some(i) = r.find('—') {
        if i > 0 {
            return &r[..i];
        }
    }
    if let Some(i) = r.find(" - ") {
        if i > 0 {
            return &r[..i];
        }
    }
    r
}

/// Equal, ignoring ASCII case and runs of white space.
fn same(a: &str, b: &str) -> bool {
    let mut x = a.split_whitespace();
    let mut y = b.split_whitespace();
    loop {
        match (x.next(), y.next()) {
            (None, None) => return true,
            (Some(p), Some(q)) if p.eq_ignore_ascii_case(q) => continue,
            _ => return false,
        }
    }
}

/// Equal like `same`, also treating typographic apostrophe `’` (U+2019) as ASCII `'`.
fn same_apos(a: &str, b: &str) -> bool {
    let mut x = a.split_whitespace();
    let mut y = b.split_whitespace();
    loop {
        match (x.next(), y.next()) {
            (None, None) => return true,
            (Some(p), Some(q)) => {
                let mut pc = p.chars().map(|c| if c == '’' { '\'' } else { c.to_ascii_lowercase() });
                let mut qc = q.chars().map(|c| if c == '’' { '\'' } else { c.to_ascii_lowercase() });
                loop {
                    match (pc.next(), qc.next()) {
                        (None, None) => break,
                        (Some(ca), Some(cb)) if ca == cb => continue,
                        _ => return false,
                    }
                }
            }
            _ => return false,
        }
    }
}

fn starts_with_ci(s: &str, lead: &str) -> bool {
    s.len() >= lead.len() && s.is_char_boundary(lead.len()) && s[..lead.len()].eq_ignore_ascii_case(lead)
}

// ---- the strip ----

/// The honesty strip, worded as the Windows substrate words it.
pub fn strip(f: &Field<'_>, m: Machine, witness: bool, out: &mut impl Room) -> fmt::Result {
    write!(out, "{} of {} intentions held", f.held(), f.holdable())?;
    for it in f.intentions().iter().filter(|i| i.outside) {
        write!(out, "  ·  outside, not ours to hold: “{}”", it.short())?;
    }
    let mut first = true;
    let mut unnamed = 0;
    for it in f.intentions().iter().filter(|i| !i.outside && !i.held()) {
        // Each one whole or not at all, and the ones left out are counted, never dropped.
        let mut need = Count(48 + it.short().len());
        if let Some(w) = it.why {
            let _ = write!(need, " ({})", w);
        }
        let need = need.0;
        if unnamed > 0 || need + TAIL > out.room() {
            unnamed += 1;
            continue;
        }
        write!(out, "{}“{}”", if first { "  ·  not holdable by this substrate: " } else { ", " }, it.short())?;
        if let Some(w) = it.why {
            write!(out, " ({})", w)?;
        }
        first = false;
    }
    if unnamed > 0 {
        write!(out, "  ·  ... and {} more not holdable, not named here: the strip ran out of room", unnamed)?;
    }
    if f.overflow {
        write!(out, "  ·  more than {} intentions: the rest were not read", MAX)?;
    }
    let has_bindings = f.intentions().iter().any(|it| matches!(it.noun, Some(Noun::Binding(_))));
    let clock_only = !has_bindings && !f.has_browser()
        && !f.has_picture()
        && !f.has_mother()
        && !f.has_workspace()
        && !f.has_days()
        && !f.has_sound()
        && f.count > 0
        && f.held() == f.count;
    if f.intentions().iter().any(|i| matches!(i.noun,Some(Noun::Shown {..}))) {
        write!(out,"  ·  a native ship decodes the clip from the disk into the window; trusted, cooperative code with no hardware isolation")?;
    } else if f.intentions().iter().any(|i| matches!(i.noun,Some(Noun::Frame {..}))) {
        write!(out,"  ·  frame delivery uses pixels and the plain HTTP network border; no video codec runs here")?;
    } else if f.intentions().iter().any(|i| matches!(i.noun,Some(Noun::Ship(_)))) {
        write!(out,"  ·  a ship's cargo is read from the disk and run in working memory Mother grants; trusted, cooperative native code with no hardware isolation")?;
    } else if f.intentions().iter().any(|i| matches!(i.noun,Some(Noun::Environment {..}))) {
        write!(out,"  ·  an environment is a grant held by Mother once installed; nothing runs from this field")?;
    } else if has_bindings {
        write!(out, "  ·  bounded values and text bindings; results name definitions, arbitrary result prose is not checked")?;
    } else if clock_only {
        write!(out, "  ·  of all the machine offers, this field uses pixels and a clock — nothing more")?;
    } else if f.has_sound() {
        if f.count > 0 && f.held() == f.count {
            write!(out, "  ·  of all the machine offers, this field uses sound out — nothing more")?;
        } else {
            write!(
                out,
                "  ·  machine offers: {}",
                if m.sound { "sound out" } else { "no sound out" }
            )?;
        }
    } else if f.has_days() {
        write!(out, "  ·  machine offers: ")?;
        let mut any = false;
        for (ok, label) in [(m.canvas, "pixels"), (m.clock, "a clock"), (m.keys, "keys"), (m.pointer, "a pointer")] {
            if ok {
                if any {
                    write!(out, ", ")?;
                }
                write!(out, "{}", label)?;
                any = true;
            }
        }
        if !any {
            write!(out, "nothing")?;
        }
        if f.holds_days() {
            write!(out, "  ·  {}", host().calendar_date())?;
        }
    } else if f.has_workspace() {
        if f.count > 0 && f.held() == f.count {
            write!(out, "  ·  workspace holds {} side-by-side field(s) from disk", f.held())?;
        } else if m.canvas && !m.disk {
            write!(out, "  ·  machine offers: pixels — not a disk")?;
        } else if m.canvas {
            write!(out, "  ·  machine offers: pixels, a disk")?;
        } else {
            write!(out, "  ·  machine offers: no pixels")?;
        }
    } else if f.has_mother() {
        write!(out, "  ·  machine offers: ")?;
        let mut any = false;
        for (ok, label) in [
            (m.canvas, "pixels"),
            (m.keys, "keys"),
            (m.pointer, "a pointer"),
            (m.clock, "a clock"),
            (m.network, "a network"),
            (m.disk, "a disk"),
        ] {
            if ok {
                if any {
                    write!(out, ", ")?;
                }
                write!(out, "{}", label)?;
                any = true;
            }
        }
        if !any {
            write!(out, "nothing")?;
        }
    } else if f.has_picture() {
        if f.count > 0 && f.held() == f.count {
            if f.asks_store() && m.disk {
                write!(out, "  ·  of all the machine offers, this field uses pixels and a disk — nothing more")?;
            } else {
                write!(out, "  ·  of all the machine offers, this field uses pixels — nothing more")?;
            }
        } else if m.canvas && f.asks_store() && !m.disk {
            write!(out, "  ·  machine offers: pixels — not a disk")?;
        } else if m.canvas && m.disk {
            write!(out, "  ·  machine offers: pixels, a disk")?;
        } else if m.canvas {
            write!(out, "  ·  machine offers: pixels")?;
        } else {
            write!(out, "  ·  machine offers: no pixels")?;
        }
    } else if f.has_browser() {
        write!(out, "  ·  machine offers: ")?;
        let mut any = false;
        for (ok, label) in [(m.pixels, "pixels"), (m.keys, "keys"), (m.clock, "a clock"), (m.network, "a network")] {
            if ok {
                if any {
                    write!(out, ", ")?;
                }
                write!(out, "{}", label)?;
                any = true;
            }
        }
        if !any {
            write!(out, "nothing")?;
        }
        if !m.network {
            write!(out, " — not a network")?;
        }
    } else {
        write!(out, "  ·  this substrate asks the machine only for pixels and a clock: ")?;
        match (m.pixels, m.clock) {
            (true, true) => write!(out, "both offered")?,
            (true, false) => write!(out, "pixels offered — not a clock")?,
            (false, true) => write!(out, "a clock offered — not pixels")?,
            (false, false) => write!(out, "neither offered")?,
        }
    }
    if f.holds(|n| matches!(n, Noun::Face { .. })).is_some() {
        write!(out, "  ·  {}", host().time_of_day())?;
    }
    if witness {
        write!(out, "  ·  {}", host().witness())?;
    }
    Ok(())
}
