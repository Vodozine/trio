"""Mother M1 proof in local QEMU (headless, SLIRP user-net to host mock AI on 10.0.2.2:8787).
VM 108 is not touched. Proves:
  1. Host cargo test passes (9/9: M0 dynamic Field, TRIOSTOR list/read/delete, HTTP POST).
  2. Boot 1 with blank 4 MB ide0 disk:
     - DHCP lease on e1000 + Mother ready on 800x600x32 VBE.
     - Prompt "sunset" -> POST /field -> settles 4/4 smooth picture live in RAM -> screendump.
     - F2 Keep -> saves sunset.trio to TRIOSTOR on ide0 (CRC32 verified).
     - Prompt "hallucinate" -> AI returns an unsupported halo -> bare metal refuses it by name
       on the honesty strip without crashing -> screendump.
     - Prompt "clock" -> AI returns a live clock field -> ticks live on 800x600 -> screendump.
     - Prompt "ephemeral" + Esc -> tossed from RAM, never written to disk.
  3. Cold power-off + Boot 2 with SAME ide0 disk:
     - Sees 1 saved field on boot.
     - F3 Shelf lists sunset.trio -> screendump.
     - Enter loads sunset.trio with CRC32 verification and settles 4/4 live.
     - F3 + Delete removes sunset.trio from TRIOSTOR; host disk check confirms entry_count == 0."""
import http.server, socket, struct, subprocess, sys, threading, time
from pathlib import Path
from PIL import Image

QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"
here = Path(__file__).resolve().parent
root = here.parent
out = root / "artifacts" / "metal"
out.mkdir(parents=True, exist_ok=True)
checks = []

MOCK_FIELDS = {
    "sunset": """\
field: sunset

there:   the canvas, beneath all
that:    a rounded tile of midnight, from 2,2 to 98,98
result:  the sky — deep evening

there:   the canvas
that:    a disc of gold at 50,48, spanning 34
result:  the sun — warm and low

there:   the canvas
that:    a rounded tile of teal, from 2,60 to 98,98, with radius 4
result:  the sea — calm water

there:   the canvas
that:    a rounded bar of coral, from 28,72 to 72,76
result:  the shimmer — light on water
""",
    "hallucinate": """\
field: badglow

there:   the canvas, beneath all
that:    a rounded tile of midnight, from 2,2 to 98,98
result:  the night

there:   the canvas
that:    a disc of gold at 50,50, spanning 30, with a halo of pink extending 5 hundredths at 50 percent strength
result:  the glowing sun
""",
    "clock": """\
field: liveclock

there:   pixels, at the middle
that:    the time of day, in large digits, hours, minutes and seconds
result:  the face
""",
    "ephemeral": """\
field: temp

there:   the canvas, beneath all
that:    a rounded tile of purple, from 10,10 to 90,90
result:  the temporary square
""",
}

received_prompts = []


class MockAIHandler(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        n = int(self.headers.get("Content-Length", "0"))
        body = self.rfile.read(n).decode("utf-8", errors="replace").strip()
        offers = self.headers.get("X-Trio-Offers", "")
        received_prompts.append((self.path, body, offers))
        reply = MOCK_FIELDS.get(body.lower(), MOCK_FIELDS["sunset"]).encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "text/plain; charset=utf-8")
        self.send_header("Content-Length", str(len(reply)))
        self.send_header("Connection", "close")
        self.end_headers()
        self.wfile.write(reply)

    def log_message(self, fmt, *args):
        pass


def check(name, ok, detail=""):
    checks.append((name, ok))
    suffix = f"  ({detail})" if detail else ""
    print(("PASS " if ok else "FAIL ") + name + suffix, flush=True)


def wait_serial(path: Path, needle: str, timeout=25.0) -> bool:
    end = time.time() + timeout
    while time.time() < end:
        if path.exists():
            txt = path.read_text(encoding="utf-8", errors="replace")
            if needle in txt:
                return True
        time.sleep(0.25)
    return False


KEYS = {" ": "spc", "/": "slash", ".": "dot", ":": "shift-semicolon", "-": "minus"}


def sendkey(mon, k, pause=0.08):
    mon.sendall(f"sendkey {k}\n".encode())
    time.sleep(pause)
    try:
        mon.settimeout(0.05)
        mon.recv(4096)
    except Exception:
        pass
    mon.settimeout(5.0)


