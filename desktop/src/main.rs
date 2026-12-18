//! trio-desktop — Mother in a window, on Windows and Linux.
//!
//! The reader and Mother are metal's own source files, compiled unchanged (the `#[path]`
//! modules below). Only the hands are this machine's: `hands.rs` (a window for pixels, keys
//! and the pointer as the PS/2 bytes Mother already reads, the wall clock, a store file),
//! `net.rs` (the border: one exchange over the operating system's TCP, TLS by rustls) and
//! `arena.rs` (executable memory for ships; metal's `native.rs` runs them).
//!
//! Usage: trio-desktop [field.trio] [--store path.img] [--quiet]
//! Alone, it holds Mother's desktop field (built in) and keeps her store in the user's data folder.
//! With no field, it reads fields/mother.trio beside it or in the working folder.

#![allow(dead_code, unused_imports, unused_variables, unused_mut, static_mut_refs)]

mod arena;
mod codex_chat;
mod codex_intent;
mod codex_rt;
mod hands;
mod net;

#[path = "../../metal/src/bindings.rs"]
mod bindings;
#[path = "../../metal/src/browser.rs"]
mod browser;
#[path = "../../metal/src/chat.rs"]
mod chat;
#[path = "../../metal/src/codex.rs"]
mod codex;
#[path = "../../metal/src/days.rs"]
mod days;
#[path = "../../metal/src/face.rs"]
mod face;
#[path = "../../metal/src/door.rs"]
mod door;
#[path = "../../metal/src/field.rs"]
mod field;
#[path = "../../metal/src/frame.rs"]
mod frame;
#[path = "../../metal/src/harbour.rs"]
mod harbour;
#[path = "../../metal/src/html.rs"]
mod html;
#[path = "../../metal/src/http.rs"]
mod http;
#[path = "../../metal/src/native.rs"]
mod native;
#[path = "../../metal/src/mother.rs"]
mod mother;
#[path = "../../metal/src/pixels.rs"]
mod pixels;
#[path = "../../metal/src/png.rs"]
mod png;
#[path = "../../metal/src/pointer.rs"]
mod pointer;
#[path = "../../metal/src/ship.rs"]
mod ship;
#[path = "../../metal/src/store.rs"]
mod store;
#[path = "../../metal/src/transport.rs"]
mod transport;
#[path = "../../metal/src/film.rs"]
mod film;
#[path = "../../metal/src/web.rs"]
mod web;
#[path = "../../metal/src/window.rs"]
mod window;

