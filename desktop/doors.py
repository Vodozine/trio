"""Doors proof for trio-desktop: Mother's AI through doors in the border.

Run 1 (fresh store):
  - [local] is a mock OpenAI server on 127.0.0.1:8788; asking "clock" must name the
    model "test-model", carry no key, and settle the clock field the mock returns.
  - F6 chooses [openrouter]; asking makes Mother wait for the key "openrouter". The
    scripted hand types a fake key; Mother keeps it in the store and asks over HTTPS.
    OpenRouter refuses the fake key (HTTP 401), which proves TLS, the path and the key
    header all crossed. The fake key must never appear in the witness.
Run 2 (same store): Mother remembers [openrouter] and its kept key, and asks without
  waiting for the hand.
Usage: python desktop/doors.py [path to trio-desktop binary]
"""
import http.server
import json
import os
import subprocess
import sys
import threading
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "artifacts" / "desktop" / "doors"
OUT.mkdir(parents=True, exist_ok=True)
EXE = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "desktop" / "target" / "debug" / ("trio-desktop.exe" if os.name == "nt" else "trio-desktop")
FIELD = ROOT / "tests" / "desktop" / "doors.trio"
CLOCK = (ROOT / "tests" / "metal" / "clock.trio").read_text(encoding="utf-8")
FAKE_KEY = "sk-or-v1-trio-doors-proof-not-a-real-key"
asked = []
asked2 = []


class Mock(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers.get("Content-Length", 0))))
        asked.append((self.path, body.get("model"), self.headers.get("Authorization"), body["messages"][-1]["content"]))
        reply = json.dumps({"choices": [{"message": {"role": "assistant", "content": CLOCK}}]}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(reply)))
        self.send_header("Connection", "close")
        self.end_headers()
        self.wfile.write(reply)

    def log_message(self, *a):
        pass


class Mock2(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers.get("Content-Length", 0))))
        asked2.append((self.path, body.get("model"), self.headers.get("Authorization"), body["messages"][-1]["content"]))
        reply = json.dumps({"choices": [{"message": {"role": "assistant", "content": CLOCK}}]}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(reply)))
        self.send_header("Connection", "close")
        self.end_headers()
        self.wfile.write(reply)

    def log_message(self, *a):
        pass


def run(name, script_lines):
    script = OUT / f"{name}.txt"
    script.write_text("\n".join(script_lines) + "\n")
    witness = OUT / f"{name}-witness.txt"
    env = dict(os.environ, TRIO_SCRIPT=str(script), TRIO_WITNESS_FILE=str(witness))
    r = subprocess.run([str(EXE), str(FIELD), "--store", str(OUT / "store.img")], env=env, timeout=90, capture_output=True, text=True, encoding="utf-8", errors="replace")
    text = witness.read_text(encoding="utf-8", errors="replace") if witness.exists() else ""
    return r.returncode, text, r.stderr


server = http.server.ThreadingHTTPServer(("127.0.0.1", 8788), Mock)
server2 = http.server.ThreadingHTTPServer(("127.0.0.1", 8789), Mock2)
threading.Thread(target=server.serve_forever, daemon=True).start()
threading.Thread(target=server2.serve_forever, daemon=True).start()
(OUT / "store.img").unlink(missing_ok=True)

code1, w1, err1 = run("run1", [
    "wait 1500",
    "type clock", "key enter", "wait 3000", f"dump {OUT / 'local.ppm'}",
    "key f6", "wait 300",
    "type clock", "key enter", "wait 500", f"dump {OUT / 'key-wait.ppm'}",
    f"type {FAKE_KEY}", "wait 200", f"dump {OUT / 'key-typed.ppm'}", "key enter", "wait 8000",
    f"dump {OUT / 'openrouter.ppm'}",
    "quit",
])
code2, w2, err2 = run("run2", [
    "wait 1500",
    "type clock", "key enter", "wait 8000",
    "quit",
])
code3, w3, err3 = run("run3", [
    "wait 1500",
    "key f6", "wait 300",
    "key f8", "wait 300",
    "type http://127.0.0.1:8789/v1", "key enter", "wait 300",
    "type custom-model", "key enter", "wait 300",
    "type clock", "key enter", "wait 3000",
    "quit",
])
code4, w4, err4 = run("run4", [
    "wait 1500",
    "type clock", "key enter", "wait 3000",
    "quit",
])
server.shutdown()
server2.shutdown()

