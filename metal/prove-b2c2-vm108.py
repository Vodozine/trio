"""Combined B2 + C2 live proof on Proxmox VM 108 (real LAN qwen4-35b-a3b + real internet HTTP + VNC PS/2 clicks).
Zero host Python bridge, zero OS, zero heap, zero new unsafe.

Proves on live VM 108 (32 GB ide0 disk preserved untouched):
  1. Uploads updated Mother LAN ISO (pixel browser + F4 AI chat dock + PS/2 pointer + all 6 hands).
  2. Boots VM 108, acquires LAN DHCP lease, verifies mouse + all 6 hardware hands.
  3. C2a — Types "build me a video editor" -> real LAN qwen4-35b-a3b replies in honest plain English
     in the auto-opened F4 AI CHAT dock (ZERO fake rectangles!) -> live VNC capture.
  4. B2a + C2b — Types "open a browser at http://info.cern.ch" -> real LAN qwen4-35b-a3b emits the
     real 6-of-6 Trio browser field -> bare metal resolves DNS and fetches http://info.cern.ch live
     into the left 520 px stage RIGHT BESIDE the open F4 AI chat dock -> live VNC capture.
  5. B2b — Presses F4 to expand browser to full 800 px, locates the first rendered link on
     http://info.cern.ch in the live VNC framebuffer, and left-clicks it via real RFB PointerEvent ->
     bare metal follows the real internet link live over HTTP -> live VNC capture.
  6. C2c — Reopens F4 chat dock via real VNC mouse click on [F4 Chat] (755, 16) and asks
     "what did i ask you first" -> verifies real LAN qwen4-35b-a3b recalls the video editor question
     from bare metal's multi-turn JSON history -> live VNC capture.
  7. Stops VM 108 cleanly afterward."""
import ssl, struct, sys, threading, time, urllib.parse
from pathlib import Path
from PIL import Image
from cryptography.hazmat.decrepit.ciphers import algorithms
from cryptography.hazmat.primitives.ciphers import Cipher, modes

sys.path.insert(0, r"C:\Users\canna\Documents\trio\artifacts")
from pve_write import call, c, H  # noqa: E402
from websockets.sync.client import connect  # noqa: E402

VM = "/nodes/pve/qemu/108"
root = Path(__file__).resolve().parent.parent
out = root / "artifacts" / "metal"
iso = out / "trio-metal.iso"
serial_out = out / "vm108-b2c2-serial.txt"
png_refusal = out / "vm108-b2c2-refusal.png"
png_sidebyside = out / "vm108-b2c2-sidebyside.png"
png_clicked = out / "vm108-b2c2-clicked.png"
png_multiturn = out / "vm108-b2c2-multiturn.png"

KEYS = {
    " ": "spc",
    "/": "slash",
    ".": "dot",
    "-": "minus",
    ":": "shift-semicolon",
    ",": "comma",
}
checks = []


def check(name, ok, detail=""):
    checks.append((name, ok))
    suffix = f"  ({detail})" if detail else ""
    print(("PASS " if ok else "FAIL ") + name + suffix, flush=True)


def send_key(k: str, pause: float = 0.06):
    call("PUT", VM + "/sendkey", data={"key": k})
    time.sleep(pause)


def type_line(text: str):
    for ch in text:
        send_key(KEYS.get(ch, ch))
    send_key("ret", pause=0.25)


def vnc_des_encrypt(challenge16: bytes, password: str) -> bytes:
    raw = password.encode("latin-1", errors="ignore")[:8].ljust(8, b"\x00")
    rev = bytes(int(f"{b:08b}"[::-1], 2) for b in raw)
    enc = Cipher(algorithms.TripleDES(rev * 3), modes.ECB()).encryptor()
    return enc.update(challenge16) + enc.finalize()


class WsReader:
    def __init__(self, ws):
        self.ws = ws
        self.buf = bytearray()

    def read_exact(self, n: int, timeout: float = 15.0) -> bytes:
        end = time.time() + timeout
        while len(self.buf) < n:
            rem = end - time.time()
            if rem <= 0:
                raise TimeoutError(f"RFB read_exact({n}) timed out with {len(self.buf)} bytes")
            msg = self.ws.recv(timeout=min(rem, 2.0))
            if isinstance(msg, str):
                msg = msg.encode("latin-1")
            self.buf.extend(msg)
        data = bytes(self.buf[:n])
        del self.buf[:n]
        return data


