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
mod hands;
mod net;

#[path = "../../metal/src/bindings.rs"]
mod bindings;
#[path = "../../metal/src/browser.rs"]
mod browser;
#[path = "../../metal/src/chat.rs"]
mod chat;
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
    let mut i = 0;
    while i < args.len() {
        match args[i].as_str() {
            "--store" if i + 1 < args.len() => {
                store_path = Some(PathBuf::from(&args[i + 1]));
                i += 1;
            }
            "--quiet" => quiet = true,
            a => field_path = Some(PathBuf::from(a)),
        }
        i += 1;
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
    // Mother keeps her rooms on the stack, as on metal; give her thread room for them.
    let worker = std::thread::Builder::new()
        .name("mother".into())
        .stack_size(256 * 1024 * 1024)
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
