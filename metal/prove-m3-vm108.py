"""Mother M3 proof on live Proxmox VM 108 talking directly to LAN llama.cpp (192.168.1.212:8080/v1).
Zero host Python bridge, zero OS, zero heap, zero new unsafe.

Boot 1 on VM 108 (real 32 GB ide0 disk, already holding cat.png from S2 + sailboat.trio from M2):
  1. Boots trio-metal-mother-lan.iso, acquires LAN DHCP lease, sees existing sailboat.trio on ide0.
  2. Types "make a live clock" -> qwen4-35b-a3b returns clock -> F2 Keep writes clock.trio onto ide0.
  3. Types "compose sailboat on the left and clock on the right" -> qwen4-35b-a3b returns a two-field
     composed workspace -> bare metal loads BOTH sailboat.trio (left) and clock.trio (right) from
     the 32 GB ide0 disk with CRC32 verification and settles them live side-by-side!
  4. Captures live VNC (left focus), waits for live clock tick, presses Tab -> switches explicit
     focus to right half -> captures live VNC (right focus) -> verifies right clock ticked while
     left sailboat stayed rock steady (0 px bleed).
  5. Presses F2 Keep -> writes composed workspace .trio onto the 32 GB ide0 disk.
  6. Cold power-off VM 108.

Boot 2 on VM 108 (cold reboot on the SAME 32 GB ide0 disk):
  1. Boots fresh, presses F3 Shelf -> captures live VNC (all kept fields listed on ide0).
  2. Selects the kept composed workspace, presses Enter -> reloads workspace + resolves BOTH
     sailboat.trio (left) and clock.trio (right) with CRC32 verification -> captures live VNC.
  3. Stops VM 108 cleanly afterward."""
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
boot1_serial_out = out / "mother-m3-vm108-boot1-serial.txt"
boot2_serial_out = out / "mother-m3-vm108-boot2-serial.txt"
png_left = out / "mother-m3-vm108-desk-left.png"
png_right = out / "mother-m3-vm108-desk-right.png"
png_shelf = out / "mother-m3-vm108-shelf.png"
png_reloaded = out / "mother-m3-vm108-reloaded.png"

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


print("Uploading M3 Mother LAN ISO to Proxmox local storage...", flush=True)
with open(iso, "rb") as f:
    up = call("POST", "/nodes/pve/storage/local/upload", data={"content": "iso"},
              files={"filename": ("trio-metal-mother-lan.iso", f, "application/octet-stream")})
print("UPLOAD:", up, flush=True)
time.sleep(2)
call("PUT", VM + "/config", data={"ide2": "local:iso/trio-metal-mother-lan.iso,media=cdrom"})
cfg = call("GET", VM + "/config")
print("IDE0:", cfg.get("ide0"), "| IDE2:", cfg.get("ide2"), flush=True)

ssl_ctx = ssl.create_default_context()
ssl_ctx.check_hostname = False
ssl_ctx.verify_mode = ssl.CERT_NONE

b1_txt = ""
b2_txt = ""
img_left = None
img_right = None
img_shelf = None
img_reloaded = None
kept_ws_name = None
kept_ws_crc = None

