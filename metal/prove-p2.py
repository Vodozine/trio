"""Pixels P2 in local QEMU (headless, no network). VM 108 is not touched.
Proves:
  1. Host unit tests pass (field reader + smooth 8x8 rasterizer + symmetry + modifier refusal).
  2. Bare-metal cat boots on QEMU 800x600x32, holds 15 of 16 (refusing only the store: no disk),
     and paints all 15 shapes into 500x500 with smooth edges.
  3. Live QEMU 500x500 framebuffer crop matches the host bare-metal raster 0/250,000 pixels diff.
  4. Bare-metal 256x256 raster is compared pixel-for-pixel against Windows store/cat.png
     (composited over black), reporting exact numerical metrics — not a feeling.
  5. Clock and browser still boot in text mode (720x400), unchanged."""
import re, socket, subprocess, sys, time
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
    print(("PASS " if ok else "FAIL ") + name + suffix)

def boot(name, field, wait=6):
    subprocess.run([sys.executable, str(here / "make-image.py"), str(field)], check=True, stdout=subprocess.DEVNULL)
    serial = out / f"pixels-p2-{name}-serial.txt"
    ppm = out / f"pixels-p2-{name}.ppm"
    serial.unlink(missing_ok=True); ppm.unlink(missing_ok=True)
    s = socket.socket(); s.bind(("127.0.0.1", 0)); port = s.getsockname()[1]; s.close()
    q = subprocess.Popen([QEMU, "-cdrom", str(out / "trio-metal.iso"), "-m", "256", "-nic", "none",
                          "-display", "none", "-serial", f"file:{serial}",
                          "-monitor", f"tcp:127.0.0.1:{port},server,nowait"])
    try:
        time.sleep(wait)
        m = socket.create_connection(("127.0.0.1", port), timeout=5); time.sleep(0.3); m.recv(4096)
        m.sendall(f"screendump {ppm}\n".encode()); time.sleep(1.5)
        m.sendall(b"quit\n"); m.close()
        q.wait(timeout=5)
    except Exception:
        q.kill(); q.wait()
    img = Image.open(ppm).convert("RGB")
    img.save(ppm.with_suffix(".png"))
    text = serial.read_text(encoding="utf-8", errors="replace") if serial.exists() else ""
    return text, img

# 1. Host unit tests (also exports pixels-p2-bare-256.ppm and pixels-p2-bare-500.ppm)
t = subprocess.run(["cargo", "test", "--lib", "--target", "x86_64-pc-windows-msvc"],
                   cwd=here, capture_output=True, text=True)
check("host cargo test passes", t.returncode == 0,
      next((l.strip() for l in t.stdout.splitlines() if "test result:" in l), f"exit {t.returncode}"))
if t.returncode != 0:
    print(t.stdout); print(t.stderr); sys.exit(1)

# 2. Boot cat in local QEMU
cat_serial, cat_img = boot("cat", root / "fields" / "cat.trio")
check("cat: BIOS switched on 800 x 600 at 32 bits", "screen: 800 x 600, 32 bits" in cat_serial)
check("cat: 15 of 16 intentions held", "15 of 16 intentions held" in cat_serial)
check("cat: the portrait refused honestly (no disk)",
      "the portrait" in cat_serial and "does not offer a disk" in cat_serial)
m_paint = re.search(r"screen: painted (\d+) shapes into (\d+)x(\d+) at \((\d+), (\d+)\)", cat_serial)
check("cat: painted 15 shapes into 500x500",
      m_paint is not None and m_paint.group(1) == "15" and m_paint.group(2) == "500",
      m_paint.group(0) if m_paint else "missing painted line")
check("cat: QEMU capture is 800 x 600", cat_img.size == (800, 600))

# 3. Verify QEMU 500x500 framebuffer crop matches host bare-metal 500x500 pixel-for-pixel
bare500 = Image.open(out / "pixels-p2-bare-500.ppm").convert("RGB")
bare500.save(out / "pixels-p2-bare-500.png")
if m_paint:
    ox, oy, side = int(m_paint.group(4)), int(m_paint.group(5)), int(m_paint.group(2))
    crop = cat_img.crop((ox, oy, ox + side, oy + side))
    b_px, c_px = list(bare500.getdata()), list(crop.getdata())
    qemu_diff = sum(1 for a, b in zip(b_px, c_px) if a != b)
    check("cat: live QEMU 500x500 crop matches host raster identically",
          qemu_diff == 0, f"{qemu_diff} / {len(b_px)} pixels differ")
    # Also verify smooth anti-aliased edge shades are present in the live QEMU capture
    uniq_cat = len(set(c_px))
    check("cat: live QEMU cat has smooth anti-aliased edges", uniq_cat > 40, f"{uniq_cat} distinct RGB shades")
