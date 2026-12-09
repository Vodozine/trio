//! Test tool for the H.264 decoder core: decodes frames of an MP4 on this machine
//! and writes the cropped planes (yuv420p, frame after frame) for a byte-for-byte
//! comparison with a reference decoder. Not part of any ship.
//!   host <clip.mp4> <out.yuv> <frames> <ms per frame> [frame.bmp at_ms]

include!("decoder.rs");

fn main() {
    let a: Vec<String> = std::env::args().collect();
    let file = std::fs::read(&a[1]).unwrap();
    let frames: u64 = a[3].parse().unwrap();
    let step: u64 = a[4].parse().unwrap();
    let mut at = 0usize;
    let mut moov: Option<Vec<u8>> = None;
    while at + 8 <= file.len() {
        let size = be32(&file, at) as usize;
        if &file[at + 4..at + 8] == b"moov" {
            moov = Some(file[at + 8..at + size].to_vec());
            break;
        }
        at += size;
    }
    let moov = moov.expect("no moov");
    let mut out = Vec::new();
    let mut bad = 0;
    for k in 0..frames {
        let mut m = moov.clone();
        let ix = match parse_moov(&mut m, k * step) {
            Ok(ix) => ix,
            Err(e) => {
                println!("frame {}: index error {:#x}", k, e);
                bad += 1;
                continue;
            }
        };
        let (w, h) = (ix.sps.mb_w as usize, ix.sps.mb_h as usize);
        let n = w * h;
        let (mut y, mut cb, mut cr) = (vec![0u8; n * 256], vec![0u8; n * 64], vec![0u8; n * 64]);
        let (mut tc, mut modes, mut info) = (vec![0u8; n * 24], vec![0u8; n * 16], vec![0u8; n * 8]);
        let mut sample = file[ix.sample_off as usize..ix.sample_off as usize + ix.sample_size as usize].to_vec();
        let mut pic = Pic { y: &mut y, cb: &mut cb, cr: &mut cr, tc: &mut tc, modes: &mut modes, info: &mut info, mb_w: w, mb_h: h };
        if let Err(e) = decode_frame(&mut sample, ix.length_size, &ix.sps, &ix.pps, &mut pic) {
            println!("frame {}: decode error {:#x}", k, e);
            bad += 1;
        }
        let (cw, ch) = (ix.sps.width(), ix.sps.height());
        let (ox, oy) = (2 * ix.sps.crop_l as usize, 2 * ix.sps.crop_t as usize);
        for r in 0..ch {
            out.extend_from_slice(&pic.y[(r + oy) * w * 16 + ox..(r + oy) * w * 16 + ox + cw]);
        }
        for r in 0..ch / 2 {
            out.extend_from_slice(&pic.cb[(r + oy / 2) * w * 8 + ox / 2..(r + oy / 2) * w * 8 + ox / 2 + cw / 2]);
        }
        for r in 0..ch / 2 {
            out.extend_from_slice(&pic.cr[(r + oy / 2) * w * 8 + ox / 2..(r + oy / 2) * w * 8 + ox / 2 + cw / 2]);
        }
        if a.len() > 6 && a[6].parse::<u64>().unwrap() == k * step {
            let mut bmp = vec![0u8; bmp_size(&ix.sps).unwrap()];
            write_bmp(&pic, &ix.sps, &mut bmp).unwrap();
            std::fs::write(&a[5], &bmp).unwrap();
        }
    }
    std::fs::write(&a[2], &out).unwrap();
    println!("{} frames, {} failed, {} bytes", frames, bad, out.len());
}
