//! Pure, hardware-free modules of trio-metal, exposed as a library so they can be
//! unit-tested on the Windows host (`cargo test --lib --target x86_64-pc-windows-msvc`).

#![cfg_attr(not(test), no_std)]

pub mod chat;
pub mod bindings;
pub mod days;
pub mod field;
pub mod html;
pub mod http;
pub mod pixels;
pub mod png;
pub mod pointer;
pub mod rsa;
pub mod sound;
pub mod store;
pub mod tls12;
pub mod web;
pub mod window;
pub mod frame;
pub mod ship;
pub mod harbour;
pub mod transport;
pub mod door;

#[cfg(test)]
mod tests {
    use super::field::{self, Machine, Noun, Room, ShapeKind};
    use super::pixels::{self, Surface};
    use core::fmt::{self, Write};

    struct Buf(String);
    impl Write for Buf {
        fn write_str(&mut self, s: &str) -> fmt::Result {
            self.0.push_str(s);
            Ok(())
        }
    }
    impl Room for Buf {
        fn room(&self) -> usize {
            2048usize.saturating_sub(self.0.len())
        }
    }

    const CAT_TRIO: &str = include_str!("../../fields/cat.trio");

    fn bare_canvas_machine() -> Machine {
        Machine {
            pixels: true,
            canvas: true,
            clock: true,
            keys: false,
            pointer: false,
            network: false,
            disk: false,
            sound: false,
        }
    }

    #[test]
    fn cat_field_holds_15_of_16_and_refuses_store_honestly() {
        let m = bare_canvas_machine();
        let f = field::read(CAT_TRIO, m);
        assert_eq!(f.name, "cat");
        assert_eq!(f.count, 16);
        assert_eq!(f.holdable(), 16);
        assert_eq!(f.held(), 15);
        assert!(!f.overflow);

        // First intention is the portrait (store) — refused because no disk.
        assert!(!f.all[0].held());
        assert_eq!(f.all[0].short(), "the portrait");
        assert_eq!(f.all[0].noun, Some(Noun::Store));

        // Remaining 15 are all held shapes.
        let mut tiles = 0;
        let mut wedges = 0;
        let mut discs = 0;
        let mut bars = 0;
        for it in &f.intentions()[1..] {
            assert!(it.held(), "expected held: {}", it.short());
            match it.noun {
                Some(Noun::Shape(s)) => match s.kind {
                    ShapeKind::Tile { .. } => tiles += 1,
                    ShapeKind::Wedge { .. } => wedges += 1,
                    ShapeKind::Disc { .. } => discs += 1,
                    ShapeKind::Bar { .. } => bars += 1,
                },
                _ => panic!("expected shape for {}", it.short()),
            }
        }
        assert_eq!((tiles, wedges, discs, bars), (1, 5, 5, 4));

        let mut buf = Buf(String::new());
        field::strip(&f, m, true, &mut buf).unwrap();
        assert!(buf.0.contains("15 of 16 intentions held"), "strip: {}", buf.0);
        assert!(buf.0.contains("the portrait"), "strip: {}", buf.0);
        assert!(buf.0.contains("does not offer a disk"), "strip: {}", buf.0);
        assert!(buf.0.contains("machine offers: pixels — not a disk"), "strip: {}", buf.0);
    }

    #[test]
    fn cat_field_without_pixel_canvas_refuses_all_16() {
        let m = Machine {
            pixels: true, // text mode only
            canvas: false,
            clock: true,
            keys: false,
            pointer: false,
            network: false,
            disk: false,
            sound: false,
        };
        let f = field::read(CAT_TRIO, m);
        assert_eq!(f.held(), 0);
        for it in &f.intentions()[1..] {
            assert!(!it.held());
        }
    }

    #[test]
    fn unsupported_picture_modifiers_are_refused_never_guessed() {
        let src: &'static str = "\
field: modifiers

there: the canvas
that: a rounded tile of midnight, from 5,5 to 95,95, with radius 10
result: good tile

there: the canvas
that: a rounded tile of gold, from 10,10 to 90,90, with a halo of pink extending 5 hundredths at 50 percent strength
result: halo tile

there: the canvas
that: a disc of teal at 50,50, spanning 20, washing into blue down
result: wash disc

there: the canvas
that: a wedge of coral, at 10,10 and 90,10 and 50,80, at half strength
result: faded wedge

there: the canvas
that: a disc of gold spanning 10, traveling [orbit] at 20 hundredths per second
result: traveler

there: the canvas, above [good tile]
that: a disc of white at 50,50, spanning 10
result: layered disc
";
        let m = bare_canvas_machine();
        let f = field::read(src, m);
        assert_eq!(f.count, 6);
        assert_eq!(f.held(), 1);
        assert!(f.all[0].held());
        for i in 1..6 {
            assert!(!f.all[i].held(), "expected unheld: {}", f.all[i].short());
            assert!(f.all[i].why.is_some());
        }
    }

    #[test]
    fn smooth_edges_produce_intermediate_blended_pixels() {
        let m = bare_canvas_machine();
        let f = field::read(CAT_TRIO, m);
        let mut buf = vec![0u32; 256 * 256];
        let mut s = Surface::new(&mut buf, 256, 256, (16, 8, 0)).unwrap();
        s.paint_field(&f, 0, 0, 256);

        // Count unique colors: with 6 colors + black background, aliased rendering would have
        // at most 7 distinct colors; smooth 8x8 anti-aliasing produces many blended edge shades.
        let mut uniq = std::collections::HashSet::new();
        for &p in s.pixels() {
            uniq.insert(p);
        }
        assert!(uniq.len() > 40, "expected smooth anti-aliased shades, got only {} colors", uniq.len());
    }

    #[test]
    fn canvas_box_gives_500_on_800x600() {
        let (ox, oy, side) = pixels::canvas_box(800, 548);
        assert_eq!((ox, oy, side), (150, 24, 500));
    }

    #[test]
    fn cat_is_left_right_symmetric_and_uses_all_six_inks() {
        let m = bare_canvas_machine();
        let f = field::read(CAT_TRIO, m);
        let side = 500usize;
        let mut buf = vec![0u32; side * side];
        let mut s = Surface::new(&mut buf, side, side, (16, 8, 0)).unwrap();
        s.paint_field(&f, 0, 0, side);

        // Every shape in cat.trio is mirror-symmetric around x = 50, except whisker 2 (14..34)
        // vs whisker 4 (66..86) — wait: 100 - 14 = 86 and 100 - 34 = 66! All 15 shapes ARE symmetric!
        let px = s.pixels();
        let mut asym = 0usize;
        for y in 0..side {
            for x in 0..(side / 2) {
                if px[y * side + x] != px[y * side + (side - 1 - x)] {
                    asym += 1;
                }
            }
        }
        assert_eq!(asym, 0, "cat raster must be exactly left-right symmetric at 500x500");

        // All 6 exact ink colors must appear as solid interior pixels.
        let expected = [
            s.rgb(26, 26, 34),    // midnight
            s.rgb(120, 120, 130), // gray
            s.rgb(236, 106, 156), // pink
            s.rgb(232, 180, 74),  // gold
            s.rgb(16, 16, 20),    // black
            s.rgb(255, 255, 255), // white
        ];
        for c in expected {
            assert!(px.contains(&c), "missing exact ink color {:#08X}", c);
        }
    }

    #[test]
    fn export_bare_cat_ppms_for_p2_comparison() {
        let m = bare_canvas_machine();
        let f = field::read(CAT_TRIO, m);
        let out_dir = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("..")
            .join("artifacts")
            .join("metal");
        std::fs::create_dir_all(&out_dir).unwrap();

        for side in [256usize, 500usize] {
            let mut buf = vec![0u32; side * side];
            let mut s = Surface::new(&mut buf, side, side, (16, 8, 0)).unwrap();
            s.paint_field(&f, 0, 0, side);
            let mut ppm = format!("P6\n{} {}\n255\n", side, side).into_bytes();
            ppm.reserve(side * side * 3);
            for &p in s.pixels() {
                ppm.push(((p >> 16) & 0xFF) as u8);
                ppm.push(((p >> 8) & 0xFF) as u8);
                ppm.push((p & 0xFF) as u8);
            }
            let path = out_dir.join(format!("pixels-p2-bare-{}.ppm", side));
            std::fs::write(&path, &ppm).unwrap();
        }
    }

    struct VecSink(Vec<u8>);
    impl super::png::Sink for VecSink {
        type Err = ();
        fn write(&mut self, bytes: &[u8]) -> Result<(), ()> {
            self.0.extend_from_slice(bytes);
            Ok(())
        }
    }

    struct MemDisk {
        data: Vec<u8>,
        writes: usize,
        flushes: usize,
    }

    impl MemDisk {
        fn blank(sectors: usize) -> Self {
            MemDisk { data: vec![0u8; sectors * 512], writes: 0, flushes: 0 }
        }
    }

