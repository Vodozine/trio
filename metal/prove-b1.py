"""Browser-in-Mother B1 proof on local QEMU (VM 108 untouched).
Runs two local HTTP servers on host (reachable from QEMU SLIRP as 10.0.2.2):
  - 127.0.0.1:8787 mock AI returning a real 6-intention Trio browser field -> http://10.0.2.2:8788/
  - 127.0.0.1:8788 local web site with linked HTML pages + intentional <script> & <img>
Proves end-to-end on bare metal (800x600x32 VBE, zero OS, zero heap):
  1. Typing "open a browser" settles browser (6/6 held), fetches page 1 over HTTP, renders HTML,
     and confesses unheld script + image honestly.
  2. PS/2 mouse left-click right on the cyan link text follows /next.html live.
  3. PS/2 mouse left-click on [<Back] returns to page 1.
  4. F2 Keep saves browser.trio to ide0 (CRC32 verified).
  5. /web https://example.com honestly confesses [tls] without crashing.
  6. Cold reboot -> F3 Shelf reopens browser.trio and fetches page 1 live again."""
import http.server, socket, subprocess, sys, threading, time
from pathlib import Path
from PIL import Image

root = Path(__file__).resolve().parent.parent
out = root / "artifacts" / "metal"
iso = out / "trio-metal.iso"
disk_path = out / "browser-b1-disk.img"
serial_path = out / "browser-b1-serial.txt"
QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"

checks = []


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

PAGE1_HTML = """<!doctype html>
<html>
<head><title>Trio Bare-Metal Home</title><script>window.x=1;</script></head>
<body>
<h1>Trio Bare-Metal Web</h1>
<p>This live HTML page crossed Intel e1000 Ethernet directly into Mother's 800x600 pixel stage with zero OS and zero heap.</p>
<p><a href="/next.html">Continue to Page Two</a></p>
<img src="/logo.png" alt="Trio emblem">
</body>
</html>
"""

PAGE2_HTML = """<!doctype html>
<html>
<head><title>Trio Page Two</title></head>
<body>
<h1>Page Two — Followed by PS/2 Mouse</h1>
<p>You clicked a real HTML link on bare metal and followed it across plain HTTP.</p>
<p><a href="/">Back to Home Page</a></p>
</body>
</html>
"""


class MockAIHandler(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        n = int(self.headers.get("Content-Length", "0"))
        _ = self.rfile.read(n)
        body = BROWSER_TRIO.encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "text/plain; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Connection", "close")
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *args):
        pass


class TestWebHandler(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        html = PAGE2_HTML if self.path.startswith("/next") else PAGE1_HTML
        body = html.encode("utf-8")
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
    ppm = out / f"browser-b1-{name}.ppm"
    png = out / f"browser-b1-{name}.png"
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


def find_link_center(im: Image.Image):
    """Finds the center of the first cyan/gold link row in the page viewport (y=90..480)."""
    xs, ys = [], []
    # Link color is either teal (79, 209, 197) or selected gold (232, 180, 74)
    for y in range(90, 480):
        for x in range(24, 700):
            r, g, b = im.getpixel((x, y))
            if (abs(r - 79) < 8 and abs(g - 209) < 8 and abs(b - 197) < 8) or (
                abs(r - 232) < 8 and abs(g - 180) < 8 and abs(b - 74) < 8
            ):
                xs.append(x)
                ys.append(y)
    if not xs:
        return None
    return (sum(xs) // len(xs), sum(ys) // len(ys))


def launch_qemu(port: int):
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
        "-monitor", f"tcp:127.0.0.1:{port},server,nowait",
    ]
    q = subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    mon = None
    for _ in range(40):
        try:
            mon = socket.create_connection(("127.0.0.1", port), timeout=2)
            break
        except OSError:
            time.sleep(0.2)
    if mon is None:
        q.kill()
        raise RuntimeError("Could not connect to QEMU monitor")
    return q, mon


def stop_qemu(q, mon):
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


# Start both local HTTP servers
ai_srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8787), MockAIHandler)
web_srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8788), TestWebHandler)
threading.Thread(target=ai_srv.serve_forever, daemon=True).start()
threading.Thread(target=web_srv.serve_forever, daemon=True).start()

# Fresh blank 4 MB disk
disk_path.write_bytes(b"\x00" * (4 * 1024 * 1024))

