"""A pixel cat in a running bare-metal Mother: handwritten fixture, then real LAN AI.

No cat-specific runtime code. The local relay records and forwards Mother's own
OpenAI request without changing it. All disks, replies and screenshots are scratch
artifacts; no remote VM is changed. The model endpoint comes from mother-lan.trio
or TRIO_AI_ENDPOINT. An AI failure remains a failure, never a fixture substitution.
"""
import hashlib
import http.server
import json
import os
import re
import socket
import subprocess
import sys
import threading
import time
import urllib.request
from pathlib import Path
from PIL import Image, ImageChops

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "artifacts" / "metal" / "cat-proof"
ISO = ROOT / "artifacts" / "metal" / "trio-metal.iso"
QEMU = Path(r"C:\Program Files\qemu\qemu-system-x86_64.exe")
OUT.mkdir(parents=True, exist_ok=True)
endpoint = os.environ.get("TRIO_AI_ENDPOINT")
if not endpoint:
    endpoint = re.search(r"at (http://\S+)", (ROOT / "fields" / "mother-lan.trio").read_text()).group(1)
endpoint = endpoint.rstrip("/")
checks = []
ai_done = threading.Event()
ai_result = {}
ai_calls = 0


def check(name, ok, detail=""):
    checks.append({"name": name, "pass": bool(ok), "detail": detail})
    print(("PASS " if ok else "FAIL ") + name + (": " + detail if detail else ""), flush=True)


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def witness():
    return serial.read_text(encoding="utf-8", errors="replace") if serial.exists() else ""


def wait_for(needle, timeout=30):
    end = time.monotonic() + timeout
    while time.monotonic() < end:
        if needle in witness():
            return True
        if q.poll() is not None:
            return False
        time.sleep(.1)
    return False


class Relay(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        global ai_calls
        body = self.rfile.read(int(self.headers.get("Content-Length", 0)))
        if self.path == "/field":
            reply = (ROOT / "fields" / "cat.trio").read_bytes()
            content_type = "text/plain; charset=utf-8"
            status = 200
        elif self.path == "/v1/chat/completions":
            ai_calls += 1
            (OUT / "ai-request.json").write_bytes(body)
            print("AI request received from bare-metal Mother; forwarding unchanged", flush=True)
            started = time.monotonic()
            try:
                request = urllib.request.Request(endpoint + "/chat/completions", data=body,
                                                 headers={"Content-Type": "application/json"})
                with urllib.request.urlopen(request, timeout=90) as response:
                    reply = response.read()
                    status = response.status
                (OUT / "ai-response.json").write_bytes(reply)
                data = json.loads(reply)
                choice = data["choices"][0]
                text = choice["message"].get("content") or ""
                (OUT / "ai-raw-content.txt").write_text(text, encoding="utf-8")
                # Save exact model field, with no repairs. Mother may also accept prose/fences.
                field_start = text.find("field:")
                if field_start >= 0:
                    field = text[field_start:].split("```", 1)[0].strip() + "\n"
                    (OUT / "ai-cat.trio").write_text(field, encoding="utf-8")
                ai_result.update(model=data.get("model"), finish_reason=choice.get("finish_reason"),
                                 usage=data.get("usage"), elapsed_seconds=round(time.monotonic() - started, 3))
                print("AI response recorded: " + json.dumps(ai_result), flush=True)
            except Exception as error:
                ai_result["error"] = str(error)
                reply = json.dumps({"error": str(error)}).encode()
                (OUT / "ai-error.json").write_bytes(reply)
                status = 502
                print("AI request failed: " + str(error), flush=True)
            finally:
                ai_done.set()
            content_type = "application/json"
        else:
            self.send_error(404)
            return
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(reply)))
        self.send_header("Connection", "close")
        self.end_headers()
        try:
            self.wfile.write(reply)
        except (BrokenPipeError, ConnectionResetError):
            print("Mother closed the connection before relay delivery", flush=True)

    def log_message(self, *args):
        pass


def command(text):
    mon.sendall((text + "\n").encode())
    time.sleep(.07)
    mon.settimeout(.08)
    try:
        mon.recv(16384)
    except socket.timeout:
        pass


def type_prompt(text):
    keys = {" ": "spc", "/": "slash", ".": "dot", ":": "shift-semicolon", "-": "minus"}
    for ch in text:
        command("sendkey " + keys.get(ch, ch))
    command("sendkey ret")


def capture(name):
    # The serial settle witness precedes pixel painting. Let the actual frame finish.
    time.sleep(2)
    ppm = OUT / (name + ".ppm")
    ppm.unlink(missing_ok=True)
    command("screendump " + ppm.as_posix())
    end = time.monotonic() + 5
    while time.monotonic() < end:
        try:
            img = Image.open(ppm).convert("RGB")
            img.load()
            img.save(ppm.with_suffix(".png"))
            return img
        except (FileNotFoundError, OSError):
            time.sleep(.1)
    raise RuntimeError("No complete framebuffer capture")