    impl super::store::BlockDevice for MemDisk {
        fn sectors(&self) -> u64 {
            (self.data.len() / 512) as u64
        }
        fn read_sector(&mut self, lba: u64, buf: &mut [u8; 512]) -> Result<(), &'static str> {
            let off = (lba as usize) * 512;
            if off + 512 > self.data.len() {
                return Err("lba out of range");
            }
            buf.copy_from_slice(&self.data[off..off + 512]);
            Ok(())
        }
        fn write_sector(&mut self, lba: u64, buf: &[u8; 512]) -> Result<(), &'static str> {
            let off = (lba as usize) * 512;
            if off + 512 > self.data.len() {
                return Err("lba out of range");
            }
            self.data[off..off + 512].copy_from_slice(buf);
            self.writes += 1;
            Ok(())
        }
        fn flush(&mut self) -> Result<(), &'static str> {
            self.flushes += 1;
            Ok(())
        }
    }

    #[test]
    fn s0_png_and_store_round_trip_and_foreign_disk_guard() {
        use super::png;
        use super::store::{self, BlockDevice, OpenState, StoreErr, FLAG_PNG};

        let m = bare_canvas_machine();
        let f = field::read(CAT_TRIO, m);
        let side = 256usize;
        let mut buf = vec![0u32; side * side];
        let mut s = Surface::new(&mut buf, side, side, (16, 8, 0)).unwrap();
        s.paint_field(&f, 0, 0, side);

        // 1. Direct PNG stream length matches png::rgb24_len(256, 256) == 196_947
        let mut vs = VecSink(Vec::new());
        png::encode_rgb24(side, side, s.pixels(), (16, 8, 0), &mut vs).unwrap();
        assert_eq!(vs.0.len(), 196_947);
        assert_eq!(vs.0.len(), png::rgb24_len(side, side));

        let out_dir = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("..")
            .join("artifacts")
            .join("metal");
        std::fs::create_dir_all(&out_dir).unwrap();
        std::fs::write(out_dir.join("store-s0-cat.png"), &vs.0).unwrap();

        // 2. Blank disk -> format + write + verify + Boot 2 persistence
        let mut disk = MemDisk::blank(4096); // 2 MB
        assert_eq!(store::probe(&mut disk), Ok(OpenState::Blank));

        let kept1 = store::put_stream(&mut disk, "cat.png", vs.0.len() as u64, FLAG_PNG, |sink| {
            png::encode_rgb24(side, side, s.pixels(), (16, 8, 0), sink)
        })
        .unwrap();
        assert!(kept1.formatted_now);
        assert!(!kept1.existed_before);
        assert_eq!(kept1.start_lba, 16);
        assert_eq!(kept1.byte_len, 196_947);
        assert_eq!(kept1.generation, 1);
        assert!(disk.flushes >= 2);

        // Extract raw bytes from MemDisk at start_lba and verify bit-for-bit equality with PNG
        let off = (kept1.start_lba as usize) * 512;
        assert_eq!(&disk.data[off..off + kept1.byte_len as usize], &vs.0[..]);

        // Boot 2 on the same disk: finds existing TRIOSTOR + cat.png, updates in place
        let OpenState::Existing(sb) = store::probe(&mut disk).unwrap() else {
            panic!("expected existing TRIOSTOR");
        };
        assert_eq!(sb.entry_count, 1);
        assert_eq!(sb.generation, 1);
        let (_, found) = store::find_entry(&mut disk, "cat.png").unwrap().unwrap();
        assert!(store::verify_entry(&mut disk, &found).unwrap());

        let kept2 = store::put_stream(&mut disk, "cat.png", vs.0.len() as u64, FLAG_PNG, |sink| {
            png::encode_rgb24(side, side, s.pixels(), (16, 8, 0), sink)
        })
        .unwrap();
        assert!(!kept2.formatted_now);
        assert!(kept2.existed_before);
        assert_eq!(kept2.start_lba, 16); // reused slot without leaking sectors
        assert_eq!(kept2.generation, 2);

        // 3. Foreign MBR disk: refused with ZERO writes
        let mut mbr = MemDisk::blank(4096);
        mbr.data[510] = 0x55;
        mbr.data[511] = 0xAA;
        let orig = mbr.data[0..1024].to_vec();
        assert_eq!(store::probe(&mut mbr), Err(StoreErr::ForeignDisk));
        let res = store::put_stream(&mut mbr, "cat.png", 10, 0, |sink| sink.write(b"0123456789"));
        assert_eq!(res, Err(StoreErr::ForeignDisk));
        assert_eq!(mbr.writes, 0);
        assert_eq!(&mbr.data[0..1024], &orig[..]);

        // 4. Foreign GPT disk (LBA 0 zeros, LBA 1 "EFI PART"): refused with ZERO writes
        let mut gpt = MemDisk::blank(4096);
        gpt.data[512..520].copy_from_slice(b"EFI PART");
        assert_eq!(store::probe(&mut gpt), Err(StoreErr::ForeignDisk));
        assert_eq!(gpt.writes, 0);

        // 5. Corrupt byte on disk caught by verify_entry
        let mut sec = [0u8; 512];
        disk.read_sector(16, &mut sec).unwrap();
        sec[42] ^= 0x01;
        disk.write_sector(16, &sec).unwrap();
        assert!(!store::verify_entry(&mut disk, &found).unwrap());
    }

    #[test]
    fn m0_dynamic_field_mother_noun_store_shelf_and_http_post() {
        use super::http;
        use super::store::{self, Entry, FLAG_FIELD, MAX_ENTRIES};

        // 1. Mother noun parses default or explicit AI endpoint
        let m = Machine {
            pixels: true,
            canvas: true,
            clock: true,
            keys: true,
            pointer: false,
            network: true,
            disk: true,
            sound: false,
        };
        let mother_src = String::from(
            "field: mother\nthere: the canvas\nthat: a shelf of fields, open to the hand and the AI at 10.0.2.2:8787\nresult: the mother\n",
        );
        let mf = field::read(&mother_src, m);
        assert_eq!(mf.held(), 1);
        assert_eq!(mf.holds_mother(), Some("10.0.2.2:8787"));

        // 2. Dynamic RAM buffer field::read works on non-'static String
        let dyn_field = String::from(
            "field: sunset\nthere: the canvas, beneath all\nthat: a rounded tile of midnight, from 2,2 to 98,98\nresult: the sky\nthere: the canvas\nthat: a disc of gold at 50,50, spanning 30\nresult: the sun\n",
        );
        let df = field::read(&dyn_field, m);
        assert_eq!(df.name, "sunset");
        assert_eq!(df.held(), 2);

        // 3. TRIOSTOR list_entries, read_bytes (with CRC verify), and remove_entry
        let mut disk = MemDisk::blank(4096);
        let bytes = dyn_field.as_bytes();
        store::put_stream(&mut disk, "sunset.trio", bytes.len() as u64, FLAG_FIELD, |sink| {
            sink.write(bytes)
        })
        .unwrap();

        let mut list = [Entry::EMPTY; MAX_ENTRIES];
        assert_eq!(store::list_entries(&mut disk, &mut list).unwrap(), 1);
        assert_eq!(list[0].name_str(), "sunset.trio");
        assert_eq!(list[0].flags & FLAG_FIELD, FLAG_FIELD);

        let mut loaded = [0u8; 4096];
        let n = store::read_bytes(&mut disk, &list[0], &mut loaded).unwrap();
        assert_eq!(&loaded[..n], bytes);

        assert_eq!(store::remove_entry(&mut disk, "sunset.trio").unwrap(), true);
        assert_eq!(store::list_entries(&mut disk, &mut list).unwrap(), 0);
        assert_eq!(store::remove_entry(&mut disk, "sunset.trio").unwrap(), false);

        // 4. HTTP POST formatting & host:port parser
        assert_eq!(http::parse_host_port("10.0.2.2:8787"), Some(("10.0.2.2", 8787)));
        assert_eq!(http::parse_host_port("http://192.168.1.50:9000/field"), Some(("192.168.1.50", 9000)));
        let mut req = [0u8; 512];
        let rlen = http::post_request("10.0.2.2", 8787, "/field", "pixels,clock,keys,network,disk", "draw a sun", &mut req);
        let req_str = core::str::from_utf8(&req[..rlen]).unwrap();
        assert!(req_str.starts_with("POST /field HTTP/1.1\r\n"));
        assert!(req_str.contains("Host: 10.0.2.2:8787\r\n"));
        assert!(req_str.contains("X-Trio-Offers: pixels,clock,keys,network,disk\r\n"));
        assert!(req_str.contains("Content-Length: 10\r\n"));
        assert!(req_str.ends_with("\r\n\r\ndraw a sun"));
    }

    #[test]
    fn m2_openai_chat_request_and_content_extraction() {
        use super::http;

        assert_eq!(
            http::parse_ai_endpoint("http://192.168.1.212:8080/v1"),
            Some(("192.168.1.212", 8080, true))
        );
        assert_eq!(
            http::parse_ai_endpoint("192.168.1.212:8080/v1/chat/completions"),
            Some(("192.168.1.212", 8080, true))
        );
        assert_eq!(
            http::parse_ai_endpoint("10.0.2.2:8787"),
            Some(("10.0.2.2", 8787, false))
        );

        let mut req = [0u8; 2048];
        let rlen = http::openai_chat_request(
            "192.168.1.212",
            8080,
            "sys \"quote\"\nline2",
            "paint a sailboat",
            &mut req,
        );
        let req_str = core::str::from_utf8(&req[..rlen]).unwrap();
        assert!(req_str.starts_with("POST /v1/chat/completions HTTP/1.1\r\n"));
        assert!(req_str.contains("Host: 192.168.1.212:8080\r\n"));
        assert!(req_str.contains("Content-Type: application/json\r\n"));
        assert!(req_str.contains("Connection: close\r\n"));
        let (_, body) = req_str.split_once("\r\n\r\n").unwrap();
        assert!(req_str.contains(&format!("Content-Length: {}\r\n", body.len())));
        assert!(body.contains("sys \\\"quote\\\"\\nline2"));
        assert!(body.contains("\"content\":\"paint a sailboat\""));

        // Real llama.cpp-style JSON with optional <think> and code fences
        let json = br#"{"id":"chatcmpl-1","choices":[{"index":0,"message":{"role":"assistant","content":"<think>plan</think>\n```trio\nfield: sailboat\n\nthere: the canvas, beneath all\nthat: a rounded tile of blue, from 2,2 to 98,98\nresult: the sky\n\nthere: the canvas\nthat: a disc of gold at 75,15, spanning 18\nresult: the sun\n```"},"finish_reason":"stop"}]}"#;
        let mut out = [0u8; 4096];
        let n = http::extract_openai_content(json, &mut out).unwrap();
        let trio = core::str::from_utf8(&out[..n]).unwrap();
        assert!(trio.starts_with("field: sailboat"));
        assert!(!trio.contains("```"));
        assert!(!trio.contains("<think>"));

        let f = field::read(trio, bare_canvas_machine());
        assert_eq!(f.name, "sailboat");
        assert_eq!(f.held(), 2);
        assert_eq!(f.count, 2);
    }

    #[test]
    fn m3_composed_workspace_grammar_and_honest_refusals() {
        let mut m = bare_canvas_machine();
        m.disk = true;
        m.keys = true;

        // 1. Valid two-field side-by-side workspace
        let desk = "\
field: desk

there:   the left half
that:    the field sunset
result:  the view

there:   the right half
that:    the field liveclock.trio
result:  the time
";
        let f = field::read(desk, m);
        assert!(f.has_workspace());
        assert!(f.holds_workspace());
        assert_eq!(f.held(), 2);
        assert_eq!(f.holdable(), 2);
        assert_eq!(f.child_on(true), Some("sunset"));
        assert_eq!(f.child_on(false), Some("liveclock"));

        // 2. Duplicate left half is refused honestly (first holds, second refused)
        let dup = "\
field: crowded

there:   the left half
that:    the field a
result:  first

there:   the left half
that:    the field b
result:  second
";
        let df = field::read(dup, m);
        assert_eq!(df.held(), 1);
        assert_eq!(df.child_on(true), Some("a"));
        assert_eq!(df.child_on(false), None);
        assert!(df.intentions()[1].why.is_some());

        // 3. Without a disk, workspace child fields are refused honestly
        let no_disk = Machine { disk: false, ..m };
        let nd = field::read(desk, no_disk);
        assert_eq!(nd.held(), 0);
        assert!(!nd.holds_workspace());
    }

    #[test]
    fn r0_ps2_pointer_decoder_clamp_resync_overflow_and_strip() {
        use super::pointer::{self, Pointer};

        let mut p = Pointer::new(800, 600);
        assert_eq!((p.x, p.y), (400, 300));

        // 1. Stray non-sync bytes (bit 3 == 0) are dropped cleanly until valid header
        assert_eq!(p.feed(0x00), None);
        assert_eq!(p.feed(0x07), None);

        // 2. Move right +50, up +30 (PS/2 Y+ means screen Y decreases to 270), left click pressed
        assert_eq!(p.feed(0x09), None); // sync=1, left=1
        assert_eq!(p.feed(50), None);
        let ev = p.feed(30).unwrap();
        assert_eq!((ev.x, ev.y), (450, 270));
        assert!(ev.left && ev.left_pressed && ev.moved);

        // 3. Holding left button down does NOT double-fire left_pressed; negative dx=-100, dy=-40 -> (350, 310)
        // -100 in 9-bit signed: X_sign=1 (0x10), b1 = 256-100 = 156; -40: Y_sign=1 (0x20), b2 = 256-40 = 216
        assert_eq!(p.feed(0x39), None); // sync|left|x_sign|y_sign
        assert_eq!(p.feed(156), None);
        let ev2 = p.feed(216).unwrap();
        assert_eq!((ev2.x, ev2.y), (350, 310));
        assert!(ev2.left && !ev2.left_pressed);

        // 4. Overflow packet (bit 6 set) is discarded cleanly without corrupting position
        assert_eq!(p.feed(0x48), None);
        assert_eq!(p.feed(100), None);
        assert_eq!(p.feed(100), None);
        assert_eq!((p.x, p.y), (350, 310));

        // 5. Clamping at screen boundaries (move far top-left -> 0, 0)
        for _ in 0..4 {
            p.feed(0x18); // x_sign=1 (negative dx), y_sign=0 (positive dy -> up)
            p.feed(100); // dx = -156
            p.feed(120); // dy = +120 -> screen y -= 120
        }
        assert_eq!((p.x, p.y), (0, 0));

        // 6. Cursor painting produces crisp black outline and white interior pixels on Surface
        let mut buf = vec![0u32; 32 * 32];
        let mut surf = Surface::new(&mut buf, 32, 32, (16, 8, 0)).unwrap();
        surf.fill(surf.rgb(10, 20, 30));
        pointer::paint_cursor(&mut surf, 4, 4);
        assert_eq!(surf.pixels()[4 * 32 + 4], 0x0000_0000); // tip outline = black
        assert_eq!(surf.pixels()[6 * 32 + 5], 0x00FF_FFFF); // interior = white

        // 7. Honesty strip confesses "a pointer" when Machine.pointer == true and omits when false
        let m_yes = Machine {
            pixels: true,
            canvas: true,
            clock: true,
            keys: true,
            pointer: true,
            network: true,
            disk: true,
            sound: false,
        };
        let m_no = Machine { pointer: false, ..m_yes };
        let mother_src = "field: mother\nthere: the canvas\nthat: a shelf of fields, open to the hand and the AI at 10.0.2.2:8787\nresult: the mother\n";
        let f_yes = field::read(mother_src, m_yes);
        let f_no = field::read(mother_src, m_no);
        let mut s_yes = Buf(String::new());
        let mut s_no = Buf(String::new());
        field::strip(&f_yes, m_yes, false, &mut s_yes).unwrap();
        field::strip(&f_no, m_no, false, &mut s_no).unwrap();
        assert!(s_yes.0.contains("a pointer"), "strip should confess pointer: {}", s_yes.0);
        assert!(!s_no.0.contains("a pointer"), "strip should omit pointer when absent: {}", s_no.0);
    }

    #[test]
    fn b0_pixel_browser_field_html_and_mouse_link_hit_test() {
        use super::html::{self, Doc};
        use super::web::{BarAction, WebView, PAGE_PAD_X};

        let m = Machine {
            pixels: true,
            canvas: true,
            clock: true,
            keys: true,
            pointer: true,
            network: true,
            disk: true,
            sound: false,
        };
        let bfield = "\
field: browser

there: above the page, at the left
that: hand-holds stepping back and forward through visited pages, and reloading [crossing]
result: [trail]

there: above the page, beside [trail]
that: an address bar open to the hand, starting at http://example.com
result: [address]

there: the border — the network door
that: an HTTP crossing for [address], carrying back status, final address, content type, and document
result: [crossing]

there: the wide remain of the workspace
that: the document of [crossing], laid out as headings, paragraphs, lists, and links, scrollable
result: [page]

there: each link inside [page]
that: open to the hand — a tap names its target as [address]
result: [follow]

there: beneath [page]
that: an honest report of [crossing] and every page feature this substrate cannot yet hold
result: [confession]
";
        let f = field::read(bfield, m);
        assert!(f.holds_browser());
        assert_eq!(f.held(), 6);
        assert_eq!(f.holdable(), 6);
        assert_eq!(f.initial_address(), "http://example.com");

        // Parse HTML with a link + script + image into html::Doc and verify pixel-to-cell hit test
        let mut doc = Doc::new();
        let page = b"<html><body><h1>Hello Metal</h1><p>Click <a href=\"/next.html\">Next Page</a> now.</p><script>x()</script><img src=\"a.png\"></body></html>";
        html::read(page, false, "http://10.0.2.2:8788/", &mut doc);
        assert_eq!(doc.link_count, 1);
        assert_eq!(doc.link(0), "http://10.0.2.2:8788/next.html");
        assert_eq!(doc.unheld.scripts, 1);
        assert_eq!(doc.unheld.images, 1);

        // Locate the first link cell in doc and verify WebView::hit_link resolves its pixel center
        let mut found = None;
        for r in 0..doc.lines {
            for c in 0..html::W {
                if doc.cells[r][c].link == 1 {
                    found = Some((r, c));
                    break;
                }
            }
            if found.is_some() {
                break;
            }
        }
        let (lr, lc) = found.expect("link cell should be laid out");
        let page_y = 90usize;
        let hit = WebView::hit_link(&doc, 0, PAGE_PAD_X, page_y, PAGE_PAD_X + lc * 8 + 4, page_y + lr * 16 + 8, 28);
        assert_eq!(hit, Some(0));
        // Clicking the heading row (row 0) should not hit any link
        let miss = WebView::hit_link(&doc, 0, PAGE_PAD_X, page_y, PAGE_PAD_X + 4, page_y + 4, 28);
        assert_eq!(miss, None);

        // Browser toolbar hit rects
        let wv = WebView::new();
        assert_eq!(wv.bar_action(0, 800, 30), Some(BarAction::Back));
        assert_eq!(wv.bar_action(0, 800, 110), Some(BarAction::Forward));
        assert_eq!(wv.bar_action(0, 800, 180), Some(BarAction::Reload));
        assert_eq!(wv.bar_action(0, 800, 400), Some(BarAction::UrlBox));
        assert_eq!(wv.bar_action(0, 800, 760), Some(BarAction::Go));
    }

    #[test]
    fn c0_chat_reply_classifier_ring_wrap_and_multiturn_openai_request() {
        use super::chat::{classify_reply, ChatLog, ReplyKind, Role, MAX_TURNS};
        use super::http;

        // 1. Reply classification: pure field, pure honest prose, and prose + field split
        let pure_f = "field: clock\n\nthere: pixels, at the middle\nthat: the time of day, in large digits\nresult: the face";
        assert_eq!(classify_reply(pure_f), ReplyKind::Field(pure_f));

        let prose = "This bare-metal machine does not hold video decoding or timelines yet. Try asking for a picture, a live clock, or a plain HTTP browser.";
        assert_eq!(classify_reply(prose), ReplyKind::Prose(prose));

        let mixed = "Here is your live clock.\n\nfield: clock\n\nthere: pixels, at the middle\nthat: the time of day, in large digits\nresult: the face";
        match classify_reply(mixed) {
            ReplyKind::Both { prose: p, field: f } => {
                assert_eq!(p, "Here is your live clock.");
                assert!(f.starts_with("field: clock"));
            }
            other => panic!("expected Both, got {:?}", other),
        }

        // 2. ChatLog FIFO ring + wire history omits System notes and keeps chronological order
        let mut log = ChatLog::new();
        for i in 0..(MAX_TURNS + 3) {
            log.push(Role::User, &format!("msg {}", i));
        }
        assert_eq!(log.len(), MAX_TURNS);
        assert_eq!(log.turn(0).unwrap().as_str(), "msg 3");

        let mut log2 = ChatLog::new();
        log2.push(Role::User, "build a video editor");
        log2.push(Role::Assistant, "Video editing is not held yet on bare metal.");
        log2.push(Role::System, "settled \"browser\" (6 of 6 held)");
        log2.push(Role::User, "what can you build?");
        let mut hist = [("", ""); 4];
        let hn = log2.recent_wire_history(&mut hist);
        assert_eq!(hn, 3);
        assert_eq!(hist[0], ("user", "build a video editor"));
        assert_eq!(hist[1], ("assistant", "Video editing is not held yet on bare metal."));
        assert_eq!(hist[2], ("user", "what can you build?"));
        assert!(log2.visual_line_count(32) >= 6);

        // 3. Multi-turn OpenAI HTTP POST includes prior history turns with exact Content-Length
        let mut req = [0u8; 4096];
        let n = http::openai_chat_request_with_history(
            "192.168.1.212",
            8080,
            "sys",
            &hist[..hn],
            "open a browser",
            &mut req,
        );
        let s = core::str::from_utf8(&req[..n]).unwrap();
        assert!(s.starts_with("POST /v1/chat/completions HTTP/1.1\r\n"));
        let split = s.find("\r\n\r\n").unwrap();
        let body = &s[split + 4..];
        assert!(s.contains(&format!("Content-Length: {}\r\n", body.len())));
        assert!(body.contains("build a video editor"));
        assert!(body.contains("Video editing is not held yet on bare metal."));
        assert!(body.contains("open a browser"));

        // 4. Long chat turns up to 768 bytes are preserved intact without clipping
        let long_reply = "A video editor is not something this bare-metal machine can hold yet. There is no timeline, no video decoding, no frame buffer compositing, and no playback engine available on this substrate. What can be built instead is a static picture using canvas shapes, a live clock, a side-by-side view of two saved fields, or a plain HTTP browser window. If any of those would be useful, let me know.";
        assert!(long_reply.len() > 384);
        let mut log3 = ChatLog::new();
        log3.push(Role::Assistant, long_reply);
        assert_eq!(log3.turn(0).unwrap().as_str(), long_reply);
    }

    #[test]
    fn b0_narrow_59_col_html_reflow_never_clips_side_by_side() {
        use super::html::{self, Doc};

        let page = b"<html><body><h1>World Wide Web</h1><p>This live HTTP page shares the 800x600 screen right beside Mother's F4 AI conversation dock with zero clipping.</p><p><a href=\"/next.html\">Follow this link cleanly at 59 columns</a></p></body></html>";
        let mut doc = Doc::new();
        html::read_width(page, false, "http://info.cern.ch/", 59, &mut doc);
        assert!(doc.lines >= 4);
        // Every single cell past column 59 must be blank!
        for r in 0..doc.lines {
            for c in 59..html::W {
                assert_eq!(doc.cells[r][c].glyph, b' ', "row {} col {} overflowed 59 cols", r, c);
            }
        }
        assert_eq!(doc.link_count, 1);
        assert_eq!(doc.link(0), "http://info.cern.ch/next.html");
    }
}

