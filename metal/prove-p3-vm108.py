"""Pixels P3 proof on live Proxmox VM 108.
Uploads artifacts/metal/trio-metal.iso as trio-metal-pixels-cat.iso, attaches it to VM 108 ide2,
starts VM 108, reads COM1 witness via termproxy, captures the live 800x600 framebuffer over
Proxmox vncproxy + vncwebsocket (RFB 3.8), compares the 500x500 cat crop pixel-for-pixel
against the host bare raster, and stops VM 108 at the end, whatever happens."""
import re, ssl, struct, sys, threading, time, urllib.parse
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
serial_out = out / "pixels-p3-vm108-serial.txt"
png_out = out / "pixels-p3-vm108-cat.png"

got = bytearray()
stop_serial = threading.Event()
checks = []


def check(name, ok, detail=""):
    checks.append((name, ok))
    suffix = f"  ({detail})" if detail else ""
    print(("PASS " if ok else "FAIL ") + name + suffix, flush=True)


def serial_text():
    return got.decode("utf-8", errors="replace")


def wait_for(needle, seconds=30):
    end = time.time() + seconds
    while time.time() < end:
        if needle in serial_text():
            return True
        time.sleep(0.25)
    return False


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


def capture_vnc(ssl_ctx) -> Image.Image:
    vp = call("POST", VM + "/vncproxy", data={"websocket": 1})
    url = "wss://%s:%d/api2/json/nodes/pve/qemu/108/vncwebsocket?port=%s&vncticket=%s" % (
        c["host"], c["port"], vp["port"], urllib.parse.quote(vp["ticket"], safe=""))
    ws = connect(url, ssl=ssl_ctx, additional_headers=H, subprotocols=["binary"], open_timeout=15)
    try:
        rd = WsReader(ws)
        ver = rd.read_exact(12)
        print("VNC server version:", ver.decode("ascii", errors="replace").strip(), flush=True)
        ws.send(b"RFB 003.008\n")

        nsec = rd.read_exact(1)[0]
        if nsec == 0:
            rlen = struct.unpack("!I", rd.read_exact(4))[0]
            raise RuntimeError("VNC refused: " + rd.read_exact(rlen).decode("utf-8", errors="replace"))
        sec_types = list(rd.read_exact(nsec))
        print("VNC security types:", sec_types, flush=True)

        if 1 in sec_types:
            ws.send(bytes([1]))
        elif 2 in sec_types:
            ws.send(bytes([2]))
            chal = rd.read_exact(16)
            ws.send(vnc_des_encrypt(chal, vp["ticket"]))
        else:
            raise RuntimeError(f"Unsupported VNC security types: {sec_types}")

        sec_result = struct.unpack("!I", rd.read_exact(4))[0]
        if sec_result != 0:
            raise RuntimeError(f"VNC auth failed with code {sec_result}")

        # ClientInit (shared = 1)
        ws.send(bytes([1]))
        # ServerInit: w(u16) h(u16) pixelformat(16) name_len(u32) name(...)
        hdr = rd.read_exact(24)
        w, h = struct.unpack("!HH", hdr[:4])
        name_len = struct.unpack("!I", hdr[20:24])[0]
        name = rd.read_exact(name_len).decode("utf-8", errors="replace")
        print(f"VNC initial desktop: {w}x{h} ({name})", flush=True)

        # SetPixelFormat: 32bpp, depth 24, little-endian, true-color, R=16, G=8, B=0 (BGRX in LE bytes)
        spf = struct.pack("!BBBBBBBBHHHBBBxxx",
                          0, 0, 0, 0,
                          32, 24, 0, 1,
                          255, 255, 255,
                          16, 8, 0)
        ws.send(spf)
        # SetEncodings: Raw (0) and DesktopSize (-223)
        ws.send(struct.pack("!BBHii", 2, 0, 2, 0, -223))

        fb = Image.new("RGB", (w, h), (0, 0, 0))
        got_full = False
        # Request full framebuffer, handle DesktopSize resize if SeaBIOS just switched to 800x600
        for attempt in range(4):
            ws.send(struct.pack("!BBHHHH", 3, 0, 0, 0, w, h))
            deadline = time.time() + 10.0
            while time.time() < deadline:
                try:
                    mtype = rd.read_exact(1, timeout=2.0)[0]
                except TimeoutError:
                    if got_full:
                        break
                    continue
                if mtype == 0:  # FramebufferUpdate
                    _, nrects = struct.unpack("!BH", rd.read_exact(3))
                    resized = False
                    for _ in range(nrects):
                        rx, ry, rw, rh, enc = struct.unpack("!HHHHi", rd.read_exact(12))
                        if enc == -223:  # DesktopSize
                            w, h = rw, rh
                            fb = Image.new("RGB", (w, h), (0, 0, 0))
                            print(f"VNC DesktopSize -> {w}x{h}", flush=True)
                            resized = True
                        elif enc == 0:  # Raw
                            raw = rd.read_exact(rw * rh * 4, timeout=20.0)
                            # Little-endian 32-bit with B@0, G@8, R@16 -> bytes are B, G, R, X
                            tile = Image.frombytes("RGB", (rw, rh), raw, "raw", "BGRX")
                            fb.paste(tile, (rx, ry))
                            if rw == w and rh == h:
                                got_full = True
                        else:
                            raise RuntimeError(f"Unexpected RFB encoding {enc}")
                    if resized:
                        got_full = False
                        break
                    if got_full:
                        return fb
                elif mtype == 1:  # SetColourMapEntries
                    _, _, n = struct.unpack("!BHH", rd.read_exact(5))
                    rd.read_exact(n * 6)
                elif mtype == 2:  # Bell
                    pass
                elif mtype == 3:  # ServerCutText
                    _, clen = struct.unpack("!3sI", rd.read_exact(7))
                    rd.read_exact(clen)
                else:
                    raise RuntimeError(f"Unknown RFB server message {mtype}")
            if got_full:
                return fb
        return fb
    finally:
        ws.close()