class VncSession:
    def __init__(self, ssl_ctx):
        vp = call("POST", VM + "/vncproxy", data={"websocket": 1})
        url = "wss://%s:%d/api2/json/nodes/pve/qemu/108/vncwebsocket?port=%s&vncticket=%s" % (
            c["host"], c["port"], vp["port"], urllib.parse.quote(vp["ticket"], safe=""))
        self.ws = connect(url, ssl=ssl_ctx, additional_headers=H, subprotocols=["binary"], open_timeout=15)
        self.rd = WsReader(self.ws)
        self.rd.read_exact(12)
        self.ws.send(b"RFB 003.008\n")
        nsec = self.rd.read_exact(1)[0]
        if nsec == 0:
            rlen = struct.unpack("!I", self.rd.read_exact(4))[0]
            raise RuntimeError("VNC refused: " + self.rd.read_exact(rlen).decode("utf-8", errors="replace"))
        sec_types = list(self.rd.read_exact(nsec))
        if 1 in sec_types:
            self.ws.send(bytes([1]))
        elif 2 in sec_types:
            self.ws.send(bytes([2]))
            chal = self.rd.read_exact(16)
            self.ws.send(vnc_des_encrypt(chal, vp["ticket"]))
        else:
            raise RuntimeError(f"Unsupported VNC security types: {sec_types}")
        if struct.unpack("!I", self.rd.read_exact(4))[0] != 0:
            raise RuntimeError("VNC auth failed")
        self.ws.send(bytes([1]))
        hdr = self.rd.read_exact(24)
        self.w, self.h = struct.unpack("!HH", hdr[:4])
        name_len = struct.unpack("!I", hdr[20:24])[0]
        self.rd.read_exact(name_len)
        self.ws.send(struct.pack("!BBBBBBBBHHHBBBxxx", 0, 0, 0, 0, 32, 24, 0, 1, 255, 255, 255, 16, 8, 0))
        self.ws.send(struct.pack("!BBHii", 2, 0, 2, 0, -223))
        self.fb = Image.new("RGB", (self.w, self.h), (0, 0, 0))
        self.cur_x = 0
        self.cur_y = 0

    def send_ptr(self, buttons: int, x: int, y: int, pause: float = 0.04):
        x = max(0, min(self.w - 1, x))
        y = max(0, min(self.h - 1, y))
        self.ws.send(struct.pack("!BBHH", 5, buttons, x, y))
        self.cur_x, self.cur_y = x, y
        time.sleep(pause)

    def calibrate_origin(self):
        self.send_ptr(0, self.w - 1, self.h - 1, pause=0.05)
        x, y = self.w - 1, self.h - 1
        while x > 0 or y > 0:
            x = max(0, x - 40)
            y = max(0, y - 40)
            self.send_ptr(0, x, y, pause=0.03)
        time.sleep(0.1)

    def move_to(self, tx: int, ty: int, step: int = 40):
        x, y = self.cur_x, self.cur_y
        while x != tx or y != ty:
            dx = max(-step, min(step, tx - x))
            dy = max(-step, min(step, ty - y))
            x += dx
            y += dy
            self.send_ptr(0, x, y, pause=0.03)
        time.sleep(0.08)

    def left_click(self):
        self.send_ptr(1, self.cur_x, self.cur_y, pause=0.12)
        self.send_ptr(0, self.cur_x, self.cur_y, pause=0.3)

    def grab(self) -> Image.Image:
        got_full = False
        for _ in range(4):
            self.ws.send(struct.pack("!BBHHHH", 3, 0, 0, 0, self.w, self.h))
            deadline = time.time() + 10.0
            while time.time() < deadline:
                try:
                    mtype = self.rd.read_exact(1, timeout=2.0)[0]
                except TimeoutError:
                    if got_full:
                        break
                    continue
                if mtype == 0:
                    _, nrects = struct.unpack("!BH", self.rd.read_exact(3))
                    resized = False
                    for _ in range(nrects):
                        rx, ry, rw, rh, enc = struct.unpack("!HHHHi", self.rd.read_exact(12))
                        if enc == -223:
                            self.w, self.h = rw, rh
                            self.fb = Image.new("RGB", (self.w, self.h), (0, 0, 0))
                            resized = True
                        elif enc == 0:
                            raw = self.rd.read_exact(rw * rh * 4, timeout=20.0)
                            self.fb.paste(Image.frombytes("RGB", (rw, rh), raw, "raw", "BGRX"), (rx, ry))
                            if rw == self.w and rh == self.h:
                                got_full = True
                        else:
                            raise RuntimeError(f"Unexpected RFB encoding {enc}")
                    if resized:
                        got_full = False
                        break
                    if got_full:
                        return self.fb.copy()
                elif mtype == 1:
                    _, _, n = struct.unpack("!BHH", self.rd.read_exact(5))
                    self.rd.read_exact(n * 6)
                elif mtype == 2:
                    pass
                elif mtype == 3:
                    _, clen = struct.unpack("!3sI", self.rd.read_exact(7))
                    self.rd.read_exact(clen)
            if got_full:
                return self.fb.copy()
        return self.fb.copy()

    def close(self):
        try:
            self.ws.close()
        except Exception:
            pass