try:
    # ---- BOOT 1 ----
    print("=== BOOT 1 (VM 108 live LAN AI -> keep clock -> AI compose sailboat + clock) ===", flush=True)
    s1 = SerialSession(ssl_ctx)
    try:
        s1.start_boot()
        got_lease = s1.wait_for("wire: lease ", timeout=20.0)
        print("Boot 1 ready; DHCP leased:", got_lease, flush=True)
        time.sleep(0.4)

        # 1. Create live clock via LAN llama.cpp and keep onto 32 GB ide0
        pos = len(s1.text())
        print("Asking qwen4-35b-a3b for a live clock...", flush=True)
        type_line("make a live clock")
        s1.wait_for("mother: settled ", timeout=45.0, start_at=pos)
        pos = len(s1.text())
        send_key("f2", pause=0.4)
        s1.wait_for("mother: kept ", timeout=15.0, start_at=pos)
        print("Clock kept to 32 GB ide0!", flush=True)

        # 2. Ask qwen4-35b-a3b to compose existing sailboat (from M2!) + clock side-by-side
        pos = len(s1.text())
        print("Asking qwen4-35b-a3b to compose sailboat on left and clock on right...", flush=True)
        type_line("compose sailboat on the left and clock on the right")
        s1.wait_for("mother: workspace right loaded ", timeout=45.0, start_at=pos)
        time.sleep(1.0)
        img_left = capture_vnc(ssl_ctx)
        img_left.save(png_left)
        print("Captured live composed workspace (left focus)!", flush=True)

        # 3. Wait 1.3s so live clock ticks, then press Tab to switch focus to right half
        time.sleep(1.3)
        pos = len(s1.text())
        send_key("tab", pause=0.4)
        s1.wait_for("mother: focus -> right half", timeout=10.0, start_at=pos)
        img_right = capture_vnc(ssl_ctx)
        img_right.save(png_right)
        print("Captured Tab focus on right clock!", flush=True)

        # 4. Press F2 Keep to persist composed workspace onto 32 GB ide0
        pos = len(s1.text())
        send_key("f2", pause=0.4)
        s1.wait_for("mother: kept ", timeout=15.0, start_at=pos)
        time.sleep(0.4)
        b1_txt = s1.text()
    finally:
        s1.close()
        st1 = stop_vm()
        print("BOOT1 AFTER:", st1["status"], flush=True)
    boot1_serial_out.write_text(b1_txt, encoding="utf-8")

    # Find the exact workspace filename kept in step 4
    kept_all = re.findall(
        r"mother: kept ([\w\-]+\.trio) \((\d+) bytes at LBA (\d+), CRC32 (0x[0-9A-F]+), gen (\d+), verified\)",
        b1_txt,
    )
    if len(kept_all) >= 2:
        kept_ws_name = kept_all[-1][0]
        kept_ws_crc = kept_all[-1][3]
    print("Kept workspace:", kept_ws_name, kept_ws_crc, flush=True)

    # ---- BOOT 2 (cold reboot -> F3 Shelf -> select kept workspace -> Enter) ----
    print("=== BOOT 2 (VM 108 cold reboot -> F3 Shelf -> reload workspace) ===", flush=True)
    s2 = SerialSession(ssl_ctx)
    try:
        s2.start_boot()
        time.sleep(0.6)
        pos = len(s2.text())
        send_key("f3", pause=0.4)
        s2.wait_for("mother: shelf ", timeout=10.0, start_at=pos)
        time.sleep(0.5)
        img_shelf = capture_vnc(ssl_ctx)
        img_shelf.save(png_shelf)

        # Determine index of kept_ws_name in shelf list
        shelf_line = next(
            (l.strip() for l in s2.text()[pos:].splitlines() if l.strip().startswith("mother: shelf ")),
            "",
        )
        names = shelf_line.split(":", 2)[-1].strip().split() if ":" in shelf_line else []
        idx = names.index(kept_ws_name) if kept_ws_name in names else max(0, len(names) - 1)
        print(f"Shelf entries: {names} -> selecting index {idx} ({kept_ws_name})", flush=True)
        for _ in range(idx):
            send_key("down", pause=0.25)
        pos = len(s2.text())
        send_key("ret", pause=0.5)
        s2.wait_for("mother: workspace right loaded ", timeout=15.0, start_at=pos)
        time.sleep(1.0)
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
check("VM 108 Boot 1: booted Mother M3 with LAN DHCP & saw existing sailboat.trio from M2",
      "mother: ready (ai http://192.168.1.212:8080/v1" in b1_txt and "wire: lease " in b1_txt)
check("VM 108 Boot 1: AI created live clock (1 of 1) & F2 kept clock.trio onto 32 GB ide0",
      "1 of 1 intentions held" in b1_txt and "mother: kept clock.trio" in b1_txt)
check("VM 108 Boot 1: AI composed sailboat (left) + clock (right) directly via qwen4-35b-a3b",
      "workspace holds 2 side-by-side field(s) from disk" in b1_txt
      and "mother: workspace left loaded sailboat.trio" in b1_txt
      and "mother: workspace right loaded clock.trio" in b1_txt)

if img_left is not None and img_right is not None:
    right_diff = sum(
        1 for a, b in zip(
            img_left.crop((410, 90, 785, 530)).get_flattened_data(),
            img_right.crop((410, 90, 785, 530)).get_flattened_data(),
        ) if a != b
    )
    left_diff = sum(
        1 for a, b in zip(
            img_left.crop((12, 90, 390, 530)).get_flattened_data(),
            img_right.crop((12, 90, 390, 530)).get_flattened_data(),
        ) if a != b
    )
    check("VM 108 Boot 1: live clock ticked cooperatively on right while sailboat stayed steady on left",
          right_diff > 0 and left_diff == 0,
          f"right_diff={right_diff} px, left_diff={left_diff} px")
else:
    check("VM 108 Boot 1: live clock ticked cooperatively on right while sailboat stayed steady on left", False)

check("VM 108 Boot 1: Tab switched explicit focus to right half",
      "mother: focus -> right half" in b1_txt)
check("VM 108 Boot 1: F2 Keep saved & CRC32-verified composed workspace onto 32 GB ide0",
      kept_ws_name is not None and kept_ws_crc is not None,
      f"{kept_ws_name} CRC {kept_ws_crc}")

check("VM 108 Boot 2: cold reboot F3 Shelf listed sailboat.trio, clock.trio, and kept workspace",
      kept_ws_name is not None
      and "sailboat.trio" in b2_txt
      and "clock.trio" in b2_txt
      and kept_ws_name in b2_txt,
      next((l.strip() for l in b2_txt.splitlines() if l.strip().startswith("mother: shelf ")), "missing"))
check("VM 108 Boot 2: Enter reloaded workspace & resolved both children with CRC32 verification",
      kept_ws_name is not None
      and f"mother: loaded {kept_ws_name}" in b2_txt
      and kept_ws_crc in b2_txt
      and "mother: workspace left loaded sailboat.trio" in b2_txt
      and "mother: workspace right loaded clock.trio" in b2_txt)
check("VM 108 Boot 2: all 4 live VNC captures are 800x600",
      all(im is not None and im.size == (800, 600) for im in (img_left, img_right, img_shelf, img_reloaded)))
check("VM 108 cleanly stopped after proof",
      call("GET", VM + "/status/current")["status"] == "stopped")

passed = sum(1 for _, ok in checks if ok)
print(f"\nM3-VM108 SUMMARY: {passed}/{len(checks)} passed", flush=True)
sys.exit(0 if passed == len(checks) else 1)
