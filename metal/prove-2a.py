"""Stage 2A proof in local QEMU: boots the browser image with an Intel e1000 on QEMU's own
user network (which runs a DHCP server at 10.0.2.2), and again with no network card at all,
capturing the COM1 witness and the 80x25 screen of each into artifacts/metal/.
Usage: python prove-2a.py [seconds]   (build first: python make-image.py ../fields/browser.trio)"""
import socket, subprocess, sys, time
from pathlib import Path

QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"
out = Path(__file__).resolve().parent.parent / "artifacts" / "metal"
iso = out / "trio-metal.iso"
wait = float(sys.argv[1]) if len(sys.argv) > 1 else 14


def boot(name, net_args):
    serial = out / f"browser-stage2a-{name}-serial.txt"
    shot = out / f"browser-stage2a-{name}.ppm"
    for f in (serial, shot):
        f.unlink(missing_ok=True)
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        port = s.getsockname()[1]
    q = subprocess.Popen([QEMU, "-cdrom", str(iso), "-m", "512", *net_args,
                          "-display", "none", "-serial", f"file:{serial}",
                          "-monitor", f"tcp:127.0.0.1:{port},server,nowait"])
    try:
        time.sleep(wait)
        with socket.create_connection(("127.0.0.1", port), timeout=5) as m:
            m.recv(4096)
            m.sendall(f"screendump {shot}\n".encode())
            time.sleep(1.0)
            m.sendall(b"quit\n")
            time.sleep(0.5)
    finally:
        try:
            q.wait(timeout=5)
        except subprocess.TimeoutExpired:
            q.kill()
    png = shot.with_suffix(".png")
    try:
        from PIL import Image
        Image.open(shot).save(png)
    except Exception as e:  # the ppm is still there
        print("png:", e)
    text = serial.read_text(encoding="utf-8", errors="replace") if serial.exists() else "(no serial)"
    print(f"===== {name} =====\n{text.strip()}\n")
    return text


with_card = boot("e1000", ["-netdev", "user,id=n0", "-device", "e1000,netdev=n0"])
no_card = boot("nonic", ["-nic", "none"])

checks = [
    ("e1000 found, link up", "wire: Intel e1000" in with_card and "link up" in with_card),
    ("DHCP lease from QEMU (10.0.2.x)", "wire: lease 10.0.2." in with_card),
    # Stage 2B holds HTTP: with the wire, [crossing] is held (it was 5 of 6 in Stage 2A).
    ("crossing held with the wire", "not holdable by this substrate" not in next((l for l in with_card.splitlines() if l.startswith("trio-metal:")), "not holdable by this substrate")),
    ("6 of 6 held with the wire", "6 of 6 intentions held" in with_card),
    ("no card: honest [no-network]", "border closed [no-network]: no Intel e1000" in no_card),
    ("no card: still 5 of 6", "5 of 6 intentions held" in no_card),
]
bad = 0
for name, ok in checks:
    print(("PASS " if ok else "FAIL ") + name)
    bad += not ok
print(f"STAGE2A_QEMU: {len(checks) - bad} passed, {bad} failed")
sys.exit(1 if bad else 0)