#[cfg(test)]
mod rsa_tests {
    use super::rsa::{self, Hash, Key};

    include!("../../tests/metal/rsa/vectors.rs");

    fn hash(name: &str) -> Hash {
        match name {
            "Sha256" => Hash::Sha256,
            "Sha384" => Hash::Sha384,
            _ => Hash::Sha512,
        }
    }

    fn verify(pss: bool, h: Hash, key: Key<'_>, msg: &[u8], sig: &[u8]) -> bool {
        if pss {
            rsa::pss_verify(key, h, msg, sig)
        } else {
            rsa::pkcs1_verify(key, h, msg, sig)
        }
    }

    #[test]
    fn rsa_vectors_verify() {
        for (name, pss, h, n, e, msg, sig) in VECTORS {
            assert!(verify(*pss, hash(h), Key { n, e }, msg, sig), "{} should verify", name);
        }
    }

    #[test]
    fn rsa_flipped_signature_bit_fails() {
        for (name, pss, h, n, e, msg, sig) in VECTORS {
            let mut bad = sig.to_vec();
            let mid = bad.len() / 2;
            bad[mid] ^= 0x01;
            assert!(!verify(*pss, hash(h), Key { n, e }, msg, &bad), "{} flipped sig must fail", name);
        }
    }

    #[test]
    fn rsa_changed_message_fails() {
        for (name, pss, h, n, e, msg, sig) in VECTORS {
            let mut bad = msg.to_vec();
            bad[0] ^= 0x80;
            assert!(!verify(*pss, hash(h), Key { n, e }, &bad, sig), "{} changed msg must fail", name);
        }
    }