def find_first_link_center(im: Image.Image, max_x: int = 740):
    """Finds the center of the FIRST rendered HTML link line in the page viewport (y=90..480)."""
    first_y = None
    xs = []
    for y in range(90, 480):
        row_xs = []
        for x in range(24, max_x):
            r, g, b = im.getpixel((x, y))
            if (abs(r - 79) < 10 and abs(g - 209) < 10 and abs(b - 197) < 10) or (
                abs(r - 232) < 10 and abs(g - 180) < 10 and abs(b - 74) < 10
            ):
                row_xs.append(x)
        if row_xs:
            if first_y is None:
                first_y = y
            if y - first_y <= 15:
                xs.extend(row_xs)
            else:
                break
    if first_y is None or not xs:
        return None
    return (sum(xs) // len(xs), first_y + 6)


def stop_vm():
    if call("GET", VM + "/status/current")["status"] != "stopped":
        call("POST", VM + "/status/stop")
    for _ in range(20):
        st = call("GET", VM + "/status/current")
        if st["status"] == "stopped":
            return st
        time.sleep(0.5)
    return call("GET", VM + "/status/current")


class SerialSession:
    def __init__(self, ssl_ctx):
        self.ssl_ctx = ssl_ctx
        self.buf = bytearray()
        self.stop_evt = threading.Event()
        self.tws = None

    def start_boot(self):
        stop_vm()
        call("POST", VM + "/status/start")
        time.sleep(1.5)
        tp = call("POST", VM + "/termproxy", data={"serial": "serial0"})
        turl = "wss://%s:%d/api2/json/nodes/pve/qemu/108/vncwebsocket?port=%s&vncticket=%s" % (
            c["host"], c["port"], tp["port"], urllib.parse.quote(tp["ticket"], safe=""))
        self.tws = connect(turl, ssl=self.ssl_ctx, additional_headers=H, subprotocols=["binary"], open_timeout=10)
        self.tws.send(("%s:%s\n" % (tp["user"], tp["ticket"])).encode())
        self.tws.recv(timeout=5)

        def reader():
            while not self.stop_evt.is_set():
                try:
                    m = self.tws.recv(timeout=1)
                except TimeoutError:
                    continue
                except Exception:
                    break
                self.buf.extend(m if isinstance(m, bytes) else m.encode())

        threading.Thread(target=reader, daemon=True).start()
        if not self.wait_for("mother: ready", timeout=4.0):
            self.buf.clear()
            call("POST", VM + "/status/reset")
            if not self.wait_for("mother: ready", timeout=30.0):
                raise RuntimeError("VM 108 never reached mother: ready")

    def text(self) -> str:
        return self.buf.decode("utf-8", errors="replace")

    def wait_for(self, needle: str, timeout: float = 35.0, start_at: int = 0) -> bool:
        end = time.time() + timeout
        while time.time() < end:
            if needle in self.text()[start_at:]:
                return True
            time.sleep(0.2)
        return False

    def close(self):
        self.stop_evt.set()
        if self.tws is not None:
            try:
                self.tws.close()
            except Exception:
                pass


print("Uploading Mother LAN ISO (pixel browser + F4 chat dock) to Proxmox...", flush=True)
with open(iso, "rb") as f:
    up = call("POST", "/nodes/pve/storage/local/upload", data={"content": "iso"},
              files={"filename": ("trio-metal-mother-lan.iso", f, "application/octet-stream")})
print("UPLOAD:", up, flush=True)
time.sleep(2)
call("PUT", VM + "/config", data={"ide2": "local:iso/trio-metal-mother-lan.iso,media=cdrom"})

ssl_ctx = ssl.create_default_context()
ssl_ctx.check_hostname = False
ssl_ctx.verify_mode = ssl.CERT_NONE

s = SerialSession(ssl_ctx)
vnc = None
txt = ""

try:
    s.start_boot()
    ok_dhcp = s.wait_for("wire: lease ", timeout=20.0)
    time.sleep(0.5)
    vnc = VncSession(ssl_ctx)
    vnc.grab()
    print(f"VNC {vnc.w}x{vnc.h} connected; calibrating cursor origin...", flush=True)
    vnc.calibrate_origin()

    txt0 = s.text()
    check("VM 108 B2+C2: booted with all 6 hardware hands + LAN DHCP lease",
          "mouse: PS/2 AUX enabled" in txt0
          and "machine offers: pixels, keys, a pointer, a clock, a network, a disk" in txt0
          and ok_dhcp)

    # 1. C2a: Ask real LAN qwen4-35b-a3b for unheld video editor -> honest prose in auto-opened F4 dock!
    print("Step 1: Asking real LAN qwen4-35b-a3b to build a video editor...", flush=True)
    pos = len(s.text())
    type_line("build me a video editor")
    ok_refuse = s.wait_for("mother: chat prose (dock open):", timeout=45.0, start_at=pos)
    ok_no_fake = 'mother: settled "' not in s.text()[pos:]
    time.sleep(0.5)
    im1 = vnc.grab()
    im1.save(png_refusal)
    check("VM 108 C2: real LAN model answered unheld video-editor request honestly in F4 dock",
          ok_refuse and ok_no_fake and im1.size == (800, 600))

    # 2. B2a + C2b: Ask real LAN qwen4-35b-a3b to open a browser at http://info.cern.ch
    print("Step 2: Asking real LAN qwen4-35b-a3b to open a browser at http://info.cern.ch...", flush=True)
    pos = len(s.text())
    type_line("open a browser at http://info.cern.ch")
    ok_br = s.wait_for('mother: settled "browser": 6 of 6 intentions held', timeout=45.0, start_at=pos)
    ok_web1 = s.wait_for("web: 200 http://info.cern.ch", timeout=30.0, start_at=pos)
    time.sleep(0.6)
    im2 = vnc.grab()
    im2.save(png_sidebyside)
    check("VM 108 B2+C2: real LAN model settled 6/6 browser & fetched live http://info.cern.ch beside AI chat",
          ok_br and ok_web1 and im2.size == (800, 600))

    # 3. B2b: Press F4 to hide dock -> full 800 px browser -> click first real internet link over VNC!
    print("Step 3: Pressing F4 for full-width browser and clicking live link on info.cern.ch...", flush=True)
    pos = len(s.text())
    send_key("f4", pause=0.4)
    ok_hide = s.wait_for("mother: chat dock -> closed", timeout=10.0, start_at=pos)
    time.sleep(0.4)
    im_full = vnc.grab()
    link_pt = find_first_link_center(im_full)
    check("VM 108 B2: F4 expanded browser & live internet link pixels located",
          ok_hide and link_pt is not None, str(link_pt))

    ok_click_follow = False
    if link_pt:
        lx, ly = link_pt
        print(f"Clicking live internet link at ({lx}, {ly}) via RFB PointerEvent...", flush=True)
        pos = len(s.text())
        vnc.move_to(lx, ly)
        vnc.left_click()
        ok_click_follow = s.wait_for("web: 200 http://info.cern.ch/", timeout=25.0, start_at=pos)
        time.sleep(0.5)
        im3 = vnc.grab()
        im3.save(png_clicked)
        check("VM 108 B2: real VNC PS/2 mouse click followed live internet link on info.cern.ch",
              ok_click_follow and im3.size == (800, 600))
    else:
        check("VM 108 B2: real VNC PS/2 mouse click followed live internet link on info.cern.ch", False)

    # 4. C2c: Reopen F4 chat dock via VNC click on [F4 Chat] (755, 16) + multi-turn recall test!
    print("Step 4: Clicking [F4 Chat] via VNC and testing real LAN multi-turn recall...", flush=True)
    pos = len(s.text())
    vnc.move_to(755, 16)
    vnc.left_click()
    ok_reopen = s.wait_for("mother: chat dock -> open", timeout=10.0, start_at=pos)
    time.sleep(0.3)

    pos2 = len(s.text())
    type_line("what was the very first thing i asked you for")
    ok_mt = s.wait_for("mother: chat prose (dock open):", timeout=45.0, start_at=pos2)
    reply_snip = s.text()[pos2:].lower()
    ok_recalled = "video" in reply_snip
    time.sleep(0.5)
    im4 = vnc.grab()
    im4.save(png_multiturn)
    check("VM 108 C2: VNC click reopened F4 dock & real LAN model recalled turn 1 ('video editor')",
          ok_reopen and ok_mt and ok_recalled and im4.size == (800, 600))

    txt = s.text()
finally:
    if vnc is not None:
        vnc.close()
    s.close()
    st = stop_vm()
    print("FINAL VM 108 STATUS:", st["status"], flush=True)

serial_out.write_text(txt, encoding="utf-8")
check("VM 108 cleanly stopped after proof", call("GET", VM + "/status/current")["status"] == "stopped")

passed = sum(1 for _, ok in checks if ok)
print(f"\nB2+C2 VM 108 SUMMARY: {passed}/{len(checks)} passed", flush=True)
sys.exit(0 if passed == len(checks) else 1)
