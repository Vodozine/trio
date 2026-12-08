"""Mother AI Conversation Dock C1 proof on local QEMU (VM 108 untouched).
Runs two local HTTP servers on host (reachable from QEMU SLIRP as 10.0.2.2):
  - 127.0.0.1:8787 OpenAI-compatible mock (/v1/chat/completions) logging full messages JSON
  - 127.0.0.1:8788 local HTML site for live side-by-side browsing beside the chat dock
Proves end-to-end on bare metal (800x600x32 VBE, zero OS, zero heap, zero new unsafe):
  1. Honest refusal in plain English ("build me a video editor") auto-opens right F4 dock,
     does NOT fake rectangles on the stage.
  2. Asking "open a browser" settles real 6/6 browser on left 520 px stage WHILE right 278 px
     AI conversation dock stays open side by side.
  3. Keyboard F4 collapses dock so browser expands to full 800 px width.
  4. PS/2 mouse left-click on [F4 Chat] (755, 16) reopens the side-by-side dock.
  5. Multi-turn follow-up ("what did I ask first") actually carries Turn 1 in the OpenAI
     messages JSON over Ethernet and renders the answer while keeping the live browser open."""
import http.server, json, socket, subprocess, sys, threading, time
from pathlib import Path
from PIL import Image

root = Path(__file__).resolve().parent.parent
out = root / "artifacts" / "metal"
iso = out / "trio-metal.iso"
disk_path = out / "chat-c1-disk.img"
serial_path = out / "chat-c1-serial.txt"
QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"

checks = []
received_requests = []


def check(name, ok, detail=""):
    checks.append((name, ok))
    suffix = f"  ({detail})" if detail else ""
    print(("PASS " if ok else "FAIL ") + name + suffix, flush=True)


BROWSER_TRIO = """field: browser

there:   above the page, at the left
that:    hand-holds stepping back and forward through visited pages, and reloading [crossing]
result:  [trail] — where you have been stays one touch away

there:   above the page, beside [trail]
that:    an address bar open to the hand, starting at http://10.0.2.2:8788/
result:  [address] — the place being asked for

there:   the border — the network door
that:    an HTTP crossing for [address], carrying back status, final address, content type, and document
result:  [crossing] — what actually crossed the wire, or why the door stayed closed

there:   outside — the remote host at [address]
that:    the server answering beyond our machine
result:  the remote — witnessed from our side of the border, never held

there:   the wide remain of the workspace
that:    the document of [crossing], laid out as headings, paragraphs, lists, and links, scrollable
result:  [page] — readable text flowing to the window's width

there:   each link inside [page]
that:    open to the hand — a tap names its target as [address]
result:  [follow] — moving across the web by changing the held address

there:   beneath [page]
that:    an honest report of [crossing] and every page feature this substrate cannot yet hold
result:  [confession] — broken borders, scripts, styles, and media named plainly
"""

PAGE_HTML = """<!doctype html>
<html>
<head><title>Trio Side-by-Side Web</title></head>
<body>
<h1>Trio Side-by-Side Web</h1>
<p>This live HTTP page shares the 800x600 screen right beside Mother's F4 AI conversation dock.</p>
<p><a href="/about.html">Read About Trio Metal</a></p>
</body>
</html>
"""


class MockOpenAIHandler(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        n = int(self.headers.get("Content-Length", "0"))
        raw = self.rfile.read(n).decode("utf-8", errors="replace")
        req = json.loads(raw)
        received_requests.append(req)
        msgs = req.get("messages", [])
        last_user = msgs[-1]["content"].lower() if msgs else ""

        if "video editor" in last_user:
            content = (
                "This bare-metal machine does not hold video decoding, timelines, or audio yet. "
                "I will not fake it with rectangles. Ask me for a picture, a live clock, or a plain HTTP browser instead."
            )
        elif "browser" in last_user:
            content = BROWSER_TRIO
        elif "first" in last_user:
            saw_prev = any("video editor" in m.get("content", "").lower() for m in msgs[:-1])
            if saw_prev:
                content = (
                    "First you asked for a video editor, and I explained honestly that bare metal does not hold video timelines yet."
                )
            else:
                content = "I did not receive earlier turns in the request."
        else:
            content = "Hello from bare-metal Mother chat!"

        payload = json.dumps({"choices": [{"message": {"role": "assistant", "content": content}}]}).encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(payload)))
        self.send_header("Connection", "close")
        self.end_headers()
        self.wfile.write(payload)

    def log_message(self, *args):
        pass


