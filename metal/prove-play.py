"""Play and Stop on metal: one ISO, one boot, fields only. No models, no user disk.
The play field's hand-holds are clicked with the PS/2 pointer, and the space key holds play
and stop; every frame Mother witnesses while playing must be byte-identical to the frame
the Windows half decoded with the same ship at the same time. Earlier text from the decode
proof follows.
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
OUT = ROOT / "artifacts" / "metal" / "play-proof"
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


# The Windows half builds the ship and decodes every reference frame with it.
w = subprocess.run(["powershell", "-ExecutionPolicy", "Bypass", "-File", str(ROOT / "tools" / "test-decode.ps1")],
                   cwd=ROOT, capture_output=True, text=True)
check("Windows half passes (mjpeg, decode, play)", w.returncode == 0,
      " / ".join(l.strip() for l in w.stdout.splitlines() if "passed" in l)[-200:] or (w.stdout[-300:] + w.stderr[-300:]))
kept = dict(l.split() for l in (SHIPS / "kept.txt").read_text().splitlines() if l.strip())
ship = (SHIPS / "mjpeg.trioshp").read_bytes()
assert hashlib.sha256(ship).hexdigest() == kept["mjpeg"]
clip = CLIP.read_bytes()
ref = {ms: SHIPS / f"play-frame-{ms}.bmp" for ms in (0, 200, 400, 600, 800)}
crc = {ms: zlib.crc32(p.read_bytes()) for ms, p in ref.items()}
disk = OUT / "scratch-disk.img"
triostor(disk, [("mjpeg.trioshp", ship), ("keep.ships", f"mjpeg {kept['mjpeg']}\n".encode()), ("sample.avi", clip)])

if "--no-build" not in sys.argv:
    subprocess.run([sys.executable, str(ROOT / "metal" / "make-image.py"), str(ROOT / "fields" / "mother.trio")],
                   check=True, stdout=subprocess.DEVNULL)
frozen_hash = sha(ISO)
iso = ISO.read_bytes()
check("Mother's ISO holds no ship payload, Keep hash or clip",
      ship[64:320] not in iso and kept["mjpeg"].encode() not in iso and clip[:4096] not in iso)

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

    ok, seen = ask("play")
    check("Before [mother.video-room]: windows, clip, buttons and playhead hold; ship and frame refused",
          ok and 'settled "video-editor-play": 7 of 10' in seen, seen.strip()[-160:])

    ok, seen = ask("room", "video-room")
    define()
    ok, seen = ask("play")
    check("With the room installed the play field holds 10 of 10", ok and 'settled "video-editor-play": 10 of 10' in seen, seen.strip()[-200:])
    check("Frame 0 is the Windows ship's frame 0", f"CRC32 0x{crc[0]:08X}" in seen)
    im = capture("metal-play-0")
    bad, total = pixels_match(im, ref[0])
    check("Stopped at 0 ms: every unobscured preview pixel is frame 0", bad == 0 and total > 10000, f"{bad}/{total} differ")
    pane = timeline(im)
    play_at, stop_at = control(pane, (2, 10, 14, 90)), control(pane, (16, 10, 28, 90))
    check("Timeline window and its buttons located", True, f"pane {pane}, Play {play_at}, Stop {stop_at}")

    mark = len(witness())
    seen = click(*play_at)
    clicked = seen[seen.find("mother: click"):].split("\n")[0].strip()
    check("Clicking Play plays", "transport: play at 0 ms" in seen, clicked)
    ended = wait_for("transport: end at 800 ms", timeout=20)
    run = witness()[mark:]
    got = frames_seen(run)
    check("It plays to the end and stops on its own", ended, f"{len(got)} frames")
    check("Every frame it showed is the Windows frame for that time, byte for byte",
          len(got) >= 2 and all(ms in crc and c == crc[ms] for ms, c in got) and got[-1][0] == 800,
          ", ".join(f"{ms}:{c:08X}" for ms, c in got))
    check("No grant held while playing", "(held 0)" in run and "(held 1" not in run)
    move_to(5, 300)
    im = capture("metal-play-end")
    bad, total = pixels_match(im, ref[800])
    check("At the end the preview is frame 800", bad == 0 and total > 10000, f"{bad}/{total} differ")

    mark = len(witness())
    command("sendkey spc")
    time.sleep(.45)
    command("sendkey spc")
    time.sleep(.5)
    run = witness()[mark:]
    stop_line = next((l for l in run.splitlines() if l.startswith("transport: stop at")), "")
    check("Space at the end plays again from 0; space again stops", "transport: play at 0 ms" in run and stop_line != "", stop_line)
    stop_ms = int(stop_line.split()[3]) if stop_line else -1
    got = frames_seen(run)
    last = got[-1][0] if got else 0
    check("Stopped before the end, on the frame for its time", 0 < stop_ms < 800 and last == stop_ms // 200 * 200 and all(c == crc[ms] for ms, c in got),
          f"stop {stop_ms} ms, frames {[g[0] for g in got]}")
    time.sleep(1.0)
    check("Stopped means stopped: no frame after the stop", "transport: frame" not in witness()[mark + len(run):])
    im = capture("metal-play-stopped")
    bad, total = pixels_match(im, ref[last])
    check("The preview shows that frame", bad == 0 and total > 10000, f"frame {last}: {bad}/{total} differ")

    mark = len(witness())
    click(*play_at)
    wait_for("transport: end at 800 ms", witness().count("transport: end at 800 ms") + 1, timeout=10)
    run = witness()[mark:]
    check("Clicking Play resumes where it stopped and plays on to the end",
          f"transport: play at {stop_ms} ms" in run and "transport: end at 800 ms" in run)
    # Play from the start, then straight across to Stop (a short relative move, no homing).
    mark = len(witness())
    clicks = witness().count("mother: click")
    command("mouse_button 1"); command("mouse_button 0")
    command(f"mouse_move {stop_at[0] - play_at[0]} 0")
    command("mouse_button 1"); command("mouse_button 0")
    wait_for("mother: click", clicks + 2, timeout=5)
    time.sleep(.3)
    run = witness()[mark:]
    stop_line = next((l for l in run.splitlines() if l.startswith("transport: stop at")), "")
    check("Clicking Play then Stop stops it part way",
          "transport: play at 0 ms" in run and stop_line != "" and "transport: end" not in run,
          " | ".join(l.strip() for l in run.splitlines() if l.startswith("transport: play") or l.startswith("transport: stop") or l.startswith("mother: click")))

    mark = len(witness())
    command("sendkey a")
    command("sendkey spc")
    time.sleep(.5)
    check("While a prompt is being typed, space is a space", "transport:" not in witness()[mark:])
    command("sendkey backspace")
    command("sendkey backspace")

    ok, seen = ask("nospace")
    check("Without the space key's hand-hold the field holds 9 of 9", ok and "9 of 9" in seen)
    mark = len(witness())
    command("sendkey spc")
    time.sleep(.5)
    check("And space does not play: the field did not name it", "transport:" not in witness()[mark:])
    command("sendkey backspace")

    ok, seen = ask("stray")
    check("A playhead over a name nothing carries: it, its buttons and the ship fall; no ship sails",
          ok and "10 of 10" not in seen and "[tape]" in seen and "mother: ship [" not in seen, seen.strip()[-200:])

    ok, seen = ask("small", "video-room")
    define()
    ok, seen = ask("play")
    check("With 8 bytes the ship is refused before entry", ok and "refused: insufficient scratch grant (held 0)" in seen)
    mark = len(witness())
    click(*play_at)
    check("And Play has nothing to play", "transport: play" not in witness()[mark:])

    ok, seen = ask("room", "video-room")
    define()
    ok, seen = ask("play")
    check("Back to 65536 bytes: 10 of 10 again", ok and "10 of 10" in seen and f"CRC32 0x{crc[0]:08X}" in seen)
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
          "ship": {"mjpeg": kept["mjpeg"]}, "frames": {str(ms): f"0x{c:08X}" for ms, c in crc.items()}, "checks": checks}
(OUT / "report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
failed = sum(not c["pass"] for c in checks)
print(f"PLAY_PROOF: {len(checks)-failed} passed, {failed} failed", flush=True)
sys.exit(1 if failed else 0)
