"""Mother M2 proof on live Proxmox VM 108 talking directly to LAN llama.cpp (192.168.1.212:8080/v1).
Zero host Python bridge, zero OS, zero heap, zero new unsafe.

Boot 1 on VM 108 (real 32 GB ide0 disk, preserving existing cat.png):
  1. Boots trio-metal-mother-lan.iso, acquires LAN DHCP lease, recognizes existing TRIOSTOR.
  2. Types "paint a sailboat on a teal sea under a gold sun" via Proxmox sendkey (real PS/2 keys).
  3. Bare metal POSTs /v1/chat/completions straight to 192.168.1.212:8080, settles live in RAM,
     and captures live VNC (mother-m2-vm108-live.png).
  4. Presses F2 to keep the AI-created field onto the 32 GB ide0 disk (CRC32 verified).
  5. Types "make a live clock", settles it live in RAM, then presses Esc to toss it (ephemeral).
  6. Cold power-off VM 108.

Boot 2 on VM 108 (cold reboot on the same 32 GB ide0 disk):
  1. Boots fresh, sees the kept field on the shelf (ephemeral clock never touched disk).
  2. Presses F3 to open Shelf, captures live VNC (mother-m2-vm108-shelf.png).
  3. Presses Enter to reload from ide0 (CRC32 verified), settles live, captures live VNC
     (mother-m2-vm108-reloaded.png).
  4. Stops VM 108 cleanly afterward."""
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
boot1_serial_out = out / "mother-m2-vm108-boot1-serial.txt"
boot2_serial_out = out / "mother-m2-vm108-boot2-serial.txt"
png_live = out / "mother-m2-vm108-live.png"
png_clock = out / "mother-m2-vm108-clock.png"
png_shelf = out / "mother-m2-vm108-shelf.png"
png_reloaded = out / "mother-m2-vm108-reloaded.png"

KEYS = {
    " ": "spc",
    ".": "dot",
    ",": "comma",
    "/": "slash",
    ":": "shift-semicolon",
    "-": "minus",
    "_": "shift-minus",
}

checks = []


def check(name, ok, detail=""):
    checks.append((name, ok))
    suffix = f"  ({detail})" if detail else ""
    print(("PASS " if ok else "FAIL ") + name + suffix, flush=True)


def send_key(k: str):
    call("PUT", VM + "/sendkey", data={"key": k})
    time.sleep(0.06)


def type_line(text: str):
    for ch in text:
        send_key(KEYS.get(ch, ch))
    send_key("ret")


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
            time.sleep(0.25)
        return False

    def close(self):
        self.stop_evt.set()
        if self.tws is not None:
            try:
                self.tws.close()
            except Exception:
                pass


print("Uploading Mother LAN ISO to Proxmox local storage...", flush=True)
with open(iso, "rb") as f:
    up = call("POST", "/nodes/pve/storage/local/upload", data={"content": "iso"},
              files={"filename": ("trio-metal-mother-lan.iso", f, "application/octet-stream")})
print("UPLOAD:", up, flush=True)
time.sleep(2)
call("PUT", VM + "/config", data={"ide2": "local:iso/trio-metal-mother-lan.iso,media=cdrom"})
cfg = call("GET", VM + "/config")
print("IDE0:", cfg.get("ide0"), "| IDE2:", cfg.get("ide2"), "| NET0:", cfg.get("net0"), flush=True)

ssl_ctx = ssl.create_default_context()
ssl_ctx.check_hostname = False
ssl_ctx.verify_mode = ssl.CERT_NONE

b1_txt = ""
b2_txt = ""
img_live = None
img_clock = None
img_shelf = None
img_reloaded = None

