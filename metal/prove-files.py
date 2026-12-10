"""File selection on metal: one ISO, one boot, fields only. No models, no user disk.
The files field lists two clips; rows are clicked with the PS/2 pointer. Choosing a row must
stop the playhead, stand it at the start of that clip and show its first frame; Play and the
space key then play the chosen clip. Every frame Mother witnesses must be byte-identical to
the frame the Windows half decoded with the same ship (tests/native/clip/screen.crc and
artifacts/harbour/play-frame-<ms>.bmp from tools/test-decode.ps1).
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
OUT = ROOT / "artifacts" / "metal" / "files-proof"
ISO = ROOT / "artifacts" / "metal" / "trio-metal.iso"
SHIPS = ROOT / "artifacts" / "harbour"
CLIP = ROOT / "tests" / "native" / "clip" / "sample.avi"
QEMU = Path(r"C:\Program Files\qemu\qemu-system-x86_64.exe")
OUT.mkdir(parents=True, exist_ok=True)
checks = []
CURSOR = (397, 297, 416, 320)  # the real PS/2 pointer overlay at the screen centre

play = (ROOT / "fields" / "video-editor-play.trio").read_text(encoding="utf-8").replace("\r\n", "\n")
room = (ROOT / "fields" / "video-room.trio").read_text(encoding="utf-8").replace("\r\n", "\n")
assert "65536 bytes" in room and "at [playhead]" in play
responses = {
    "room": room.encode(),
    "small": room.replace("65536 bytes", "8 bytes").encode(),
    "play": play.encode(),
    "nospace": play.replace("\n\nthere: the space key\nthat: a hand-hold for play and stop\nresult: [space]", "").encode(),
    "stray": play.replace("a playhead over [clip]", "a playhead over [tape]").encode(),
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


def ask(prompt, field_name="video-editor-play"):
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




def move_to(x, y):
    """Home the PS/2 pointer at the top-left corner, then walk to (x, y) in small steps."""
    for _ in range(30):
        command("mouse_move -60 -60")
    rx, ry = x, y
    while rx or ry:
        sx, sy = min(40, rx), min(40, ry)
        command(f"mouse_move {sx} {sy}")
        rx -= sx
        ry -= sy


def click(x, y):
    mark = len(witness())
    clicks = witness().count("mother: click")
    move_to(x, y)
    command("mouse_button 1")
    time.sleep(.1)
    command("mouse_button 0")
    wait_for("mother: click", clicks + 1, timeout=5)
    time.sleep(.3)
    return witness()[mark:]


def timeline(im):
    """The timeline window's pane, found by its border colour down the middle column."""
    W, H = im.size
    px = im.load()
    edge = (68, 68, 92)
    top = next(y for y in range(int(H * .55), H) if px[W // 2, y] == edge)
    bottom = next(y for y in range(H - 1, top, -1) if px[20, y] == edge and px[W // 2, y] == edge)
    return int(W * .02), top, int(W * .98) - int(W * .02), bottom - top + 1


def control(pane, bounds):
    x, y, w, h = pane[0] + 2, pane[1] + 30, max(0, pane[2] - 4), max(0, pane[3] - 32)
    a, b, c, d = bounds
    r = (x + w * a // 100, y + h * b // 100, w * c // 100 - w * a // 100, h * d // 100 - h * b // 100)
    return r[0] + r[2] // 2, r[1] + r[3] // 2


def frames_seen(text):
    out = []
    for line in text.splitlines():
        if line.startswith("transport: frame at "):
            ms = int(line.split()[3])
            crc = int(line.split("CRC32 ")[1].split()[0], 16)
            out.append((ms, crc))
    return out




FIELD = "video-editor-files"
files = (ROOT / "fields" / "video-editor-files.trio").read_text(encoding="utf-8").replace("\r\n", "\n")
assert 'a list of [first], [second]\n' in files
responses["files"] = files.encode()
responses["gone"] = files.replace('a clip "screen.avi"', 'a clip "missing.avi"').encode()
responses["late"] = files.replace('a clip "sample.avi"', 'a clip "missing.avi"').encode()
CLIPS = ROOT / "tests" / "native" / "clip"
SCREEN = dict(l.split() for l in (CLIPS / "screen.crc").read_text().splitlines() if l.strip())
SAMPLE = {str(ms): f"{zlib.crc32((SHIPS / f'play-frame-{ms}.bmp').read_bytes()):08X}" for ms in (0, 200, 400, 600, 800)}
kept = dict(l.split() for l in (SHIPS / "kept.txt").read_text().splitlines() if l.strip())
ship = (SHIPS / "mjpeg.trioshp").read_bytes()
assert hashlib.sha256(ship).hexdigest() == kept["mjpeg"]
disk = OUT / "scratch-disk.img"
triostor(disk, [("mjpeg.trioshp", ship), ("keep.ships", f"mjpeg {kept['mjpeg']}\n".encode()),
                ("sample.avi", (CLIPS / "sample.avi").read_bytes()), ("screen.avi", (CLIPS / "screen.avi").read_bytes())], sectors=8192)
LIT = (70, 110, 190)


def files_pane(im):
    """The files window's pane (canvas 2,2 to 24,70), found by its border colour."""
    W, H = im.size
    px = im.load()
    edge = (68, 68, 92)
    col = int(W * .13)
    top = next(y for y in range(H) if px[col, y] == edge)
    bottom = next(y for y in range(top + 40, H) if px[col, y] == edge)
    return int(W * .02), top, int(W * .24) - int(W * .02), bottom - top + 1


def list_rect(pane, bounds=(2, 4, 98, 98)):
    x, y, w, h = pane[0] + 2, pane[1] + 30, max(0, pane[2] - 4), max(0, pane[3] - 32)
    a, b, c, d = bounds
    return x + w * a // 100, y + h * b // 100, w * c // 100 - w * a // 100, h * d // 100 - h * b // 100


def row(r, k):
    return r[0] + r[2] // 2, r[1] + k * 20 + 10


def lit_rows(im, r):
    px = im.load()
    return [px[r[0] + r[2] - 3, r[1] + k * 20 + 10] == LIT for k in range(2)]


def shown(text):
    return [(l.split()[3], l.split("CRC32 0x")[1].split()[0]) for l in text.splitlines() if l.startswith("transport: frame at ")]


if "--no-build" not in sys.argv:
    subprocess.run([sys.executable, str(ROOT / "metal" / "make-image.py"), str(ROOT / "fields" / "mother.trio")], check=True, stdout=subprocess.DEVNULL)
serial = OUT / "serial.txt"
serial.unlink(missing_ok=True)
server = http.server.ThreadingHTTPServer(("127.0.0.1", 8787), Fixtures)
threading.Thread(target=server.serve_forever, daemon=True).start()
with socket.socket() as sock:
    sock.bind(("127.0.0.1", 0)); port = sock.getsockname()[1]
q = mon = None
try:
    q = subprocess.Popen([str(QEMU), "-cdrom", str(ISO), "-boot", "d", "-drive", f"file={disk},if=ide,index=0,media=disk,format=raw",
        "-netdev", "user,id=n0", "-device", "e1000,netdev=n0", "-m", "256", "-display", "none", "-serial", f"file:{serial}",
        "-monitor", f"tcp:127.0.0.1:{port},server,nowait"])
    check("Mother booted once", wait_for("mother: ready"))
    mon = socket.create_connection(("127.0.0.1", port), timeout=5); mon.recv(4096)
    ask("room", "video-room"); define()

    ok, seen = ask("files", FIELD)
    check("The files field holds 12 of 12", ok and "12 of 12" in seen, seen.strip()[-200:])
    check("It opens on the first clip: frame 0 of sample.avi, the Windows ship's bytes", f"CRC32 0x{SAMPLE['0']}" in seen)
    im = capture("files-0")
    bad, total = pixels_match(im, SHIPS / "play-frame-0.bmp")
    check("Every unobscured preview pixel is sample.avi's frame 0", bad == 0 and total > 10000, f"{bad}/{total} differ")
    r = list_rect(files_pane(im))
    check("The first row is lit, the second is not", lit_rows(im, r) == [True, False], f"list at {r}")

    seen = click(*row(r, 1))
    lines = [l for l in seen.splitlines() if l.startswith("transport:") and not l.startswith("transport: took") and not l.startswith("transport: drew")]
    check("Clicking the second row chooses screen.avi and shows its frame 0",
          lines[:2] == ['transport: chose "screen.avi"', f"transport: frame at 0 ms, CRC32 0x{SCREEN['0']} (held 0)"], "; ".join(lines))
    im = capture("files-1")
    check("The second row is lit, the first is not", lit_rows(im, r) == [False, True])
    check("The playhead stands at the start of a 15.3 s clip, stopped", "transport: play" not in seen)

    mark = len(witness())
    command("sendkey spc")
    ended = wait_for("transport: end at 15200 ms", timeout=120)
    run = witness()[mark:]
    got = shown(run)
    check("Space plays the chosen clip to its end", ended and "transport: play at 0 ms" in run)
    check("Every frame of screen.avi is shown once, each the Windows frame for its time",
          sorted(ms for ms, _ in got) == sorted(ms for ms in SCREEN if ms != "0") and all(SCREEN[ms] == c for ms, c in got), f"{len(got)} of {len(SCREEN) - 1}")

    command("sendkey spc")
    wait_for("transport: play at 0 ms", witness().count("transport: play at 0 ms") + 0, timeout=5)
    time.sleep(1.0)
    seen = click(*row(r, 0))
    lines = [l for l in seen.splitlines() if l.startswith("transport:") and not l.startswith("transport: took") and not l.startswith("transport: drew")]
    tail = lines[-3:]
    check("Clicking the first row while playing stops, chooses sample.avi and shows its frame 0",
          len(tail) == 3 and tail[0].startswith("transport: stop at ") and tail[1:] == ['transport: chose "sample.avi"', f"transport: frame at 0 ms, CRC32 0x{SAMPLE['0']} (held 0)"],
          "; ".join(tail))
    time.sleep(.6)
    check("Stopped means stopped after a choice", "transport: frame" not in witness()[mark:].split('transport: chose "sample.avi"')[1].split("\n", 2)[2])
    im = capture("files-back")
    bad, total = pixels_match(im, SHIPS / "play-frame-0.bmp")
    check("The preview shows sample.avi's frame 0 again, pixel for pixel", bad == 0 and total > 10000, f"{bad}/{total} differ")
    check("The first row is lit again", lit_rows(im, r) == [True, False])

    mark = len(witness())
    command("sendkey spc")
    ended = wait_for("transport: end at 800 ms", timeout=20)
    got = shown(witness()[mark:])
    check("Space plays sample.avi to its end, each frame the Windows frame", ended and got and got[-1][0] == "800" and all(SAMPLE.get(ms) == c for ms, c in got),
          ", ".join(f"{ms}:{c}" for ms, c in got))

    mark = len(witness())
    seen = click(r[0] + 5, r[1] + 2 * 20 + 8)
    check("A click below the last row does nothing", "transport:" not in seen)

    ok, seen = ask("gone", FIELD)
    check("With screen.avi missing: 11 of 12, only that clip refused; the list opens on sample.avi",
          ok and "11 of 12" in seen and f"CRC32 0x{SAMPLE['0']}" in seen, seen.strip()[-200:])
    seen = click(*row(r, 1))
    check("Clicking the missing clip is refused and nothing is chosen",
          'transport: refused "missing.avi": no such clip in the store' in seen and "transport: chose" not in seen and "transport: frame" not in seen)
    im = capture("files-gone")
    check("The first row stays lit", lit_rows(im, r) == [True, False])

    ok, seen = ask("late", FIELD)
    check("With the first clip missing the list opens on the first clip the disk holds",
          ok and "11 of 12" in seen and f"CRC32 0x{SCREEN['0']}" in seen, seen.strip()[-200:])
    im = capture("files-late")
    check("and its row is the lit one", lit_rows(im, r) == [False, True])
    check("No grant held anywhere in the run", "(held 1" not in witness())
finally:
    if mon:
        try: command("quit")
        except OSError: pass
        mon.close()
    if q:
        try: q.wait(timeout=5)
        except subprocess.TimeoutExpired: q.kill(); q.wait()
    server.shutdown(); server.server_close()
failed = sum(not c["pass"] for c in checks)
(OUT / "report.json").write_text(json.dumps(checks, indent=1))
print(f"FILES_PROOF: {len(checks)-failed} passed, {failed} failed", flush=True)