def type_line(mon, text):
    for ch in text:
        sendkey(mon, KEYS.get(ch, ch))
    sendkey(mon, "ret", pause=0.2)


def dump_screen(mon, name):
    ppm = out / f"mother-m1-{name}.ppm"
    ppm.unlink(missing_ok=True)
    mon.sendall(f"screendump {ppm}\n".encode())
    time.sleep(1.2)
    img = Image.open(ppm).convert("RGB")
    img.save(ppm.with_suffix(".png"))
    return img


# 1. Host unit tests (M0)
t = subprocess.run(["cargo", "test", "--lib", "--target", "x86_64-pc-windows-msvc"],
                   cwd=here, capture_output=True, text=True)
check("M0 host cargo test passes", t.returncode == 0,
      next((l.strip() for l in t.stdout.splitlines() if "test result:" in l), f"exit {t.returncode}"))
if t.returncode != 0:
    print(t.stdout); print(t.stderr); sys.exit(1)

# Build Mother ISO
subprocess.run([sys.executable, str(here / "make-image.py"), str(root / "fields" / "mother.trio")],
               check=True, stdout=subprocess.DEVNULL)

# Start local mock AI HTTP server on port 8787 (reachable as 10.0.2.2:8787 from QEMU user-net)
httpd = http.server.ThreadingHTTPServer(("127.0.0.1", 8787), MockAIHandler)
srv_thread = threading.Thread(target=httpd.serve_forever, daemon=True)
srv_thread.start()

disk_path = out / "mother-m1-disk.img"
disk_path.write_bytes(bytes(4 * 1024 * 1024))  # blank 4 MB disk


def start_qemu(serial_path: Path):
    serial_path.unlink(missing_ok=True)
    s = socket.socket()
    s.bind(("127.0.0.1", 0))
    mport = s.getsockname()[1]
    s.close()
    q = subprocess.Popen([
        QEMU,
        "-cdrom", str(out / "trio-metal.iso"),
        "-boot", "d",
        "-drive", f"file={disk_path},if=ide,index=0,media=disk,format=raw",
        "-netdev", "user,id=n0",
        "-device", "e1000,netdev=n0",
        "-m", "256",
        "-display", "none",
        "-serial", f"file:{serial_path}",
        "-monitor", f"tcp:127.0.0.1:{mport},server,nowait",
    ])
    time.sleep(1.5)
    mon = socket.create_connection(("127.0.0.1", mport), timeout=5)
    time.sleep(0.3)
    try:
        mon.recv(4096)
    except Exception:
        pass
    return q, mon