if "--no-build" not in sys.argv:
    subprocess.run([sys.executable, str(ROOT / "metal" / "make-image.py"), str(ROOT / "fields" / "mother.trio")], check=True)
frozen_hash = sha(ISO)
disk = OUT / "scratch-disk.img"
disk.write_bytes(bytes(4 * 1024 * 1024))
serial = OUT / "serial.txt"
serial.unlink(missing_ok=True)
server = http.server.ThreadingHTTPServer(("127.0.0.1", 8787), Relay)
threading.Thread(target=server.serve_forever, daemon=True).start()
with socket.socket() as sock:
    sock.bind(("127.0.0.1", 0))
    port = sock.getsockname()[1]
q = None
mon = None
try:
    q = subprocess.Popen([
        str(QEMU), "-cdrom", str(ISO), "-boot", "d",
        "-drive", f"file={disk},if=ide,index=0,media=disk,format=raw",
        "-netdev", "user,id=n0", "-device", "e1000,netdev=n0", "-m", "256",
        "-display", "none", "-serial", f"file:{serial}",
        "-monitor", f"tcp:127.0.0.1:{port},server,nowait",
    ])
    ready = wait_for("mother: ready")
    check("Mother boots with the existing language binary", ready)
    if not ready:
        raise RuntimeError("Mother failed to boot")
    mon = socket.create_connection(("127.0.0.1", port), timeout=5)
    mon.recv(4096)
    type_prompt("cat")
    ok = wait_for('mother: settled "cat": 16 of 16 intentions held')
    check("Handwritten cat loads as Trio after boot, 16/16 held", ok)
    img = capture("handwritten-cat")
    colors = dict((color, n) for n, color in (img.crop((0, 80, 800, 500)).getcolors(800 * 600) or []))
    check("Handwritten cat paints gray, pink and gold pixels",
          all(colors.get(c, 0) > 20 for c in [(120, 120, 130), (236, 106, 156), (232, 180, 74)]))
    command("sendkey f2")
    check("Handwritten cat kept as Trio and PNG on scratch disk", wait_for("mother: kept cat.trio"))
    type_prompt("/ai 10.0.2.2:8787/v1")
    before = witness().count("mother: settled")
    type_prompt("draw a cat face with pointed ears and eyes using at most 8 shapes")
    deadline = time.monotonic() + 100
    while time.monotonic() < deadline:
        current = witness()
        if current.count("mother: settled") > before or "mother: ai error:" in current or "mother: ai border closed" in current:
            break
        if ai_done.is_set() and "error" in ai_result:
            break
        time.sleep(.2)
    check("A real model received Mother's unmodified request", ai_calls == 1 and ai_done.is_set() and "error" not in ai_result)
    rows = re.findall(r'mother: settled "([^"]+)": (\d+) of (\d+) intentions held', witness())
    model_settled = len(rows) > before
    check("Real AI reply settled into a new field on bare metal", model_settled, str(rows[-1] if model_settled else ai_result))
    ai_img = capture("ai-cat")
    check("Real AI field has no unheld intentions or reader overflow",
          model_settled and rows[-1][1] == rows[-1][2] and int(rows[-1][2]) > 0 and "the rest were not read" not in witness())
    check("Model reply completed without token truncation", ai_result.get("finish_reason") == "stop", str(ai_result.get("finish_reason")))
    # Visual inspection of this capture is required; a nonempty picture is not proof of a cat.
    check("AI framebuffer capture is the real 800x600 display", ai_img.size == (800, 600))
    check("AI drawing replaces the previous cat's actual pixels",
          ImageChops.difference(img.crop((0, 90, 800, 530)), ai_img.crop((0, 90, 800, 530))).getbbox() is not None)
    check("Mother ISO unchanged throughout both tests", sha(ISO) == frozen_hash, frozen_hash)
finally:
    if mon:
        try:
            command("quit")
        except OSError:
            pass
        mon.close()
    if q:
        try:
            q.wait(timeout=5)
        except subprocess.TimeoutExpired:
            q.kill()
            q.wait()
    server.shutdown()
    server.server_close()
    report = {"iso_sha256": frozen_hash, "iso_bytes": ISO.stat().st_size,
              "model_calls": ai_calls, "ai": ai_result, "checks": checks,
              "visual_verdict": "pending human/assistant inspection of actual screenshots",
              "scope": "Existing generic shape grammar; shared dictionary not implemented by this test"}
    (OUT / "report.json").write_text(json.dumps(report, indent=2), encoding="utf-8")

failed = sum(not c["pass"] for c in checks)
print(f"CAT_PROOF: {len(checks)-failed} passed, {failed} failed", flush=True)
sys.exit(1 if failed else 0)