    #[test]
    fn rsa_wrong_padding_mode_fails() {
        for (name, pss, h, n, e, msg, sig) in VECTORS {
            assert!(!verify(!*pss, hash(h), Key { n, e }, msg, sig), "{} other padding must fail", name);
        }
    }

    #[test]
    fn rsa_refuses_oversize_and_even_moduli() {
        let big = [0xFFu8; 513];
        assert!(Key { n: &big, e: &[1, 0, 1] }.size().is_none());
        let even = [0xFEu8; 256];
        assert!(Key { n: &even, e: &[1, 0, 1] }.size().is_none());
        let ok = [0xFFu8; 256];
        assert_eq!(Key { n: &ok, e: &[1, 0, 1] }.size(), Some(256));
    }
}

#[cfg(test)]
mod days_tests {
    use super::days::{
        self, ControlHit, Date, DaysSpec, DaysState, MonthGrid, StageControls,
    };
    use super::field::{self, Machine, Room};
    use core::fmt::{self, Write};

    struct Buf(String);
    impl Write for Buf {
        fn write_str(&mut self, s: &str) -> fmt::Result {
            self.0.push_str(s);
            Ok(())
        }
    }
    impl Room for Buf {
        fn room(&self) -> usize {
            2048usize.saturating_sub(self.0.len())
        }
    }

    const DAYS_STAGE_TRIO: &str = include_str!("../../tests/metal/days-stage.trio");
    const FULL_CALENDAR_TRIO: &str = include_str!("../../fields/calendar.trio");

    fn days_machine() -> Machine {
        Machine {
            pixels: true,
            canvas: true,
            clock: true,
            keys: true,
            pointer: true,
            network: false, // Calendar needs no network once settled
            disk: false,    // Calendar needs no disk to run
            sound: false,
        }
    }

    fn strip_of(f: &field::Field<'_>, m: Machine) -> String {
        let mut b = Buf(String::new());
        field::strip(f, m, false, &mut b).unwrap();
        b.0
    }

    #[test]
    fn d0_gregorian_lengths_leap_centuries_invalid_dates_and_offsets() {
        // Month lengths in non-leap (2026) and leap (2024) years
        let non_leap = [31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];
        let leap = [31, 29, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];
        for m in 1..=12u8 {
            assert_eq!(days::days_in_month(2026, m), non_leap[(m - 1) as usize]);
            assert_eq!(days::days_in_month(2024, m), leap[(m - 1) as usize]);
        }
        assert_eq!(days::days_in_month(2026, 0), 0);
        assert_eq!(days::days_in_month(2026, 13), 0);

        // Leap-century rules: 1900 non-leap, 2000 leap, 2100 non-leap, 2400 leap
        assert!(!days::is_leap_year(1900));
        assert!(days::is_leap_year(2000));
        assert!(days::is_leap_year(2024));
        assert!(!days::is_leap_year(2026));
        assert!(!days::is_leap_year(2100));
        assert!(days::is_leap_year(2400));

        // Strict validation: never normalize impossible dates
        assert!(Date::new(1900, 2, 29).is_none());
        assert!(Date::new(2000, 2, 29).is_some());
        assert!(Date::new(2024, 2, 29).is_some());
        assert!(Date::new(2026, 2, 29).is_none());
        assert!(Date::new(2100, 2, 29).is_none());
        assert!(Date::new(2024, 2, 30).is_none());
        assert!(Date::new(2026, 4, 31).is_none());
        assert!(Date::new(2026, 0, 10).is_none());
        assert!(Date::new(2026, 13, 1).is_none());
        assert!(Date::new(2026, 5, 0).is_none());
        assert!(Date::new(0, 1, 1).is_none());

        // Known weekdays (0=Sun..6=Sat) and round-trip days
        let epoch = Date::new(1970, 1, 1).unwrap();
        assert_eq!(epoch.to_days(), 0);
        assert_eq!(epoch.weekday(), 4); // Thursday
        assert_eq!(Date::from_days(0), Some(epoch));

        let y2k_leap = Date::new(2000, 2, 29).unwrap();
        assert_eq!(y2k_leap.weekday(), 2); // Tuesday
        assert_eq!(Date::from_days(y2k_leap.to_days()), Some(y2k_leap));

        let dec8_2026 = Date::new(2026, 12, 8).unwrap();
        assert_eq!(dec8_2026.weekday(), 2); // Tuesday
        assert_eq!(Date::from_days(dec8_2026.to_days()), Some(dec8_2026));

        // Week offsets: Dec 1, 2026 is Tuesday (dow=2)
        // Monday-first => col 1 (Mon=0, Tue=1); Sunday-first => col 2 (Sun=0, Mon=1, Tue=2)
        assert_eq!(days::first_day_col(2026, 12, false), Some(1));
        assert_eq!(days::first_day_col(2026, 12, true), Some(2));
        assert_eq!(days::weekday_short(0, false), "Mon");
        assert_eq!(days::weekday_short(6, false), "Sun");
        assert_eq!(days::weekday_short(0, true), "Sun");
        assert_eq!(days::weekday_short(6, true), "Sat");

        // 6x7 grid cell check on Dec 2026 (Sunday-first vs Monday-first)
        let g_sun = MonthGrid::build(2026, 12, Some(dec8_2026), true, true).unwrap();
        assert_eq!(g_sun.cell(0, 0).unwrap().date, Date::new(2026, 11, 29).unwrap());
        assert!(!g_sun.cell(0, 0).unwrap().in_month);
        assert_eq!(g_sun.cell(0, 2).unwrap().date, Date::new(2026, 12, 1).unwrap());
        assert!(g_sun.cell(0, 2).unwrap().in_month);
        // Dec 8 is col 2 of row 1
        assert_eq!(g_sun.cell(1, 2).unwrap().date, dec8_2026);
        assert!(g_sun.cell(1, 2).unwrap().is_today);
        assert_eq!(g_sun.cells.iter().filter(|c| c.is_today).count(), 1);

        // Monday-first Dec 2026: col 0 is Nov 30, col 1 is Dec 1
        let g_mon = MonthGrid::build(2026, 12, Some(dec8_2026), false, true).unwrap();
        assert_eq!(g_mon.cell(0, 0).unwrap().date, Date::new(2026, 11, 30).unwrap());
        assert_eq!(g_mon.cell(0, 1).unwrap().date, Date::new(2026, 12, 1).unwrap());
        assert_eq!(g_mon.cell(1, 1).unwrap().date, dec8_2026);
        assert!(g_mon.cell(1, 1).unwrap().is_today);

        // Badge off => never highlights today
        let g_nobadge = MonthGrid::build(2026, 12, Some(dec8_2026), true, false).unwrap();
        assert_eq!(g_nobadge.cells.iter().filter(|c| c.is_today).count(), 0);
    }

    #[test]
    fn d0_navigation_rollover_return_and_ungated_controls() {
        let dec8 = Date::new(2026, 12, 8).unwrap();
        let spec = DaysSpec {
            has_month: true,
            sunday_first: true,
            show_today_badge: true,
            has_heading: true,
            has_year: true,
            has_today_line: true,
            has_returning: true,
        };
        let mut st = DaysState::open(spec, dec8);
        assert_eq!((st.view_year, st.view_month), (2026, 12));

        // Dec -> Jan forward rollover
        assert!(st.step_next());
        assert_eq!((st.view_year, st.view_month), (2027, 1));
        // Step one more month so Dec 8 is definitely not visible in grid
        assert!(st.step_next());
        assert_eq!((st.view_year, st.view_month), (2027, 2));
        let g = st.grid().unwrap();
        assert_eq!(g.cells.iter().filter(|c| c.is_today).count(), 0);

        // Return to today
        assert!(st.return_today());
        assert_eq!((st.view_year, st.view_month), (2026, 12));

        // Jan -> Dec backward rollover
        let jan5 = Date::new(2026, 1, 5).unwrap();
        let mut st2 = DaysState::open(spec, jan5);
        assert!(st2.step_prev());
        assert_eq!((st2.view_year, st2.view_month), (2025, 12));
        assert!(st2.step_next());
        assert_eq!((st2.view_year, st2.view_month), (2026, 1));

        // Without returning held, navigation is a no-op and controls have no hit boxes
        let mut locked = DaysState::open(DaysSpec { has_returning: false, ..spec }, dec8);
        assert!(!locked.step_next());
        assert!(!locked.step_prev());
        assert!(!locked.return_today());
        assert_eq!((locked.view_year, locked.view_month), (2026, 12));

        let c_on = StageControls::for_stage(0, 32, 800, 500, true);
        assert_eq!(c_on.hit(c_on.today_btn.x + 5, c_on.today_btn.y + 5), Some(ControlHit::Today));
        assert_eq!(c_on.hit(c_on.prev_btn.x + 5, c_on.prev_btn.y + 5), Some(ControlHit::Prev));
        assert_eq!(c_on.hit(c_on.next_btn.x + 5, c_on.next_btn.y + 5), Some(ControlHit::Next));
        let c_off = StageControls::for_stage(0, 32, 800, 500, false);
        assert_eq!(c_off.hit(c_on.today_btn.x + 5, c_on.today_btn.y + 5), None);
    }

