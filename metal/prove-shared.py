"""One-boot Mother shared-definition proof. No models and no existing user disk.
Mother owns one seven-intention clock definition; two saved child fields contain
only two and one projections. Both tick, survive a rejected replacement, and
show a new shared format with child files byte-identical on disk.
"""
import hashlib
import http.server
import json
import socket
import struct
import subprocess
import sys
import threading
import time
from pathlib import Path
from PIL import Image, ImageChops

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "artifacts" / "metal" / "shared-proof"
ISO = ROOT / "artifacts" / "metal" / "trio-metal.iso"
QEMU = Path(r"C:\Program Files\qemu\qemu-system-x86_64.exe")
OUT.mkdir(parents=True, exist_ok=True)
checks = []
definitions = (ROOT / "fields" / "mother-clock-definitions.trio").read_text(encoding="utf-8")
updated = definitions.replace('[hh] ":" [mm] ":" [ss]', '"Now " [hh] ":" [mm]')
assert updated != definitions
responses = {
    "definitions": definitions.encode(),
    "updated": updated.encode(),
    "left": (ROOT / "fields" / "shared-clock-left.trio").read_bytes(),
    "right": (ROOT / "fields" / "shared-clock-right.trio").read_bytes(),
    "bad": b'field: invalid\n\nthere: the field itself\nthat: text joining [b]\nresult: [a]\n\nthere: the field itself\nthat: text joining [a]\nresult: [b]\n',
}


def check(name, ok, detail=""):
    checks.append({"name": name, "pass": bool(ok), "detail": detail})
    print(("PASS " if ok else "FAIL ") + name + (": " + detail if detail else ""), flush=True)


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def witness():
    return serial.read_text(encoding="utf-8", errors="replace") if serial.exists() else ""


def wait_for(needle, count=1, timeout=25):
    end = time.monotonic() + timeout
    while time.monotonic() < end:
        if witness().count(needle) >= count:
            return True
        if q.poll() is not None:
            return False
        time.sleep(.1)
    return False


