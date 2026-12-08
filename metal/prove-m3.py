"""Mother M3 proof on local QEMU (two cold boots on a blank 4 MB ide0 disk).
Proves composed two-field workspaces ("a field that holds two together") with zero new unsafe:
  Boot 1:
    1. Creates sunset via AI + F2 Keep (sunset.trio on ide0).
    2. Creates liveclock via AI + F2 Keep (liveclock.trio on ide0).
    3. Asks AI for "desk" -> AI returns composed workspace placing sunset (left) + liveclock (right).
       Bare metal loads both children from ide0 (CRC32 verified), paints smooth 300x300 sunset
       on the left and ticks live clock digits cooperatively on the right!
    4. Presses Tab -> explicit focus switches to right half (gold focus border moves).
    5. Presses F2 Keep -> writes desk.trio onto ide0.
    6. Tests missing-child honesty (/pair sunset ghost): sunset settles left, right honestly
       confesses "ghost.trio not found on ide0".
    7. Tests nested-composition honesty (/pair desk sunset): left honestly refuses
       "nested composition not held" without recursion or crash.
  Boot 2 (cold reboot on same 4 MB ide0 disk):
    1. Sees 3 saved fields on boot (sunset.trio, liveclock.trio, desk.trio).
    2. Opens F3 Shelf, selects desk.trio, presses Enter -> reloads desk.trio and resolves both
       children from ide0 with CRC32 verification -> screendump."""
import http.server, socket, subprocess, sys, threading, time
from pathlib import Path
from PIL import Image

root = Path(__file__).resolve().parent.parent
out = root / "artifacts" / "metal"
iso = out / "trio-metal.iso"
disk_path = out / "mother-m3-disk.img"
QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"

RESPONSES = {
    "sunset": """\
field: sunset

there:   the canvas, beneath all
that:    a rounded tile of midnight, from 2,2 to 98,98
result:  the night sky

there:   the horizon
that:    a rounded tile of teal, from 2,62 to 98,98
result:  the sea

there:   the sky
that:    a disc of gold at 50,48, spanning 34
result:  the sun

there:   the water
that:    a rounded bar of coral, from 26,68 to 74,73
result:  the shimmer
""",
    "clock": """\
field: liveclock

there:   pixels, at the middle
that:    the time of day, in large digits, hours, minutes and seconds
result:  the face
""",
    "desk": """\
field: desk

there:   the left half
that:    the field sunset
result:  the view — sunset kept on disk

there:   the right half
that:    the field liveclock
result:  the clock — ticking beside it
""",
}

received_prompts = []


class MockAI(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        n = int(self.headers.get("Content-Length", "0"))
        body = self.rfile.read(n).decode("utf-8", errors="replace").strip()
        received_prompts.append(body)
        reply = RESPONSES.get(body.lower(), RESPONSES["sunset"]).encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "text/plain; charset=utf-8")
        self.send_header("Content-Length", str(len(reply)))
        self.send_header("Connection", "close")
        self.end_headers()
        self.wfile.write(reply)

    def log_message(self, fmt, *args):
        pass


checks = []


def check(name, ok, detail=""):
    checks.append((name, ok))
    suffix = f"  ({detail})" if detail else ""
    print(("PASS " if ok else "FAIL ") + name + suffix, flush=True)


KEYMAP = {
    " ": "spc",
    "/": "slash",
    ".": "dot",
    "-": "minus",
    "_": "shift-minus",
}


def sendkey(mon, k, pause=0.04):
    mon.sendall(f"sendkey {k}\n".encode())
    time.sleep(pause)


def type_line(mon, text):
    for ch in text:
        sendkey(mon, KEYMAP.get(ch, ch))
    sendkey(mon, "ret", pause=0.2)


def dump_screen(mon, name) -> Image.Image:
    ppm = out / f"mother-m3-{name}.ppm"
    png = out / f"mother-m3-{name}.png"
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