    #[test]
    fn d0_shared_fixture_parity_defaults_and_reordering() {
        let m = days_machine();
        let f = field::read(DAYS_STAGE_TRIO, m);
        assert_eq!(f.name, "days-stage");
        assert_eq!(f.holdable(), 5);
        assert_eq!(f.held(), 5);
        assert!(f.holds_days());

        let spec = DaysSpec::from_field(&f);
        assert!(spec.has_month);
        assert!(spec.sunday_first);
        assert!(spec.show_today_badge);
        assert!(spec.has_heading);
        assert!(spec.has_year);
        assert!(spec.has_today_line);
        assert!(spec.has_returning);

        let s = strip_of(&f, m);
        assert!(s.starts_with("5 of 5 intentions held"), "strip: {}", s);
        assert!(s.contains("UTC"), "strip should state UTC clock convention: {}", s);
        assert!(!s.contains("network"), "calendar must not claim to need a network: {}", s);

        // Monday-first default and optional badge when modifiers are omitted
        let minimal = "\
field: days-monday
there: the wide remain of the workspace
that:  the month, weeks as rows
result: the month — Monday-first default
";
        let f_min = field::read(minimal, m);
        assert_eq!(f_min.held(), 1);
        let sp_min = DaysSpec::from_field(&f_min);
        assert!(sp_min.has_month);
        assert!(!sp_min.sunday_first, "default week start must be Monday-first");
        assert!(!sp_min.show_today_badge, "badge must stay off unless requested");

        // Reordered intentions: [year] and [today-line] before [heading] still hold 5 of 5
        let reordered = "\
field: days-reordered

there:   inside [heading], beneath the name
that:    today, written plainly
result:  [today-line] — the date

there:   inside [heading], after the name
that:    the year, glowing
result:  [year] — the year

there:   the wide remain of the workspace
that:    the month, weeks as rows, Sunday first, days ruled by faint lines, today wearing its badge
result:  the month

there:   beside the returning
that:    the month’s name, large
result:  [heading] — typographic apostrophe too

there:   above the month, at the left
that:    a hand-hold returning to today, and hand-holds stepping the months
result:  the returning
";
        let f_re = field::read(reordered, m);
        assert_eq!(f_re.holdable(), 5);
        assert_eq!(f_re.held(), 5, "reordered strip: {}", strip_of(&f_re, m));

        // Omitting year leaves remaining intentions held and spec.has_year == false (held, not drawn)
        let no_year = "\
field: days-no-year
there:   beside the returning
that:    the month's name, large
result:  [heading]

there:   inside [heading], beneath the name
that:    today, written plainly
result:  [today-line]

there:   the wide remain of the workspace
that:    the month, weeks as rows
result:  the month
";
        let f_ny = field::read(no_year, m);
        assert_eq!(f_ny.held(), 3);
        let sp_ny = DaysSpec::from_field(&f_ny);
        assert!(sp_ny.has_heading);
        assert!(!sp_ny.has_year);
        assert!(sp_ny.has_today_line);
        assert!(sp_ny.has_month);
    }

    #[test]
    fn d0_hostile_grammar_invalid_rtc_and_result_non_steering() {
        let m = days_machine();

        // 1. Missing clock or invalid RTC refuses honestly without inventing today
        let no_clock = Machine { clock: false, ..m };
        let f_nc = field::read(DAYS_STAGE_TRIO, no_clock);
        assert_eq!(f_nc.held(), 0);
        let s_nc = strip_of(&f_nc, no_clock);
        assert!(s_nc.contains("the machine does not offer a clock"), "strip: {}", s_nc);

        let mut f_bad_rtc = field::read(DAYS_STAGE_TRIO, m);
        assert_eq!(f_bad_rtc.held(), 5);
        f_bad_rtc.refuse_days_date("the clock chip did not offer a valid calendar date");
        assert_eq!(f_bad_rtc.held(), 0);
        let s_bad = strip_of(&f_bad_rtc, m);
        assert!(s_bad.contains("valid calendar date"), "strip: {}", s_bad);

        // 2. Returning requires keys or pointer; display-only intentions still hold without them
        let display_only = Machine { keys: false, pointer: false, ..m };
        let f_do = field::read(DAYS_STAGE_TRIO, display_only);
        assert_eq!(f_do.held(), 4);
        assert!(!DaysSpec::from_field(&f_do).has_returning);
        let s_do = strip_of(&f_do, display_only);
        assert!(s_do.contains("keys or a pointer"), "strip: {}", s_do);

        // 3. Wrong parent: year inside [month] instead of [heading]
        let wrong_parent = "\
field: wrong-parent
there:   beside the returning
that:    the month's name, large
result:  [heading]

there:   inside [month], after the name
that:    the year, glowing
result:  [year]

there:   the wide remain of the workspace
that:    the month, weeks as rows
result:  [month]
";
        let f_wp = field::read(wrong_parent, m);
        assert_eq!(f_wp.held(), 2);
        assert!(!DaysSpec::from_field(&f_wp).has_year);
        let s_wp = strip_of(&f_wp, m);
        assert!(s_wp.contains("not the right kind of intention"), "strip: {}", s_wp);

        // 4. Orphan year (no heading) and wrong position inside [heading]
        let orphan_and_pos = "\
field: orphan-pos
there:   inside [heading], after the name
that:    the year, glowing
result:  [year]
";
        let f_or = field::read(orphan_and_pos, m);
        assert_eq!(f_or.held(), 0);
        assert!(strip_of(&f_or, m).contains("named by no intention"));

        let bad_pos = "\
field: bad-pos
there:   beside the returning
that:    the month's name, large
result:  [heading]

there:   inside [heading], somewhere nice
that:    the year, glowing
result:  [year]
";
        let f_bp = field::read(bad_pos, m);
        assert_eq!(f_bp.held(), 1);
        assert!(strip_of(&f_bp, m).contains("after the name"));

        // 5. Cascade: unread modifier on heading knocks out both [year] and [today-line]
        let cascade = "\
field: days-cascade
there:   beside the returning
that:    the month's name, large and red
result:  [heading]

there:   inside [heading], after the name
that:    the year, glowing
result:  [year]

there:   inside [heading], beneath the name
that:    today, written plainly
result:  [today-line]
";
        let f_ca = field::read(cascade, m);
        assert_eq!(f_ca.held(), 0);
        let s_ca = strip_of(&f_ca, m);
        assert!(s_ca.contains("unread — large and red"), "strip: {}", s_ca);
        assert!(s_ca.contains("its place [heading] is not held"), "strip: {}", s_ca);

        // 6. Unread modifier & duplicate modifier
        let bad_mods = "\
field: bad-mods
there:   the wide remain
that:    the month, Sunday first, Sunday first
result:  the dup-month

there:   beside the returning
that:    the month's name large, large
result:  [heading]

there:   inside [heading], after the name
that:    the year, glowing red
result:  [year]
";
        let f_bm = field::read(bad_mods, m);
        assert_eq!(f_bm.held(), 0);
        let s_bm = strip_of(&f_bm, m);
        assert!(s_bm.contains("Sunday first (said twice)"), "strip: {}", s_bm);
        assert!(s_bm.contains("large (said twice)"), "strip: {}", s_bm);
        assert!(s_bm.contains("glowing red"), "strip: {}", s_bm);

        // 7. Malformed requests containing familiar words never acquire extra behavior
        let familiar = "\
field: familiar-words
there:   beneath the month
that:    a note every year
result:  the yearly

there:   the wide remain
that:    the month with six calendars
result:  the mashup
";
        let f_fam = field::read(familiar, m);
        assert_eq!(f_fam.held(), 0);
        assert!(!DaysSpec::from_field(&f_fam).is_active());

        // 8. Explanatory result text never steers behavior
        let result_text = "\
field: result-non-steering
there:   beside the returning
that:    the month's name
result:  [heading] — the year, glowing, today written plainly

there:   the wide remain of the workspace
that:    the month, weeks as rows
result:  the month — Sunday first, today wearing its badge, a hand-hold returning to today
";
        let f_rt = field::read(result_text, m);
        assert_eq!(f_rt.held(), 2);
        let sp_rt = DaysSpec::from_field(&f_rt);
        assert!(sp_rt.has_heading);
        assert!(sp_rt.has_month);
        assert!(!sp_rt.sunday_first, "result text must not flip sunday_first");
        assert!(!sp_rt.show_today_badge, "result text must not flip today badge");
        assert!(!sp_rt.has_year, "result text must not summon year");
        assert!(!sp_rt.has_today_line, "result text must not summon today-line");
        assert!(!sp_rt.has_returning, "result text must not summon returning");

        // 9. Full Windows calendar.trio: holds exactly the 5 Slice 1 intentions, leaves Google outside,
        //    and honestly refuses the 8 deferred intentions (never silently clamps or hallucinates).
        let f_full = field::read(FULL_CALENDAR_TRIO, m);
        assert_eq!(f_full.holdable(), 13);
        assert_eq!(f_full.held(), 5);
        assert_eq!(f_full.intentions().iter().filter(|i| i.outside).count(), 1);
    }
}

#[cfg(test)]
mod sound_tests {
    use super::field::{self, Machine, Room};
    use super::sound::{
        self, WavErr, PO_SR_CELV, PO_SR_DCH, PO_SR_FIFOE, PREFERRED_ENTRY_SAMPLES,
    };
    use core::fmt::{self, Write};

    struct Buf(String);
    impl Write for Buf {
        fn write_str(&mut self, s: &str) -> fmt::Result {
            self.0.push_str(s);
            Ok(())
        }
    }
    impl Room for Buf {
        fn room(&self) -> usize {
            2048usize.saturating_sub(self.0.len())
        }
    }

    const TONE_TRIO: &str = include_str!("../../tests/metal/tone.trio");
    const TONE_WAV: &[u8] = include_bytes!("../../tests/metal/tone.wav");

    fn sound_machine(sound: bool) -> Machine {
        Machine {
            pixels: true,
            canvas: false,
            clock: true,
            keys: false,
            pointer: false,
            network: false,
            disk: false,
            sound,
        }
    }

    fn make_wav(fmt_tag: u16, ch: u16, rate: u32, bits: u16, pcm_len: usize) -> Vec<u8> {
        let block_align = ch * (bits / 8);
        let byte_rate = rate * (block_align as u32);
        let mut v = Vec::new();
        v.extend_from_slice(b"RIFF");
        v.extend_from_slice(&(36u32 + pcm_len as u32).to_le_bytes());
        v.extend_from_slice(b"WAVEfmt ");
        v.extend_from_slice(&16u32.to_le_bytes());
        v.extend_from_slice(&fmt_tag.to_le_bytes());
        v.extend_from_slice(&ch.to_le_bytes());
        v.extend_from_slice(&rate.to_le_bytes());
        v.extend_from_slice(&byte_rate.to_le_bytes());
        v.extend_from_slice(&block_align.to_le_bytes());
        v.extend_from_slice(&bits.to_le_bytes());
        v.extend_from_slice(b"data");
        v.extend_from_slice(&(pcm_len as u32).to_le_bytes());
        v.resize(44 + pcm_len, 0);
        v
    }