else:
    check("cat: live QEMU 500x500 crop matches host raster identically", False, "no painted bounds")
    check("cat: live QEMU cat has smooth anti-aliased edges", False, "no painted bounds")

# 4. Pixel-for-pixel comparison at 256x256 against Windows store/cat.png
win_rgba = Image.open(root / "store" / "cat.png").convert("RGBA")
win_bg = Image.new("RGBA", win_rgba.size, (0, 0, 0, 255))
win256 = Image.alpha_composite(win_bg, win_rgba).convert("RGB")
bare256 = Image.open(out / "pixels-p2-bare-256.ppm").convert("RGB")
bare256.save(out / "pixels-p2-bare-256.png")

W, H = win256.size
w_px = win256.load()
b_px = bare256.load()

total = W * H
exact = 0
near2 = 0
sum_abs = 0
sum_sq = 0
max_ch_diff = 0
interior_total = 0
interior_diff = 0

diff_img = Image.new("RGB", (W, H), (0, 0, 0))
d_px = diff_img.load()

for y in range(H):
    for x in range(W):
        wr, wg, wb = w_px[x, y]
        br, bg, bb = b_px[x, y]
        dr, dg, db = abs(wr - br), abs(wg - bg), abs(wb - bb)
        m = max(dr, dg, db)
        if m == 0:
            exact += 1
        if m <= 2:
            near2 += 1
        sum_abs += dr + dg + db
        sum_sq += dr * dr + dg * dg + db * db
        if m > max_ch_diff:
            max_ch_diff = m
        d_px[x, y] = (min(255, dr * 4), min(255, dg * 4), min(255, db * 4))

        # Interior check: a pixel whose 3x3 neighborhood in Windows cat.png is flat (not an edge)
        if 1 <= x < W - 1 and 1 <= y < H - 1:
            c0 = w_px[x, y]
            if all(w_px[x + dx, y + dy] == c0 for dy in (-1, 0, 1) for dx in (-1, 0, 1)):
                interior_total += 1
                if (br, bg, bb) != c0:
                    interior_diff += 1

mae = sum_abs / (total * 3.0)
rmse = (sum_sq / (total * 3.0)) ** 0.5
exact_pct = 100.0 * exact / total
diff_pixels = total - exact

# Build side-by-side comparison PNG: Windows 256 | Bare 256 | Diff x4
strip_cmp = Image.new("RGB", (W * 3 + 16, H), (32, 32, 32))
strip_cmp.paste(win256, (0, 0))
strip_cmp.paste(bare256, (W + 8, 0))
strip_cmp.paste(diff_img, (W * 2 + 16, 0))
strip_cmp.save(out / "pixels-p2-compare.png")

print("\n===== 256x256 pixel-for-pixel vs Windows store/cat.png (over black) =====")
print(f"total pixels:     {total}")
print(f"exact RGB match:  {exact} ({exact_pct:.2f}%)")
print(f"differing pixels: {diff_pixels} ({100.0 * diff_pixels / total:.2f}%)")
print(f"within <=2/ch:    {near2} ({100.0 * near2 / total:.2f}%)")
print(f"interior flat px: {interior_total - interior_diff} / {interior_total} exact ({interior_diff} differ)")
print(f"mean abs diff:    {mae:.3f} / 255 per channel")
print(f"RMSE:             {rmse:.3f} / 255 per channel")
print(f"max channel diff: {max_ch_diff} / 255")

check("256x256 vs Windows cat.png: 100% of flat interior pixels match exactly",
      interior_diff == 0, f"{interior_diff} / {interior_total} interior pixels differ")
check("256x256 vs Windows cat.png: >93% exact pixels & MAE < 2.0/255",
      exact_pct > 93.0 and mae < 2.0, f"{exact_pct:.2f}% exact, MAE {mae:.3f}/255")

# 5. Regression checks: clock and browser stay text mode, unchanged
clock_serial, clock_img = boot("clock", root / "tests" / "metal" / "clock-and-timer.trio")
check("clock: still text mode (720 x 400) and 2 of 2 held",
      "screen:" not in clock_serial and "2 of 2 intentions held" in clock_serial and clock_img.size == (720, 400))

browser_serial, browser_img = boot("browser", root / "fields" / "browser.trio")
check("browser: still text mode (720 x 400)",
      "screen:" not in browser_serial and browser_img.size == (720, 400))

print("\n===== cat serial =====\n" + cat_serial.strip()[:2500])
bad = sum(1 for _, ok in checks if not ok)
print(f"\nPIXELS_P2_QEMU: {len(checks) - bad} passed, {bad} failed")
sys.exit(0 if bad == 0 else 1)
