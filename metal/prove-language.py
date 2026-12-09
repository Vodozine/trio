"""Local, deterministic Mother language proof: one binary, one boot, text-only changes.
No agent/model calls. Fixture HTTP only supplies handwritten Trio to the existing loader.
All evidence is isolated under artifacts/metal/language-pilot. No existing disk is used.
"""
import hashlib
import http.server
import json
import socket
import subprocess
import sys
import threading
import time
from pathlib import Path
from PIL import Image, ImageChops

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "artifacts" / "metal" / "language-pilot"
QEMU = Path(r"C:\Program Files\qemu\qemu-system-x86_64.exe")
ISO = ROOT / "artifacts" / "metal" / "trio-metal.iso"
OUT.mkdir(parents=True, exist_ok=True)
checks = []
requests = []


def check(name, ok, detail=""):
    checks.append({"name": name, "pass": bool(ok), "detail": detail})
    print(("PASS " if ok else "FAIL ") + name + (": " + detail if detail else ""), flush=True)


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def wait_for(needle, timeout=30):
    end = time.monotonic() + timeout
    while time.monotonic() < end:
        if serial.exists() and needle in serial.read_text(encoding="utf-8", errors="replace"):
            return True
        if q.poll() is not None:
            return False
        time.sleep(.1)
    return False


class Fixtures(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        prompt = self.rfile.read(int(self.headers.get("Content-Length", 0))).decode().strip()
        requests.append(prompt)
        if prompt in ("defined", "quiet"):
            name = "clock-defined.trio" if prompt == "defined" else "clock-quiet.trio"
            body = (ROOT / "fields" / name).read_bytes()
        elif prompt == "broken":
            body = b'field: missing-word\n\nthere: the field itself\nthat: text joining [absent]\nresult: [broken-face]\n'
        elif prompt == "cycle":
            body = b'field: cycle\n\nthere: the field itself\nthat: text joining [b]\nresult: [a]\n\nthere: the field itself\nthat: text joining [a]\nresult: [b]\n'
        else:
            self.send_error(400)
            return
        self.send_response(200)
        self.send_header("Content-Type", "text/plain; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Connection", "close")
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *args):
        pass


def command(text):
    mon.sendall((text + "\n").encode())
    time.sleep(.08)
    mon.settimeout(.1)
    try:
        mon.recv(16384)
    except socket.timeout:
        pass


def type_prompt(text):
    for ch in text:
        command("sendkey " + ch)
    command("sendkey ret")


def capture(name):
    ppm = OUT / (name + ".ppm")
    ppm.unlink(missing_ok=True)
    command("screendump " + ppm.as_posix())
    end = time.monotonic() + 5
    while time.monotonic() < end:
        try:
            img = Image.open(ppm).convert("RGB")
            img.load()
            img.save(ppm.with_suffix(".png"))
            return img
        except (FileNotFoundError, OSError):
            time.sleep(.1)
    raise RuntimeError("QEMU did not deliver a complete screendump")


if "--no-build" not in sys.argv:
    subprocess.run([sys.executable, str(ROOT / "metal" / "make-image.py"), str(ROOT / "fields" / "mother.trio")], check=True)

frozen_hash = sha(ISO)
disk = OUT / "scratch-disk.img"
disk.write_bytes(bytes(4 * 1024 * 1024))
serial = OUT / "serial.txt"
serial.unlink(missing_ok=True)
# Fail explicitly if the fixture port is busy; never disrupt another service.
server = http.server.ThreadingHTTPServer(("127.0.0.1", 8787), Fixtures)
threading.Thread(target=server.serve_forever, daemon=True).start()
with socket.socket() as sock:
    sock.bind(("127.0.0.1", 0))
    port = sock.getsockname()[1]
q = None
mon = None
try:
    q = subprocess.Popen([
        str(QEMU), "-cdrom", str(ISO), "-boot", "d",
        "-drive", f"file={disk},if=ide,index=0,media=disk,format=raw",
        "-netdev", "user,id=n0", "-device", "e1000,netdev=n0",
        "-m", "256", "-display", "none", "-serial", f"file:{serial}",
        "-monitor", f"tcp:127.0.0.1:{port},server,nowait",
        "-rtc", "base=2026-12-09T12:34:50,clock=vm",
    ])
    ready = wait_for("mother: ready", 30)
    check("Mother boots once", ready)
    if not ready:
        raise RuntimeError("Mother failed to boot")
    mon = socket.create_connection(("127.0.0.1", port), timeout=5)
    mon.recv(4096)
    type_prompt("defined")
    ok = wait_for('mother: settled "clock-defined": 9 of 9 intentions held')
    check("Trio-defined clock loaded after boot, 9/9 held", ok)
    first = capture("defined-first")
    time.sleep(2.1)
    second = capture("defined-ticking")
    # Exclude bars, cursor, status strip. Changes must be inside both actual clock views.
    check("Main clock changes actual framebuffer pixels",
          ImageChops.difference(first.crop((40, 120, 420, 285)), second.crop((40, 120, 420, 285))).getbbox() is not None)
    check("Second view of the same definition also ticks",
          ImageChops.difference(first.crop((40, 290, 420, 430)), second.crop((40, 290, 420, 430))).getbbox() is not None)
    type_prompt("quiet")
    ok = wait_for('mother: settled "clock-quiet": 6 of 6 intentions held')
    quiet = capture("quiet")
    check("Different format and layout loaded without reboot, 6/6 held", ok)
    gold = (232, 180, 74)
    colors = quiet.crop((0, 90, 800, 460)).getcolors(800 * 600) or []
    check("Quiet clock paints its Trio-chosen gold ink", sum(n for n, color in colors if color == gold) > 100)
    type_prompt("broken")
    check("Unknown reference refused by result name",
          wait_for('mother: settled "missing-word": 0 of 1 intentions held') and wait_for("binding refers to a missing result"))
    capture("missing-refusal")
    type_prompt("cycle")
    check("Cyclic definition refused without hanging",
          wait_for('mother: settled "cycle": 0 of 2 intentions held') and wait_for("binding is cyclic"))
    capture("cycle-refusal")
    type_prompt("defined")
    # Wait for a second occurrence, rather than matching the first load's witness.
    end = time.monotonic() + 20
    while time.monotonic() < end:
        if serial.read_text(encoding="utf-8", errors="replace").count('mother: settled "clock-defined": 9 of 9') >= 2:
            break
        time.sleep(.1)
    check("Mother accepts a valid definition again after both refusals",
          serial.read_text(encoding="utf-8", errors="replace").count('mother: settled "clock-defined": 9 of 9') >= 2)
    capture("defined-restored")
    check("Exactly the requested handwritten fixture texts were loaded", requests == ["defined", "quiet", "broken", "cycle", "defined"], repr(requests))
    check("Frozen Mother ISO unchanged throughout the single boot", sha(ISO) == frozen_hash, frozen_hash)
finally:
    if mon:
        try:
            command("quit")
        except OSError:
            pass
        mon.close()
    if q:
        try:
            q.wait(timeout=5)
        except subprocess.TimeoutExpired:
            q.kill()
            q.wait()
    server.shutdown()
    server.server_close()
    report = {"iso_sha256": frozen_hash, "iso_bytes": ISO.stat().st_size,
              "model_calls": 0, "boot_count": 1, "checks": checks}
    (OUT / "report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")

failed = sum(not c["pass"] for c in checks)
print(f"LANGUAGE_PILOT: {len(checks)-failed} passed, {failed} failed", flush=True)
sys.exit(1 if failed else 0)
