"""Pixels P1 in local QEMU (headless, no network). Builds and boots three images:
  cat      fields/cat.trio          stamped for the canvas: wake asks the BIOS for pixels
  clock    tests/metal/clock-and-timer.trio   must still start in text, unchanged
  browser  fields/browser.trio      must still start in text, unchanged
Keeps each one's COM1 witness and a screen capture in artifacts/metal/pixels-p1-*,
and checks what the serial line says. VM 108 is not touched."""
import socket, subprocess, sys, time
from pathlib import Path

QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"
here = Path(__file__).resolve().parent
root = here.parent
out = root / "artifacts" / "metal"
checks = []

def check(name, ok):
    checks.append((name, ok))
    print(("PASS " if ok else "FAIL ") + name)

def boot(name, field, wait=6):
    subprocess.run([sys.executable, str(here / "make-image.py"), str(field)], check=True, stdout=subprocess.DEVNULL)
    serial = out / f"pixels-p1-{name}-serial.txt"
    ppm = out / f"pixels-p1-{name}.ppm"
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
    try:
        from PIL import Image
        img = Image.open(ppm); img.save(ppm.with_suffix(".png"))
        size = img.size
    except Exception as e:
        print("png:", e); size = None
    text = serial.read_text(encoding="utf-8", errors="replace") if serial.exists() else ""
    return text, size

cat, cat_size = boot("cat", root / "fields" / "cat.trio")
check("cat: the BIOS switched on 800 x 600 at 32 bits", "screen: 800 x 600, 32 bits" in cat)
check("cat: the strip was painted on pixels", "screen: painted" in cat)
check("cat: the capture is 800 x 600", cat_size == (800, 600))
check("cat: whisker four is named, or counted (no silent cut)", "whisker four" in cat or "more not holdable" in cat)

clock, clock_size = boot("clock", root / "tests" / "metal" / "clock-and-timer.trio")
check("clock: no pixel mode asked for (text, as before)", "screen:" not in clock)
check("clock: 2 of 2 intentions held", "2 of 2 intentions held" in clock)
check("clock: the capture is text mode (720 x 400)", clock_size == (720, 400))

browser, browser_size = boot("browser", root / "fields" / "browser.trio")
check("browser: no pixel mode asked for (text, as before)", "screen:" not in browser)
check("browser: the capture is text mode (720 x 400)", browser_size == (720, 400))

for name, text in (("cat", cat), ("clock", clock), ("browser", browser)):
    print(f"\n===== {name} serial =====\n" + text.strip()[:2500])
bad = sum(1 for _, ok in checks if not ok)
print(f"\nPIXELS_P1_QEMU: {len(checks) - bad} passed, {bad} failed")
