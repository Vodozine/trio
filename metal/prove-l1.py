"""L1 proof in local QEMU: the loader lifts the high part above 1 MB, from a CD and a disk.

Builds the browser image with TRIO_LOADER_PAD bytes of a known pattern built in (default
2 MiB), so the image runs far past the old 0x70000 real-mode ceiling, then boots it twice:
  - from the ISO   (El Torito loads the low part; wake reads 2048-byte CD sectors),
  - from the raw disk image (BIOS loads one sector; wake reads 512-byte sectors).
Each boot must say `loader: pad N bytes intact` (read back with volatile reads at boot),
hold the browser field 6 of 6, and still cross https://example.com in TLS 1.3.
Finally the image is rebuilt with no pad, as a normal build.
Usage: python prove-l1.py [pad_bytes]"""
import os, subprocess, sys, time
from pathlib import Path

QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"
here = Path(__file__).resolve().parent
out = here.parent / "artifacts" / "metal"
field = here.parent / "fields" / "browser.trio"
pad = int(sys.argv[1]) if len(sys.argv) > 1 else 2 * 1024 * 1024
checks = []


def check(name, ok):
    checks.append((name, ok))
    print(("PASS " if ok else "FAIL ") + name, flush=True)


def build(pad_bytes):
    env = dict(os.environ, TRIO_LOADER_PAD=str(pad_bytes))
    r = subprocess.run([sys.executable, str(here / "make-image.py"), str(field)], env=env,
                       capture_output=True, text=True)
    line = (r.stdout.strip().splitlines() or [""])[-1]
    print("  build:", line)
    return r.returncode == 0, line


def boot(kind, seconds=60):
    serial = out / f"loader-l1-{kind}-serial.txt"
    serial.unlink(missing_ok=True)
    media = (["-cdrom", str(out / "trio-metal.iso")] if kind == "cd" else
             ["-drive", f"file={out / 'trio-metal.img'},format=raw,if=ide,index=0,media=disk,snapshot=on"])
    q = subprocess.Popen([QEMU, "-cpu", "max", *media, "-m", "512", "-rtc", "base=utc",
                          "-netdev", "user,id=n0", "-device", "e1000,netdev=n0", "-display", "none",
                          "-serial", f"file:{serial}", "-no-reboot"])
    end = time.time() + seconds
    text = ""
    while time.time() < end:
        text = serial.read_text(encoding="utf-8", errors="replace") if serial.exists() else ""
        if "nav[boot 1/1]" in text:
            break
        time.sleep(0.5)
    time.sleep(1)
    q.kill()
    q.wait()
    return serial.read_text(encoding="utf-8", errors="replace") if serial.exists() else ""


ok, line = build(pad)
check(f"build with a {pad}-byte pad", ok)
size = int(line.split("image: ")[1].split(" bytes")[0]) if "image: " in line else 0
check(f"image is far past the old 0x70000 ceiling ({size} bytes > 0x70000 - 0x7C00 = 427008)", size > 427008)

for kind in ("cd", "disk"):
    t = boot(kind)
    lines = [l for l in t.splitlines() if l.startswith(("loader:", "nav[boot"))]
    for l in lines:
        print(f"  {kind}: {l[:140]}")
    check(f"{kind}: loader says the whole pad arrived intact above 1 MB", f"loader: pad {pad} bytes intact" in t)
    check(f"{kind}: browser field held 6 of 6", "6 of 6 intentions held" in t)
    check(f"{kind}: boot https://example.com still crosses in TLS 1.3", "nav[boot 1/1]: https://example.com -> HTTP 200" in t)

ok, _ = build(0)
check("rebuilt as a normal image (no pad)", ok)

bad = sum(1 for _, ok in checks if not ok)
print(f"\nLOADER_L1_QEMU: {len(checks) - bad} passed, {bad} failed")
sys.exit(1 if bad else 0)