try:
    # --- BOOT 1: Ask AI for browser, click link, click Back, Keep, test TLS refusal ---
    q, mon = launch_qemu(45621)
    try:
        ok_ready = wait_serial("mother: ready", 20)
        ok_mouse = wait_serial("mouse: PS/2 AUX enabled", 10)
        ok_net = wait_serial("wire: Intel e1000", 10)
        check("B1: Mother booted with Intel e1000 + PS/2 pointer", ok_ready and ok_mouse and ok_net)

        # Ask AI for a browser
        pos = len(serial_text())
        type_line(mon, "open a browser")
        ok_settled = wait_serial('mother: settled "browser": 6 of 6 intentions held', 20, pos)
        ok_p1 = wait_serial("web: 200 http://10.0.2.2:8788/", 20, pos)
        ok_unheld = wait_serial("1 script, 1 image", 10, pos)
        time.sleep(0.4)
        img1 = dump_screen(mon, "page1")
        check("B1: AI returned real browser field (6/6 held) and fetched page 1 live over HTTP",
              ok_settled and ok_p1 and img1.size == (800, 600))
        check("B1: honest confession named unheld 1 script + 1 image", ok_unheld)

        # Find the rendered link pixels in page 1 and click them with PS/2 mouse!
        link_pt = find_link_center(img1)
        check("B1: rendered HTML link pixels found in page viewport", link_pt is not None, str(link_pt))
        cur_x, cur_y = 400, 300
        if link_pt:
            lx, ly = link_pt
            pos = len(serial_text())
            mouse_step_move(mon, lx - cur_x, ly - cur_y)
            cur_x, cur_y = lx, ly
            mouse_left_click(mon)
            ok_p2 = wait_serial("web: 200 http://10.0.2.2:8788/next.html", 15, pos)
            time.sleep(0.3)
            img2 = dump_screen(mon, "page2")
            check("B1: PS/2 mouse click on HTML link followed /next.html live",
                  ok_p2 and img2.size == (800, 600))

        # Click [Back] button on browser bar at (36, 70)
        pos = len(serial_text())
        mouse_step_move(mon, 36 - cur_x, 70 - cur_y)
        cur_x, cur_y = 36, 70
        mouse_left_click(mon)
        ok_back = wait_serial("web: 200 http://10.0.2.2:8788/", 15, pos)
        check("B1: PS/2 mouse click on [Back] returned to page 1", ok_back)

        # F2 Keep browser.trio on ide0
        pos = len(serial_text())
        mon.sendall(b"sendkey f2\n")
        ok_kept = wait_serial("mother: kept browser.trio", 15, pos)
        check("B1: F2 Keep saved browser.trio onto ide0 (CRC32 verified)", ok_kept)

        # Test honest HTTPS / TLS refusal via /web https://example.com
        pos = len(serial_text())
        type_line(mon, "/web https://example.com")
        ok_tls_settled = wait_serial('mother: settled "browser": 6 of 6 intentions held', 15, pos)
        ok_tls = wait_serial("web: border closed [tls]: https://example.com", 15, pos)
        time.sleep(0.3)
        img_tls = dump_screen(mon, "tls")
        check("B1: https:// settled 6/6 and refused honestly as [tls] without crashing",
              ok_tls_settled and ok_tls and img_tls.size == (800, 600))
    finally:
        stop_qemu(q, mon)

    # --- BOOT 2: Cold reboot and reopen browser.trio from F3 Shelf ---
    q2, mon2 = launch_qemu(45622)
    try:
        ok_r2 = wait_serial("mother: ready", 20)
        ok_sh_cnt = wait_serial("shelf 1 fields", 10)
        pos = len(serial_text())
        mon2.sendall(b"sendkey f3\n")
        time.sleep(0.5)
        mon2.sendall(b"sendkey ret\n")
        ok_reopen = wait_serial("mother: loaded browser.trio", 15, pos)
        ok_refetch = wait_serial("web: 200 http://10.0.2.2:8788/", 20, pos)
        time.sleep(0.3)
        img_re = dump_screen(mon2, "reopened")
        check("B1: cold reboot -> F3 Shelf reopened browser.trio and fetched live HTTP page",
              ok_r2 and ok_sh_cnt and ok_reopen and ok_refetch and img_re.size == (800, 600))
    finally:
        stop_qemu(q2, mon2)
finally:
    ai_srv.shutdown()
    web_srv.shutdown()

passed = sum(1 for _, ok in checks if ok)
print(f"\nB1 SUMMARY: {passed}/{len(checks)} passed", flush=True)
sys.exit(0 if passed == len(checks) else 1)
