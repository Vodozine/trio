"""First light for trio-desktop: Mother in a window, asked for a field by a scripted hand.
A mock AI on 127.0.0.1:8787 answers the prompt "clock" with tests/metal/clock.trio. The
window is dumped before and after; the witness lines are printed.
Usage: python desktop/smoke.py [path to trio-desktop binary]
"""
import http.server
import os
import subprocess
import sys
import threading
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "artifacts" / "desktop" / "smoke"
OUT.mkdir(parents=True, exist_ok=True)
EXE = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "desktop" / "target" / "debug" / ("trio-desktop.exe" if os.name == "nt" else "trio-desktop")
answers = {"clock": (ROOT / "tests" / "metal" / "clock.trio").read_bytes()}
asked = []


class Mock(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        body = self.rfile.read(int(self.headers.get("Content-Length", 0))).decode(errors="replace").strip()
        asked.append((self.path, body))
        reply = answers.get(body)
        if reply is None:
            self.send_error(400)
            return
        self.send_response(200)
        self.send_header("Content-Type", "text/plain; charset=utf-8")
        self.send_header("Content-Length", str(len(reply)))
        self.send_header("Connection", "close")
        self.end_headers()
        self.wfile.write(reply)

    def log_message(self, *a):
        pass


server = http.server.ThreadingHTTPServer(("127.0.0.1", 8787), Mock)
threading.Thread(target=server.serve_forever, daemon=True).start()
script = OUT / "script.txt"
script.write_text(f"""wait 1500
dump {OUT / 'before.ppm'}
type clock
key enter
wait 3000
dump {OUT / 'after.ppm'}
quit
""")
store = OUT / "store.img"
store.unlink(missing_ok=True)
env = dict(os.environ, TRIO_SCRIPT=str(script), TRIO_WITNESS_FILE=str(OUT / "witness.txt"))
r = subprocess.run([str(EXE), str(ROOT / "tests" / "desktop" / "mother.trio"), "--store", str(store)], env=env, timeout=60, capture_output=True, text=True)
server.shutdown()
print("exit", r.returncode)
print((OUT / "witness.txt").read_text(errors="replace") if (OUT / "witness.txt").exists() else r.stdout)
print("stderr:", r.stderr[-800:])
print("asked:", asked)
try:
    from PIL import Image
    for n in ("before", "after"):
        p = OUT / f"{n}.ppm"
        if p.exists():
            Image.open(p).save(OUT / f"{n}.png")
            print("saved", OUT / f"{n}.png")
except ImportError:
    pass
