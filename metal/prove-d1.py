"""Days-in-Mother D1 proof on local QEMU (VM 108 untouched).
Boots Mother (800x600x32 VBE, zero OS, zero heap) with a fixed CMOS RTC
(-rtc base=2026-12-08T12:00:00,clock=vm) and local mock AI + HTTP servers:
  1. Settles shared fixture tests/metal/days-stage.trio (5/5 held), checks serial
     (2026-12, today=2026-12-08) and rendered pixels (today badge + glowing year).
  2. Exercises focused keyboard navigation separately (Right -> 2027-01 -> 2027-02
     with badge gone, Left -> 2027-01, Home -> 2026-12).
  3. Exercises PS/2 pointer clicks separately ([>] -> 2027-01, [<] x2 -> 2026-11,
     [Today] -> 2026-12 with badge restored).
  4. Keeps declaration via F2 while stepped to 2027-01 (proving Keep saves .trio,
     never the browsed month).
  5. Verifies typing releases Days focus cleanly into prompt, unheld calendar
     requests refuse honestly, chat dock opens/closes, and pixel browser still
     fetches and follows links.
  6. Cold reboot -> F3 Shelf reopens days-stage.trio fresh at 2026-12."""
import http.server, socket, subprocess, sys, threading, time
from pathlib import Path
from PIL import Image

root = Path(__file__).resolve().parent.parent
out = root / "artifacts" / "metal"
iso = out / "trio-metal.iso"
disk_path = out / "days-d1-disk.img"
serial_path = out / "days-d1-serial.txt"
QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"

DAYS_STAGE_TRIO = (root / "tests" / "metal" / "days-stage.trio").read_text(encoding="utf-8")

HOSTILE_DAYS_TRIO = """field: days-hostile

there:   beside the returning
that:    the month's name, large
result:  [heading]

there:   inside [heading], after the name
that:    the year, glowing red
result:  [year]

there:   the workspace, a slim column
that:    four calendars, each a colored dot and a name
result:  the palettes
"""

