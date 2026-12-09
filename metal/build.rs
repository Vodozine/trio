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
    // The native-ship proof (N1): built in only when asked; the ships themselves stay on disk.
    println!("cargo:rustc-check-cfg=cfg(native_proof)");
    println!("cargo:rerun-if-env-changed=TRIO_NATIVE_PROOF");
    if env::var("TRIO_NATIVE_PROOF").as_deref() == Ok("1") {
        println!("cargo:rustc-cfg=native_proof");
    }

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

    // Built-in tone WAV (harbour rule 9 / METAL-SOUND-HANDS.md):
    // Embedded when TRIO_TONE_WAV is set or when the built-in field asks for "one short WAV".
    // Empty for all other fields so clock/cat/browser images gain zero extra bytes.
    let tone_out = PathBuf::from(env::var("OUT_DIR").unwrap()).join("tone.wav");
    println!("cargo:rerun-if-env-changed=TRIO_TONE_WAV");
    let field_text = std::fs::read_to_string(&field).unwrap_or_default();
    let asks_wav = field_text.to_ascii_lowercase().contains("one short wav");
    let tone_bytes = match env::var("TRIO_TONE_WAV") {
        Ok(v) if v.eq_ignore_ascii_case("none") || v.is_empty() => Vec::new(),
        Ok(v) => {
            let p = PathBuf::from(v).canonicalize().expect("TRIO_TONE_WAV file does not exist");
            println!("cargo:rerun-if-changed={}", p.display());
            std::fs::read(&p).expect("could not read TRIO_TONE_WAV")
        }
        Err(_) if asks_wav => {
            let beside = field.parent().map(|d| d.join("tone.wav"));
            let default_wav = here.join("..").join("tests").join("metal").join("tone.wav");
            let chosen = match beside {
                Some(ref p) if p.exists() => p.clone(),
                _ => default_wav,
            };
            if chosen.exists() {
                let p = chosen.canonicalize().unwrap_or(chosen);
                println!("cargo:rerun-if-changed={}", p.display());
                std::fs::read(&p).expect("could not read built-in tone.wav")
            } else {
                Vec::new()
            }
        }
        Err(_) => Vec::new(),
    };
    std::fs::write(&tone_out, tone_bytes).expect("could not write OUT_DIR/tone.wav");
}
