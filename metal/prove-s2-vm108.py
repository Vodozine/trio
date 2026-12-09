"""Store S2 proof on live Proxmox VM 108 (two cold boots on the real 32 GB ide0 disk).
Uploads artifacts/metal/trio-metal.iso as trio-metal-store-cat.iso, attaches it to VM 108 ide2:
  Boot 1: identifies 32 GB ide0 QEMU HARDDISK, initializes TRIOSTOR on blank disk, writes
          and CRC32-verifies cat.png (196,947 bytes at LBA 16), holds 16 of 16, stops VM 108.
  Boot 2: cold-starts VM 108, finds existing TRIOSTOR gen 1 + verified cat.png on ide0,
          commits gen 2 at LBA 16, holds 16 of 16, captures 800x600 live VNC screen, compares
          pixel-for-pixel with local QEMU, and stops VM 108 cleanly afterward."""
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
boot1_serial_out = out / "store-s2-vm108-boot1-serial.txt"
boot2_serial_out = out / "store-s2-vm108-boot2-serial.txt"
png_out = out / "store-s2-vm108-cat-16of16.png"

checks = []


def check(name, ok, detail=""):
    checks.append((name, ok))
    suffix = f"  ({detail})" if detail else ""
    print(("PASS " if ok else "FAIL ") + name + suffix, flush=True)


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
        rd.read_exact(12)
        ws.send(b"RFB 003.008\n")
        nsec = rd.read_exact(1)[0]
        if nsec == 0:
            rlen = struct.unpack("!I", rd.read_exact(4))[0]
            raise RuntimeError("VNC refused: " + rd.read_exact(rlen).decode("utf-8", errors="replace"))
        sec_types = list(rd.read_exact(nsec))
        if 1 in sec_types:
            ws.send(bytes([1]))
        elif 2 in sec_types:
            ws.send(bytes([2]))
            chal = rd.read_exact(16)
            ws.send(vnc_des_encrypt(chal, vp["ticket"]))
        else:
            raise RuntimeError(f"Unsupported VNC security types: {sec_types}")
        if struct.unpack("!I", rd.read_exact(4))[0] != 0:
            raise RuntimeError("VNC auth failed")
        ws.send(bytes([1]))
        hdr = rd.read_exact(24)
        w, h = struct.unpack("!HH", hdr[:4])
        name_len = struct.unpack("!I", hdr[20:24])[0]
        rd.read_exact(name_len)
        ws.send(struct.pack("!BBBBBBBBHHHBBBxxx", 0, 0, 0, 0, 32, 24, 0, 1, 255, 255, 255, 16, 8, 0))
        ws.send(struct.pack("!BBHii", 2, 0, 2, 0, -223))
        fb = Image.new("RGB", (w, h), (0, 0, 0))
        got_full = False
        for _ in range(4):
            ws.send(struct.pack("!BBHHHH", 3, 0, 0, 0, w, h))
            deadline = time.time() + 10.0
            while time.time() < deadline:
                try:
                    mtype = rd.read_exact(1, timeout=2.0)[0]
                except TimeoutError:
                    if got_full:
                        break
                    continue
                if mtype == 0:
                    _, nrects = struct.unpack("!BH", rd.read_exact(3))
                    resized = False
                    for _ in range(nrects):
                        rx, ry, rw, rh, enc = struct.unpack("!HHHHi", rd.read_exact(12))
                        if enc == -223:
                            w, h = rw, rh
                            fb = Image.new("RGB", (w, h), (0, 0, 0))
                            resized = True
                        elif enc == 0:
                            raw = rd.read_exact(rw * rh * 4, timeout=20.0)
                            fb.paste(Image.frombytes("RGB", (rw, rh), raw, "raw", "BGRX"), (rx, ry))
                            if rw == w and rh == h:
                                got_full = True
                        else:
                            raise RuntimeError(f"Unexpected RFB encoding {enc}")
                    if resized:
                        got_full = False
                        break
                    if got_full:
                        return fb
                elif mtype == 1:
                    _, _, n = struct.unpack("!BHH", rd.read_exact(5))
                    rd.read_exact(n * 6)
                elif mtype == 2:
                    pass
                elif mtype == 3:
                    _, clen = struct.unpack("!3sI", rd.read_exact(7))
                    rd.read_exact(clen)
            if got_full:
                return fb
        return fb
    finally:
        ws.close()


def stop_vm():
    if call("GET", VM + "/status/current")["status"] != "stopped":
        call("POST", VM + "/status/stop")
    for _ in range(20):
        st = call("GET", VM + "/status/current")
        if st["status"] == "stopped":
            return st
        time.sleep(0.5)
    return call("GET", VM + "/status/current")


