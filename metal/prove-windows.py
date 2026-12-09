"""Prove shared window layout through Mother's live loader, without model calls."""
import hashlib
import http.server
import json
import socket
import subprocess
import sys
import threading
import time
from pathlib import Path
from PIL import Image, ImageChops

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / 'artifacts' / 'video-editor' / 'metal'
OUT.mkdir(parents=True, exist_ok=True)
ISO = ROOT / 'artifacts' / 'metal' / 'trio-metal.iso'
QEMU = Path(r'C:\Program Files\qemu\qemu-system-x86_64.exe')
source = (ROOT / 'fields' / 'video-editor.trio').read_text(encoding='utf-8')
requests, checks = [], []

def check(name, ok):
    checks.append({'name': name, 'pass': bool(ok)})
    print(('PASS ' if ok else 'FAIL ') + name, flush=True)

class Fixture(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        prompt = self.rfile.read(int(self.headers['Content-Length'])).decode().strip()
        requests.append(prompt)
        if prompt == 'editor': body = source
        elif prompt == 'moved': body = source.replace('26,2 to 98,70', '36,2 to 98,70').replace('"Preview"', '"Monitor"')
        elif prompt == 'broken': body = source.replace('24,70', '101,70')
        else:
            self.send_error(400)
            return
        body = body.encode()
        self.send_response(200)
        self.send_header('Content-Type', 'text/plain')
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        self.wfile.write(body)
    def log_message(self, *args): pass

if '--no-build' not in sys.argv:
    subprocess.run([sys.executable, str(ROOT/'metal'/'make-image.py'), str(ROOT/'fields'/'mother.trio')], check=True)
digest = hashlib.sha256(ISO.read_bytes()).hexdigest()
serial = OUT/'serial.txt'
serial.unlink(missing_ok=True)
server = http.server.ThreadingHTTPServer(('127.0.0.1', 8787), Fixture)
threading.Thread(target=server.serve_forever, daemon=True).start()
with socket.socket() as sock:
    sock.bind(('127.0.0.1', 0))
    port = sock.getsockname()[1]
q, mon = None, None

def wait_for(text):
    end = time.monotonic()+30
    while time.monotonic()<end:
        if serial.exists() and text in serial.read_text(errors='replace'): return True
        if q.poll() is not None: return False
        time.sleep(.1)
    return False

def command(text):
    mon.sendall((text+'\n').encode())
    time.sleep(.08)
    mon.settimeout(.1)
    try: mon.recv(16384)
    except socket.timeout: pass

def prompt(text):
    for c in text: command('sendkey '+c)
    command('sendkey ret')

def capture(name):
    path=OUT/(name+'.ppm')
    path.unlink(missing_ok=True)
    command('screendump '+path.as_posix())
    end=time.monotonic()+5
    while time.monotonic()<end:
        try:
            im=Image.open(path).convert('RGB')
            im.load()
            im.save(path.with_suffix('.png'))
            return im
        except (OSError,FileNotFoundError): time.sleep(.1)
    raise RuntimeError('No complete framebuffer capture')

try:
    q=subprocess.Popen([str(QEMU),'-cdrom',str(ISO),'-boot','d','-m','256','-display','none','-serial','file:'+str(serial),'-monitor',f'tcp:127.0.0.1:{port},server,nowait','-netdev','user,id=n0','-device','e1000,netdev=n0'])
    if not wait_for('mother: ready'): raise RuntimeError('Mother did not boot')
    mon=socket.create_connection(('127.0.0.1',port),timeout=5)
    mon.recv(4096)
    prompt('editor')
    check('Three panes loaded into Mother after boot',wait_for('mother: settled "video-editor": 3 of 3 intentions held'))
    first=capture('three-windows')
    prompt('moved')
    # Wait for the second settlement rather than matching the first occurrence.
    end=time.monotonic()+15
    while time.monotonic()<end and serial.read_text(errors='replace').count('mother: settled "video-editor": 3 of 3')<2: time.sleep(.1)
    check('Changed Trio layout settles in same running Mother',serial.read_text(errors='replace').count('mother: settled "video-editor": 3 of 3')==2)
    second=capture('moved-window')
    check('Moving the preview in text changes the actual stage',ImageChops.difference(first.crop((180,100,780,450)),second.crop((180,100,780,450))).getbbox() is not None)
    edge=(68,68,92)
    check('Preview left border moves from 26 to 36 percent',first.getpixel((208,200))==edge and second.getpixel((208,200))!=edge and second.getpixel((288,200))==edge)
    prompt('broken')
    check('Out-of-range pane refused while other two remain held',wait_for('mother: settled "video-editor": 2 of 3 intentions held'))
    capture('bad-bounds-refused')
    check('Same Mother binary throughout',hashlib.sha256(ISO.read_bytes()).hexdigest()==digest)
    check('Only handwritten fixture requests; zero model calls',requests==['editor','moved','broken'])
finally:
    if mon:
        try: command('quit')
        except OSError: pass
        mon.close()
    if q:
        try: q.wait(timeout=5)
        except subprocess.TimeoutExpired: q.kill(); q.wait()
    server.shutdown()
    server.server_close()
    (OUT/'report.json').write_text(json.dumps({'iso_sha256':digest,'model_calls':0,'checks':checks},indent=2))
sys.exit(1 if any(not c['pass'] for c in checks) else 0)