try:
    # ---- BOOT 1 ----
    s1 = out / "mother-m1-boot1-serial.txt"
    q, mon = start_qemu(s1)
    try:
        ok_ready = wait_serial(s1, "mother: ready (ai 10.0.2.2:8787, shelf 0 fields)", 25)
        ok_lease = wait_serial(s1, "wire: lease 10.0.2.", 20)
        check("Boot 1: Mother booted on 800x600x32 with blank shelf", ok_ready)
        check("Boot 1: e1000 got SLIRP DHCP lease", ok_lease)

        # Prompt 1: sunset
        type_line(mon, "sunset")
        ok_sun = wait_serial(s1, 'mother: settled "sunset": 4 of 4 intentions held', 20)
        time.sleep(0.5)
        sun_img = dump_screen(mon, "sunset")
        check("Boot 1: AI created sunset field & settled 4/4 live in RAM", ok_sun and sun_img.size == (800, 600))

        # F2 Keep sunset to ide0
        sendkey(mon, "f2", pause=0.5)
        ok_keep = wait_serial(s1, "mother: kept sunset.trio (", 15)
        check("Boot 1: F2 Keep wrote & CRC32-verified sunset.trio on ide0", ok_keep)

        # Prompt 2: hallucinate (must refuse halo by name, never crash!)
        type_line(mon, "hallucinate")
        ok_hal = wait_serial(s1, 'mother: settled "badglow": 1 of 2 intentions held', 20)
        time.sleep(0.5)
        hal_img = dump_screen(mon, "hallucinate")
        s1_now = s1.read_text(encoding="utf-8", errors="replace")
        check("Boot 1: AI hallucinated halo refused honestly by name on strip",
              ok_hal and "the glowing sun" in s1_now and "with a halo" in s1_now)

        # Prompt 3: live clock on pixels
        type_line(mon, "clock")
        ok_clk = wait_serial(s1, 'mother: settled "liveclock": 1 of 1 intentions held', 20)
        time.sleep(1.2)
        clk_img = dump_screen(mon, "clock")
        check("Boot 1: AI created live clock & painted digits on 800x600", ok_clk and clk_img.size == (800, 600))

        # Prompt 4: ephemeral -> Esc toss (never touches disk)
        type_line(mon, "ephemeral")
        ok_tmp = wait_serial(s1, 'mother: settled "temp": 1 of 1 intentions held', 20)
        sendkey(mon, "esc", pause=0.5)
        ok_toss = wait_serial(s1, 'mother: tossed "temp"', 10)
        check("Boot 1: ephemeral field settled in RAM then tossed with Esc", ok_tmp and ok_toss)

        mon.sendall(b"quit\n")
        time.sleep(0.4)
        mon.close()
        q.wait(timeout=10)
    except Exception:
        q.kill()
        q.wait()
        raise

    # Verify mock AI received our 4 prompts with X-Trio-Offers header
    check("Mock AI received 4 POST /field requests with hardware offers",
          len(received_prompts) == 4 and all(p == "/field" and "pixels" in o and "disk" in o for p, _, o in received_prompts),
          f"{[b for _, b, _ in received_prompts]}")

    # ---- BOOT 2 (cold reboot on SAME disk) ----
    s2 = out / "mother-m1-boot2-serial.txt"
    q2, mon2 = start_qemu(s2)
    try:
        ok_b2 = wait_serial(s2, "mother: ready (ai 10.0.2.2:8787, shelf 1 fields)", 25)
        check("Boot 2 (cold reboot): saw exactly 1 saved field on ide0 (ephemeral fields did not persist)", ok_b2)

        # F3 Open Shelf
        sendkey(mon2, "f3", pause=0.5)
        ok_shelf = wait_serial(s2, "mother: shelf (1 fields): sunset.trio", 10)
        time.sleep(0.4)
        shelf_img = dump_screen(mon2, "shelf")
        check("Boot 2: F3 Shelf listed sunset.trio from ide0", ok_shelf and shelf_img.size == (800, 600))

        # Enter Load sunset.trio
        sendkey(mon2, "ret", pause=0.5)
        ok_load = wait_serial(s2, "mother: loaded sunset.trio (", 10) and wait_serial(s2, 'mother: settled "sunset": 4 of 4 intentions held', 10)
        check("Boot 2: Enter loaded sunset.trio (CRC32 verified) & settled 4/4", ok_load)

        # F3 + Delete removes sunset.trio from ide0
        sendkey(mon2, "f3", pause=0.5)
        sendkey(mon2, "delete", pause=0.5)
        ok_del = wait_serial(s2, "mother: deleted sunset.trio", 10)
        check("Boot 2: Delete removed sunset.trio from ide0", ok_del)

        mon2.sendall(b"quit\n")
        time.sleep(0.4)
        mon2.close()
        q2.wait(timeout=10)
    except Exception:
        q2.kill()
        q2.wait()
        raise

    # Verify raw disk superblock entry_count == 0 after deletion
    raw = disk_path.read_bytes()
    sb_magic = raw[0:8]
    sb_ver, sb_count, sb_next, sb_total, sb_gen = struct.unpack("<IIQQI", raw[8:36])
    check("Host disk check: TRIOSTOR entry_count == 0 after delete",
          sb_magic == b"TRIOSTOR" and sb_ver == 1 and sb_count == 0 and sb_gen >= 2,
          f"entries={sb_count}, gen={sb_gen}")

    print("\n===== BOOT 1 serial =====\n" + s1.read_text(encoding="utf-8", errors="replace").strip())
    print("\n===== BOOT 2 serial =====\n" + s2.read_text(encoding="utf-8", errors="replace").strip())
finally:
    httpd.shutdown()

bad = sum(1 for _, ok in checks if not ok)
print(f"\nMOTHER_M1_QEMU: {len(checks) - bad} passed, {bad} failed")
sys.exit(0 if bad == 0 else 1)
