"""Pointer R2 proof on live Proxmox VM 108 (real RFB PointerEvent clicks over Proxmox VNC).
Uploads the 6-hand Mother LAN ISO to VM 108 ide2, boots against the real 32 GB ide0 disk
(holding cat.png, sailboat.trio, clock.trio, desk.trio):
  1. Verifies `mouse: PS/2 AUX enabled` and all 6 hands on the honesty strip.
  2. Tests VNC PointerEvent delivery first without changing VM config; if Proxmox's default
     USB tablet swallows pointer events, sets `tablet: 0` (pre-approved) and reboots cleanly.
  3. Sends real RFB PointerEvent clicks over Proxmox VNC:
     - Left-clicks [F3 Shelf] (750, 16) -> opens disk shelf -> live VNC capture.
     - Left-clicks desk.trio row (180, 163) -> loads sailboat + live clock -> live VNC capture.
     - Left-clicks right clock pane (600, 300) -> switches focus without Tab -> live VNC capture
       and checks crisp arrow cursor pixels at (600, 300).
  4. Types `/toss` via Proxmox sendkey right after mouse traffic -> zero lost keys.
  5. Stops VM 108 cleanly afterward."""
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
serial_out = out / "pointer-r2-vm108-serial.txt"
png_shelf = out / "pointer-r2-vm108-shelf.png"
png_pane = out / "pointer-r2-vm108-pane.png"

KEYS = {" ": "spc", "/": "slash", ".": "dot", "-": "minus"}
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
    send_key("ret", pause=0.2)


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
        """Sweeps from bottom-right to (0, 0) in small PS/2-safe steps so BOTH QEMU's VNC
        relative tracker and bare metal's clamped cursor are locked at (0, 0)."""
        # First jump VNC tracker to (799, 599) then step smoothly down to (0, 0)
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
        self.send_ptr(0, self.cur_x, self.cur_y, pause=0.25)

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

    def wait_for(self, needle: str, timeout: float = 15.0, start_at: int = 0) -> bool:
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


print("Uploading 6-hand Mother LAN ISO to Proxmox local storage...", flush=True)
with open(iso, "rb") as f:
    up = call("POST", "/nodes/pve/storage/local/upload", data={"content": "iso"},
              files={"filename": ("trio-metal-mother-lan.iso", f, "application/octet-stream")})
print("UPLOAD:", up, flush=True)
time.sleep(2)
call("PUT", VM + "/config", data={"ide2": "local:iso/trio-metal-mother-lan.iso,media=cdrom"})

ssl_ctx = ssl.create_default_context()
ssl_ctx.check_hostname = False
ssl_ctx.verify_mode = ssl.CERT_NONE


def run_pointer_session(label: str):
    s = SerialSession(ssl_ctx)
    vnc = None
    try:
        s.start_boot()
        time.sleep(0.6)
        vnc = VncSession(ssl_ctx)
        # Grab once first so VNC mode is synced to 800x600
        vnc.grab()
        print(f"{label}: VNC {vnc.w}x{vnc.h} connected; calibrating cursor origin...", flush=True)
        vnc.calibrate_origin()

        # Click [F3 Shelf] at (750, 16)
        pos = len(s.text())
        vnc.move_to(750, 16)
        vnc.left_click()
        if not s.wait_for("mother: click ", timeout=4.0, start_at=pos):
            print(f"{label}: no PS/2 click received (USB tablet likely intercepting VNC)", flush=True)
            return None, None, s.text()

        s.wait_for("mother: shelf ", timeout=8.0, start_at=pos)
        time.sleep(0.4)
        im_shelf = vnc.grab()
        im_shelf.save(png_shelf)
        print(f"{label}: clicked [F3 Shelf] open!", flush=True)

        # Find desk.trio row index
        shelf_line = next(
            (l.strip() for l in s.text()[pos:].splitlines() if l.strip().startswith("mother: shelf ")),
            "",
        )
        names = shelf_line.split(":", 2)[-1].strip().split() if ":" in shelf_line else []
        idx = names.index("desk.trio") if "desk.trio" in names else max(0, len(names) - 1)
        row_y = 56 + 49 + idx * 24 + 10
        print(f"{label}: clicking desk.trio at (180, {row_y}) (row {idx} in {names})...", flush=True)

        pos = len(s.text())
        vnc.move_to(180, row_y)
        vnc.left_click()
        s.wait_for("mother: workspace right loaded ", timeout=12.0, start_at=pos)
        time.sleep(0.8)

        # Click right clock pane at (600, 300) to switch focus without Tab
        pos = len(s.text())
        vnc.move_to(600, 300)
        vnc.left_click()
        s.wait_for("mother: focus -> right half", timeout=8.0, start_at=pos)
        time.sleep(0.4)
        im_pane = vnc.grab()
        im_pane.save(png_pane)
        print(f"{label}: clicked right clock pane to focus!", flush=True)

        # Verify PS/2 keyboard coexistence right after VNC mouse clicks
        pos = len(s.text())
        type_line("/toss")
        s.wait_for('mother: tossed "desk"', timeout=10.0, start_at=pos)
        return im_shelf, im_pane, s.text()
    finally:
        if vnc is not None:
            vnc.close()
        s.close()
        stop_vm()