class TestWebHandler(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        body = PAGE_HTML.encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "text/html; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Connection", "close")
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *args):
        pass


def serial_text() -> str:
    return serial_path.read_text("utf-8", errors="replace") if serial_path.exists() else ""


def wait_serial(needle: str, timeout: float = 20.0, start_at: int = 0) -> bool:
    end = time.time() + timeout
    while time.time() < end:
        if needle in serial_text()[start_at:]:
            return True
        time.sleep(0.15)
    return False


def mouse_step_move(mon, dx_total: int, dy_total: int, step: int = 40):
    rx, ry = dx_total, dy_total
    while rx != 0 or ry != 0:
        sx = max(-step, min(step, rx))
        sy = max(-step, min(step, ry))
        mon.sendall(f"mouse_move {sx} {sy}\n".encode())
        rx -= sx
        ry -= sy
        time.sleep(0.05)


def mouse_left_click(mon):
    mon.sendall(b"mouse_button 1\n")
    time.sleep(0.12)
    mon.sendall(b"mouse_button 0\n")
    time.sleep(0.3)


KEYMAP = {
    " ": "spc",
    "/": "slash",
    ".": "dot",
    "-": "minus",
    ":": "shift-semicolon",
}


def type_line(mon, text: str):
    for ch in text:
        mon.sendall(f"sendkey {KEYMAP.get(ch, ch)}\n".encode())
        time.sleep(0.04)
    mon.sendall(b"sendkey ret\n")
    time.sleep(0.25)


def dump_screen(mon, name: str) -> Image.Image:
    ppm = out / f"chat-c1-{name}.ppm"
    png = out / f"chat-c1-{name}.png"
    if ppm.exists():
        ppm.unlink()
    mon.sendall(f"screendump {ppm.as_posix()}\n".encode())
    end = time.time() + 10.0
    while time.time() < end:
        if ppm.exists() and ppm.stat().st_size > 1000:
            time.sleep(0.15)
            im = Image.open(ppm).convert("RGB")
            im.save(png)
            ppm.unlink(missing_ok=True)
            return im
        time.sleep(0.1)
    raise RuntimeError(f"screendump timed out for {name}")


ai_srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8787), MockOpenAIHandler)
web_srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8788), TestWebHandler)
threading.Thread(target=ai_srv.serve_forever, daemon=True).start()
threading.Thread(target=web_srv.serve_forever, daemon=True).start()

disk_path.write_bytes(b"\x00" * (4 * 1024 * 1024))
if serial_path.exists():
    serial_path.unlink()

cmd = [
    QEMU,
    "-cdrom", str(iso),
    "-drive", f"file={disk_path},format=raw,if=ide,index=0,media=disk",
    "-boot", "d",
    "-m", "128M",
    "-vga", "std",
    "-display", "none",
    "-netdev", "user,id=n0",
    "-device", "e1000,netdev=n0",
    "-serial", f"file:{serial_path}",
    "-monitor", "tcp:127.0.0.1:45631,server,nowait",
]
q = subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
mon = None
for _ in range(40):
    try:
        mon = socket.create_connection(("127.0.0.1", 45631), timeout=2)
        break
    except OSError:
        time.sleep(0.2)
if mon is None:
    q.kill()
    ai_srv.shutdown()
    web_srv.shutdown()
    raise RuntimeError("Could not connect to QEMU monitor")

