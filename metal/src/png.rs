//! png — turns an RGB pixel buffer into a valid RFC 2083 PNG using uncompressed DEFLATE
//! stored blocks. Pure `no_std` Rust: zero `unsafe`, zero heap, zero zlib library, and
//! streaming so it needs no output buffer in `.bss`.

/// Standard IEEE 802.3 CRC-32 (used by PNG chunks and TRIOSTOR checksums).
pub struct Crc32(u32);

impl Crc32 {
    pub const fn new() -> Self {
        Crc32(0xFFFF_FFFF)
    }

    pub fn update(&mut self, bytes: &[u8]) {
        let mut c = self.0;
        for &b in bytes {
            c ^= b as u32;
            for _ in 0..8 {
                let mask = (c & 1).wrapping_neg();
                c = (c >> 1) ^ (0xEDB8_8320 & mask);
            }
        }
        self.0 = c;
    }

    pub const fn finish(self) -> u32 {
        self.0 ^ 0xFFFF_FFFF
    }
}

pub fn crc32(bytes: &[u8]) -> u32 {
    let mut h = Crc32::new();
    h.update(bytes);
    h.finish()
}

/// RFC 1950 Adler-32 checksum (used at the end of the zlib stream inside IDAT).
struct Adler32 {
    a: u32,
    b: u32,
}

impl Adler32 {
    const fn new() -> Self {
        Adler32 { a: 1, b: 0 }
    }

    fn update(&mut self, bytes: &[u8]) {
        const MOD: u32 = 65521;
        for &byte in bytes {
            self.a += byte as u32;
            if self.a >= MOD {
                self.a -= MOD;
            }
            self.b += self.a;
            if self.b >= MOD {
                self.b -= MOD;
            }
        }
    }

    const fn finish(self) -> u32 {
        (self.b << 16) | self.a
    }
}

/// Anywhere PNG bytes can stream to (a disk sector writer, or a Vec in host tests).
pub trait Sink {
    type Err;
    fn write(&mut self, bytes: &[u8]) -> Result<(), Self::Err>;
}

const MAX_STORED: usize = 65_535;
const PNG_SIG: [u8; 8] = [0x89, b'P', b'N', b'G', 0x0D, 0x0A, 0x1A, 0x0A];

/// Exact byte length of an uncompressed 24-bit RGB PNG for `width x height`.
pub const fn rgb24_len(width: usize, height: usize) -> usize {
    let raw = height * (1 + width * 3);
    let blocks = if raw == 0 { 1 } else { (raw + MAX_STORED - 1) / MAX_STORED };
    let zlib = 2 + raw + blocks * 5 + 4;
    8 + (12 + 13) + (12 + zlib) + 12
}

struct ChunkWriter<'a, S: Sink + ?Sized> {
    sink: &'a mut S,
    crc: Crc32,
}

impl<'a, S: Sink + ?Sized> ChunkWriter<'a, S> {
    fn begin(sink: &'a mut S, len: u32, kind: &[u8; 4]) -> Result<Self, S::Err> {
        sink.write(&len.to_be_bytes())?;
        sink.write(kind)?;
        let mut crc = Crc32::new();
        crc.update(kind);
        Ok(ChunkWriter { sink, crc })
    }

    fn data(&mut self, bytes: &[u8]) -> Result<(), S::Err> {
        self.crc.update(bytes);
        self.sink.write(bytes)
    }

    fn end(self) -> Result<(), S::Err> {
        self.sink.write(&self.crc.finish().to_be_bytes())
    }
}

/// Streams a valid 24-bit RGB PNG (`color_type = 2`) for `pixels[..width * height]`.
/// `shift` is `(r_shift, g_shift, b_shift)` matching `pixels::Surface`.
pub fn encode_rgb24<S: Sink + ?Sized>(
    width: usize,
    height: usize,
    pixels: &[u32],
    shift: (u32, u32, u32),
    sink: &mut S,
) -> Result<(), S::Err> {
    sink.write(&PNG_SIG)?;

    // IHDR: width, height, 8-bit, RGB (2), deflate (0), standard filter (0), no interlace (0)
    let mut ihdr = [0u8; 13];
    ihdr[0..4].copy_from_slice(&(width as u32).to_be_bytes());
    ihdr[4..8].copy_from_slice(&(height as u32).to_be_bytes());
    ihdr[8] = 8;
    ihdr[9] = 2;
    {
        let mut cw = ChunkWriter::begin(sink, 13, b"IHDR")?;
        cw.data(&ihdr)?;
        cw.end()?;
    }

    // IDAT: zlib header (0x78 0x01 = deflate 32K window, no preset dict, check bits valid)
    // followed by stored DEFLATE blocks of up to 65,535 bytes each, then Adler-32.
    let raw_total = height * (1 + width * 3);
    let blocks = if raw_total == 0 { 1 } else { (raw_total + MAX_STORED - 1) / MAX_STORED };
    let zlib_len = 2 + raw_total + blocks * 5 + 4;
    {
        let mut cw = ChunkWriter::begin(sink, zlib_len as u32, b"IDAT")?;
        cw.data(&[0x78, 0x01])?;

        let mut adler = Adler32::new();
        let mut remaining = raw_total;
        let mut in_block: usize = 0;

        // Helper to emit a slice of raw scanline bytes, automatically splitting across
        // 65,535-byte stored DEFLATE blocks without allocating.
        let mut emit_raw = |mut chunk: &[u8], cw: &mut ChunkWriter<'_, S>| -> Result<(), S::Err> {
            adler.update(chunk);
            while !chunk.is_empty() {
                if in_block == 0 {
                    let take = remaining.min(MAX_STORED);
                    let bfinal: u8 = if take == remaining { 1 } else { 0 };
                    let len = take as u16;
                    let nlen = !len;
                    let mut hdr = [0u8; 5];
                    hdr[0] = bfinal;
                    hdr[1..3].copy_from_slice(&len.to_le_bytes());
                    hdr[3..5].copy_from_slice(&nlen.to_le_bytes());
                    cw.data(&hdr)?;
                    in_block = take;
                }
                let n = chunk.len().min(in_block);
                cw.data(&chunk[..n])?;
                chunk = &chunk[n..];
                in_block -= n;
                remaining -= n;
            }
            Ok(())
        };

        // Stream row by row in tiny stack chunks (up to 64 pixels = 192 bytes at a time).
        let mut row_buf = [0u8; 192];
        for y in 0..height {
            emit_raw(&[0u8], &mut cw)?; // filter type 0 (None)
            let row = &pixels[y * width..(y + 1) * width];
            let mut x = 0;
            while x < width {
                let take = (width - x).min(64);
                for i in 0..take {
                    let p = row[x + i];
                    row_buf[i * 3] = ((p >> shift.0) & 0xFF) as u8;
                    row_buf[i * 3 + 1] = ((p >> shift.1) & 0xFF) as u8;
                    row_buf[i * 3 + 2] = ((p >> shift.2) & 0xFF) as u8;
                }
                emit_raw(&row_buf[..take * 3], &mut cw)?;
                x += take;
            }
        }

        cw.data(&adler.finish().to_be_bytes())?;
        cw.end()?;
    }

    // IEND
    let cw = ChunkWriter::begin(sink, 0, b"IEND")?;
    cw.end()?;
    Ok(())
}