class Fixtures(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        prompt = self.rfile.read(int(self.headers.get("Content-Length", 0))).decode().strip()
        body = responses.get(prompt)
        if body is None:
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
    time.sleep(.07)
    mon.settimeout(.08)
    try:
        mon.recv(16384)
    except socket.timeout:
        pass


def type_prompt(text):
    keys = {" ": "spc", "/": "slash", "-": "minus"}
    for ch in text:
        command("sendkey " + keys.get(ch, ch))
    command("sendkey ret")


def capture(name):
    # A settlement witness precedes painting. Wait before requesting real framebuffer.
    time.sleep(1.2)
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
    raise RuntimeError("No complete framebuffer capture")


def pair():
    before = witness().count("mother: workspace right loaded")
    type_prompt("/pair shared-left shared-right")
    return wait_for("mother: workspace right loaded", before + 1)


def disk_entries():
    raw = disk.read_bytes()
    entries = {}
    for i in range(64):
        entry = raw[512 + 64 * i:512 + 64 * (i + 1)]
        name = entry[:32].split(b"\0", 1)[0].decode("utf-8", errors="replace")
        lba, size = struct.unpack_from("<QQ", entry, 32)
        flags = struct.unpack_from("<I", entry, 52)[0]
        if flags & 1:
            entries[name] = raw[lba * 512:lba * 512 + size]
    return entries


if "--no-build" not in sys.argv:
    subprocess.run([sys.executable, str(ROOT / "metal" / "make-image.py"), str(ROOT / "fields" / "mother.trio")], check=True)
frozen_hash = sha(ISO)
disk = OUT / "scratch-disk.img"
disk.write_bytes(bytes(4 * 1024 * 1024))
serial = OUT / "serial.txt"
serial.unlink(missing_ok=True)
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
        "-netdev", "user,id=n0", "-device", "e1000,netdev=n0", "-m", "256",
        "-display", "none", "-serial", f"file:{serial}",
        "-monitor", f"tcp:127.0.0.1:{port},server,nowait",
        "-rtc", "base=2026-12-09T12:34:10,clock=vm",
    ])
    ready = wait_for("mother: ready")
    check("Mother booted once", ready)
    if not ready:
        raise RuntimeError("Mother failed to boot")
    mon = socket.create_connection(("127.0.0.1", port), timeout=5)
    mon.recv(4096)
    type_prompt("left")
    check("Shared reference refused before installation",
          wait_for('mother: settled "shared-left": 0 of 2') and wait_for("Mother has no shared definitions installed"))
    capture("missing-definitions")
    type_prompt("definitions")
    check("Seven definitions loaded as Trio after boot", wait_for('mother: settled "clock-meanings": 7 of 7'))
    type_prompt("/define")
    check("Mother installed one canonical definition source", wait_for("mother: definitions installed: 7 intentions") and wait_for("generation 1"))
    type_prompt("/toss")
    check("Original live definition field tossed while Mother retains its scope", wait_for('mother: tossed "clock-meanings"'))
    type_prompt("left")
    check("Left field resolves shared results using only two local intentions", wait_for('mother: settled "shared-left": 2 of 2'))
    command("sendkey f2")
    check("Left source kept without importing definitions", wait_for("mother: kept shared-left.trio"))
    type_prompt("right")
    check("Right field resolves shared results using only one local intention", wait_for('mother: settled "shared-right": 1 of 1'))
    command("sendkey f2")
    check("Right source kept without importing definitions", wait_for("mother: kept shared-right.trio"))
    baseline_children = disk_entries()
    check("Both children loaded together", pair())
    first = capture("shared-first")
    time.sleep(1.2)
    ticking = capture("shared-ticking")
    for name, box in [("left", (20, 120, 380, 450)), ("right", (420, 120, 780, 450))]:
        check(name + " pane ticks from Mother's clock definition", ImageChops.difference(first.crop(box), ticking.crop(box)).getbbox() is not None)
    type_prompt("bad")
    check("Cyclic replacement read as unheld", wait_for('mother: settled "invalid": 0 of 2'))
    type_prompt("/define")
    check("Failed replacement leaves previous definitions intact", wait_for("mother: definitions refused:") and "generation 2" not in witness())
    check("Both original children work again after failed replacement", pair())
    capture("after-refusal")
    type_prompt("updated")
    check("Alternate shared definition loaded", wait_for('mother: settled "clock-meanings": 7 of 7', count=2))
    type_prompt("/define")
    check("Mother atomically replaced the definition source", wait_for("generation 2"))
    check("Same child files resolve the replacement", pair())
    capture("shared-updated")
    check("Same binary throughout all definition and field changes", sha(ISO) == frozen_hash, frozen_hash)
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

# Read the final scratch disk to establish byte identity, not merely matching names.
entries = disk_entries()
for prompt, name in [("left", "shared-left.trio"), ("right", "shared-right.trio")]:
    check(name + " has no imported intentions (loader trims outer whitespace)", entries.get(name) == responses[prompt].strip())
    check(name + " is byte-identical before and after shared replacements", entries.get(name) == baseline_children.get(name) and name in entries)

report = {"iso_sha256": frozen_hash, "iso_bytes": ISO.stat().st_size, "boot_count": 1,
          "model_calls": 0, "checks": checks, "shared_definition_intentions": 7,
          "child_intentions": [2, 1],
          "child_source_sha256": {name: hashlib.sha256(data).hexdigest() for name, data in entries.items()},
          "visual_verdict": "pending screenshot inspection"}
(OUT / "report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
failed = sum(not c["pass"] for c in checks)
print(f"SHARED_PROOF: {len(checks)-failed} passed, {failed} failed", flush=True)
sys.exit(1 if failed else 0)
