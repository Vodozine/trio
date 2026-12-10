"""Video decode on metal: one ISO, one boot, fields only. No models, no user disk.
Mother holds [mother.video-room] as a definition; the decode field names a clip on the disk,
[clip], through [harbour.mjpeg], at a time, and the frame shown inside the preview window. The ship,
its Keep line and the clip live on a fresh TRIOSTOR scratch disk; Mother's image holds none of
them. The frame Mother shows must be byte-identical to the frame the Windows half decoded with
the same ship, and every unobscured preview pixel must match it.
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

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "artifacts" / "metal" / "decode-proof"
ISO = ROOT / "artifacts" / "metal" / "trio-metal.iso"
SHIPS = ROOT / "artifacts" / "harbour"
CLIP = ROOT / "tests" / "native" / "clip" / "sample.avi"
QEMU = Path(r"C:\Program Files\qemu\qemu-system-x86_64.exe")
OUT.mkdir(parents=True, exist_ok=True)
checks = []
CURSOR = (397, 297, 416, 320)  # the real PS/2 pointer overlay at the screen centre

decode = (ROOT / "fields" / "video-editor-decode.trio").read_text(encoding="utf-8").replace("\r\n", "\n")
room = (ROOT / "fields" / "video-room.trio").read_text(encoding="utf-8").replace("\r\n", "\n")
assert "65536 bytes" in room and "at 0 ms" in decode
responses = {
    "room": room.encode(),
    "small": room.replace("65536 bytes", "8 bytes").encode(),
    "show": decode.encode(),
    "later": decode.replace("at 0 ms", "at 800 ms").encode(),
    "beyond": decode.replace("at 0 ms", "at 1000 ms").encode(),
    "gone": decode.replace('a clip "sample.avi"', 'a clip "missing.avi"').encode(),
    "stray": decode.replace("that: [clip], through", "that: [tape], through").encode(),
}


def check(name, ok, detail=""):
    checks.append({"name": name, "pass": bool(ok), "detail": detail})
    print(("PASS " if ok else "FAIL ") + name + (": " + detail if detail else ""), flush=True)


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def witness():
    return serial.read_text(encoding="utf-8", errors="replace") if serial.exists() else ""


def wait_for(needle, count=1, timeout=30):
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


def ask(prompt, field_name="video-editor-decode"):
    before = witness().count(f'mother: settled "{field_name}"')
    mark = len(witness())
    type_prompt(prompt)
    ok = wait_for(f'mother: settled "{field_name}"', before + 1)
    time.sleep(.3)
    return ok, witness()[mark:]


def define():
    mark = len(witness())
    type_prompt("/define")
    wait_for("mother: definitions", witness().count("mother: definitions") + 1)
    return witness()[mark:]


def capture(name):
    path = OUT / (name + ".ppm")
    path.unlink(missing_ok=True)
    command("screendump " + path.as_posix())
    end = time.monotonic() + 5
    while time.monotonic() < end:
        try:
            im = Image.open(path).convert("RGB")
            im.load()
            im.save(path.with_suffix(".png"))
            return im
        except (OSError, FileNotFoundError):
            time.sleep(.1)
    raise RuntimeError("No complete framebuffer")


def in_cursor(x, y):
    return CURSOR[0] <= x <= CURSOR[2] and CURSOR[1] <= y <= CURSOR[3]


def black_box(im):
    """The preview's black stage. The 4:3 frame is letterboxed inside the wide preview, so the
    stage's left and right bars are pure black from its top to its bottom: walk them out."""
    W, H = im.size
    px = im.load()
    xl, xr, ym = int(W * .26) + 6, int(W * .98) - 6, int(H * .4)
    if px[xl, ym] != (0, 0, 0) or px[xr, ym] != (0, 0, 0):
        return None
    top = ym
    while top > 0 and px[xl, top - 1] == (0, 0, 0):
        top -= 1
    bottom = ym
    while bottom < H - 1 and px[xl, bottom + 1] == (0, 0, 0):
        bottom += 1
    while xl > 0 and px[xl - 1, ym] == (0, 0, 0):
        xl -= 1
    while xr < W - 1 and px[xr + 1, ym] == (0, 0, 0):
        xr += 1
    return xl, top, xr - xl + 1, bottom - top + 1


