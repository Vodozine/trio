"""Store S1 in local QEMU (headless, no network). VM 108 is not touched.
Proves the ATA PIO primary master (ide0) disk hand and TRIOSTOR bare PNG store:
  1. Host cargo test passes (8/8: PNG, TRIOSTOR, foreign-disk guard, raster).
  2. Cat with NO disk -> 15 of 16 held (honest no-disk refusal, no regression).
  3. Cat with FOREIGN MBR disk -> 15 of 16 held, foreign-data refusal, disk SHA-256 untouched.
  4. Cat with BLANK 4 MB ide0 disk (Boot 1) -> 16 of 16 held, TRIOSTOR + cat.png written & verified.
  5. Host Python reads TRIOSTOR straight from the raw QEMU disk image, extracts cat.png,
     verifies CRC32, decodes with Pillow, and confirms 0/65,536 pixel diff vs bare 256x256 cat.
  6. Cat with the SAME disk (Boot 2) -> finds existing TRIOSTOR + verified cat.png on boot, 16 of 16.
  7. Clock (2 of 2) and browser still boot in 720x400 text mode, unchanged."""
import hashlib, re, socket, struct, subprocess, sys, time, zlib
from pathlib import Path
from PIL import Image

QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"
here = Path(__file__).resolve().parent
root = here.parent
out = root / "artifacts" / "metal"
out.mkdir(parents=True, exist_ok=True)
checks = []


def check(name, ok, detail=""):
    checks.append((name, ok))
    suffix = f"  ({detail})" if detail else ""
    print(("PASS " if ok else "FAIL ") + name + suffix, flush=True)


def build_iso(field):
    subprocess.run([sys.executable, str(here / "make-image.py"), str(field)],
                   check=True, stdout=subprocess.DEVNULL)


def boot(name, disk_path=None, wait=7):
    serial = out / f"store-s1-{name}-serial.txt"
    ppm = out / f"store-s1-{name}.ppm"
    serial.unlink(missing_ok=True)
    ppm.unlink(missing_ok=True)
    s = socket.socket()
    s.bind(("127.0.0.1", 0))
    port = s.getsockname()[1]
    s.close()
    cmd = [
        QEMU,
        "-cdrom", str(out / "trio-metal.iso"),
        "-boot", "d",
        "-m", "256",
        "-nic", "none",
        "-display", "none",
        "-serial", f"file:{serial}",
        "-monitor", f"tcp:127.0.0.1:{port},server,nowait",
    ]
    if disk_path is not None:
        cmd.extend(["-drive", f"file={disk_path},if=ide,index=0,media=disk,format=raw"])
    q = subprocess.Popen(cmd)
    try:
        time.sleep(wait)
        m = socket.create_connection(("127.0.0.1", port), timeout=5)
        time.sleep(0.3)
        m.recv(4096)
        m.sendall(f"screendump {ppm}\n".encode())
        time.sleep(1.5)
        m.sendall(b"quit\n")
        m.close()
        q.wait(timeout=5)
    except Exception:
        q.kill()
        q.wait()
    img = Image.open(ppm).convert("RGB")
    img.save(ppm.with_suffix(".png"))
    text = serial.read_text(encoding="utf-8", errors="replace") if serial.exists() else ""
    return text, img


# 1. Host unit tests (S0)
t = subprocess.run(["cargo", "test", "--lib", "--target", "x86_64-pc-windows-msvc"],
                   cwd=here, capture_output=True, text=True)
check("S0 host cargo test passes", t.returncode == 0,
      next((l.strip() for l in t.stdout.splitlines() if "test result:" in l), f"exit {t.returncode}"))
if t.returncode != 0:
    print(t.stdout)
    print(t.stderr)
    sys.exit(1)

# Build cat ISO once for all four cat disk tests
build_iso(root / "fields" / "cat.trio")

# 2. Cat with NO disk
nodisk_txt, nodisk_img = boot("nodisk", disk_path=None)
check("no disk: 15 of 16 intentions held", "15 of 16 intentions held" in nodisk_txt)
check("no disk: portrait refused honestly (no disk)",
      "the portrait" in nodisk_txt and "does not offer a disk" in nodisk_txt)
check("no disk: 800x600 cat still painted", nodisk_img.size == (800, 600) and "screen: painted 15 shapes" in nodisk_txt)

# 3. Cat with FOREIGN MBR disk (must refuse and leave disk 100% untouched)
mbr_path = out / "store-s1-foreign-mbr.img"
mbr_bytes = bytearray(4 * 1024 * 1024)  # 4 MB
mbr_bytes[0:16] = b"FAKE-BOOTLOADER!"
mbr_bytes[446:462] = bytes([0x80, 0x00, 0x02, 0x00, 0x83, 0xFE, 0xFF, 0xFF, 0x01, 0x00, 0x00, 0x00, 0x00, 0x20, 0x00, 0x00])
mbr_bytes[510] = 0x55
mbr_bytes[511] = 0xAA
mbr_path.write_bytes(mbr_bytes)
sha_before = hashlib.sha256(mbr_path.read_bytes()).hexdigest()

foreign_txt, foreign_img = boot("foreign", disk_path=mbr_path)
sha_after = hashlib.sha256(mbr_path.read_bytes()).hexdigest()
check("foreign MBR: 15 of 16 intentions held", "15 of 16 intentions held" in foreign_txt)
check("foreign MBR: refused honestly (foreign data)",
      "disk holds foreign data" in foreign_txt and "store: refused" in foreign_txt)
check("foreign MBR: zero bytes modified on disk", sha_before == sha_after,
      "SHA-256 identical" if sha_before == sha_after else f"{sha_before[:12]} != {sha_after[:12]}")

