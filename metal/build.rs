// The image is laid out by link.ld (the boot sector first, at 0x7C00), and the field it
// holds is built into it: there is no disk to read a field from.
use std::{env, path::PathBuf};

fn main() {
    let here = PathBuf::from(env::var("CARGO_MANIFEST_DIR").unwrap());
    if env::var("CARGO_CFG_TARGET_OS").as_deref() == Ok("none") {
        println!("cargo:rustc-link-arg=-T{}", here.join("link.ld").display());
    }
    println!("cargo:rerun-if-changed=link.ld");
    println!("cargo:rerun-if-changed=src/wake.s");

    // Which field to build in: TRIO_FIELD, or the clock and the timer.
    let field = env::var("TRIO_FIELD").map(PathBuf::from)
        .unwrap_or_else(|_| here.join("..").join("tests").join("metal").join("clock-and-timer.trio"));
    let field = field.canonicalize().expect("the field to build in does not exist");
    println!("cargo:rustc-env=TRIO_FIELD_PATH={}", field.display());
    println!("cargo:rerun-if-env-changed=TRIO_FIELD");
    println!("cargo:rerun-if-changed={}", field.display());

    // The loader's proof (L1): TRIO_LOADER_PAD bytes of a known pattern built into the image,
    // read back at boot. Empty unless asked for, so a normal image carries nothing extra.
    let pad: usize = env::var("TRIO_LOADER_PAD").ok().and_then(|v| v.parse().ok()).unwrap_or(0);
    let bytes: Vec<u8> = (0..pad).map(|i| (i.wrapping_mul(31).wrapping_add(7) & 0xFF) as u8).collect();
    let out = PathBuf::from(env::var("OUT_DIR").unwrap()).join("pad.bin");
    std::fs::write(&out, bytes).expect("could not write the loader pad");
    println!("cargo:rerun-if-env-changed=TRIO_LOADER_PAD");
}