def fit(w, h, bw, bh):
    return (bw, max(1, h * bw // w)) if w * bh > h * bw else (max(1, w * bh // h), bh)


def pixels_match(im, bmp_path):
    box = black_box(im)
    if box is None:
        return None, 0
    x, y, w, h = box
    ref = Image.open(bmp_path).convert("RGB")
    dw, dh = fit(ref.width, ref.height, w, h)
    ox, oy = x + (w - dw) // 2, y + (h - dh) // 2
    got, want = im.load(), ref.load()
    bad = total = 0
    for dy in range(dh):
        for dx in range(dw):
            if in_cursor(ox + dx, oy + dy):
                continue
            total += 1
            if got[ox + dx, oy + dy] != want[dx * ref.width // dw, dy * ref.height // dh]:
                bad += 1
    return bad, total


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


# The Windows half builds the ship and decodes the reference frames with it.
w = subprocess.run(["powershell", "-ExecutionPolicy", "Bypass", "-File", str(ROOT / "tools" / "test-decode.ps1")],
                   cwd=ROOT, capture_output=True, text=True)
check("Windows decode half builds the ship and passes", w.returncode == 0,
      next((l.strip() for l in reversed(w.stdout.splitlines()) if "passed" in l), w.stdout[-300:] + w.stderr[-300:]))
kept = dict(l.split() for l in (SHIPS / "kept.txt").read_text().splitlines() if l.strip())
ship = (SHIPS / "mjpeg.trioshp").read_bytes()
assert hashlib.sha256(ship).hexdigest() == kept["mjpeg"]
clip = CLIP.read_bytes()
frame0, frame4 = SHIPS / "mjpeg-frame0.bmp", SHIPS / "mjpeg-frame4.bmp"
crc0, crc4 = zlib.crc32(frame0.read_bytes()), zlib.crc32(frame4.read_bytes())
disk = OUT / "scratch-disk.img"
triostor(disk, [("mjpeg.trioshp", ship), ("keep.ships", f"mjpeg {kept['mjpeg']}\n".encode()), ("sample.avi", clip)])

if "--no-build" not in sys.argv:
    subprocess.run([sys.executable, str(ROOT / "metal" / "make-image.py"), str(ROOT / "fields" / "mother.trio")],
                   check=True, stdout=subprocess.DEVNULL)
frozen_hash = sha(ISO)
iso = ISO.read_bytes()
check("Mother's ISO holds no ship payload, Keep hash or clip",
      ship[64:320] not in iso and kept["mjpeg"].encode() not in iso and bytes.fromhex(kept["mjpeg"]) not in iso
      and clip[:4096] not in iso and clip[-4096:] not in iso)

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

    ok, seen = ask("show")
    check("Before [mother.video-room] exists: clip and windows hold, ship and frame refused",
          ok and 'settled "video-editor-decode": 4 of 6' in seen and "Mother holds no environment by that name" in seen,
          seen.strip()[-200:])

    ok, seen = ask("room", "video-room")
    check("65536-byte environment read as a field after boot", ok and "1 of 1" in seen)
    seen = define()
    check("Mother installed [video-room]", "definitions installed: 1 intention" in seen and "generation 1" in seen, seen.strip()[:160])

    ok, seen = ask("show")
    check("The decode field holds 6 of 6", ok and 'settled "video-editor-decode": 6 of 6' in seen, seen.strip()[-300:])
    check("Ship read the clip from the disk, grants released",
          'ship [mjpeg] read "sample.avi" at 0 ms: 230454 bytes in 65536 bytes of working memory' in seen and "grants released (held 0)" in seen)
    check("Mother's frame is byte-identical to the Windows ship's frame 0", f"320x240 BMP, 230454 bytes, CRC32 0x{crc0:08X}" in seen,
          f"0x{crc0:08X}")
    im = capture("metal-decode-0ms")
    bad, total = pixels_match(im, frame0)
    check("Every unobscured preview pixel matches frame 0", bad == 0 and total > 10000, f"{bad}/{total} differ")

    ok, seen = ask("later")
    check("At 800 ms: a different frame, still the same bytes as Windows",
          ok and "6 of 6" in seen and f"CRC32 0x{crc4:08X}" in seen and crc4 != crc0, f"0x{crc4:08X}")
    im = capture("metal-decode-800ms")
    bad, total = pixels_match(im, frame4)
    check("Every unobscured preview pixel matches the 800 ms frame", bad == 0 and total > 10000, f"{bad}/{total} differ")

    ok, seen = ask("beyond")
    check("At 1000 ms (past the clip): the ship refuses, nothing shown",
          ok and "4 of 6" in seen and "module reported error 0x80000013 (held 0)" in seen and "(held 0)" in seen)
    im = capture("metal-decode-beyond")
    check("Old frame pixels are gone after the refusal", pixels_match(im, frame4)[0] != 0)

    ok, seen = ask("gone")
    check("A clip the disk does not hold is refused, the ship never sails",
          ok and "3 of 6" in seen and "its material is not in the store" in seen and "read \"missing.avi\"" not in seen,
          seen.strip()[-200:])

    ok, seen = ask("stray")
    check("Reading a name no intention carries is refused before any ship runs",
          ok and "of 6" in seen and "6 of 6" not in seen and "mother: ship [" not in seen, seen.strip()[-200:])

    ok, seen = ask("small", "video-room")
    seen = define()
    check("8-byte environment installed at runtime (generation 2)", "generation 2" in seen, seen.strip()[:160])
    ok, seen = ask("show")
    check("Same field, same ISO: refused before entry with 8 bytes, nothing held",
          ok and "4 of 6" in seen and "refused: insufficient scratch grant (held 0)" in seen)

    ok, seen = ask("room", "video-room")
    define()
    ok, seen = ask("show")
    check("Redefined back to 65536 bytes (generation 3): frame 0 again",
          "generation 3" in witness() and ok and "6 of 6" in seen and f"CRC32 0x{crc0:08X}" in seen)
    im = capture("metal-decode-again")
    bad, total = pixels_match(im, frame0)
    check("Preview pixels match frame 0 again", bad == 0 and total > 10000, f"{bad}/{total} differ")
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
          "ship": {"mjpeg": kept["mjpeg"]}, "clip_sha256": hashlib.sha256(clip).hexdigest(),
          "frames": {"0ms": f"0x{crc0:08X}", "800ms": f"0x{crc4:08X}"}, "checks": checks}
(OUT / "report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
failed = sum(not c["pass"] for c in checks)
print(f"DECODE_PROOF: {len(checks)-failed} passed, {failed} failed", flush=True)
sys.exit(1 if failed else 0)