# 4. Cat with BLANK 4 MB ide0 disk (Boot 1 -> 16 of 16!)
blank_path = out / "store-s1-blank.img"
blank_path.write_bytes(bytes(4 * 1024 * 1024))

boot1_txt, boot1_img = boot("boot1", disk_path=blank_path, wait=8)
boot1_img.save(out / "store-s1-cat-16of16.png")
check("Boot 1 (blank ide0): identified ATA disk", "disk: ide0 " in boot1_txt)
check("Boot 1 (blank ide0): initialized TRIOSTOR & kept cat.png verified",
      "store: blank disk on ide0" in boot1_txt and "store: kept cat.png (196947 bytes at LBA 16," in boot1_txt and "gen 1, verified)" in boot1_txt)
check("Boot 1 (blank ide0): 16 of 16 intentions held",
      "16 of 16 intentions held" in boot1_txt and "uses pixels and a disk" in boot1_txt)
m_paint = re.search(r"screen: painted 15 shapes into (\d+)x(\d+) at \((\d+), (\d+)\)", boot1_txt)
bare500 = Image.open(out / "pixels-p2-bare-500.ppm").convert("RGB")
if m_paint:
    ox, oy, side = int(m_paint.group(3)), int(m_paint.group(4)), int(m_paint.group(1))
    crop = boot1_img.crop((ox, oy, ox + side, oy + side))
    diff500 = sum(1 for a, b in zip(bare500.getdata(), crop.getdata()) if a != b)
    check("Boot 1 (blank ide0): 500x500 cat matches bare raster identically",
          diff500 == 0, f"{diff500} / {side*side} pixels differ, at ({ox}, {oy})")
else:
    check("Boot 1 (blank ide0): 500x500 cat matches bare raster identically", False, "no painted line")

# 5. Host Python parses TRIOSTOR straight off the QEMU raw disk and extracts cat.png!
raw_disk = blank_path.read_bytes()
sb_magic = raw_disk[0:8]
sb_ver, sb_count, sb_next, sb_total, sb_gen = struct.unpack("<IIQQI", raw_disk[8:36])
sb_crc_stored = struct.unpack("<I", raw_disk[508:512])[0]
sb_crc_calc = zlib.crc32(raw_disk[0:508]) & 0xFFFFFFFF
check("Host extract: TRIOSTOR superblock valid",
      sb_magic == b"TRIOSTOR" and sb_ver == 1 and sb_count == 1 and sb_gen == 1 and sb_crc_stored == sb_crc_calc,
      f"entries={sb_count}, next_lba={sb_next}, gen={sb_gen}")

dir0 = raw_disk[512:512 + 64]
ename = dir0[0:32].split(b"\x00", 1)[0].decode("utf-8", errors="replace")
elba, elen, ecrc, eflags = struct.unpack("<QQII", dir0[32:56])
extracted = raw_disk[elba * 512: elba * 512 + elen]
calc_crc = zlib.crc32(extracted) & 0xFFFFFFFF
ext_path = out / "store-s1-extracted-cat.png"
ext_path.write_bytes(extracted)
ext_img = Image.open(ext_path)
ext_img.verify()
ext_img = Image.open(ext_path).convert("RGB")
ref256 = Image.open(out / "pixels-p2-bare-256.ppm").convert("RGB")
diff256 = sum(1 for a, b in zip(ext_img.getdata(), ref256.getdata()) if a != b)
check("Host extract: cat.png from QEMU disk decodes in Pillow & matches 256x256 cat 0 diff",
      ename == "cat.png" and elen == 196947 and ecrc == calc_crc and ext_img.size == (256, 256) and diff256 == 0,
      f"name={ename}, bytes={elen}, crc={ecrc:#010x}, diff={diff256}/65536")

# 6. Boot 2 on the SAME disk (reboot persistence!)
boot2_txt, boot2_img = boot("boot2", disk_path=blank_path, wait=8)
check("Boot 2 (same ide0): found existing TRIOSTOR & verified cat.png on boot",
      "store: found TRIOSTOR gen 1 (1 entries)" in boot2_txt
      and "store: existing cat.png (196947 bytes at LBA 16," in boot2_txt
      and "verified)" in boot2_txt)
check("Boot 2 (same ide0): 16 of 16 intentions held (gen 2, reused LBA 16)",
      "16 of 16 intentions held" in boot2_txt and "at LBA 16," in boot2_txt and "gen 2, verified)" in boot2_txt)

# 7. Regressions: clock & browser unchanged
build_iso(root / "tests" / "metal" / "clock-and-timer.trio")
clk_txt, clk_img = boot("clock", disk_path=None, wait=6)
check("clock: still 720x400 text mode & 2 of 2 held (never touches disk)",
      "2 of 2 intentions held" in clk_txt and "disk:" not in clk_txt and "screen:" not in clk_txt and clk_img.size == (720, 400))

build_iso(root / "fields" / "browser.trio")
br_txt, br_img = boot("browser", disk_path=None, wait=6)
check("browser: still 720x400 text mode (never touches disk)",
      "disk:" not in br_txt and "screen:" not in br_txt and br_img.size == (720, 400))

for label, txt in (("nodisk", nodisk_txt), ("foreign", foreign_txt), ("boot1", boot1_txt), ("boot2", boot2_txt)):
    print(f"\n===== {label} serial =====\n" + txt.strip()[:1200])

bad = sum(1 for _, ok in checks if not ok)
print(f"\nSTORE_S1_QEMU: {len(checks) - bad} passed, {bad} failed")
sys.exit(0 if bad == 0 else 1)