im_shelf = None
im_pane = None
txt = ""
tablet_toggled = False

try:
    im_shelf, im_pane, txt = run_pointer_session("TRY1 (default config)")
    if im_shelf is None:
        print("Setting tablet: 0 on VM 108 (pre-approved) so Proxmox VNC routes to PS/2 AUX...", flush=True)
        call("PUT", VM + "/config", data={"tablet": 0})
        tablet_toggled = True
        time.sleep(1.0)
        im_shelf, im_pane, txt = run_pointer_session("TRY2 (tablet=0)")
finally:
    st = stop_vm()
    print("FINAL VM 108 STATUS:", st["status"], "| tablet_toggled:", tablet_toggled, flush=True)

serial_out.write_text(txt, encoding="utf-8")

check("VM 108 R2: PS/2 AUX mouse probed & enabled on i8042",
      "mouse: PS/2 AUX enabled" in txt)
check("VM 108 R2: honesty strip confesses all 6 hardware hands including 'a pointer'",
      "machine offers: pixels, keys, a pointer, a clock, a network, a disk" in txt)
check("VM 108 R2: real VNC RFB left-click opened [F3 Shelf]",
      "mother: click (750, 16)" in txt and "mother: shelf " in txt and "desk.trio" in txt)
check("VM 108 R2: real VNC RFB left-click on desk.trio row loaded sailboat + live clock",
      "mother: loaded desk.trio" in txt
      and "mother: workspace left loaded sailboat.trio" in txt
      and "mother: workspace right loaded clock.trio" in txt)
check("VM 108 R2: real VNC RFB left-click on right half switched focus without Tab",
      "mother: click (600, 300)" in txt and "mother: focus -> right half" in txt)
if im_pane is not None:
    px_tip = im_pane.getpixel((600, 300))
    px_fill = im_pane.getpixel((601, 302))
    check("VM 108 R2: 12x18 arrow cursor rendered cleanly at hotspot (600, 300) over live VNC",
          px_tip == (0, 0, 0) and px_fill == (255, 255, 255),
          f"tip={px_tip}, fill={px_fill}")
else:
    check("VM 108 R2: 12x18 arrow cursor rendered cleanly at hotspot (600, 300) over live VNC", False)
check("VM 108 R2: PS/2 keyboard typing works cleanly right after VNC mouse clicks",
      'mother: tossed "desk"' in txt)
check("VM 108 cleanly stopped after proof",
      call("GET", VM + "/status/current")["status"] == "stopped")

passed = sum(1 for _, ok in checks if ok)
print(f"\nR2-VM108 SUMMARY: {passed}/{len(checks)} passed (tablet_toggled={tablet_toggled})", flush=True)
sys.exit(0 if passed == len(checks) else 1)
