//! Pure, hardware-free modules of trio-metal, exposed as a library so they can be
//! unit-tested on the Windows host (`cargo test --lib --target x86_64-pc-windows-msvc`).

#![cfg_attr(not(test), no_std)]

pub mod chat;
pub mod field;
pub mod html;
pub mod http;
pub mod pixels;
pub mod png;
pub mod pointer;
pub mod rsa;
pub mod store;
pub mod web;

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