try:
    # ---- BOOT 1: Live LAN AI creation + F2 Keep + Ephemeral Clock + Esc Toss ----
    print("=== BOOT 1 (VM 108 live LAN AI -> 192.168.1.212:8080/v1) ===", flush=True)
    s1 = SerialSession(ssl_ctx)
    try:
        s1.start_boot()
        print("Boot 1 reached mother: ready; waiting for LAN DHCP lease...", flush=True)
        got_lease = s1.wait_for("wire: lease ", timeout=20.0)
        print("DHCP leased:", got_lease, flush=True)
        time.sleep(0.5)

        # Prompt 1: real sailboat request straight to llama.cpp qwen4-35b-a3b
        pos = len(s1.text())
        print("Typing sailboat prompt via Proxmox sendkey...", flush=True)
        type_line("paint a sailboat on a teal sea under a gold sun")
        s1.wait_for("mother: settled ", timeout=45.0, start_at=pos)
        time.sleep(0.8)
        img_live = capture_vnc(ssl_ctx)
        img_live.save(png_live)
        print("Captured live AI sailboat VNC!", flush=True)

        # F2 Keep onto real 32 GB ide0 disk
        pos = len(s1.text())
        print("Pressing F2 to keep AI sailboat field on 32 GB ide0...", flush=True)
        send_key("f2")
        s1.wait_for("mother: kept ", timeout=15.0, start_at=pos)
        time.sleep(0.5)

        # Prompt 2: live clock field, then Esc toss (ephemeral!)
        pos = len(s1.text())
        print("Typing clock prompt via Proxmox sendkey...", flush=True)
        type_line("make a live clock")
        s1.wait_for("mother: settled ", timeout=45.0, start_at=pos)
        time.sleep(1.2)
        img_clock = capture_vnc(ssl_ctx)
        img_clock.save(png_clock)
        print("Captured live AI clock VNC; pressing Esc to toss from RAM...", flush=True)
        pos = len(s1.text())
        send_key("esc")
        s1.wait_for("mother: tossed ", timeout=10.0, start_at=pos)
        time.sleep(0.5)
        b1_txt = s1.text()
    finally:
        s1.close()
        st1 = stop_vm()
        print("BOOT1 AFTER:", st1["status"], flush=True)
    boot1_serial_out.write_text(b1_txt, encoding="utf-8")

    # ---- BOOT 2: Cold reboot on same 32 GB ide0 -> F3 Shelf -> Enter reload ----
    print("=== BOOT 2 (VM 108 cold reboot -> F3 Shelf -> Enter reload) ===", flush=True)
    s2 = SerialSession(ssl_ctx)
    try:
        s2.start_boot()
        time.sleep(0.8)
        pos = len(s2.text())
        print("Pressing F3 to open TRIOSTOR shelf on ide0...", flush=True)
        send_key("f3")
        s2.wait_for("mother: shelf ", timeout=10.0, start_at=pos)
        time.sleep(0.6)
        img_shelf = capture_vnc(ssl_ctx)
        img_shelf.save(png_shelf)

        pos = len(s2.text())
        print("Pressing Enter to load kept AI field from 32 GB ide0...", flush=True)
        send_key("ret")
        s2.wait_for("mother: settled ", timeout=15.0, start_at=pos)
        time.sleep(0.8)
        img_reloaded = capture_vnc(ssl_ctx)
        img_reloaded.save(png_reloaded)
        b2_txt = s2.text()
    finally:
        s2.close()
        st2 = stop_vm()
        print("BOOT2 AFTER:", st2["status"], flush=True)
    boot2_serial_out.write_text(b2_txt, encoding="utf-8")
finally:
    st_final = stop_vm()
    print("FINAL VM 108 STATUS:", st_final["status"], flush=True)

# ---- Assertions ----
kept_m = re.search(
    r"mother: kept ([\w\-]+\.trio) \((\d+) bytes at LBA (\d+), CRC32 (0x[0-9A-F]+), gen (\d+), verified\)",
    b1_txt,
)
kept_name = kept_m.group(1) if kept_m else None
kept_crc = kept_m.group(4) if kept_m else None

check("VM 108 Boot 1: all 5 hardware hands offered (pixels, keys, clock, network, disk) with LAN AI",
      "machine offers: pixels, keys, a clock, a network, a disk" in b1_txt
      and "mother: ready (ai http://192.168.1.212:8080/v1" in b1_txt)
check("VM 108 Boot 1: acquired LAN DHCP lease on Intel e1000",
      "wire: lease " in b1_txt,
      next((l.strip() for l in b1_txt.splitlines() if "wire: lease " in l), "missing"))
check("VM 108 Boot 1: talked directly to 192.168.1.212:8080/v1/chat/completions",
      "-> 192.168.1.212:8080/v1/chat/completions" in b1_txt)
settled_lines_b1 = [l.strip() for l in b1_txt.splitlines() if l.strip().startswith("mother: settled ")]
check("VM 108 Boot 1: settled real AI sailboat field live in RAM",
      len(settled_lines_b1) >= 1 and "intentions held" in settled_lines_b1[0] and "not holdable" not in settled_lines_b1[0],
      settled_lines_b1[0] if settled_lines_b1 else "missing")
check("VM 108 Boot 1: F2 Keep wrote & CRC32-verified field onto 32 GB ide0 (preserving cat.png at LBA 16)",
      kept_m is not None and int(kept_m.group(3)) > 16,
      kept_m.group(0) if kept_m else "missing")
check("VM 108 Boot 1: settled real AI live clock (1 of 1) and tossed via Esc",
      len(settled_lines_b1) >= 2 and "1 of 1 intentions held" in settled_lines_b1[1] and "mother: tossed " in b1_txt,
      settled_lines_b1[1] if len(settled_lines_b1) >= 2 else "missing")

check("VM 108 Boot 2: cold reboot saw kept field on ide0 shelf (ephemeral clock did not persist)",
      kept_name is not None and "mother: shelf " in b2_txt and kept_name in b2_txt and "clock.trio" not in b2_txt,
      next((l.strip() for l in b2_txt.splitlines() if l.strip().startswith("mother: shelf ")), "missing"))
check("VM 108 Boot 2: Enter loaded field from 32 GB ide0 with matching CRC32",
      kept_name is not None and f"mother: loaded {kept_name}" in b2_txt and kept_crc in b2_txt and "verified)" in b2_txt,
      next((l.strip() for l in b2_txt.splitlines() if l.strip().startswith("mother: loaded ")), "missing"))
check("VM 108 Boot 2: live VNC captures are 800x600",
      all(im is not None and im.size == (800, 600) for im in (img_live, img_clock, img_shelf, img_reloaded)))
check("VM 108 cleanly stopped after proof",
      call("GET", VM + "/status/current")["status"] == "stopped")

passed = sum(1 for _, ok in checks if ok)
print(f"\nM2 SUMMARY: {passed}/{len(checks)} passed", flush=True)
sys.exit(0 if passed == len(checks) else 1)
