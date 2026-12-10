"""The video editor on the desktop: ships run here as on metal.
A store file holds the H.264 and MJPEG ships, their kept hashes and the clips; a mock AI
wire on 127.0.0.1:8789 answers prompts with fields. Mother is asked for the 256 KB room,
defines it, then is asked for the H.264 editor. Every frame Mother witnesses must be the
Windows ship's bytes for the same time (artifacts/harbour/h264-*.bmp, tests/native/clip/
screen-mp4.crc, both checked against ffmpeg by tests/H264Tests.cs).
Usage: python desktop/editor.py [path to trio-desktop binary]
"""
import hashlib, http.server, os, struct, subprocess, sys, threading, zlib
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "artifacts" / "desktop" / "editor"
OUT.mkdir(parents=True, exist_ok=True)
EXE = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "desktop" / "target" / "release" / ("trio-desktop.exe" if os.name == "nt" else "trio-desktop")
SHIPS = ROOT / "artifacts" / "harbour"
CLIPS = ROOT / "tests" / "native" / "clip"
checks = []


def check(name, ok, detail=""):
    checks.append(bool(ok))
    print(("PASS " if ok else "FAIL ") + name + (": " + detail if detail and not ok else ""), flush=True)


def field(name):
    return (ROOT / "fields" / name).read_text(encoding="utf-8").replace("\r\n", "\n")


answers = {"h264room": field("h264-room.trio"), "h264": field("video-editor-h264.trio")}


class Mock(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        body = self.rfile.read(int(self.headers.get("Content-Length", 0))).decode(errors="replace").strip()
        reply = answers.get(body)
        if reply is None:
            self.send_error(400)
            return
        reply = reply.encode()
        self.send_response(200)
        self.send_header("Content-Type", "text/plain; charset=utf-8")
        self.send_header("Content-Length", str(len(reply)))
        self.send_header("Connection", "close")
        self.end_headers()
        self.wfile.write(reply)

    def log_message(self, *a):
        pass


def triostor(path, entries, sectors=16384):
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


def stock(path):
    kept = dict(l.split() for l in (SHIPS / "kept.txt").read_text().splitlines() if l.strip())
    ship, mjpeg = (SHIPS / "h264.trioshp").read_bytes(), (SHIPS / "mjpeg.trioshp").read_bytes()
    assert hashlib.sha256(ship).hexdigest() == kept["h264"]
    triostor(path, [("h264.trioshp", ship), ("mjpeg.trioshp", mjpeg), ("keep.ships", f"h264 {kept['h264']}\nmjpeg {kept['mjpeg']}\n".encode()),
                    ("sample.mp4", (CLIPS / "sample.mp4").read_bytes()), ("screen.mp4", (CLIPS / "screen.mp4").read_bytes())])


def run(script_lines, name):
    store = OUT / f"{name}.img"
    stock(store)
    script = OUT / f"{name}.txt"
    script.write_text("\n".join(script_lines + ["quit"]) + "\n")
    wit = OUT / f"{name}-witness.txt"
    wit.unlink(missing_ok=True)
    env = dict(os.environ, TRIO_SCRIPT=str(script), TRIO_WITNESS_FILE=str(wit))
    r = subprocess.run([str(EXE), str(ROOT / "tests" / "desktop" / "editor-mother.trio"), "--store", str(store)], env=env, timeout=180,
                       capture_output=True, text=True, encoding="utf-8", errors="replace")
    return r, wit.read_text(encoding="utf-8", errors="replace") if wit.exists() else r.stdout


def frames(text):
    return [(int(l.split()[3]), l.split("CRC32 0x")[1].split()[0]) for l in text.splitlines() if l.startswith("transport: frame at ")]


if __name__ == "__main__":
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 8789), Mock)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    sample0 = f"{zlib.crc32((SHIPS / 'h264-sample-0.bmp').read_bytes()):08X}"
    r, w = run(["wait 1500", "type h264room", "key enter", "wait 2500", "type /define", "key enter", "wait 1500",
                "type h264", "key enter", "wait 5000", f"dump {OUT / 'open.ppm'}"], "open")
    print(w[-2500:])
    check("Mother ends cleanly", r.returncode == 0, f"exit {r.returncode} {r.stderr[-400:]}")
    check("The room is defined", 'settled "h264-room"' in w)
    check("The H.264 editor holds 12 of 12", 'settled "video-editor-h264"' in w and "12 of 12" in w)
    opened = [l.split("CRC32 0x")[1].split()[0] for l in w.splitlines() if l.startswith("frame: decoded by a ship")]
    check("A ship ran on the desktop: [h264] read sample.mp4 at 0 ms", 'ship [h264] read "sample.mp4" at 0 ms' in w)
    check("Frame 0 of sample.mp4 is the Windows ship's bytes", opened[:1] == [sample0], f"{opened} want {sample0}")
    check("The grants are released (held 0)", "held 0" in w)
    screen = dict(l.split() for l in (CLIPS / "screen-mp4.crc").read_text().splitlines() if l.strip())
    r, w = run(["wait 1500", "type h264room", "key enter", "wait 2500", "type /define", "key enter", "wait 1500",
                "type h264", "key enter", "wait 4000", "click 60 136", "wait 1500", "key space", "wait 4000", "key space", "wait 500",
                f"dump {OUT / 'played.ppm'}"], "play")
    check("A click on the second row chooses screen.mp4", 'chose "screen.mp4"' in w)
    f = frames(w)
    bad = [(ms, c) for ms, c in f if screen.get(str(ms), "").upper().removeprefix("0X") != c.upper()]
    check("Space plays: more than 10 frames shown", len(f) > 10, str(len(f)))
    check("Every played frame is the Windows ship's bytes for its time", f and not bad, f"{len(bad)} of {len(f)} differ: {bad[:3]}")
    server.shutdown()
    print(f"EDITOR: {sum(checks)} passed, {len(checks) - sum(checks)} failed")
    sys.exit(0 if all(checks) else 1)