    #[test]
    fn a0_wav_parser_accepts_shared_fixture_and_refuses_all_wrong_formats() {
        let wav = sound::parse_wav(TONE_WAV).expect("shared tone.wav must validate");
        assert_eq!(wav.frame_count, 48_000);
        assert_eq!(wav.sample_count, 96_000);
        assert_eq!(wav.pcm.len(), 192_000);

        assert_eq!(sound::parse_wav(&[]), Err(WavErr::Empty));
        assert_eq!(sound::parse_wav(b"not a wav"), Err(WavErr::NotRiffWave));
        assert_eq!(sound::parse_wav(&make_wav(1, 2, 44_100, 16, 400)), Err(WavErr::WrongFormat));
        assert_eq!(sound::parse_wav(&make_wav(1, 1, 48_000, 16, 400)), Err(WavErr::WrongFormat));
        assert_eq!(sound::parse_wav(&make_wav(1, 2, 48_000, 8, 400)), Err(WavErr::WrongFormat));
        assert_eq!(sound::parse_wav(&make_wav(3, 2, 48_000, 32, 400)), Err(WavErr::NotPcm));
        assert_eq!(sound::parse_wav(&make_wav(1, 2, 48_000, 16, 0)), Err(WavErr::InvalidDataLength));
        assert_eq!(sound::parse_wav(&make_wav(1, 2, 48_000, 16, 6)), Err(WavErr::InvalidDataLength));
        let mut trunc = make_wav(1, 2, 48_000, 16, 400);
        trunc.truncate(50);
        assert_eq!(sound::parse_wav(&trunc), Err(WavErr::TruncatedChunk));
    }

    #[test]
    fn a0_bar_validation_bdl_planning_and_dma_completion_contract() {
        // BAR validation: I/O space (bit 0 == 1), non-zero, within 16-bit I/O range.
        assert_eq!(sound::validate_io_bar(0xC001, 0x40), Ok(0xC000));
        assert!(sound::validate_io_bar(0xFEBF_0000, 0x40).is_err()); // MMIO refused
        assert!(sound::validate_io_bar(0x0001, 0x40).is_err());      // port 0 refused
        assert!(sound::validate_io_bar(0xFFE1, 0x40).is_err());      // overflows 0xFFFF

        // BDL plan for 96,000 samples uses 2 entries of 48,000 samples (LVI = 1), exercising CIV 0 -> 1.
        let plan = sound::plan_bdl(0x0020_0000, 192_000, 0x0030_0000).expect("valid DMA layout");
        assert_eq!(plan.count, 2);
        assert_eq!(plan.lvi, 1);
        assert_eq!(plan.total_samples, 96_000);
        assert_eq!(plan.entries[0].phys_addr, 0x0020_0000);
        assert_eq!(plan.entries[0].sample_count, PREFERRED_ENTRY_SAMPLES);
        assert_eq!(plan.entries[0].flags, 0);
        assert_eq!(plan.entries[1].phys_addr, 0x0020_0000 + 96_000);
        assert_eq!(plan.entries[1].sample_count, PREFERRED_ENTRY_SAMPLES);
        assert_eq!(plan.entries[1].flags, 0);

        // Reject unaligned BDL, unaligned PCM DMA pointer (AC'97 masks bits [1:0]), >4 GiB addresses, or odd PCM lengths.
        assert!(sound::plan_bdl(0x0020_0000, 192_000, 0x0030_0004).is_err());
        assert!(sound::plan_bdl(0x0020_0003, 192_000, 0x0030_0000).is_err());
        assert!(sound::plan_bdl(0x1_0000_0000, 192_000, 0x0030_0000).is_err());
        assert!(sound::plan_bdl(0x0020_0000, 192_000, 0xFFFF_FF80).is_err());
        assert!(sound::plan_bdl(0x0020_0000, 6, 0x0030_0000).is_err());

        // Exact completion: DCH alone is NOT complete!
        assert!(!sound::is_complete(PO_SR_DCH, 1, 1, 0));                           // missing CELV
        assert!(!sound::is_complete(PO_SR_DCH | PO_SR_CELV, 0, 1, 0));              // CIV != LVI
        assert!(!sound::is_complete(PO_SR_DCH | PO_SR_CELV, 1, 1, 12));             // PICB > 0
        assert!(!sound::is_complete(PO_SR_DCH | PO_SR_CELV | PO_SR_FIFOE, 1, 1, 0)); // FIFOE set
        assert!(sound::is_complete(PO_SR_DCH | PO_SR_CELV, 1, 1, 0));               // all 5 hold!

        // Partial consumed accounting never rounds up.
        assert_eq!(sound::consumed_samples(&plan, 0, 48_000, false), 0);
        assert_eq!(sound::consumed_samples(&plan, 0, 10_000, false), 38_000);
        assert_eq!(sound::consumed_samples(&plan, 1, 48_000, false), 48_000);
        assert_eq!(sound::consumed_samples(&plan, 1, 500, false), 95_500);
        assert_eq!(sound::consumed_samples(&plan, 1, 0, true), 96_000);

        // Progress detection.
        assert!(sound::made_progress(0, 48_000, 0, 47_000));
        assert!(sound::made_progress(0, 100, 1, 48_000));
        assert!(!sound::made_progress(0, 48_000, 0, 48_000));
        assert!(!sound::made_progress(1, 100, 1, 200));
    }

    #[test]
    fn a0_tone_field_grammar_honesty_strip_and_refusal_cascade() {
        // 1. Valid tone.trio with sound out offered -> 2 of 2 held, sound out — nothing more.
        let m = sound_machine(true);
        let f = field::read(TONE_TRIO, m);
        assert_eq!(f.name, "tone");
        assert!(f.has_sound());
        assert!(f.holds_sound());
        assert_eq!(f.held(), 2);
        let mut s = Buf(String::new());
        field::strip(&f, m, false, &mut s).unwrap();
        assert!(s.0.contains("2 of 2 intentions held"), "strip: {}", s.0);
        assert!(s.0.contains("this field uses sound out — nothing more"), "strip: {}", s.0);

        // 2. Without sound out -> [tone] held, [heard] refused honestly.
        let m_no = sound_machine(false);
        let f_no = field::read(TONE_TRIO, m_no);
        assert_eq!(f_no.held(), 1);
        assert!(!f_no.holds_sound());
        let mut s_no = Buf(String::new());
        field::strip(&f_no, m_no, false, &mut s_no).unwrap();
        assert!(s_no.0.contains("does not offer sound out"), "strip: {}", s_no.0);

        // 3. Runtime WAV refusal cascades to [heard].
        let mut f_bad = field::read(TONE_TRIO, m);
        f_bad.refuse_tone(WavErr::WrongFormat.message());
        assert_eq!(f_bad.held(), 0);
        assert!(!f_bad.holds_sound());
        let mut s_bad = Buf(String::new());
        field::strip(&f_bad, m, false, &mut s_bad).unwrap();
        assert!(s_bad.0.contains("never converted"), "strip: {}", s_bad.0);
        assert!(s_bad.0.contains("[tone] is not held"), "strip: {}", s_bad.0);

        // 4. Wrong rate / mono / misplaced / missing-material fields refused cleanly.
        for src in [
            include_str!("../../tests/metal/tone-wrong-rate.trio"),
            include_str!("../../tests/metal/tone-mono.trio"),
            include_str!("../../tests/metal/tone-misplaced.trio"),
            include_str!("../../tests/metal/tone-missing.trio"),
        ] {
            let fx = field::read(src, m);
            assert!(fx.held() < fx.holdable(), "expected refusal for {}", fx.name);
        }
    }
}

#[cfg(test)]
mod tls12_tests {
    use super::tls12::{
        self, AeadState, AuthKind, Tls12Error, Tls12Verifier, DOWNGRADE_TLS12, DOWNGRADE_TLS13,
    };

    fn hex(s: &str) -> Vec<u8> {
        (0..s.len()).step_by(2).map(|i| u8::from_str_radix(&s[i..i + 2], 16).unwrap()).collect()
    }

    #[test]
    fn tls12_prf_sha256_and_sha384_match_python_reference() {
        let secret: Vec<u8> = (1u8..=32).collect();
        let seed: Vec<u8> = (0xA0u8..=0xDF).collect();

        let mut p256 = [0u8; 48];
        tls12::prf_sha256(&secret, b"master secret", &seed[..32], &seed[32..], &mut p256);
        assert_eq!(
            p256.as_slice(),
            hex("77a6ee87ac26a6a8af37fbf961d6322751a43356953bb24b221dfbedf00d65efc6dc40260c44355e99a1be83afe7f75a")
        );

        let mut p384 = [0u8; 48];
        tls12::prf_sha384(&secret, b"extended master secret", &seed, &[], &mut p384);
        assert_eq!(
            p384.as_slice(),
            hex("a9d6b5aa1b4288ca01ce1b57049dcca50fc5f5ca2b902886b95b8caef166fcd24f4f36ab74f2fb8209a9a3a15d4ef6fe")
        );

        let mut kb256 = [0u8; 40];
        tls12::prf_sha256(&p256, b"key expansion", &seed, &[], &mut kb256);
        assert_eq!(
            kb256.as_slice(),
            hex("0e3a771676abe6886b237762c0cce8eb5e4504113501eed6a9ce054d036129e216a774e7f5fbd60c")
        );

        let mut kb384 = [0u8; 72];
        tls12::prf_sha384(&p384, b"key expansion", &seed, &[], &mut kb384);
        assert_eq!(
            kb384.as_slice(),
            hex("36a3bdeb8bfb2c952e605eef32574dc0052edfb54eab2c93e2271a4a2d9d8931e5502dca14190bd07887d75d9725442137281e6936f0e0f5650a1573d5eaacc7c89a7bcd719651e7")
        );
    }

    #[test]
    fn tls12_aead_128_and_256_roundtrip_and_tamper_rejection() {
        let k128 = [0x11u8; 16];
        let k256 = [0x22u8; 32];
        let iv = [0xA1, 0xB2, 0xC3, 0xD4];
        let msg = b"GET / HTTP/1.1\r\nHost: visir.is\r\n\r\n";

        for state in [AeadState::new_128(&k128, iv), AeadState::new_256(&k256, iv)] {
            let mut rec = [0u8; 128];
            let n = state.seal_record(7, 23, msg, &mut rec).expect("seal");
            assert_eq!(n, 5 + 8 + msg.len() + 16);
            assert_eq!(&rec[0..3], &[23, 0x03, 0x03]);

            // Valid open succeeds
            let mut payload = rec[5..n].to_vec();
            let plain = state.open_in_place(7, 23, &mut payload).expect("open");
            assert_eq!(plain, msg);

            // Wrong sequence number fails AAD
            let mut bad_seq = rec[5..n].to_vec();
            assert!(state.open_in_place(8, 23, &mut bad_seq).is_none());

            // Wrong content type fails AAD
            let mut bad_ct = rec[5..n].to_vec();
            assert!(state.open_in_place(7, 22, &mut bad_ct).is_none());

            // Flipped ciphertext bit fails GCM tag
            let mut flipped = rec[5..n].to_vec();
            flipped[10] ^= 0x01;
            assert!(state.open_in_place(7, 23, &mut flipped).is_none());
        }
    }

