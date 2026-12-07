//! paint, for the field: large digits made of block cells, and the strip in plain text.
//! The font is data: eleven glyphs, three cells wide and five tall, each cell drawn two
//! columns wide so the digits stand square on an 80 x 25 screen.

use crate::hands::{self, COLS, ROWS};

const GLYPHS: [[u8; 5]; 10] = [
    [0b111, 0b101, 0b101, 0b101, 0b111], // 0
    [0b010, 0b110, 0b010, 0b010, 0b111], // 1
    [0b111, 0b001, 0b111, 0b100, 0b111], // 2
    [0b111, 0b001, 0b111, 0b001, 0b111], // 3
    [0b101, 0b101, 0b111, 0b001, 0b001], // 4
    [0b111, 0b100, 0b111, 0b001, 0b111], // 5
    [0b111, 0b100, 0b111, 0b101, 0b111], // 6
    [0b111, 0b001, 0b001, 0b001, 0b001], // 7
    [0b111, 0b101, 0b111, 0b101, 0b111], // 8
    [0b111, 0b101, 0b111, 0b001, 0b111], // 9
];
const COLON: [u8; 5] = [0, 1, 0, 1, 0];
const BLOCK: u8 = 0xDB; // a full cell, in the screen's own character set


fn width(text: &str) -> usize {
    let mut w = 0;
    for (i, c) in text.bytes().enumerate() {
        if i > 0 {
            w += 2;
        }
        w += if c == b':' { 2 } else { 6 };
    }
    w
}

/// Large digits, centred across the screen, top row `row`.
pub fn big(text: &str, row: usize, colour: u8) {
    let mut col = COLS.saturating_sub(width(text)) / 2;
    for c in text.bytes() {
        let (rows, cells): (&[u8; 5], usize) = match c {
            b'0'..=b'9' => (&GLYPHS[(c - b'0') as usize], 3),
            b':' => (&COLON, 1),
            _ => continue,
        };
        for (y, bits) in rows.iter().enumerate() {
            for x in 0..cells {
                let on = bits >> (cells - 1 - x) & 1 == 1;
                let g = if on { BLOCK } else { b' ' };
                hands::put(col + x * 2, row + y, g, colour);
                hands::put(col + x * 2 + 1, row + y, g, colour);
            }
        }
        col += cells * 2 + 2;
    }
}

/// Plain text, centred on one row.
pub fn line(text: &str, row: usize, colour: u8) {
    let n = text.chars().count().min(COLS);
    let mut col = (COLS - n) / 2;
    for c in text.chars().take(COLS) {
        hands::put(col, row, cp437(c), colour);
        col += 1;
    }
}

/// The strip, at the bottom, wrapped over as many rows as it needs (up to eight).
/// Returns the first row it took.
pub fn strip(text: &str, colour: u8) -> usize {
    let n = text.chars().count();
    let rows = ((n + COLS - 1) / COLS).clamp(1, 8);
    let top = ROWS - rows;
    for r in top..ROWS {
        hands::clear_row(r, colour);
    }
    for (i, c) in text.chars().take(rows * COLS).enumerate() {
        hands::put(i % COLS, top + i / COLS, cp437(c), colour);
    }
    top
}

/// The screen's character set has no dashes or curly quotes; the nearest it has.
fn cp437(c: char) -> u8 {
    match c {
        ' '..='~' => c as u8,
        '·' => 0xFA,
        '—' | '–' => b'-',
        '“' | '”' => b'"',
        '‘' | '’' => b'\'',
        '×' => b'x',
        _ => b'?',
    }
}