use std::path::PathBuf;

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let mut field_path: Option<PathBuf> = None;
    let mut store_path: Option<PathBuf> = None;
    let mut quiet = false;
    let mut codex_live = false;
    let (mut ai_url, mut ai_model) = codex_chat::model_config();
    let mut i = 0;
    while i < args.len() {
        match args[i].as_str() {
            "--codex-live" => {
                codex_live = true;
            }
            "--ai" if i + 1 < args.len() => {
                ai_url = args[i + 1].clone();
                i += 1;
            }
            "--model" if i + 1 < args.len() => {
                ai_model = args[i + 1].clone();
                i += 1;
            }
            "--codex" if i + 1 < args.len() => {
                let p = PathBuf::from(&args[i + 1]);
                let raw = match std::fs::read_to_string(&p) {
                    Ok(s) => s.replace("\r\n", "\n"),
                    Err(e) => {
                        eprintln!("trio-desktop: cannot read {}: {}", p.display(), e);
                        std::process::exit(2);
                    }
                };
                run_codex_window(&raw);
                return;
            }
            "--codex-prompt" => {
                let mut out = String::new();
                let _ = codex::write_prompt(&mut out);
                print!("{}", out);
                return;
            }
            "--codex-check" if i + 1 < args.len() => {
                let p = PathBuf::from(&args[i + 1]);
                let raw = match std::fs::read_to_string(&p) {
                    Ok(s) => s.replace("\r\n", "\n"),
                    Err(e) => {
                        eprintln!("trio-desktop: cannot read {}: {}", p.display(), e);
                        std::process::exit(2);
                    }
                };
                let f = codex::read(&raw);
                let mut out = String::new();
                let _ = codex::write_confession(&f, &mut out);
                print!("{}", out);
                std::process::exit(if f.ok() { 0 } else { 1 });
            }
            "--store" if i + 1 < args.len() => {
                store_path = Some(PathBuf::from(&args[i + 1]));
                i += 1;
            }
            "--quiet" => quiet = true,
            a => field_path = Some(PathBuf::from(a)),
        }
        i += 1;
    }
    if codex_live {
        let init = field_path.as_ref().and_then(|p| {
            std::fs::read_to_string(p)
                .ok()
                .map(|s| s.replace("\r\n", "\n"))
        });
        codex_chat::run_codex_live_window(&ai_url, &ai_model, init.as_deref());
        return;
    }
    // With no field named, Mother's own desktop field: the one beside the program if it is
    // there, else the one built in, so the program alone is enough.
    let source = match field_path.or_else(field_beside) {
        Some(path) => match std::fs::read_to_string(&path) {
            Ok(s) => s.replace("\r\n", "\n"),
            Err(e) => {
                eprintln!("trio-desktop: cannot read {}: {}", path.display(), e);
                std::process::exit(2);
            }
        },
        None => MOTHER_FIELD.replace("\r\n", "\n"),
    };
    let store_path = store_path.unwrap_or_else(default_store);
    // Mother's State (~150 KB) + ready_stack (1 MB) + ship cargo (64 KB) fit comfortably in 8 MB
    // (large buffers like Doc, web_reply, and ship_frame are already heap-allocated below).
    let worker = std::thread::Builder::new()
        .name("mother".into())
        .stack_size(8 * 1024 * 1024)
        .spawn(move || run(source, store_path, !quiet))
        .expect("a thread for Mother");
    let _ = worker.join();
}

/// Mother's desktop field, built into the program.
const MOTHER_FIELD: &str = include_str!("../../fields/mother-desktop.trio");

fn field_beside() -> Option<PathBuf> {
    let dir = std::env::current_exe().ok()?.parent()?.to_path_buf();
    let p = dir.join("fields").join("mother-desktop.trio");
    p.exists().then_some(p)
}

/// Mother's store in the user's own data folder, so it is the same store from wherever
/// the program starts. If no such folder can be made, a file where the program started.
fn default_store() -> PathBuf {
    let home = |v: &str| std::env::var_os(v).map(PathBuf::from);
    let dir = if cfg!(windows) {
        home("APPDATA").map(|d| d.join("Trio"))
    } else if cfg!(target_os = "macos") {
        home("HOME").map(|d| d.join("Library").join("Application Support").join("Trio"))
    } else {
        home("XDG_DATA_HOME").or_else(|| home("HOME").map(|d| d.join(".local").join("share"))).map(|d| d.join("trio"))
    };
    match dir {
        Some(d) if std::fs::create_dir_all(&d).is_ok() => d.join("trio-store.img"),
        _ => PathBuf::from("trio-store.img"),
    }
}