    #[test]
    fn tls12_downgrade_sentinel_detected() {
        let mut r = [0x55u8; 32];
        assert!(!tls12::has_downgrade_sentinel(&r));
        r[24..32].copy_from_slice(&DOWNGRADE_TLS13);
        assert!(tls12::has_downgrade_sentinel(&r));
        r[24..32].copy_from_slice(&DOWNGRADE_TLS12);
        assert!(tls12::has_downgrade_sentinel(&r));
    }

    struct MemPipe {
        rx: Vec<u8>,
        rx_pos: usize,
        tx: Vec<u8>,
    }

    impl embedded_io::ErrorType for MemPipe {
        type Error = embedded_io::ErrorKind;
    }

    impl embedded_io::Read for MemPipe {
        fn read(&mut self, buf: &mut [u8]) -> Result<usize, Self::Error> {
            let rem = self.rx.len() - self.rx_pos;
            if rem == 0 {
                return Ok(0);
            }
            let take = rem.min(buf.len());
            buf[..take].copy_from_slice(&self.rx[self.rx_pos..self.rx_pos + take]);
            self.rx_pos += take;
            Ok(take)
        }
    }

    impl embedded_io::Write for MemPipe {
        fn write(&mut self, buf: &[u8]) -> Result<usize, Self::Error> {
            self.tx.extend_from_slice(buf);
            Ok(buf.len())
        }
        fn flush(&mut self) -> Result<(), Self::Error> {
            Ok(())
        }
    }

    struct FakeRng(u64);
    impl rand_core::RngCore for FakeRng {
        fn next_u32(&mut self) -> u32 {
            self.next_u64() as u32
        }
        fn next_u64(&mut self) -> u64 {
            self.0 = self.0.wrapping_mul(6364136223846793005).wrapping_add(1442695040888963407);
            self.0
        }
        fn fill_bytes(&mut self, dest: &mut [u8]) {
            for b in dest.iter_mut() {
                *b = (self.next_u64() >> 24) as u8;
            }
        }
        fn try_fill_bytes(&mut self, dest: &mut [u8]) -> Result<(), rand_core::Error> {
            self.fill_bytes(dest);
            Ok(())
        }
    }
    impl rand_core::CryptoRng for FakeRng {}

    struct NoopVerifier;
    impl Tls12Verifier for NoopVerifier {
        type Error = &'static str;
        fn verify_cert_chain(&mut self, _certs: &[&[u8]]) -> Result<(), Self::Error> {
            Ok(())
        }
        fn verify_ske(&mut self, _a: AuthKind, _s: u16, _p: &[u8], _sig: &[u8]) -> Result<(), Self::Error> {
            Ok(())
        }
    }

    #[test]
    fn tls12_exchange_refuses_downgraded_server_hello() {
        // ServerHello (version 0x0303, random ending in DOWNGRD\x01, cipher 0xC02F, comp 0)
        let mut sh = Vec::new();
        sh.extend_from_slice(&[0x03, 0x03]);
        sh.extend_from_slice(&[0x11u8; 24]);
        sh.extend_from_slice(&DOWNGRADE_TLS13);
        sh.push(0); // session_id_len
        sh.extend_from_slice(&[0xC0, 0x2F, 0x00]); // cipher + comp
        let mut rec = vec![22u8, 0x03, 0x03];
        let hs_len = 4 + sh.len();
        rec.extend_from_slice(&(hs_len as u16).to_be_bytes());
        rec.push(2); // ServerHello
        rec.extend_from_slice(&[0, ((sh.len() >> 8) & 0xFF) as u8, (sh.len() & 0xFF) as u8]);
        rec.extend_from_slice(&sh);

        let pipe = MemPipe { rx: rec, rx_pos: 0, tx: Vec::new() };
        let mut rng = FakeRng(0xCAFE_BABE);
        let mut ver = NoopVerifier;
        let mut out = [0u8; 256];
        let mut rx = [0u8; 4096];
        let mut tx = [0u8; 1024];
        let r = tls12::exchange(pipe, &mut rng, &mut ver, "example.com", b"GET / HTTP/1.1\r\n\r\n", &mut out, &mut rx, &mut tx);
        assert_eq!(r, Err(Tls12Error::Downgrade));
    }
}

#[cfg(test)]
mod decode_tests {
    use super::field::{self, Machine, Noun, Room};
    use core::fmt::{self, Write};

    struct Buf(String);
    impl Write for Buf {
        fn write_str(&mut self, s: &str) -> fmt::Result {
            self.0.push_str(s);
            Ok(())
        }
    }
    impl Room for Buf {
        fn room(&self) -> usize {
            usize::MAX
        }
    }

    const DECODE: &str = include_str!("../../fields/video-editor-decode.trio");

    fn machine(disk: bool) -> Machine {
        Machine { pixels: true, canvas: true, clock: true, keys: true, pointer: true, network: true, disk, sound: false }
    }

    fn strip(f: &field::Field<'_>, m: Machine) -> String {
        let mut b = Buf(String::new());
        field::strip(f, m, false, &mut b).unwrap();
        b.0
    }

    #[test]
    fn decode_field_reads_clip_ship_and_shown_frame() {
        let m = machine(true);
        let f = field::read(DECODE, m);
        assert_eq!(f.held(), 6, "{}", strip(&f, m));
        let shown = f.intentions().iter().find(|i| matches!(i.noun, Some(Noun::Shown { .. })));
        assert!(matches!(shown.and_then(|i| i.noun), Some(Noun::Shown { ship: "frame" })));
        assert!(f.intentions().iter().any(|i| matches!(i.noun, Some(Noun::Clip { file: "sample.avi" }))));
    }

    #[test]
    fn decode_field_confesses_without_a_disk_and_with_stray_names() {
        let m = machine(false);
        let f = field::read(DECODE, m);
        assert!(f.held() < 6);
        let s = strip(&f, m);
        assert!(s.contains("disk"), "{}", s);

        let stray = DECODE.replace("reading [clip]", "reading [nothing]");
        let f = field::read(&stray, machine(true));
        let s = strip(&f, machine(true));
        assert!(f.held() < 6 && s.contains("[nothing]"), "{}", s);

        let unshown = DECODE.replace("that: [frame]\n", "that: [film]\n");
        let f = field::read(&unshown, machine(true));
        assert!(f.held() < 6, "{}", strip(&f, machine(true)));
    }

    const PLAY: &str = include_str!("../../fields/video-editor-play.trio");

    fn why_of(src: &str, name: &str) -> String {
        let m = machine(true);
        let f = field::read(src, m);
        let it = f.intentions().iter().find(|i| i.name().eq_ignore_ascii_case(name)).unwrap();
        if it.held() { return String::new(); }
        let mut b = Buf(String::new());
        field::strip(&f, m, false, &mut b).unwrap();
        b.0
    }

    #[test]
    fn play_field_reads_buttons_playhead_and_ship_at_playhead() {
        let f = field::read(PLAY, machine(true));
        assert_eq!(f.held(), 9);
        assert!(field::read(PLAY, Machine { pointer: false, ..machine(true) }).held() < 9);
        assert!(why_of(&PLAY.replace("a playhead over [clip]", "a playhead over [tape]"), "play").contains("[playhead] is not held"));
        assert!(why_of(&PLAY.replace("stopping [playhead]", "stopping [clip]"), "stop").contains("[clip] is not"));
        assert!(why_of(&PLAY.replace("at [playhead]", "at [cursor]"), "frame").contains("[cursor] is named by no intention"));
        let other = PLAY.replace("a playhead over [clip]", "a playhead over [other]") + "
there: the store
that: a clip \"sample.avi\"
result: [other]
";
        assert!(why_of(&other, "frame").contains("its playhead runs over another clip"));
        let two = PLAY.to_string() + "
there: inside [timeline-window], from 30,10 to 60,50
that: a playhead over [clip]
result: [second]
";
        assert!(why_of(&two, "playhead").contains("one playhead per field"));
        assert!(why_of(&PLAY.replace("inside [timeline-window], from 2,10", "inside [clip], from 2,10"), "play").contains("[clip] is not"));
    }

    const FILES: &str = include_str!("../../fields/video-editor-files.trio");

    #[test]
    fn files_field_reads_a_list_the_playhead_and_ship_stand_over() {
        let m = machine(true);
        let f = field::read(FILES, m);
        assert_eq!(f.held(), 11, "{}", strip(&f, m));
        let l = crate::transport::list_of(&f).unwrap();
        assert_eq!(l.names().collect::<Vec<_>>(), ["first", "second"]);
        assert_eq!(crate::transport::member_file(&f, "second"), Some("screen.avi"));
        // Rows are 20 pixels high inside the list's rectangle; a point below the last row hits none.
        let area = (0, 0, 800, 600);
        let (x, y, _, _) = crate::transport::rect(area, [2, 2, 24, 70], l.bounds);
        assert_eq!(crate::transport::row_hit(&f, area, x + 4, y + 3), Some(0));
        assert_eq!(crate::transport::row_hit(&f, area, x + 4, y + 23), Some(1));
        assert_eq!(crate::transport::row_hit(&f, area, x + 4, y + 43), None);
        assert_eq!(crate::transport::row_hit(&f, area, 700, 300), None);
        assert!(field::read(FILES, Machine { pointer: false, ..m }).held() < 11);

        assert!(why_of(&FILES.replace("a list of [first], [second]", "a list of [first], [third]"), "chosen").contains("its material [third] is named by no intention"));
        assert!(why_of(&FILES.replace("a list of [first], [second]", "a list of [first], [playhead]"), "chosen").contains("its material [playhead] is not a clip"));
        assert!(why_of(&FILES.replace("a list of [first], [second]", "a list of [first], [first]"), "chosen").contains("a list names each clip once"));
        assert!(why_of(&FILES.replace("the pointer choosing one", "the pointer choosing two"), "chosen").contains("a list is a list of"));
        // What stands over an unheld list falls with it.
        let broken = FILES.replace("a list of [first], [second]", "a list of [first], [third]");
        assert!(why_of(&broken, "playhead").contains("[chosen] is not held"));
        assert!(why_of(&broken, "frame").contains("[chosen]"));
        let two = FILES.to_string() + "
there: inside [files-window], from 2,50 to 98,98
that: a list of [second], the pointer choosing one
result: [again]
";
        assert!(why_of(&two, "chosen").contains("one list per field"));
        // One ship reads every member: clips of one kind.
        assert!(why_of(&FILES.replace("a clip \"screen.avi\"", "a clip \"screen.mp4\""), "chosen").contains("a list holds clips of one kind"));
    }

    const H264: &str = include_str!("../../fields/video-editor-h264.trio");

