"""Mother on the desktop: fields/mother-desktop.trio holds the AI harness, its doors and the
H.264 room. At first start only the harness is there. Asked, it calls the video editor (a mock
AI on the local door answers with fields/video-editor-razor.trio); the editor's decoder runs in
Mother's room as [mother.h264-room] with nothing sent to define it. The razor cuts, Delete turns
a piece to black, F2 keeps the creation, and the next start finds it on the shelf.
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
        asked.append(body["messages"][-1]["content"])
        reply = json.dumps({"choices": [{"message": {"role": "assistant", "content": EDITOR}}]}).encode()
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

r, w, store = run(["wait 2000", f"dump {E.OUT / 'mother-first.ppm'}", "type a video editor with a razor", "key enter", "wait 4000",
    f"dump {E.OUT / 'mother-editor.ppm'}",
    f"click {R.RAZOR[0]} {R.RAZOR[1]}", "wait 300", f"click {R.at_x(4200)} {R.TRACK_Y}", "wait 1500",
    f"click {R.RAZOR[0]} {R.RAZOR[1]}", "wait 300", f"click {R.at_x(9000)} {R.TRACK_Y}", "wait 300",
    f"click {R.DELETE[0]} {R.DELETE[1]}", "wait 1500", "key f2", "wait 800"], "mother")
first = w[:w.find("mother: ask")] if "mother: ask" in w else w
E.check("Mother ends cleanly", r.returncode == 0, f"exit {r.returncode} {r.stderr[-300:]}")
E.check("Mother's field holds the AI harness, its doors and the room: 5 of 6, the ChatGPT door refused by name", "trio-desktop: mother: 5 of 6 intentions held" in w, w[:600])
E.check("At first start only the AI harness is there: no app settles before it is asked", "mother: ready" in first and "settled" not in first)
E.check("The harness calls the app through its door", 'mother: ask "a video editor with a razor" -> door [local]' in w and asked == ["a video editor with a razor"], str(asked))
E.check("The app settles: 12 of 12", 'settled "video-editor-razor": 12 of 12' in w)
E.check("Its decoder runs in Mother's room, with nothing sent to define it", "262144 bytes of working memory" in w and "definitions installed" not in w)
E.check("The editor opens on screen.mp4's frame 0, the Windows ship's bytes", f"CRC32 0x{SCREEN[0]}" in w)
E.check("The razor cuts and Delete turns the piece to black", "transport: cut [whole] at 4100 ms" in w and "transport: removed [whole-2]: black for 11.2 seconds" in w)
E.check("F2 keeps the creation", "mother: kept video-editor-razor.trio" in w)
text = R.kept(store, "video-editor-razor.trio").replace("\r\n", "\n")
E.check("The kept creation holds the edited prose", "a track of [whole], [whole-2], in turn" in text and "that: black for 11.2 seconds\nresult: [whole-2]" in text, text[-300:])

r, w, _ = run(["wait 2500"], "mother", fresh=False)
first = w
E.check("Next start: still only the harness, the creation waiting on the shelf", "shelf 1 fields" in w and "settled" not in w, w[-300:])
server.shutdown()
print(f"MOTHER: {sum(E.checks)} passed, {len(E.checks) - sum(E.checks)} failed")
sys.exit(0 if all(E.checks) else 1)
