"""H.264 on metal: one ISO, one boot, fields only. No models, no user disk.
The H.264 editor field lists two MP4 clips; [harbour.h264] reads the chosen one in the
256 KB [h264-room]. Choosing a row shows that clip's first frame; the space key plays it.
Every frame Mother witnesses must be byte-identical to the frame the Windows half decoded
with the same ship (tests/native/clip/screen-mp4.crc, checked against ffmpeg's decode by
tests/H264Tests.cs, and artifacts/harbour/h264-*.bmp from tools/test-decode.ps1).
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
OUT = ROOT / "artifacts" / "metal" / "h264-proof"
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




FIELD = "video-editor-h264"
h264 = (ROOT / "fields" / "video-editor-h264.trio").read_text(encoding="utf-8").replace("\r\n", "\n")
h264_room = (ROOT / "fields" / "h264-room.trio").read_text(encoding="utf-8").replace("\r\n", "\n")
assert "inside [mother.h264-room], at [playhead]\nthat: [chosen], through [harbour.h264]" in h264 and "262144 bytes" in h264_room
responses["h264room"] = h264_room.encode()
responses["h264"] = h264.encode()
responses["mixed"] = h264.replace('a clip "sample.mp4"', 'a clip "sample.avi"').encode()
responses["tight"] = h264.replace("inside [mother.h264-room]", "inside [mother.video-room]").encode()
CLIPS = ROOT / "tests" / "native" / "clip"
SCREEN = dict(l.split() for l in (CLIPS / "screen-mp4.crc").read_text().splitlines() if l.strip())
SAMPLE = {str(ms): f"{zlib.crc32((SHIPS / f'h264-sample-{ms}.bmp').read_bytes()):08X}" for ms in (0, 200, 400, 600, 800)}
kept = dict(l.split() for l in (SHIPS / "kept.txt").read_text().splitlines() if l.strip())
ship = (SHIPS / "h264.trioshp").read_bytes()
mjpeg = (SHIPS / "mjpeg.trioshp").read_bytes()
assert hashlib.sha256(ship).hexdigest() == kept["h264"] and hashlib.sha256(mjpeg).hexdigest() == kept["mjpeg"]
disk = OUT / "scratch-disk.img"
triostor(disk, [("h264.trioshp", ship), ("mjpeg.trioshp", mjpeg), ("keep.ships", f"h264 {kept['h264']}\nmjpeg {kept['mjpeg']}\n".encode()),
                ("sample.mp4", (CLIPS / "sample.mp4").read_bytes()), ("screen.mp4", (CLIPS / "screen.mp4").read_bytes()),
                ("sample.avi", (CLIPS / "sample.avi").read_bytes())], sectors=8192)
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
    ask("h264room", "h264-room"); define()

    ok, seen = ask("h264", FIELD)
    check("The H.264 editor field holds 12 of 12", ok and "12 of 12" in seen, seen.strip()[-300:])
    check("It opens on sample.mp4: frame 0, the Windows ship's bytes", f"CRC32 0x{SAMPLE['0']}" in seen, seen.strip()[-300:])
    check("The ship ran in 262144 bytes of working memory", "262144 bytes of working memory" in seen or "in 262144" in witness())
    im = capture("h264-0")
    bad, total = pixels_match(im, SHIPS / "h264-sample-0.bmp")
    check("Every unobscured preview pixel is sample.mp4's frame 0", bad == 0 and total > 10000, f"{bad}/{total} differ")
    r = list_rect(files_pane(im))
    check("The first row is lit, the second is not", lit_rows(im, r) == [True, False], f"list at {r}")

    seen = click(*row(r, 1))
    lines = [l for l in seen.splitlines() if l.startswith("transport:") and not l.startswith("transport: took") and not l.startswith("transport: drew")]
    check("Clicking the second row chooses screen.mp4 and shows its frame 0",
          lines[:2] == ['transport: chose "screen.mp4"', f"transport: frame at 0 ms, CRC32 0x{SCREEN['0']} (held 0)"], "; ".join(lines))
    im = capture("h264-1")
    bad, total = pixels_match(im, SHIPS / "h264-screen-0.bmp")
    check("Every unobscured preview pixel is screen.mp4's frame 0", bad == 0 and total > 10000, f"{bad}/{total} differ")
    check("The playhead stands at the start, stopped", "transport: play" not in seen)

    mark = len(witness())
    command("sendkey spc")
    ended = wait_for("transport: end at 15200 ms", timeout=120)
    run = witness()[mark:]
    got = shown(run)
    check("Space plays screen.mp4 to its end", ended and "transport: play at 0 ms" in run)
    check("Every frame of screen.mp4 is shown once, each the Windows frame for its time",
          sorted(int(ms) for ms, _ in got) == sorted(int(ms) for ms in SCREEN if ms != "0") and all(SCREEN[ms] == c for ms, c in got), f"{len(got)} of {len(SCREEN) - 1}")
    took = [l for l in run.splitlines() if l.startswith("transport: took")]
    check("None of them read from the disk while playing (the clip stays in the receive room)", took and all("from the receive room" in l for l in took), took[0] if took else "")
    runs = sorted(int(l.split("ship run ")[1].split()[0]) for l in took if "ship run " in l)
    if runs:
        print(f"TIMING: ship run median {runs[len(runs) // 2]} ms, max {runs[-1]} ms over {len(runs)} frames", flush=True)

    seen = click(*row(r, 0))
    lines = [l for l in seen.splitlines() if l.startswith("transport:") and not l.startswith("transport: took") and not l.startswith("transport: drew")]
    check("Clicking the first row chooses sample.mp4 again and shows its frame 0",
          lines[-2:] == ['transport: chose "sample.mp4"', f"transport: frame at 0 ms, CRC32 0x{SAMPLE['0']} (held 0)"], "; ".join(lines))
    mark = len(witness())
    command("sendkey spc")
    ended = wait_for("transport: end at 800 ms", timeout=20)
    got = shown(witness()[mark:])
    check("Space plays sample.mp4 to its end, each frame the Windows frame", ended and got and got[-1][0] == "800" and all(SAMPLE.get(ms) == c for ms, c in got),
          ", ".join(f"{ms}:{c}" for ms, c in got))

    ok, seen = ask("mixed", FIELD)
    check("A list of an AVI and an MP4 is refused: one ship reads every member", "a list holds clips of one kind" in seen, seen.strip()[-300:])
    ok, seen = ask("tight", FIELD)
    check("The H.264 ship in a room Mother does not hold is refused", "12 of 12" not in seen, seen.strip()[-300:])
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
print(f"H264_PROOF: {len(checks)-failed} passed, {failed} failed", flush=True)