def run_cold_boot(label, ssl_ctx, grab_vnc=False):
    stop_vm()
    call("POST", VM + "/status/start")
    time.sleep(1.5)
    got = bytearray()
    stop_evt = threading.Event()
    img = None

    tp = call("POST", VM + "/termproxy", data={"serial": "serial0"})
    turl = "wss://%s:%d/api2/json/nodes/pve/qemu/108/vncwebsocket?port=%s&vncticket=%s" % (
        c["host"], c["port"], tp["port"], urllib.parse.quote(tp["ticket"], safe=""))
    tws = connect(turl, ssl=ssl_ctx, additional_headers=H, subprotocols=["binary"], open_timeout=10)
    try:
        tws.send(("%s:%s\n" % (tp["user"], tp["ticket"])).encode())
        tws.recv(timeout=5)

        def reader():
            while not stop_evt.is_set():
                try:
                    m = tws.recv(timeout=1)
                except TimeoutError:
                    continue
                except Exception:
                    break
                got.extend(m if isinstance(m, bytes) else m.encode())

        threading.Thread(target=reader, daemon=True).start()
        # Note: if start already booted fast, we reset once after termproxy is attached so we
        # capture byte 0 cleanly — wait: on Boot 1 that would cause a second write if Boot 1
        # already finished before reset! So only reset if we didn't already see "screen: painted".
        end = time.time() + 4.0
        while time.time() < end:
            if b"screen: painted" in got:
                break
            time.sleep(0.2)
        if b"screen: painted" not in got:
            got.clear()
            call("POST", VM + "/status/reset")
            end = time.time() + 30.0
            while time.time() < end:
                if b"screen: painted" in got:
                    break
                time.sleep(0.25)
        time.sleep(1.5)
        if grab_vnc:
            img = capture_vnc(ssl_ctx)
    finally:
        stop_evt.set()
        try:
            tws.close()
        except Exception:
            pass
        st = stop_vm()
        print(f"{label} AFTER: {st['status']}", flush=True)
    return got.decode("utf-8", errors="replace"), img


print("Uploading store-enabled cat ISO to Proxmox local storage...", flush=True)
with open(iso, "rb") as f:
    up = call("POST", "/nodes/pve/storage/local/upload", data={"content": "iso"},
              files={"filename": ("trio-metal-store-cat.iso", f, "application/octet-stream")})
print("UPLOAD:", up, flush=True)
time.sleep(2)
call("PUT", VM + "/config", data={"ide2": "local:iso/trio-metal-store-cat.iso,media=cdrom"})
cfg = call("GET", VM + "/config")
print("IDE0:", cfg.get("ide0"), "| IDE2:", cfg.get("ide2"), "| BOOT:", cfg.get("boot"), flush=True)

ssl_ctx = ssl.create_default_context()
ssl_ctx.check_hostname = False
ssl_ctx.verify_mode = ssl.CERT_NONE

try:
    b1_txt, _ = run_cold_boot("BOOT1", ssl_ctx, grab_vnc=False)
    boot1_serial_out.write_text(b1_txt, encoding="utf-8")

    b2_txt, b2_img = run_cold_boot("BOOT2", ssl_ctx, grab_vnc=True)
    boot2_serial_out.write_text(b2_txt, encoding="utf-8")
    if b2_img is not None:
        b2_img.save(png_out)
finally:
    stop_vm()

check("VM 108 Boot 1: identified 32GB ide0 ATA disk (LBA48)",
      "disk: ide0 " in b1_txt and "32768 MiB, LBA48" in b1_txt,
      next((l.strip() for l in b1_txt.splitlines() if l.strip().startswith("disk:")), "missing"))
check("VM 108 Boot 1: wrote & CRC32-verified cat.png (196947 bytes at LBA 16)",
      "store: kept cat.png (196947 bytes at LBA 16, CRC32 0xDC9E2087," in b1_txt and "verified)" in b1_txt)
check("VM 108 Boot 1: 16 of 16 intentions held",
      "16 of 16 intentions held" in b1_txt and "uses pixels and a disk" in b1_txt)

check("VM 108 Boot 2 (cold reboot): found existing TRIOSTOR & verified cat.png on ide0",
      "store: found TRIOSTOR gen " in b2_txt
      and "store: existing cat.png (196947 bytes at LBA 16, CRC32 0xDC9E2087, verified)" in b2_txt)
check("VM 108 Boot 2: 16 of 16 intentions held (reused LBA 16)",
      "16 of 16 intentions held" in b2_txt and "store: kept cat.png (196947 bytes at LBA 16, CRC32 0xDC9E2087," in b2_txt)
check("VM 108 Boot 2: VNC capture is 800 x 600", b2_img is not None and b2_img.size == (800, 600))

m_paint = re.search(r"screen: painted 15 shapes into (\d+)x(\d+) at \((\d+), (\d+)\)", b2_txt)
bare500 = Image.open(out / "pixels-p2-bare-500.ppm").convert("RGB")
if b2_img is not None and m_paint:
    ox, oy, side = int(m_paint.group(3)), int(m_paint.group(4)), int(m_paint.group(1))
    crop = b2_img.crop((ox, oy, ox + side, oy + side))
    diff500 = sum(1 for a, b in zip(bare500.getdata(), crop.getdata()) if a != b)
    check("VM 108 Boot 2: 500x500 cat matches bare raster identically",
          diff500 == 0, f"{diff500} / {side*side} pixels differ")
    qemu16 = Image.open(out / "store-s1-cat-16of16.png").convert("RGB")
    diff_full = sum(1 for a, b in zip(qemu16.getdata(), b2_img.getdata()) if a != b)
    check("VM 108 Boot 2: full 800x600 16/16 screen matches local QEMU identically",
          diff_full == 0, f"{diff_full} / {800*600} pixels differ")
else:
    check("VM 108 Boot 2: 500x500 cat matches bare raster identically", False, "no capture")
    check("VM 108 Boot 2: full 800x600 16/16 screen matches local QEMU identically", False, "no capture")

check("VM 108: stopped cleanly after S2", call("GET", VM + "/status/current")["status"] == "stopped")

print("\n===== VM 108 BOOT 1 serial =====\n" + b1_txt.strip())
print("\n===== VM 108 BOOT 2 serial =====\n" + b2_txt.strip())
bad = sum(1 for _, ok in checks if not ok)
print(f"\nSTORE_S2_VM108: {len(checks) - bad} passed, {bad} failed")
sys.exit(0 if bad == 0 else 1)