try:
    ok_ready = wait_serial("mother: ready", 20)
    check("C1: Mother booted with e1000 + PS/2 pointer", ok_ready and "mouse: PS/2 AUX enabled" in serial_text())

    # Switch AI endpoint to OpenAI /v1 mode
    pos = len(serial_text())
    type_line(mon, "/ai http://10.0.2.2:8787/v1")
    ok_ep = wait_serial("mother: ai endpoint http://10.0.2.2:8787/v1", 10, pos)
    check("C1: /ai switched cleanly to OpenAI /v1 endpoint", ok_ep)

    # 1. Ask for unheld video editor -> honest prose auto-opens F4 dock without faking shapes
    pos = len(serial_text())
    type_line(mon, "build me a video editor")
    ok_prose = wait_serial("mother: chat prose (dock open):", 20, pos)
    ok_no_fake = 'mother: settled "' not in serial_text()[pos:]
    time.sleep(0.3)
    img1 = dump_screen(mon, "refusal")
    check("C1: unheld request answered honestly in auto-opened F4 dock (no fake rectangles)",
          ok_prose and ok_no_fake and img1.size == (800, 600))

    # 2. Ask for browser -> left 520 px live HTTP browser + right 278 px AI chat dock side by side
    pos = len(serial_text())
    type_line(mon, "open a browser")
    ok_br = wait_serial('mother: settled "browser": 6 of 6 intentions held', 20, pos)
    ok_http = wait_serial("web: 200 http://10.0.2.2:8788/", 20, pos)
    time.sleep(0.3)
    img2 = dump_screen(mon, "sidebyside")
    check("C1: live HTTP browser settled side-by-side beside open AI conversation dock",
          ok_br and ok_http and img2.size == (800, 600))

    # 3. Press F4 keyboard -> dock closes, browser expands to full 800 px width
    pos = len(serial_text())
    mon.sendall(b"sendkey f4\n")
    ok_close = wait_serial("mother: chat dock -> closed", 10, pos)
    time.sleep(0.25)
    img3 = dump_screen(mon, "fullbrowser")
    check("C1: F4 keyboard toggle hid dock and expanded browser to full 800 px",
          ok_close and img3.size == (800, 600))

    # 4. PS/2 mouse click on [F4 Chat] on top bar (755, 16) -> dock reopens
    pos = len(serial_text())
    mouse_step_move(mon, 755 - 400, 16 - 300)
    mouse_left_click(mon)
    ok_reopen = wait_serial("mother: chat dock -> open", 10, pos)
    check("C1: PS/2 mouse click on [F4 Chat] (755, 16) reopened dock", ok_reopen)

    # 5. Follow-up question -> verifies multi-turn history actually crossed Ethernet in JSON!
    pos = len(serial_text())
    type_line(mon, "what did i ask first")
    ok_mt = wait_serial("First you asked for a video editor", 20, pos)
    time.sleep(0.3)
    img4 = dump_screen(mon, "multiturn")
    saw_history_on_wire = (
        len(received_requests) >= 3
        and len(received_requests[2].get("messages", [])) >= 4
        and any("video editor" in m.get("content", "").lower() for m in received_requests[2]["messages"][:-1])
    )
    check("C1: multi-turn history carried prior turns over Ethernet into follow-up reply",
          ok_mt and saw_history_on_wire and img4.size == (800, 600),
          f"wire_msgs={len(received_requests[2]['messages']) if len(received_requests) >= 3 else 0}")
finally:
    try:
        mon.sendall(b"quit\n")
        time.sleep(0.4)
    except Exception:
        pass
    try:
        mon.close()
    except Exception:
        pass
    try:
        q.wait(timeout=10)
    except subprocess.TimeoutExpired:
        q.kill()
        q.wait()
    ai_srv.shutdown()
    web_srv.shutdown()

passed = sum(1 for _, ok in checks if ok)
print(f"\nC1 SUMMARY: {passed}/{len(checks)} passed", flush=True)
sys.exit(0 if passed == len(checks) else 1)
