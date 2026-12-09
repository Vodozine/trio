"""Pointer R1 proof on local QEMU (real PS/2 AUX mouse packets + keyboard coexistence).
Uses a copy of the 4 MB TRIOSTOR disk holding sunset.trio, liveclock.trio, and desk.trio:
  1. Verifies `mouse: PS/2 AUX enabled` and `machine offers: ..., a pointer, ...`.
  2. Moves PS/2 mouse from center (400, 300) to [F3 Shelf] (750, 16) and left-clicks ->
     opens TRIOSTOR shelf -> screendump (pointer-r1-shelf-click.png).
  3. Moves PS/2 mouse to row 2 (desk.trio at 180, 163) and left-clicks ->
     loads desk.trio (sunset left + liveclock right) -> screendump (pointer-r1-desk-loaded.png).
  4. Moves PS/2 mouse to right half (600, 300) and left-clicks ->
     switches explicit focus to right half (no Tab key!) -> screendump (pointer-r1-pane-click.png).
  5. Types `/toss` via PS/2 keyboard right after mouse clicks -> proves unified i8042 demux
     delivers every keystroke cleanly with zero stalls."""
import shutil, socket, subprocess, sys, time
from pathlib import Path
from PIL import Image

root = Path(__file__).resolve().parent.parent
out = root / "artifacts" / "metal"
iso = out / "trio-metal.iso"
src_disk = out / "mother-m3-disk.img"
disk_path = out / "pointer-r1-disk.img"
serial_path = out / "pointer-r1-serial.txt"
QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"

checks = []


def check(name, ok, detail=""):
    checks.append((name, ok))
    suffix = f"  ({detail})" if detail else ""
    print(("PASS " if ok else "FAIL ") + name + suffix, flush=True)


def serial_text() -> str:
    return serial_path.read_text("utf-8", errors="replace") if serial_path.exists() else ""


def wait_serial(needle: str, timeout: float = 15.0, start_at: int = 0) -> bool:
    end = time.time() + timeout
    while time.time() < end:
        if needle in serial_text()[start_at:]:
            return True
        time.sleep(0.15)
    return False


def mouse_step_move(mon, dx_total: int, dy_total: int, step: int = 40):
    """Sends smooth relative moves via QEMU monitor `mouse_move dx dy` so 9-bit PS/2 deltas never overflow."""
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
    time.sleep(0.25)


KEYMAP = {" ": "spc", "/": "slash", ".": "dot", "-": "minus"}


def type_line(mon, text: str):
    for ch in text:
        mon.sendall(f"sendkey {KEYMAP.get(ch, ch)}\n".encode())
        time.sleep(0.04)
    mon.sendall(b"sendkey ret\n")
    time.sleep(0.2)


def dump_screen(mon, name: str) -> Image.Image:
    ppm = out / f"pointer-r1-{name}.ppm"
    png = out / f"pointer-r1-{name}.png"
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


if not src_disk.exists():
    raise RuntimeError(f"Missing M3 disk image {src_disk}; run prove-m3.py first")
shutil.copyfile(src_disk, disk_path)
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
    "-monitor", "tcp:127.0.0.1:45611,server,nowait",
]
q = subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
mon = None
for _ in range(40):
    try:
        mon = socket.create_connection(("127.0.0.1", 45611), timeout=2)
        break
    except OSError:
        time.sleep(0.2)
if mon is None:
    q.kill()
    raise RuntimeError("Could not connect to QEMU monitor")

try:
    ok_ready = wait_serial("mother: ready", 20)
    txt = serial_text()
    check("R1: PS/2 AUX mouse probed & enabled on i8042",
          ok_ready and "mouse: PS/2 AUX enabled" in txt)
    check("R1: honesty strip confesses 'a pointer' among all 6 hardware hands",
          "machine offers: pixels, keys, a pointer, a clock, a network, a disk" in txt)

    # Cursor starts at (400, 300). Move to [F3 Shelf] at (750, 16) and left-click.
    pos = len(serial_text())
    mouse_step_move(mon, 750 - 400, 16 - 300)
    mouse_left_click(mon)
    ok_clk1 = wait_serial("mother: click (750, 16)", 10, pos)
    ok_sh = wait_serial("mother: shelf (3 fields): sunset.trio liveclock.trio desk.trio", 10, pos)
    img_shelf = dump_screen(mon, "shelf-click")
    check("R1: mouse click on [F3 Shelf] (750, 16) opened disk shelf",
          ok_clk1 and ok_sh and img_shelf.size == (800, 600))

    # Move from (750, 16) to shelf row 2 (desk.trio at 180, 163) and left-click.
    pos = len(serial_text())
    mouse_step_move(mon, 180 - 750, 163 - 16)
    mouse_left_click(mon)
    ok_clk2 = wait_serial("mother: click (180, 163)", 10, pos)
    ok_desk = wait_serial("mother: loaded desk.trio", 10, pos)
    ok_both = (
        wait_serial("mother: workspace left loaded sunset.trio", 10, pos)
        and wait_serial("mother: workspace right loaded liveclock.trio", 10, pos)
    )
    time.sleep(0.5)
    img_desk = dump_screen(mon, "desk-loaded")
    check("R1: mouse click on desk.trio row (180, 163) loaded composed workspace",
          ok_clk2 and ok_desk and ok_both and img_desk.size == (800, 600))

    # Move from (180, 163) to right half (600, 300) and left-click -> focus right half!
    pos = len(serial_text())
    mouse_step_move(mon, 600 - 180, 300 - 163)
    mouse_left_click(mon)
    ok_clk3 = wait_serial("mother: click (600, 300)", 10, pos)
    ok_foc = wait_serial("mother: focus -> right half", 10, pos)
    img_pane = dump_screen(mon, "pane-click")
    check("R1: mouse click on right half (600, 300) switched focus without Tab",
          ok_clk3 and ok_foc and img_pane.size == (800, 600))

    # Verify crisp white cursor pixels were actually painted at (600, 300)!
    # Tip (600, 300) is black outline (0,0,0), interior (601, 302) is white (255,255,255)
    px_tip = img_pane.getpixel((600, 300))
    px_fill = img_pane.getpixel((601, 302))
    check("R1: 12x18 arrow cursor rendered cleanly at hotspot (600, 300)",
          px_tip == (0, 0, 0) and px_fill == (255, 255, 255),
          f"tip={px_tip}, fill={px_fill}")

    # Keyboard coexistence right after heavy mouse traffic: type /toss + Enter!
    pos = len(serial_text())
    type_line(mon, "/toss")
    ok_toss = wait_serial('mother: tossed "desk"', 10, pos)
    check("R1: PS/2 keyboard typing works cleanly alongside mouse packets (zero lost keys)",
          ok_toss)
finally:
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

passed = sum(1 for _, ok in checks if ok)
print(f"\nR1 SUMMARY: {passed}/{len(checks)} passed", flush=True)
sys.exit(0 if passed == len(checks) else 1)