checks = [
    ("run 1 ends cleanly", code1 == 0),
    ("the field holds 4 of 5 (ChatGPT refused by name)", "mother: 4 of 5 intentions held" in w1 and "[chatgpt]" in w1),
    ("[local] is chosen first", 'mother: door [local] chosen: http://127.0.0.1:8788/v1, the model test-model' in w1),
    ("the ask goes through [local]", 'door [local] http://127.0.0.1:8788/v1/chat/completions (the model test-model)' in w1),
    ("the mock was asked with the model, no key", len(asked) >= 1 and asked[0] == ("/v1/chat/completions", "test-model", None, "clock")),
    ("the clock settles through [local]", 'settled "metal-clock": 1 of 1 intentions held' in w1),
    ("F6 chooses [openrouter]", "mother: door [openrouter] chosen: https://openrouter.ai/api/v1, the model openrouter/auto, opened with a key" in w1),
    ("Mother waits for the key", 'mother: the door [openrouter] waits for the key "openrouter"' in w1),
    ("the key is kept in the store", f'mother: the key "openrouter" kept in the store ({len(FAKE_KEY)} characters, never shown)' in w1),
    ("the ask crosses to OpenRouter over https", "door [openrouter] https://openrouter.ai:443/api/v1/chat/completions (the model openrouter/auto)" in w1),
    ("OpenRouter refuses the fake key", "mother: ai error: HTTP 401" in w1),
    ("the fake key never appears in the witness", FAKE_KEY not in w1 and FAKE_KEY not in w2),
    ("run 2 ends cleanly", code2 == 0),
    ("run 2 remembers [openrouter]", "mother: door [openrouter] chosen" in w2 and "door [local] chosen" not in w2),
    ("run 2 does not wait for the key", "waits for the key" not in w2),
    ("run 2 asks OpenRouter with the kept key", "door [openrouter] https://openrouter.ai:443" in w2 and "mother: ai error: HTTP 401" in w2),
    ("only the local ask reached the mock", len(asked) == 1),
    ("run 3 ends cleanly", code3 == 0),
    ("F8 saves custom address and model", "mother: door [local] saved: http://127.0.0.1:8789/v1, the model custom-model" in w3),
    ("run 3 asks the custom door", len(asked2) >= 1 and asked2[0] == ("/v1/chat/completions", "custom-model", None, "clock")),
    ("run 4 ends cleanly", code4 == 0),
    ("run 4 remembers saved custom address and model", "mother: door [local] chosen: http://127.0.0.1:8789/v1, the model custom-model" in w4),
    ("run 4 asks the custom door again", len(asked2) == 2 and asked2[1] == ("/v1/chat/completions", "custom-model", None, "clock")),
]
for label, ok in checks:
    print(("PASS " if ok else "FAIL ") + label)
passed = sum(ok for _, ok in checks)
print(f"DOORS: {passed} passed, {len(checks) - passed} failed")
if passed != len(checks):
    print("--- run 1 witness ---\n" + w1 + "\n" + err1[-600:])
    print("--- run 2 witness ---\n" + w2 + "\n" + err2[-600:])
    print("--- run 3 witness ---\n" + w3 + "\n" + err3[-600:])
    print("--- run 4 witness ---\n" + w4 + "\n" + err4[-600:])
    print("asked:", asked, "asked2:", asked2)
try:
    from PIL import Image
    for n in ("local", "key-wait", "key-typed", "openrouter"):
        p = OUT / f"{n}.ppm"
        if p.exists():
            Image.open(p).save(OUT / f"{n}.png")
except ImportError:
    pass
sys.exit(0 if passed == len(checks) else 1)