print("Uploading ISO to Proxmox local storage...", flush=True)
with open(iso, "rb") as f:
    up = call("POST", "/nodes/pve/storage/local/upload", data={"content": "iso"},
              files={"filename": ("trio-metal-pixels-cat.iso", f, "application/octet-stream")})
print("UPLOAD:", up, flush=True)
time.sleep(2)
call("PUT", VM + "/config", data={"ide2": "local:iso/trio-metal-pixels-cat.iso,media=cdrom"})
cfg = call("GET", VM + "/config")
print("IDE0:", cfg.get("ide0"), "| IDE2:", cfg.get("ide2"), "| BOOT:", cfg.get("boot"), flush=True)

if call("GET", VM + "/status/current")["status"] != "running":
    call("POST", VM + "/status/start")
    time.sleep(2)

ssl_ctx = ssl.create_default_context()
ssl_ctx.check_hostname = False
ssl_ctx.verify_mode = ssl.CERT_NONE

vm_img = None
try:
    tp = call("POST", VM + "/termproxy", data={"serial": "serial0"})
    turl = "wss://%s:%d/api2/json/nodes/pve/qemu/108/vncwebsocket?port=%s&vncticket=%s" % (
        c["host"], c["port"], tp["port"], urllib.parse.quote(tp["ticket"], safe=""))
    tws = connect(turl, ssl=ssl_ctx, additional_headers=H, subprotocols=["binary"], open_timeout=10)
    tws.send(("%s:%s\n" % (tp["user"], tp["ticket"])).encode())
    tws.recv(timeout=5)

    def reader():
        while not stop_serial.is_set():
            try:
                m = tws.recv(timeout=1)
            except TimeoutError:
                continue
            except Exception:
                break
            got.extend(m if isinstance(m, bytes) else m.encode())

    threading.Thread(target=reader, daemon=True).start()
    call("POST", VM + "/status/reset")

    painted = wait_for("screen: painted 15 shapes into 500x500", 30)
    time.sleep(1.5)  # let framebuffer settle completely before VNC grab
    vm_img = capture_vnc(ssl_ctx)
    vm_img.save(png_out)
    tws.close()
finally:
    stop_serial.set()
    call("POST", VM + "/status/stop")
    time.sleep(3)
    st = call("GET", VM + "/status/current")
    print("VM108_AFTER:", st["status"], "UPTIME:", st.get("uptime"), flush=True)
    serial_out.write_text(serial_text(), encoding="utf-8")

txt = serial_text()
check("VM 108: BIOS switched on 800 x 600 at 32 bits", "screen: 800 x 600, 32 bits" in txt)
check("VM 108: 15 of 16 intentions held", "15 of 16 intentions held" in txt)
check("VM 108: the portrait refused honestly (no disk)",
      "the portrait" in txt and "does not offer a disk" in txt)
m_paint = re.search(r"screen: painted (\d+) shapes into (\d+)x(\d+) at \((\d+), (\d+)\)", txt)
check("VM 108: painted 15 shapes into 500x500",
      m_paint is not None and m_paint.group(1) == "15" and m_paint.group(2) == "500",
      m_paint.group(0) if m_paint else "missing")
check("VM 108: VNC capture is 800 x 600", vm_img is not None and vm_img.size == (800, 600),
      str(vm_img.size) if vm_img else "none")

bare500 = Image.open(out / "pixels-p2-bare-500.ppm").convert("RGB")
if vm_img is not None and m_paint:
    ox, oy, side = int(m_paint.group(4)), int(m_paint.group(5)), int(m_paint.group(2))
    crop = vm_img.crop((ox, oy, ox + side, oy + side))
    diff = sum(1 for a, b in zip(bare500.getdata(), crop.getdata()) if a != b)
    check("VM 108: live 500x500 cat matches bare raster identically",
          diff == 0, f"{diff} / {side * side} pixels differ")
    qemu_full = Image.open(out / "pixels-p2-cat.png").convert("RGB")
    full_diff = sum(1 for a, b in zip(qemu_full.getdata(), vm_img.getdata()) if a != b)
    print(f"VM 108 vs local QEMU full 800x600 diff: {full_diff} / {800*600} pixels", flush=True)
else:
    check("VM 108: live 500x500 cat matches bare raster identically", False, "no capture")

check("VM 108: stopped cleanly after capture", call("GET", VM + "/status/current")["status"] == "stopped")

print("\n===== VM 108 serial =====\n" + txt.strip())
bad = sum(1 for _, ok in checks if not ok)
print(f"\nPIXELS_P3_VM108: {len(checks) - bad} passed, {bad} failed")
sys.exit(0 if bad == 0 else 1)