/// Standalone Stage 2 interactive window runner for any Codex v1 `.trio` field.
fn run_codex_window(source: &str) {
    use chrono::Datelike;
    use chrono::Timelike;
    use minifb::{Key, MouseButton, MouseMode, Window, WindowOptions};

    const W: usize = 800;
    const H: usize = 600;
    const FONT: &[u8; 4096] = include_bytes!("font16.bin");

    let mut rt = codex_rt::CodexRuntime::new(source);
    let mut win = Window::new("Trio Codex v1", W, H, WindowOptions::default())
        .expect("trio-desktop: failed to open Codex window");
    win.set_target_fps(60);

    let mut fb = vec![0u32; W * H];
    let mut prev_down = false;
    let t0 = std::time::Instant::now();
    let mut last = t0;

    while win.is_open() && !win.is_key_down(Key::Escape) {
        let now_inst = std::time::Instant::now();
        let dt_ms = now_inst.duration_since(last).as_millis() as u64;
        last = now_inst;

        let local = chrono::Local::now();
        let clk = codex_rt::ClockSnapshot {
            year: local.year(),
            month: local.month() as u8,
            day: local.day() as u8,
            weekday: local.weekday().num_days_from_sunday() as u8,
            hour: local.hour() as u8,
            min: local.minute() as u8,
            sec: local.second() as u8,
            ms: now_inst.duration_since(t0).as_millis() as u64,
        };

        if dt_ms > 0 {
            rt.step_ms(dt_ms, clk);
        }

        let down = win.get_mouse_down(MouseButton::Left);
        let just_pressed = down && !prev_down;
        if let Some((mx, my)) = win.get_mouse_pos(MouseMode::Clamp) {
            if down || prev_down {
                rt.pointer_event(mx as usize, my as usize, down, just_pressed, clk);
            }
        }
        prev_down = down;

        for k in win.get_keys_pressed(minifb::KeyRepeat::No) {
            let (name, ch) = match k {
                Key::Space => ("space", Some(' ')),
                Key::Enter => ("enter", None),
                Key::Backspace => ("backspace", None),
                Key::R => ("r", Some('r')),
                Key::S => ("s", Some('s')),
                Key::P => ("p", Some('p')),
                Key::Key0 | Key::NumPad0 => ("0", Some('0')),
                Key::Key1 | Key::NumPad1 => ("1", Some('1')),
                Key::Key2 | Key::NumPad2 => ("2", Some('2')),
                Key::Key3 | Key::NumPad3 => ("3", Some('3')),
                Key::Key4 | Key::NumPad4 => ("4", Some('4')),
                Key::Key5 | Key::NumPad5 => ("5", Some('5')),
                Key::Key6 | Key::NumPad6 => ("6", Some('6')),
                Key::Key7 | Key::NumPad7 => ("7", Some('7')),
                Key::Key8 | Key::NumPad8 => ("8", Some('8')),
                Key::Key9 | Key::NumPad9 => ("9", Some('9')),
                Key::Period | Key::NumPadDot => (".", Some('.')),
                _ => continue,
            };
            rt.key_event(name, ch, clk);
        }

        if let Some(mut surf) = pixels::Surface::new(&mut fb, W, H, (16, 8, 0)) {
            rt.paint(&mut surf, (0, 0, W, H), FONT);
        }
        let _ = win.update_with_buffer(&fb, W, H);
    }
}

fn run(source: String, store_path: PathBuf, witness: bool) {
    field::set_host(field::Host::Desktop);
    arena::ready_stack();
    hands::set_witness(witness);
    let source: &'static str = Box::leak(source.into_boxed_str());
    let screen = hands::open_window();
    let disk = hands::open_disk(&store_path);
    let machine = field::Machine {
        pixels: true,
        canvas: true,
        clock: true,
        keys: true,
        pointer: true,
        network: true,
        disk: disk.is_ok(),
        sound: false,
    };
    let f = field::read(source, machine);
    hands::send("trio-desktop: Mother in a window; metal's reader, this machine's hands\r\n");
    match &disk {
        Ok(d) => {
            let line = format!("disk: {} ({} sectors)\r\n", store_path.display(), d.sectors);
            hands::send(&line);
        }
        Err(why) => {
            let line = format!("disk: none: {}\r\n", why);
            hands::send(&line);
        }
    }
    let Some(default_ai) = f.holds_mother() else {
        let mut t = mother_text::Text::new();
        let _ = field::strip(&f, machine, witness, &mut t);
        hands::send(&format!("trio-desktop: this field holds no Mother: {}\r\n", t.0));
        std::process::exit(1);
    };
    let mut doc = Box::new(html::Doc::new());
    let mut web_reply = vec![0u8; 2 * 1024 * 1024];
    let mut ship_frame = vec![0u8; frame::MAX_BYTES];
    let net = Some(net::Net::new());
    mother::run(&f, machine, &screen, default_ai, net, disk.ok(), &mut doc, &mut web_reply, &mut ship_frame, witness, None);
}