    #[test]
    fn h264_field_names_its_ship_and_room() {
        let m = machine(true);
        let f = field::read(H264, m);
        assert_eq!(f.held(), 11, "{}", strip(&f, m));
        assert_eq!(crate::transport::member_file(&f, "first"), Some("sample.mp4"));
        assert_eq!(crate::transport::member_file(&f, "second"), Some("screen.mp4"));
        assert!(why_of(&H264.replace("a clip \"sample.mp4\"", "a clip \"sample.avi\""), "chosen").contains("a list holds clips of one kind"));
        let room = include_str!("../../fields/h264-room.trio");
        let at = room.find("that: ").unwrap() + 6;
        let line = room[at..].lines().next().unwrap();
        assert_eq!(crate::harbour::environment("the harbour", line), Ok(262144));
    }

    const RAZOR: &str = include_str!("../../fields/video-editor-razor.trio");

    #[test]
    fn seconds_read_and_write_as_a_field_writes_them() {
        use crate::transport::{seconds, write_seconds};
        assert_eq!(seconds("4.2"), Some(4200));
        assert_eq!(seconds("15.3"), Some(15300));
        assert_eq!(seconds("0"), Some(0));
        assert_eq!(seconds("1.25"), Some(1250));
        for bad in ["", ".5", "4.", "4.2345", "-1", "4,2", "1e3"] { assert_eq!(seconds(bad), None, "{}", bad); }
        for (ms, text) in [(4200u64, "4.2"), (4000, "4"), (1250, "1.25"), (11, "0.011"), (15300, "15.3")] {
            let mut t = String::new();
            write_seconds(&mut t, ms).unwrap();
            assert_eq!(t, text);
            assert_eq!(seconds(&t), Some(ms));
        }
    }

    #[test]
    fn razor_field_reads_a_track_of_pieces_in_turn() {
        let m = machine(true);
        let f = field::read(RAZOR, m);
        assert_eq!(f.held(), 12, "{}", strip(&f, m));
        assert_eq!(crate::transport::track_ms(&f), 15300);
        let order = RAZOR.replace("a track of [whole], in turn", "a track of [late], [gap], [early], in turn").replace(
            "that: [screen] from 0 to 15.3 seconds
result: [whole]",
            "that: [screen] from 10 to 12 seconds
result: [late]

there: inside [track]
that: black for 1.5 seconds
result: [gap]

there: inside [track]
that: [screen] from 2 to 4 seconds
result: [early]");
        let f = field::read(&order, m);
        assert_eq!(f.held(), 14, "{}", strip(&f, m));
        assert_eq!(crate::transport::track_ms(&f), 5500);
        let at = |ms| crate::transport::piece_at(&f, ms).map(|(k, start, n, p)| (k, start, n, p.black()));
        assert_eq!(at(0), Some((0, 0, "late", false)));
        assert_eq!(at(1999), Some((0, 0, "late", false)));
        assert_eq!(at(2000), Some((1, 2000, "gap", true)));
        assert_eq!(at(3500), Some((2, 3500, "early", false)));
    }

    #[test]
    fn razor_field_refuses_by_name() {
        let piece = |that: &str| RAZOR.replace("that: [screen] from 0 to 15.3 seconds", that);
        assert!(why_of(&piece("that: [screen] from 4 to 4 seconds"), "whole").contains("a piece ends after it begins"));
        assert!(why_of(&piece("that: [screen] from 4.2345 to 5 seconds"), "whole").contains("seconds are whole"));
        assert!(why_of(&piece("that: black for 0 seconds"), "whole").contains("black lasts longer than no time"));
        assert!(why_of(&piece("that: [track] from 0 to 1 seconds"), "whole").contains("is not a clip"));
        assert!(why_of(&RAZOR.replace("there: inside [track]
that: [screen]", "there: inside [preview-window]
that: [screen]"), "whole").contains("is not the right kind"));
        let stray = RAZOR.replace("result: [whole]", "result: [whole]

there: inside [track]
that: black for 2 seconds
result: [stray]");
        assert!(why_of(&stray, "stray").contains("its track does not name it in turn"));
        assert!(why_of(&RAZOR.replace("a track of [whole], in turn", "a track of [whole], [whole], in turn"), "track").contains("names each piece once"));
        assert!(why_of(&RAZOR.replace("a track of [whole], in turn", "a track of [whole], [ghost], in turn"), "track").contains("[ghost] is named by no intention"));
        assert!(why_of(&RAZOR.replace("cutting [track], carried by the pointer", "cutting [playhead], carried by the pointer"), "razor").contains("is not a track"));
        assert!(why_of(&RAZOR.replace(", carried by the pointer", ""), "razor").contains("a razor is a razor cutting [track], carried by the pointer"));
        assert!(why_of(&RAZOR.replace("removing the chosen piece of [track]", "removing the chosen piece of [playhead]"), "delete").contains("is not a track"));
    }
}

#[cfg(test)]
mod door_tests {
    use super::field::{self, Machine, Room};
    use core::fmt::{self, Write};

    struct Buf(String);
    impl Write for Buf {
        fn write_str(&mut self, s: &str) -> fmt::Result {
            self.0.push_str(s);
            Ok(())
        }
    }
    impl Room for Buf {
        fn room(&self) -> usize {
            4096usize.saturating_sub(self.0.len())
        }
    }

    const MOTHER_DESKTOP: &str = include_str!("../../fields/mother-desktop.trio");

    fn desktop() -> Machine {
        Machine { pixels: true, canvas: true, clock: true, keys: true, pointer: true, network: true, disk: true, sound: false }
    }

    fn strip(text: &str, m: Machine) -> String {
        let f = field::read(text, m);
        let mut b = Buf(String::new());
        field::strip(&f, m, false, &mut b).unwrap();
        b.0
    }

    /// Mother, one door and the given extra intentions, through [ai].
    fn with(extra: &str) -> String {
        format!("field: t\n\nthere: the canvas\nthat: a shelf of fields, open to the hand and the AI through [ai]\nresult: [mother]\n\n{}", extra)
    }

    #[test]
    fn mother_desktop_holds_two_doors_and_a_room_and_refuses_chatgpt_by_name() {
        let f = field::read(MOTHER_DESKTOP, desktop());
        assert_eq!((f.held(), f.count), (5, 6));
        assert_eq!(f.holds_mother(), Some("[ai]"));
        let mut doors = [("", crate::door::Door { address: "", model: "", key: None }); crate::door::CHOICE_MAX];
        let n = f.doors("[ai]", &mut doors);
        assert_eq!(n, 2);
        assert_eq!(doors[0].0, "local");
        assert_eq!(doors[0].1, crate::door::Door { address: "http://127.0.0.1:1234/v1", model: "qwen/qwen3-4b", key: None });
        assert_eq!(doors[1].0, "openrouter");
        assert_eq!(doors[1].1.key, Some("openrouter"));
        let s = strip(MOTHER_DESKTOP, desktop());
        assert!(s.contains("5 of 6 intentions held"), "{}", s);
        assert!(s.contains("[chatgpt]") && s.contains("door: a door is a door to"), "{}", s);
    }

    #[test]
    fn a_key_never_crosses_in_the_clear() {
        let s = strip(&with("there: the border\nthat: a door to \"http://example.org/v1\", the model \"m\", opened with the key \"k\"\nresult: [ai]\n"), desktop());
        assert!(s.contains("door: a door opened with a key is an https:// address"), "{}", s);
        assert!(s.contains("its door [ai] is not held"), "{}", s);
    }

    #[test]
    fn a_door_names_its_model_and_stands_in_the_border() {
        let s = strip(&with("there: the border\nthat: a door to \"https://example.org/v1\"\nresult: [ai]\n"), desktop());
        assert!(s.contains("a door names the model it asks for"), "{}", s);
        let s = strip(&with("there: the canvas\nthat: a door to \"https://example.org/v1\", the model \"m\"\nresult: [ai]\n"), desktop());
        assert!(s.contains("a door stands in the border"), "{}", s);
        let s = strip(&with("there: the border\nthat: a door to \"https://example.org/api\", the model \"m\"\nresult: [ai]\n"), desktop());
        assert!(s.contains("a door's address ends in /v1"), "{}", s);
    }

    #[test]
    fn a_choice_holds_only_doors_and_mother_needs_hers() {
        let s = strip(&with("there: the border\nthat: a door to \"https://example.org/v1\", the model \"m\"\nresult: [a]\n\nthere: inside [mother]\nthat: one of [a], [mother], the hand choosing one\nresult: [ai]\n"), desktop());
        assert!(s.contains("choice of doors: [mother] is not a door"), "{}", s);
        let s = strip(&with(""), desktop());
        assert!(s.contains("its door [ai] is named by no intention"), "{}", s);
        let s = strip(&with("there: the border\nthat: a door to \"https://example.org/v1\", the model \"m\"\nresult: [ai]\n"), desktop());
        assert!(s.contains("2 of 2 intentions held"), "{}", s);
    }

    #[test]
    fn a_door_needs_a_network() {
        let m = Machine { network: false, ..desktop() };
        let s = strip(&with("there: the border\nthat: a door to \"https://example.org/v1\", the model \"m\"\nresult: [ai]\n"), m);
        assert!(s.contains("door: the machine does not offer a network"), "{}", s);
    }

    #[test]
    fn a_door_request_names_the_model_and_carries_the_key() {
        let u = crate::http::parse("https://openrouter.ai/api/v1").unwrap();
        let mut out = [0u8; 2048];
        let n = crate::http::door_chat_request(&u, "openrouter/auto", Some("sk-test"), "trio-desktop", "sys", &[], "clock", &mut out);
        let r = core::str::from_utf8(&out[..n]).unwrap();
        assert!(r.starts_with("POST /api/v1/chat/completions HTTP/1.1\r\nHost: openrouter.ai\r\n"), "{}", r);
        assert!(r.contains("\r\nAuthorization: Bearer sk-test\r\n"), "{}", r);
        assert!(r.contains("{\"model\":\"openrouter/auto\",\"messages\":["), "{}", r);
        let u = crate::http::parse("http://127.0.0.1:1234/v1").unwrap();
        let n = crate::http::door_chat_request(&u, "m", None, "trio-metal", "sys", &[], "clock", &mut out);
        let r = core::str::from_utf8(&out[..n]).unwrap();
        assert!(r.starts_with("POST /v1/chat/completions HTTP/1.1\r\nHost: 127.0.0.1:1234\r\n"), "{}", r);
        assert!(!r.contains("Authorization"), "{}", r);
    }

    #[test]
    fn the_old_request_is_unchanged() {
        let mut out = [0u8; 2048];
        let n = crate::http::openai_chat_request("10.0.2.2", 8787, "sys", "clock", &mut out);
        let r = core::str::from_utf8(&out[..n]).unwrap();
        assert!(r.contains("\r\n\r\n{\"messages\":[{\"role\":\"system\""), "{}", r);
        assert!(!r.contains("\"model\""), "{}", r);
    }
}
