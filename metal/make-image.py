"""Builds trio-metal and wraps it two ways, into artifacts/metal/:
  trio-metal.iso  a CD image that starts the BIOS way (El Torito, no emulation); the low
                  part is loaded at 0x7C00, wake.s finds its mark and reads the high part.
  trio-metal.img  a raw disk image: the BIOS loads the first sector, wake.s reads the rest.
The high part (all of Rust) runs at 1 MB; wake.s lifts it there 32 KB at a time, so the
image is no longer held under the old 0x70000 real-mode ceiling.
Usage: python make-image.py [field.trio]   (default: tests/metal/clock-and-timer.trio)
Nothing here touches anything outside this repository's artifacts folder."""
import os, struct, subprocess, sys
from pathlib import Path

here = Path(__file__).resolve().parent
out = here.parent / "artifacts" / "metal"
out.mkdir(parents=True, exist_ok=True)
env = dict(os.environ)
if len(sys.argv) > 1:
    env["TRIO_FIELD"] = str(Path(sys.argv[1]).resolve())
else:
    env.pop("TRIO_FIELD", None)

subprocess.run(["cargo", "build", "--release"], cwd=here, env=env, check=True)
objcopy = Path.home() / ".rustup/toolchains/stable-x86_64-pc-windows-msvc/lib/rustlib/x86_64-pc-windows-msvc/bin/rust-objcopy.exe"
flat = out / "trio-metal.bin"
subprocess.run([str(objcopy), "-O", "binary", str(here / "target/x86_64-unknown-none/release/trio-metal"), str(flat)], check=True)

image = flat.read_bytes()
image += b"\0" * (-len(image) % 512)
assert image[510:512] == b"\x55\xaa" and image[512:516] == b"MTAL", "the image is not laid out as wake.s expects"

# The stamp right after the mark (stamp_pixels in wake.s): 1 when the field stands on the
# canvas, so wake asks the BIOS for pixels. Every other field boots in text, as before.
field_text = Path(env.get("TRIO_FIELD", here.parent / "tests" / "metal" / "clock-and-timer.trio")).read_text(encoding="utf-8")
canvas = any(line.split(":", 1)[1].strip().startswith("the canvas")
             for line in field_text.splitlines() if line.strip().startswith("there:"))
assert image[516] == 0, "the stamp byte after the mark is not where wake.s keeps it"
image = bytearray(image)
image[516] = 1 if canvas else 0
# The high part: where it starts in the file and how many 32 KB pieces wake.s reads.
high_offset, high_chunks = struct.unpack_from("<II", image, 521)
assert high_offset % 2048 == 0 and high_offset >= 1024, "the high part is not 2048-aligned in the image"
assert high_chunks > 0, "the image has no high part"
need = high_offset + high_chunks * 32768
assert len(image) <= need, "the high part is longer than its stamped pieces"
image += b"\0" * (need - len(image))   # whole pieces, so no read runs off the end
image = bytes(image)
(out / "trio-metal.img").write_bytes(image)

# ---- the CD: ISO 9660 with an El Torito boot catalog ----
S = 2048
def both16(v): return struct.pack("<H", v) + struct.pack(">H", v)
def both32(v): return struct.pack("<I", v) + struct.pack(">I", v)
def dirrec(extent, size, ident):
    r = bytes([34, 0]) + both32(extent) + both32(size) + bytes(7) + bytes([2, 0, 0]) + both16(1) + bytes([1, ident])
    return r

PVD, BOOTREC, TERM, PATH_L, PATH_M, ROOT, CATALOG, BOOT = 16, 17, 18, 19, 20, 21, 22, 23
image = bytearray(image)
struct.pack_into("<I", image, 517, BOOT)   # stamp_cd_lba: where the boot image starts on the CD
image = bytes(image)
boot_sectors = (len(image) + S - 1) // S
total = BOOT + boot_sectors
iso = bytearray(total * S)
def put(sector, data, at=0): iso[sector * S + at: sector * S + at + len(data)] = data

pvd = bytearray(S)
pvd[0] = 1; pvd[1:6] = b"CD001"; pvd[6] = 1
pvd[8:40] = b" " * 32
pvd[40:72] = b"TRIO-METAL".ljust(32)
pvd[80:88] = both32(total)
pvd[120:124] = both16(1); pvd[124:128] = both16(1); pvd[128:132] = both16(S)
pvd[132:140] = both32(10)
pvd[140:144] = struct.pack("<I", PATH_L); pvd[148:152] = struct.pack(">I", PATH_M)
pvd[156:190] = dirrec(ROOT, S, 0)
pvd[190:813] = b" " * (813 - 190)
for at in (813, 830, 847, 864): pvd[at:at + 17] = b"0" * 16 + b"\0"
pvd[881] = 1
put(PVD, pvd)

rec = bytearray(S)
rec[0] = 0; rec[1:6] = b"CD001"; rec[6] = 1
rec[7:39] = b"EL TORITO SPECIFICATION".ljust(32, b"\0")
rec[71:75] = struct.pack("<I", CATALOG)
put(BOOTREC, rec)

put(TERM, bytes([255]) + b"CD001" + bytes([1]))
put(PATH_L, bytes([1, 0]) + struct.pack("<I", ROOT) + struct.pack("<H", 1) + bytes([0, 0]))
put(PATH_M, bytes([1, 0]) + struct.pack(">I", ROOT) + struct.pack(">H", 1) + bytes([0, 0]))
put(ROOT, dirrec(ROOT, S, 0) + dirrec(ROOT, S, 1))

validation = bytearray(32)
validation[0] = 1; validation[30] = 0x55; validation[31] = 0xAA
validation[4:28] = b"trio".ljust(24, b"\0")
checksum = -sum(struct.unpack("<16H", bytes(validation))) & 0xFFFF
validation[28:30] = struct.pack("<H", checksum)
assert sum(struct.unpack("<16H", bytes(validation))) & 0xFFFF == 0
entry = bytearray(32)
entry[0] = 0x88                                    # bootable
entry[1] = 0                                       # no emulation
entry[2:4] = struct.pack("<H", 0)                  # load at the default, 0x7C0:0
entry[6:8] = struct.pack("<H", high_offset // 512)  # the low part only; wake.s reads the high part
entry[8:12] = struct.pack("<I", BOOT)
put(CATALOG, bytes(validation) + bytes(entry))
put(BOOT, image)

(out / "trio-metal.iso").write_bytes(iso)
field = env.get("TRIO_FIELD", "tests/metal/clock-and-timer.trio")
print(f"field: {field}" + ("  (stands on the canvas: stamped for pixels)" if canvas else ""))
print(f"image: {len(image)} bytes (low {high_offset} B, high {high_chunks} x 32 KB at 1 MB); iso: {len(iso)} bytes; out: {out}")