BROWSER_TRIO = """field: browser

there:   above the page, at the left
that:    hand-holds stepping back and forward through visited pages, and reloading [crossing]
result:  [trail] — where you have been stays one touch away

there:   above the page, beside [trail]
that:    an address bar open to the hand, starting at http://10.0.2.2:8789/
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

PAGE1_HTML = "<!doctype html><html><body><h1>Smoke</h1><p><a href=\"/next.html\">Next page</a></p></body></html>"
PAGE2_HTML = "<!doctype html><html><body><h1>Page Two</h1><p>Browser still works.</p></body></html>"

checks = []


def check(name, ok, detail=""):
    checks.append((name, ok))
    suffix = f"  ({detail})" if detail else ""
    print(("PASS " if ok else "FAIL ") + name + suffix, flush=True)


class MockAIHandler(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        n = int(self.headers.get("Content-Length", "0"))
        raw = self.rfile.read(n).decode("utf-8", errors="replace").lower()
        if "bad" in raw:
            reply = HOSTILE_DAYS_TRIO
        elif "browser" in raw:
            reply = BROWSER_TRIO
        elif "hello" in raw:
            reply = "Chat dock is alive and reading input cleanly."
        else:
            reply = DAYS_STAGE_TRIO
        body = reply.encode("utf-8")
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


KEYMAP = {" ": "spc", "/": "slash", ".": "dot", "-": "minus", ":": "shift-semicolon"}


def type_line(mon, text: str):
    for ch in text:
        mon.sendall(f"sendkey {KEYMAP.get(ch, ch)}\n".encode())
        time.sleep(0.04)
    mon.sendall(b"sendkey ret\n")
    time.sleep(0.25)


def send_key(mon, key: str, pause: float = 0.25):
    mon.sendall(f"sendkey {key}\n".encode())
    time.sleep(pause)


def dump_screen(mon, name: str) -> Image.Image:
    ppm = out / f"days-d1-{name}.ppm"
    png = out / f"days-d1-{name}.png"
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


def count_color(im: Image.Image, target, tol: int = 8, box=(0, 56, 800, 540)) -> int:
    tr, tg, tb = target
    x0, y0, x1, y1 = box
    hits = 0
    for y in range(y0, y1):
        for x in range(x0, x1):
            r, g, b = im.getpixel((x, y))
            if abs(r - tr) <= tol and abs(g - tg) <= tol and abs(b - tb) <= tol:
                hits += 1
    return hits


def find_link_center(im: Image.Image):
    xs, ys = [], []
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
        "-cpu", "max",
        "-rtc", "base=2026-12-08T12:00:00,clock=vm",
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


ai_srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8787), MockAIHandler)
web_srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8789), TestWebHandler)
threading.Thread(target=ai_srv.serve_forever, daemon=True).start()
threading.Thread(target=web_srv.serve_forever, daemon=True).start()

disk_path.write_bytes(b"\x00" * (4 * 1024 * 1024))

try:
    # --- BOOT 1: Calendar settle, keys, pointer, Keep, hostile refusal, chat & browser smoke ---
    q, mon = launch_qemu(45631)
    try:
        ok_ready = wait_serial("mother: ready", 20)
        ok_mouse = wait_serial("mouse: PS/2 AUX enabled", 10)
        ok_net = wait_serial("wire: Intel e1000", 10)
        check("D1: Mother booted with fixed RTC, e1000, and PS/2 pointer", ok_ready and ok_mouse and ok_net)

        # 1. Settle shared fixture days-stage.trio
        pos = len(serial_text())
        type_line(mon, "open calendar")
        ok_settled = wait_serial('mother: settled "days-stage": 5 of 5 intentions held', 20, pos)
        ok_open = wait_serial(
            "mother: days open -> 2026-12 (today=2026-12-08 sun=1 badge=1 year=1 today_line=1 ret=1)",
            15,
            pos,
        )
        time.sleep(0.4)
        img_dec = dump_screen(mon, "dec2026")
        badge_dec = count_color(img_dec, (214, 74, 132), box=(0, 112, 800, 540))
        year_dec = count_color(img_dec, (232, 180, 74), box=(160, 56, 520, 110))
        check("D1: shared fixture settled 5/5 at 2026-12 (today=2026-12-08)", ok_settled and ok_open)
        check("D1: Dec 2026 rendered today badge and glowing year pixels",
              badge_dec >= 200 and year_dec >= 20, f"badge_px={badge_dec}, year_px={year_dec}")

        # 2. Focused keys separately: Right -> 2027-01, Right -> 2027-02 (badge off-screen), Left -> 2027-01, Home -> 2026-12
        pos = len(serial_text())
        send_key(mon, "right")
        ok_k1 = wait_serial("mother: days key-next -> 2027-01", 8, pos)
        pos = len(serial_text())
        send_key(mon, "right")
        ok_k2 = wait_serial("mother: days key-next -> 2027-02", 8, pos)
        time.sleep(0.3)
        img_feb = dump_screen(mon, "feb2027")
        badge_feb = count_color(img_feb, (214, 74, 132), box=(0, 112, 800, 540))
        pos = len(serial_text())
        send_key(mon, "left")
        ok_k3 = wait_serial("mother: days key-prev -> 2027-01", 8, pos)
        pos = len(serial_text())
        send_key(mon, "home")
        ok_k4 = wait_serial("mother: days key-today -> 2026-12", 8, pos)
        check("D1: focused keys step forward (Dec->Jan->Feb), back, and return Home",
              ok_k1 and ok_k2 and ok_k3 and ok_k4)
        check("D1: Feb 2027 pixels drop today badge cleanly", badge_feb == 0, f"badge_px={badge_feb}")

        # 3. PS/2 pointer clicks separately: [>] (136,79), [<] (102,79), [Today] (47,79)
        cur_x, cur_y = 400, 300
        pos = len(serial_text())
        mouse_step_move(mon, 136 - cur_x, 79 - cur_y)
        cur_x, cur_y = 136, 79
        mouse_left_click(mon)
        ok_m1 = wait_serial("mother: days click-next -> 2027-01", 8, pos)

        # Keep while stepped to 2027-01 to prove Keep saves only .trio, not browsed month
        pos = len(serial_text())
        send_key(mon, "f2")
        ok_kept = wait_serial("mother: kept days-stage.trio", 15, pos)

        pos = len(serial_text())
        mouse_step_move(mon, 102 - cur_x, 79 - cur_y)
        cur_x, cur_y = 102, 79
        mouse_left_click(mon)
        ok_m2 = wait_serial("mother: days click-prev -> 2026-12", 8, pos)
        pos = len(serial_text())
        mouse_left_click(mon)
        ok_m3 = wait_serial("mother: days click-prev -> 2026-11", 8, pos)

        pos = len(serial_text())
        mouse_step_move(mon, 47 - cur_x, 79 - cur_y)
        cur_x, cur_y = 47, 79
        mouse_left_click(mon)
        ok_m4 = wait_serial("mother: days click-today -> 2026-12", 8, pos)
        time.sleep(0.3)
        img_ret = dump_screen(mon, "returned")
        badge_ret = count_color(img_ret, (214, 74, 132), box=(0, 112, 800, 540))
        check("D1: PS/2 mouse clicks step [>], [<]x2, and [Today] back to Dec 2026",
              ok_m1 and ok_m2 and ok_m3 and ok_m4 and badge_ret >= 200, f"badge_px={badge_ret}")
        check("D1: F2 Keep saved days-stage.trio onto ide0 while viewing 2027-01", ok_kept)

        # 4. Prompt isolation + honest refusal of unheld requests (typing releases Days focus!)
        pos = len(serial_text())
        type_line(mon, "bad calendar")
        ok_ref = wait_serial('mother: settled "days-hostile": 1 of 3 intentions held', 15, pos)
        ok_ref_why = wait_serial("glowing red", 5, pos) and wait_serial("four calendars", 5, pos)
        check("D1: typing released Days focus; unheld requests refused honestly by intention",
              ok_ref and ok_ref_why)

        # 5. Chat dock + browser smoke test
        pos = len(serial_text())
        send_key(mon, "f4")
        ok_chat_open = wait_serial("mother: chat dock -> open", 8, pos)
        pos = len(serial_text())
        type_line(mon, "hello")
        ok_chat_reply = wait_serial("mother: chat reply", 15, pos) or wait_serial("hello", 15, pos)
        send_key(mon, "f4")

        pos = len(serial_text())
        type_line(mon, "open browser")
        ok_br = wait_serial('mother: settled "browser": 6 of 6 intentions held', 20, pos)
        ok_p1 = wait_serial("web: 200 http://10.0.2.2:8789/", 15, pos)
        time.sleep(0.4)
        img_br = dump_screen(mon, "browser")
        lp = find_link_center(img_br)
        ok_p2 = False
        if lp:
            pos = len(serial_text())
            mouse_step_move(mon, lp[0] - cur_x, lp[1] - cur_y)
            cur_x, cur_y = lp
            mouse_left_click(mon)
            ok_p2 = wait_serial("web: 200 http://10.0.2.2:8789/next.html", 15, pos)
        check("D1: chat dock and browser still keep their input and cross live",
              ok_chat_open and ok_chat_reply and ok_br and ok_p1 and ok_p2)
    finally:
        stop_qemu(q, mon)

    # --- BOOT 2: Cold reboot -> F3 Shelf reopens kept days-stage.trio fresh at 2026-12 ---
    q2, mon2 = launch_qemu(45632)
    try:
        ok_boot2 = wait_serial("mother: ready", 20)
        pos = len(serial_text())
        send_key(mon2, "f3", pause=0.4)
        ok_shelf = wait_serial("days-stage.trio", 10, pos)
        pos = len(serial_text())
        send_key(mon2, "ret", pause=0.4)
        ok_reopen = wait_serial('mother: settled "days-stage": 5 of 5 intentions held', 15, pos)
        ok_reopen_month = wait_serial("mother: days open -> 2026-12 (today=2026-12-08", 10, pos)
        time.sleep(0.4)
        img_re = dump_screen(mon2, "reopened")
        badge_re = count_color(img_re, (214, 74, 132), box=(0, 112, 800, 540))
        check("D1: cold reboot F3 Shelf reopened kept days-stage.trio fresh at 2026-12",
              ok_boot2 and ok_shelf and ok_reopen and ok_reopen_month and badge_re >= 200,
              f"badge_px={badge_re}")
    finally:
        stop_qemu(q2, mon2)
finally:
    ai_srv.shutdown()
    web_srv.shutdown()

passed = sum(1 for _, ok in checks if ok)
print(f"\nD1 SUMMARY: {passed}/{len(checks)} passed", flush=True)
if passed != len(checks):
    print("--- LAST SERIAL ---", flush=True)
    print(serial_text()[-2500:], flush=True)
    sys.exit(1)