mod mother_text {
    pub struct Text(pub String);
    impl Text {
        pub fn new() -> Self {
            Text(String::new())
        }
    }
    impl core::fmt::Write for Text {
        fn write_str(&mut self, s: &str) -> core::fmt::Result {
            self.0.push_str(s);
            Ok(())
        }
    }
    impl crate::field::Room for Text {
        fn room(&self) -> usize {
            usize::MAX / 2
        }
    }
}

#[cfg(test)]
mod codex_tests {
    use super::{arena, codex};

    #[test]
    fn prompt_fits_mother_budget_and_lists_all_22_atoms() {
        let mut p = String::new();
        codex::write_prompt(&mut p).unwrap();
        assert_eq!(codex::ATOMS.len(), 22);
        assert!(
            p.len() < codex::MAX_PROMPT_BUDGET,
            "prompt {} bytes exceeds Mother budget {}",
            p.len(),
            codex::MAX_PROMPT_BUDGET
        );
        for spec in &codex::ATOMS {
            assert!(p.contains(spec.name), "prompt missing atom {}", spec.name);
        }
        assert!(!p.contains("[when "), "prompt must not use [when ...] meta-notation");
        assert!(!p.contains("-> pulse"), "prompt must not use -> as doc annotation");
    }

    #[test]
    fn parses_thanos_bill_splitter_and_pomodoro_cleanly() {
        let bill = r#"field: bill-splitter

there: memory
that: cell type=num init=42.5
result: [bill] check [bill] >= 0

there: memory
that: cell type=num init=18
result: [tipPct] check [tipPct] >= 0 and [tipPct] <= 30

there: memory
that: cell type=num init=2
result: [people] check [people] >= 1 and [people] <= 10

there: field
that: expr [bill] * [tipPct] / 100
result: [tipAmt]

there: field
that: expr [bill] + [tipAmt]
result: [grand]

there: field
that: expr [grand] / [people]
result: [perPerson]

there: field
that: text "Tip: [tipAmt:.2]"
result: [tipText]

there: workspace
that: box rect=2,2..98,98 layout=col gap=3 fill=midnight border=teal
result: [root]

there: inside [root]
that: input bind=[bill] placeholder="Bill amount"
result: [billIn]

there: inside [root]
that: slider bind=[tipPct] min=0 max=30 step=1 label="Tip %"
result: [tipSlider]

there: inside [root]
that: label value=[tipText] size=3 ink=green align=left
result: [tipOut]

there: inside [root]
that: button label="Reset" key="r"
result: [reset]

there: field
that: on [reset] -> set [bill] = 42.5; set [tipPct] = 18; set [people] = 2
result: [reset_rule]
"#;
        let f = codex::read(bill);
        let mut msg = String::new();
        let _ = codex::write_confession(&f, &mut msg);
        assert!(f.ok(), "bill-splitter should pass cleanly:\n{}", msg);
        assert_eq!(f.count, 13);
        assert_eq!(f.triads[0].check, Some("[bill] >= 0"));
        assert!(codex::looks_like_codex(bill));
    }

