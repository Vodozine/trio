"""Pixels P0: boot today's image built with fields/cat.trio in local QEMU (no network, headless)
and keep what it says: the COM1 witness and one screen capture. No new kernel code."""
import socket, subprocess, time
from pathlib import Path
QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"
here = Path(__file__).resolve().parent
out = here.parent / "artifacts" / "metal"
iso = out / "trio-metal.iso"
serial = out / "pixels-p0-serial.txt"
ppm = out / "pixels-p0-screen.ppm"
serial.unlink(missing_ok=True); ppm.unlink(missing_ok=True)
s = socket.socket(); s.bind(("127.0.0.1", 0)); mport = s.getsockname()[1]; s.close()
q = subprocess.Popen([QEMU, "-cdrom", str(iso), "-m", "256", "-nic", "none", "-display", "none",
                      "-serial", f"file:{serial}", "-monitor", f"tcp:127.0.0.1:{mport},server,nowait"])
try:
    time.sleep(6)
    m = socket.create_connection(("127.0.0.1", mport), timeout=5); time.sleep(0.3); m.recv(4096)
    m.sendall(f"screendump {ppm}\n".encode()); time.sleep(1.5)
    m.sendall(b"quit\n"); m.close()
    q.wait(timeout=10)
except Exception as e:
    print("monitor:", e); q.kill()
try:
    from PIL import Image
    Image.open(ppm).save(ppm.with_suffix(".png"))
except Exception as e:
    print("png:", e)
print("===== serial =====")
print(serial.read_text(encoding="utf-8", errors="replace").strip() if serial.exists() else "(no serial)")
