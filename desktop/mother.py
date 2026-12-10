"""What Mother holds on the desktop, checked: fields/mother-desktop.trio holds the AI harness,
its doors and the H.264 room. At first start only the harness is there. The AI (a stand-in on
the local door) answers a question with a field; that field's ship runs in the room Mother's own
field holds, with nothing sent to define it. F2 keeps the field and the next start shows it on
the shelf. A room Mother does not hold is refused by name.
Usage: python desktop/mother.py [path to trio-desktop binary]
"""
import os, subprocess, sys
import editor as E
import razor_parts as R

import http.server, json, threading

# The real Mother field, its local door pointed at a mock AI that speaks the same protocol.
MOTHER = (E.ROOT / "fields" / "mother-desktop.trio").read_text(encoding="utf-8").replace(
    '"http://127.0.0.1:1234/v1", the model "qwen/qwen3-4b"', '"http://127.0.0.1:8788/v1", the model "test-model"')
FIELD = E.OUT / "mother-test.trio"
FIELD.write_text(MOTHER, encoding="utf-8")
SCREEN = R.screen_crc()
EDITOR = E.field("video-editor-razor.trio")
asked = []


class Mock(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        body = json.loads(self.rfile.read(int(self.headers.get("Content-Length", 0))))
        ask = body["messages"][-1]["content"]
        asked.append(ask)
        field = EDITOR.replace("[mother.h264-room]", "[mother.no-room]") if "does not hold" in ask else EDITOR
        reply = json.dumps({"choices": [{"message": {"role": "assistant", "content": field}}]}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(reply)))
        self.send_header("Connection", "close")
        self.end_headers()
        self.wfile.write(reply)

    def log_message(self, *a):
        pass


def run(lines, name, fresh=True):
    store = E.OUT / f"{name}.img"
    if fresh:
        E.stock(store)
    script = E.OUT / f"{name}.txt"
    script.write_text("\n".join(lines + ["quit"]) + "\n")
    wit = E.OUT / f"{name}-witness.txt"
    wit.unlink(missing_ok=True)
    env = dict(os.environ, TRIO_SCRIPT=str(script), TRIO_WITNESS_FILE=str(wit))
    r = subprocess.run([str(E.EXE), str(FIELD), "--store", str(store)], env=env, timeout=180, capture_output=True, text=True, encoding="utf-8", errors="replace")
    return r, wit.read_text(encoding="utf-8", errors="replace") if wit.exists() else r.stdout, store


server = http.server.ThreadingHTTPServer(("127.0.0.1", 8788), Mock)
threading.Thread(target=server.serve_forever, daemon=True).start()

r, w, store = run(["wait 2000", "type play screen.mp4", "key enter", "wait 4000", "key f2", "wait 800"], "mother")
first = w[:w.find("mother: ask")] if "mother: ask" in w else w
E.check("Mother ends cleanly", r.returncode == 0, f"exit {r.returncode} {r.stderr[-300:]}")
E.check("Mother's field holds the AI harness, its doors and the room: 5 of 6, the ChatGPT door refused by name", "trio-desktop: mother: 5 of 6 intentions held" in w, w[:600])
E.check("At first start only the AI harness is there: nothing settles before it is asked", "mother: ready" in first and "settled" not in first)
E.check("The ask goes through the door Mother holds", 'mother: ask "play screen.mp4" -> door [local]' in w and asked[:1] == ["play screen.mp4"], str(asked))
E.check("The field the AI wrote settles in full", 'settled "video-editor-razor": 12 of 12' in w)
E.check("Its ship runs in the room Mother's own field holds, with nothing sent to define it", "262144 bytes of working memory" in w and "definitions installed" not in w and f"CRC32 0x{SCREEN[0]}" in w)
E.check("F2 keeps it", "mother: kept video-editor-razor.trio" in w)

r, w, _ = run(["wait 2500"], "mother", fresh=False)
E.check("Next start: still only the harness, the kept field waiting on the shelf", "shelf 1 fields" in w and "settled" not in w, w[-300:])

r, w, _ = run(["wait 2000", "type a room mother does not hold", "key enter", "wait 4000"], "mother-unheld")
E.check("A room Mother does not hold is refused by name", "Mother holds no environment by that name" in w, w[-600:])
server.shutdown()
print(f"MOTHER: {sum(E.checks)} passed, {len(E.checks) - sum(E.checks)} failed")
sys.exit(0 if all(E.checks) else 1)