    #[test]
    fn parses_checklist_repeat_scoped_vars_and_video_razor_ship() {
        let checklist = r#"field: checklist

there: store
that: cell type=text init=""
result: [draft]

there: store
that: table cols="task:text" max=64
result: [tasks] check len([tasks]) <= 64

there: workspace
that: box rect=2,2..98,98 layout=col gap=3 fill=midnight
result: [root]

there: inside [root]
that: repeat over=[tasks] as=t
result: [rows]

there: inside [rows]
that: label value=[t.task] size=3 ink=white align=left
result: [rowtext]

there: inside [rows]
that: button label="Delete"
result: [del]

there: field
that: on [del] -> delete [tasks] at=[t.index]
result: [del_rule]
"#;
        let f = codex::read(checklist);
        let mut msg = String::new();
        let _ = codex::write_confession(&f, &mut msg);
        assert!(f.ok(), "checklist should pass cleanly:\n{}", msg);

        let razor = r#"field: video-editor-razor

there: store
that: blob file="screen.mp4"
result: [reel]

there: memory
that: table cols="start:num,dur:num" max=64 seed="0,15.3"
result: [clips]

there: memory
that: cell type=num init=0
result: [playhead] check [playhead] >= 0

there: field
that: query from=[clips] where=([playhead] >= start and [playhead] < start + dur) limit=1
result: [active_seg]

there: workspace
that: box rect=2,2..98,68 title="Preview"
result: [preview]

there: inside [preview]
that: button label="Split" key="r"
result: [razor_btn]

there: field
that: on [razor_btn] when [playhead] > [active_seg.start] -> update [clips] at=[active_seg.index] dur=([playhead] - [active_seg.start]); push [clips] start=[playhead], dur=([active_seg.start] + [active_seg.dur] - [playhead])
result: [split_rule] strength 80

there: border
that: ship room=[mother.h264-room] mod=[harbour.h264] in=[reel] arg=[playhead]
result: [frame]

there: inside [preview]
that: surface from=[frame]
result: [shown_frame]
"#;
        let fr = codex::read(razor);
        let mut rmsg = String::new();
        let _ = codex::write_confession(&fr, &mut rmsg);
        assert!(fr.ok(), "video-editor-razor should pass cleanly:\n{}", rmsg);
        assert_eq!(fr.triads[6].strength, Some(80));
    }

    #[test]
    fn refuses_wrong_reference_roles_before_any_event_fires() {
        let cases = [
            ("expr [t] - 1", "[t]"),
            ("on [t] when [run] -> set [left] = [t] - 1", "[t]"),
            ("on [t] when [t.pulse] -> set [left] = 0", "[t.pulse]"),
            ("on [t.dt] -> set [left] = 0", "[t.dt]"),
            ("on [left] -> set [left] = 0", "[left]"),
            ("on [t] -> set [left] = 1; set [t.dt] = 0", "[t.dt]"),
            ("on [t] -> set [left] = [Left] - 1", "[Left]"),
            ("expr [t.seconds]", "[t.seconds]"),
            ("text \"[t:02]\"", "[t:02]"),
            ("expr [t.dt] - [t]", "[t]"),
        ];
        for (clause, reference) in cases {
            let source = format!(
                "field: timer\n\nthere: field\nthat: {clause}\nresult: [dec]\n\n\
                 there: border\nthat: tick ms=1000 when=[run]\nresult: [t]\n\n\
                 there: memory\nthat: cell type=bool init=false\nresult: [run]\n\n\
                 there: memory\nthat: cell type=num init=300\nresult: [left]"
            );
            let field = codex::read(&source);
            assert_eq!(field.refused_count(), 1, "{clause}");
            let mut report = String::new();
            codex::write_confession(&field, &mut report).unwrap();
            assert!(report.contains(&format!("refused [dec] at {reference}:")), "{report}");
        }
    }

    #[test]
    fn checks_tick_references_in_invariants_and_control_bindings() {
        let source = "field: bad-uses\n\n\
            there: border\nthat: tick ms=1000\nresult: [beat] check [beat] > 0\n\n\
            there: workspace\nthat: input bind=[beat.dt]\nresult: [entry]";
        let field = codex::read(source);
        assert_eq!(field.refused_count(), 2);
        assert_eq!(field.triads[0].bad_ref, Some("[beat]"));
        assert_eq!(field.triads[1].bad_ref, Some("[beat.dt]"));
    }