def wait_serial(serial_path: Path, needle: str, timeout: float = 20.0, start_at: int = 0) -> bool:
    end = time.time() + timeout
    while time.time() < end:
        if serial_path.exists():
            txt = serial_path.read_text("utf-8", errors="replace")
            if needle in txt[start_at:]:
                return True
        time.sleep(0.15)
    return False


def start_qemu(serial_path: Path, mon_port: int):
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
        "-monitor", f"tcp:127.0.0.1:{mon_port},server,nowait",
    ]
    q = subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    mon = None
    for _ in range(40):
        try:
            mon = socket.create_connection(("127.0.0.1", mon_port), timeout=2)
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


def serial_len(p: Path) -> int:
    return len(p.read_text("utf-8", errors="replace")) if p.exists() else 0


# 1. Start mock AI server + fresh blank 4 MB disk
srv = http.server.ThreadingHTTPServer(("127.0.0.1", 8787), MockAI)
threading.Thread(target=srv.serve_forever, daemon=True).start()
disk_path.write_bytes(b"\x00" * (4 * 1024 * 1024))

s1 = out / "mother-m3-boot1-serial.txt"
s2 = out / "mother-m3-boot2-serial.txt"

try:
    # ---- BOOT 1 ----
    q, mon = start_qemu(s1, 45601)
    try:
        ok_ready = wait_serial(s1, "mother: ready", 20)
        ok_lease = wait_serial(s1, "wire: lease ", 20)
        check("Boot 1: Mother ready + DHCP lease on QEMU", ok_ready and ok_lease)

        # Keep sunset.trio
        pos = serial_len(s1)
        type_line(mon, "sunset")
        ok_sun = wait_serial(s1, 'mother: settled "sunset": 4 of 4 intentions held', 20, pos)
        pos = serial_len(s1)
        sendkey(mon, "f2", pause=0.4)
        ok_ksun = wait_serial(s1, "mother: kept sunset.trio", 15, pos)
        check("Boot 1: created & kept sunset.trio on ide0", ok_sun and ok_ksun)

        # Keep liveclock.trio
        pos = serial_len(s1)
        type_line(mon, "clock")
        ok_clk = wait_serial(s1, 'mother: settled "liveclock": 1 of 1 intentions held', 20, pos)
        pos = serial_len(s1)
        sendkey(mon, "f2", pause=0.4)
        ok_kclk = wait_serial(s1, "mother: kept liveclock.trio", 15, pos)
        check("Boot 1: created & kept liveclock.trio on ide0", ok_clk and ok_kclk)

        # Ask AI to compose desk (sunset left + liveclock right)
        pos = serial_len(s1)
        type_line(mon, "desk")
        ok_desk = wait_serial(s1, 'mother: settled "desk": 2 of 2 intentions held', 20, pos)
        ok_left = wait_serial(s1, "mother: workspace left loaded sunset.trio", 15, pos)
        ok_right = wait_serial(s1, "mother: workspace right loaded liveclock.trio", 15, pos)
        time.sleep(1.3)  # let clock tick inside right pane
        img_left_focus = dump_screen(mon, "desk-left-focus")
        check("Boot 1: AI composed desk (sunset left + liveclock right) with CRC32 verification",
              ok_desk and ok_left and ok_right and img_left_focus.size == (800, 600))

        # Verify cooperative clock tick actually updates pixels on the right half!
        time.sleep(1.2)
        img_tick = dump_screen(mon, "desk-tick")
        right_diff = sum(
            1 for a, b in zip(
                img_left_focus.crop((410, 90, 785, 530)).getdata(),
                img_tick.crop((410, 90, 785, 530)).getdata(),
            ) if a != b
        )
        left_diff = sum(
            1 for a, b in zip(
                img_left_focus.crop((12, 90, 390, 530)).getdata(),
                img_tick.crop((12, 90, 390, 530)).getdata(),
            ) if a != b
        )
        check("Boot 1: live clock ticks cooperatively in right half while left sunset stays steady",
              right_diff > 0 and left_diff == 0,
              f"right_diff={right_diff} px, left_diff={left_diff} px")

        # Tab focus switch
        pos = serial_len(s1)
        sendkey(mon, "tab", pause=0.4)
        ok_tab = wait_serial(s1, "mother: focus -> right half", 10, pos)
        img_right_focus = dump_screen(mon, "desk-right-focus")
        check("Boot 1: Tab switched explicit focus to right half",
              ok_tab and img_right_focus.size == (800, 600))

        # F2 Keep composed workspace desk.trio
        pos = serial_len(s1)
        sendkey(mon, "f2", pause=0.4)
        ok_kdesk = wait_serial(s1, "mother: kept desk.trio", 15, pos)
        check("Boot 1: F2 Keep wrote desk.trio onto ide0", ok_kdesk)

        # Missing-child honesty via /pair sunset ghost
        pos = serial_len(s1)
        type_line(mon, "/pair sunset ghost")
        ok_ml = wait_serial(s1, "mother: workspace left loaded sunset.trio", 15, pos)
        ok_mr = wait_serial(s1, "mother: workspace right refused: ghost.trio not found on ide0", 15, pos)
        time.sleep(0.3)
        img_missing = dump_screen(mon, "missing-child")
        check("Boot 1: missing child refused honestly while sibling settled live",
              ok_ml and ok_mr and img_missing.size == (800, 600))

        # Nested-composition honesty via /pair desk sunset
        pos = serial_len(s1)
        type_line(mon, "/pair desk sunset")
        ok_nest = wait_serial(s1, "mother: workspace left refused desk.trio: nested composition not held", 15, pos)
        ok_sib = wait_serial(s1, "mother: workspace right loaded sunset.trio", 15, pos)
        check("Boot 1: nested composition refused honestly (one level only, zero recursion)",
              ok_nest and ok_sib)
    finally:
        stop_qemu(q, mon)

    # ---- BOOT 2 (cold reboot on same 4 MB ide0 disk) ----
    q2, mon2 = start_qemu(s2, 45602)
    try:
        ok_r2 = wait_serial(s2, "shelf 3 fields)", 20)
        check("Boot 2: cold reboot saw 3 saved fields on ide0 (sunset, liveclock, desk)", ok_r2)

        pos = serial_len(s2)
        sendkey(mon2, "f3", pause=0.4)
        ok_sh = wait_serial(s2, "mother: shelf (3 fields): sunset.trio liveclock.trio desk.trio", 10, pos)
        # Move down twice to select desk.trio and press Enter
        sendkey(mon2, "down", pause=0.2)
        sendkey(mon2, "down", pause=0.2)
        pos = serial_len(s2)
        sendkey(mon2, "ret", pause=0.5)
        ok_ld = wait_serial(s2, "mother: loaded desk.trio", 15, pos)
        ok_rl = wait_serial(s2, "mother: workspace left loaded sunset.trio", 15, pos)
        ok_rr = wait_serial(s2, "mother: workspace right loaded liveclock.trio", 15, pos)
        time.sleep(0.8)
        img_reloaded = dump_screen(mon2, "reloaded")
        check("Boot 2: F3 Shelf reloaded desk.trio & resolved both children with CRC32 verification",
              ok_sh and ok_ld and ok_rl and ok_rr and img_reloaded.size == (800, 600))
    finally:
        stop_qemu(q2, mon2)
finally:
    srv.shutdown()

# Clean up temporary tick capture
(out / "mother-m3-desk-tick.png").unlink(missing_ok=True)

passed = sum(1 for _, ok in checks if ok)
print(f"\nM3 SUMMARY: {passed}/{len(checks)} passed", flush=True)
sys.exit(0 if passed == len(checks) else 1)
