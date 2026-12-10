"""Harbour part 3 on metal: one ISO, one boot, fields only. No models, no user disk.
Mother holds an environment as a definition ([mother.crc-room]); a child field names a
ship by the Keep ([harbour.crc32-le]) and Mother runs it through the native hand. The
environment is redefined at runtime and the same child is refused before entry. The
network carries only field text from a local fixture; the ships are read from a fresh
TRIOSTOR scratch disk after boot. Replaces prove-native.py (the TRIO_NATIVE_PROOF hook).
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
import zlib
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "artifacts" / "metal" / "harbour-proof"
ISO = ROOT / "artifacts" / "metal" / "trio-metal.iso"
SHIPS = ROOT / "artifacts" / "harbour"
NATIVE = ROOT / "tests" / "native"
QEMU = Path(r"C:\Program Files\qemu\qemu-system-x86_64.exe")
OUT.mkdir(parents=True, exist_ok=True)
checks = []


def child(name, ship, reading='"123456789"', room="crc-room"):
    return (f"field: {name}\n\nthere: inside [mother.{room}]\nthat: {reading}, through [harbour.{ship}]\n"
            f"result: [checksum]\n").encode()


responses = {
    "room": (NATIVE / "mother-room-4096.trio").read_bytes(),
    "small": (NATIVE / "mother-room-8.trio").read_bytes(),
    "display": (NATIVE / "mother-with-display.trio").read_bytes(),
    "sum": (NATIVE / "checksum.trio").read_bytes(),
    "sumbe": child("native-checksum-be", "crc32-be"),
    "liar": child("native-liar", "crc32-liar"),
    "stranger": child("native-stranger", "crc32-nobody"),
    "elsewhere": child("native-elsewhere", "crc32-le", room="no-room"),
    "clip": child("native-clip", "crc32-le", reading="[clip]"),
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


def ask(prompt, field_name):
    """Types a prompt and returns the new witness text from that settlement onward."""
    before = witness().count(f'mother: settled "{field_name}"')
    mark = len(witness())
    type_prompt(prompt)
    ok = wait_for(f'mother: settled "{field_name}"', before + 1)
    return ok, witness()[mark:]


def define():
    mark = len(witness())
    type_prompt("/define")
    wait_for("mother: definitions", witness().count("mother: definitions") + 1)
    return witness()[mark:]


def triostor(path, entries, sectors=8192):
    disk = bytearray(sectors * 512)
    lba = 16
    for slot, (name, data) in enumerate(entries):
        disk[lba * 512: lba * 512 + len(data)] = data
        e = name.encode().ljust(32, b"\0") + struct.pack("<QQII", lba, len(data), zlib.crc32(data), 1)
        disk[512 + slot * 64: 512 + slot * 64 + 64] = e.ljust(64, b"\0")
        lba += (len(data) + 511) // 512
    sb = bytearray(512)
    sb[0:36] = b"TRIOSTOR" + struct.pack("<IIQQI", 1, len(entries), lba, sectors, 1)
    sb[508:512] = struct.pack("<I", zlib.crc32(bytes(sb[:508])))
    disk[0:512] = sb
    path.write_bytes(disk)


# The ships come from the Windows half's build; Mother's image must hold none of them.
w = subprocess.run(["powershell", "-ExecutionPolicy", "Bypass", "-File", str(ROOT / "tools" / "test-native.ps1")],
                   cwd=ROOT, capture_output=True, text=True)
check("Windows native half builds the ships and passes", w.returncode == 0,
      next((l.strip() for l in reversed(w.stdout.splitlines()) if "passed" in l), w.stdout[-200:]))
kept = dict(l.split() for l in (SHIPS / "kept.txt").read_text().splitlines() if l.strip())
files = {n: (SHIPS / f"{n}.trioshp").read_bytes() for n in ("crc32-le", "crc32-be", "crc32-liar")}
for n, b in files.items():
    assert hashlib.sha256(b).hexdigest() == kept[n], n
keep = "".join(f"{n} {kept[n]}\n" for n in files).encode()
disk = OUT / "scratch-disk.img"
triostor(disk, [(f"{n}.trioshp", b) for n, b in files.items()] + [("keep.ships", keep)])

if "--no-build" not in sys.argv:
    subprocess.run([sys.executable, str(ROOT / "metal" / "make-image.py"), str(ROOT / "fields" / "mother.trio")],
                   check=True, stdout=subprocess.DEVNULL)
frozen_hash = sha(ISO)
iso = ISO.read_bytes()
check("Mother's ISO holds no ship payload or Keep hash",
      all(b[64:320] not in iso and kept[n].encode() not in iso and bytes.fromhex(kept[n]) not in iso for n, b in files.items()))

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
    ])
    ready = wait_for("mother: ready")
    check("Mother booted once", ready)
    if not ready:
        raise RuntimeError("Mother failed to boot")
    mon = socket.create_connection(("127.0.0.1", port), timeout=5)
    mon.recv(4096)

    ok, seen = ask("sum", "native-checksum")
    check("Ship refused before Mother holds the environment",
          ok and 'settled "native-checksum": 0 of 1' in seen and "refused: Mother holds no environment by that name (held 0)" in seen)

    ok, seen = ask("room", "mother-harbour-definitions")
    check("4096-byte environment read as a field after boot", ok and "1 of 1" in seen)
    seen = define()
    check("Mother installed the environment", "definitions installed: 1 intention" in seen and "generation 1" in seen, seen.strip()[:160])

    ok, seen = ask("sum", "native-checksum")
    check("[harbour.crc32-le] in [mother.crc-room] holds, check vector 2639f4cb (CBF43926 little-endian)",
          ok and 'settled "native-checksum": 1 of 1' in seen
          and "ship [crc32-le] = 2639f4cb in 4096 bytes of working memory, grants released (held 0)" in seen)

    ok, seen = ask("sumbe", "native-checksum-be")
    check("Big-endian ship gives cbf43926 with no rebuild", ok and "1 of 1" in seen and "ship [crc32-be] = cbf43926" in seen)

    ok, seen = ask("liar", "native-liar")
    check("Lying ship refused at runtime, grants released",
          ok and "0 of 1" in seen and "refused: invalid returned count: consumed (held 0)" in seen)

    ok, seen = ask("stranger", "native-stranger")
    check("Ship the Keep does not name is refused", ok and "0 of 1" in seen and "the Keep names no ship by that name" in seen)

    ok, seen = ask("elsewhere", "native-elsewhere")
    check("Environment Mother does not hold is refused", ok and "0 of 1" in seen and "Mother holds no environment by that name" in seen)

    ok, seen = ask("clip", "native-clip")
    check("[clip] through a ship with no clip in the field refused, never run",
          ok and "0 of 1" in seen and "its material [clip]" in seen and "mother: ship [" not in seen, seen.strip()[-160:])

    ok, seen = ask("display", "mother-bad-definitions")
    seen = define()
    check("Definitions with a display refused; generation 1 kept",
          "definitions refused:" in seen and "generation 2" not in witness())
    ok, seen = ask("sum", "native-checksum")
    check("Same child still holds after the refused replacement", ok and "= 2639f4cb in 4096 bytes" in seen)

    ok, seen = ask("small", "mother-harbour-definitions")
    seen = define()
    check("8-byte environment installed at runtime (generation 2)", "generation 2" in seen, seen.strip()[:160])
    ok, seen = ask("sum", "native-checksum")
    check("Same child, same ISO: refused before entry with 8 bytes, nothing held",
          ok and 'settled "native-checksum": 0 of 1' in seen and "refused: insufficient scratch grant (held 0)" in seen)

    ok, seen = ask("room", "mother-harbour-definitions")
    define()
    ok, seen = ask("sum", "native-checksum")
    check("Redefined back to 4096 bytes (generation 3): holds again", "generation 3" in witness() and ok and "= 2639f4cb" in seen)
    check("Same binary throughout", sha(ISO) == frozen_hash, frozen_hash)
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

report = {"iso_sha256": frozen_hash, "iso_bytes": ISO.stat().st_size, "boot_count": 1, "model_calls": 0,
          "ships": {n: kept[n] for n in files}, "checks": checks}
(OUT / "report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
failed = sum(not c["pass"] for c in checks)
print(f"HARBOUR_PROOF: {len(checks)-failed} passed, {failed} failed", flush=True)
sys.exit(1 if failed else 0)