    #[test]
    fn catches_bouncing_ball_undef_ref_and_passes_when_fixed() {
        let broken = r#"field: bounce

there: memory
that: cell type=num init=1
result: [speed]

there: workspace
that: box rect=2,2..98,98 layout=none fill=black
result: [arena]

there: inside [arena]
that: pointer in=[arena]
result: [ptr]

there: field
that: on [p.click] -> set [speed] = min([speed] + 0.25, 8)
result: [boost]
"#;
        let f_bad = codex::read(broken);
        assert!(!f_bad.ok());
        assert_eq!(f_bad.refused_count(), 1);
        assert!(matches!(
            f_bad.triads[3].status,
            codex::TriadStatus::Refused("reference points to an undefined result name")
        ));

        let fixed = broken.replace("[p.click]", "[ptr.click]");
        let f_ok = codex::read(&fixed);
        assert!(f_ok.ok());
    }

    #[test]
    fn refuses_bad_atoms_places_inks_coords_strengths_and_fences() {
        let cases: &[(&str, &str)] = &[
            (
                "markdown fence",
                "```trio\nfield: x\n\nthere: memory\nthat: cell type=num init=0\nresult: [a]\n```",
            ),
            (
                "unknown app noun",
                "field: x\n\nthere: workspace\nthat: calendar month=12\nresult: [cal]",
            ),
            (
                "wrong place",
                "field: x\n\nthere: workspace\nthat: cell type=num init=1\nresult: [n]",
            ),
            (
                "bad ink",
                "field: x\n\nthere: workspace\nthat: box rect=2,2..98,98 fill=chartreuse\nresult: [r]",
            ),
            (
                "coord over 100",
                "field: x\n\nthere: workspace\nthat: box rect=0,0..420,240 fill=midnight\nresult: [r]",
            ),
            (
                "bad strength",
                "field: x\n\nthere: memory\nthat: cell type=num init=0\nresult: [n] strength 150",
            ),
            (
                "bracketed when",
                "field: x\n\nthere: memory\nthat: cell type=num init=0\nresult: [n]\n\nthere: field\nthat: on [n] [when [n] > 0] -> set [n] = 0\nresult: [r]",
            ),
            (
                "duplicate result",
                "field: x\n\nthere: memory\nthat: cell type=num init=0\nresult: [n]\n\nthere: memory\nthat: cell type=num init=1\nresult: [n]",
            ),
            (
                "grouped that lines",
                "field: x\n\nthere: memory\nthat: cell type=num init=0\nthat: cell type=num init=1\nresult: [n]",
            ),
        ];
        for (label, src) in cases {
            let f = codex::read(src);
            assert!(!f.ok(), "case '{}' should be refused", label);
        }
    }

    #[test]
    fn supports_more_than_24_triads_and_confesses_overflow_past_128() {
        let mut src = String::from("field: big\n\n");
        for i in 0..40 {
            src.push_str(&format!(
                "there: memory\nthat: cell type=num init={}\nresult: [c{}]\n\n",
                i, i
            ));
        }
        let f = codex::read(&src);
        assert!(f.ok());
        assert_eq!(f.count, 40);

        let mut too_big = String::from("field: huge\n\n");
        for i in 0..130 {
            too_big.push_str(&format!(
                "there: memory\nthat: cell type=num init={}\nresult: [c{}]\n\n",
                i, i
            ));
        }
        let f2 = codex::read(&too_big);
        assert!(f2.overflow);
        assert!(!f2.ok());
        assert_eq!(f2.count, codex::CODEX_MAX);
    }

    #[test]
    fn desktop_arena_wx_protection_toggles_cleanly() {
        let p = arena::base();
        assert!(!p.is_null());
        arena::protect_code(false).expect("RW protect should succeed");
        unsafe {
            core::ptr::write_volatile(p, 0xC3); // x64 RET
        }
        arena::protect_code(true).expect("RX protect should succeed");
        let b = unsafe { core::ptr::read_volatile(p) };
        assert_eq!(b, 0xC3);
        arena::protect_code(false).expect("restore RW should succeed");
        unsafe {
            core::ptr::write_volatile(p, 0);
        }
    }
}
