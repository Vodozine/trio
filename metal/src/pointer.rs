//! pointer — pure safe PS/2 3-byte mouse packet decoder and 12 x 18 pixel arrow cursor.
//! Zero `unsafe`, zero heap: the i8042 port I/O stays inside `hands.rs`.

use crate::pixels::Surface;

/// One decoded PS/2 mouse event in screen coordinates.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
pub struct PointerEvent {
    pub x: usize,
    pub y: usize,
    pub left: bool,
    pub right: bool,
    pub middle: bool,
    pub left_pressed: bool,
    pub right_pressed: bool,
    pub moved: bool,
}

/// Stateful 3-byte PS/2 auxiliary packet decoder with screen-clamped position.
pub struct Pointer {
    width: usize,
    height: usize,
    pub x: usize,
    pub y: usize,
    pub left: bool,
    pub right: bool,
    pub middle: bool,
    buf: [u8; 3],
    idx: usize,
}

impl Pointer {
    pub fn new(width: usize, height: usize) -> Self {
        Pointer {
            width: width.max(1),
            height: height.max(1),
            x: width / 2,
            y: height / 2,
            left: false,
            right: false,
            middle: false,
            buf: [0; 3],
            idx: 0,
        }
    }

    /// Feeds one raw byte from the i8042 AUX port. Returns `Some(PointerEvent)` when a valid
    /// 3-byte packet completes; drops out-of-sync and overflow packets cleanly.
    pub fn feed(&mut self, byte: u8) -> Option<PointerEvent> {
        if self.idx == 0 && (byte & 0x08) == 0 {
            // Bit 3 is always 1 in byte 0 of a standard PS/2 packet: drop stray byte to resync.
            return None;
        }
        self.buf[self.idx] = byte;
        self.idx += 1;
        if self.idx < 3 {
            return None;
        }
        self.idx = 0;

        let b0 = self.buf[0];
        let b1 = self.buf[1];
        let b2 = self.buf[2];

        // Discard packets with X or Y overflow set (bits 6 or 7).
        if (b0 & 0xC0) != 0 {
            return None;
        }

        let dx = if (b0 & 0x10) != 0 { (b1 as i32) - 256 } else { b1 as i32 };
        let dy = if (b0 & 0x20) != 0 { (b2 as i32) - 256 } else { b2 as i32 };

        let max_x = (self.width - 1) as i32;
        let max_y = (self.height - 1) as i32;
        let nx = (self.x as i32 + dx).clamp(0, max_x) as usize;
        // PS/2 Y is positive upward; screen Y is positive downward.
        let ny = (self.y as i32 - dy).clamp(0, max_y) as usize;

        let left = (b0 & 0x01) != 0;
        let right = (b0 & 0x02) != 0;
        let middle = (b0 & 0x04) != 0;

        let left_pressed = left && !self.left;
        let right_pressed = right && !self.right;
        let moved = nx != self.x || ny != self.y;

        self.x = nx;
        self.y = ny;
        self.left = left;
        self.right = right;
        self.middle = middle;

        Some(PointerEvent {
            x: nx,
            y: ny,
            left,
            right,
            middle,
            left_pressed,
            right_pressed,
            moved,
        })
    }
}

/// Crisp 12 x 18 classic arrow cursor (hotspot at top-left `(x, y)`):
/// `.` transparent, `#` black outline, `@` bright white fill.
const CURSOR_BITMAP: [&[u8; 12]; 18] = [
    b"#...........",
    b"##..........",
    b"#@#.........",
    b"#@@#........",
    b"#@@@#.......",
    b"#@@@@#......",
    b"#@@@@@#.....",
    b"#@@@@@@#....",
    b"#@@@@@@@#...",
    b"#@@@@@@@@#..",
    b"#@@@@@@@@@#.",
    b"#@@@@@######",
    b"#@@#@@#.....",
    b"#@##@@#.....",
    b"##..#@@#....",
    b"#...#@@#....",
    b".....#@@#...",
    b"......##....",
];

/// Paints the arrow cursor on top of the surface, clipped cleanly to screen bounds.
pub fn paint_cursor(surface: &mut Surface<'_>, x: usize, y: usize) {
    let black = surface.rgb(0, 0, 0);
    let white = surface.rgb(255, 255, 255);
    for (dy, row) in CURSOR_BITMAP.iter().enumerate() {
        let py = y + dy;
        if py >= surface.height {
            break;
        }
        for (dx, &cell) in row.iter().enumerate() {
            let px = x + dx;
            if px >= surface.width {
                break;
            }
            match cell {
                b'#' => surface.rect(px, py, 1, 1, black),
                b'@' => surface.rect(px, py, 1, 1, white),
                _ => {}
            }
        }
    }
}
