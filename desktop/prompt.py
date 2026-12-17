"""Prompt proof for trio-desktop: Mother builds her AI prompt from what she holds.

Checks:
  1. First ask: system prompt names Mother's field, host trio-desktop, actual machine offers,
     and allows https:// (not the old hardcoded Bare-Metal Mother / plain HTTP only string).
  2. After keeping the returned clock field (F2), the next ask's system prompt automatically
     lists the saved field on Mother's shelf and names the currently open field on stage.
  3. After installing a shared definition (/define), the next ask's system prompt automatically
     lists [mother.<name>] so the AI knows what Mother holds.
Usage: python desktop/prompt.py [path to trio-desktop binary]
"""
import http.server
import json
import os
import subprocess
import sys
import threading
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "artifacts" / "desktop" / "prompt"
OUT.mkdir(parents=True, exist_ok=True)
EXE = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "desktop" / "target" / "debug" / ("trio-desktop.exe" if os.name == "nt" else "trio-desktop")
FIELD = ROOT / "tests" / "desktop" / "doors.trio"
CLOCK = (ROOT / "tests" / "metal" / "clock.trio").read_text(encoding="utf-8")
DEF_FIELD = """field: shared-clock

there:   the clock
that:    the hour of day
result:  [hh]
"""
prompts = []


class Mock(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers.get("Content-Length", 0))))
        sys_msg = ""
        for m in body.get("messages", []):
            if m.get("role") == "system":
                sys_msg = m.get("content", "")
                break
        user_msg = body["messages"][-1]["content"]
        prompts.append((user_msg, sys_msg))
        out = DEF_FIELD if user_msg == "define-hour" else CLOCK
        reply = json.dumps({"choices": [{"message": {"role": "assistant", "content": out}}]}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(reply)))
        self.send_header("Connection", "close")
        self.end_headers()
        self.wfile.write(reply)

    def log_message(self, *a):
        pass


server = http.server.ThreadingHTTPServer(("127.0.0.1", 8788), Mock)
threading.Thread(target=server.serve_forever, daemon=True).start()
(OUT / "store.img").unlink(missing_ok=True)

script = OUT / "run.txt"
script.write_text("\n".join([
    "wait 1500",
    "type clock", "key enter", "wait 2500",
    "key f2", "wait 400",
    "type define-hour", "key enter", "wait 2500",
    "type /define", "key enter", "wait 400",
    "type after-define", "key enter", "wait 2500",
    "quit",
]) + "\n")
witness = OUT / "witness.txt"
env = dict(os.environ, TRIO_SCRIPT=str(script), TRIO_WITNESS_FILE=str(witness))
r = subprocess.run([str(EXE), str(FIELD), "--store", str(OUT / "store.img")], env=env, timeout=60, capture_output=True, text=True, encoding="utf-8", errors="replace")
server.shutdown()
w = witness.read_text(encoding="utf-8", errors="replace") if witness.exists() else ""

p1 = prompts[0][1] if len(prompts) >= 1 else ""
p2 = prompts[1][1] if len(prompts) >= 2 else ""
p3 = prompts[2][1] if len(prompts) >= 3 else ""

checks = [
    ("run ends cleanly", r.returncode == 0),
    ("three asks reached the mock", len(prompts) == 3),
    ("prompt 1 names Mother's field and desktop host", 'field "mother-doors"' in p1 and "host trio-desktop" in p1),
    ("prompt 1 lists actual machine offers", "offers: pixels,clock,keys,network,disk" in p1),
    ("prompt 1 does not claim bare-metal-only or plain-HTTP-only", "Bare-Metal Mother" not in p1 and "plain HTTP only" not in p1),
    ("prompt 1 allows https on desktop", "http:// or https://" in p1),
    ("prompt 2 lists kept metal-clock on Mother's shelf", "Saved fields currently on Mother's shelf: metal-clock" in p2),
    ("prompt 2 names currently open field on stage", 'Currently open on stage: field "metal-clock"' in p2),
    ("prompt 3 lists installed [mother.hh] definition", "- [mother.hh]: the hour of day" in p3),
]
for label, ok in checks:
    print(("PASS " if ok else "FAIL ") + label)
passed = sum(ok for _, ok in checks)
print(f"PROMPT: {passed} passed, {len(checks) - passed} failed")
if passed != len(checks):
    print("--- witness ---\n" + w + "\n" + r.stderr[-600:])
    for idx, (u, s) in enumerate(prompts, 1):
        print(f"--- prompt {idx} ({u}) ---\n{s[:600]}")
sys.exit(0 if passed == len(checks) else 1)
