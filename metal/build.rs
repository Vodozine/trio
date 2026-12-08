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
}
