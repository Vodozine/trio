"""A real H.264 clip -> explicit FFmpeg ship -> HTTP -> Windows and running Mother.
No model, user video, existing disk, permanent harbour entry or invented keeper.
"""
import hashlib
import http.server
import importlib.util
import io
import json
import shutil
import socket
import subprocess
import sys
import threading
import time
import urllib.error
import urllib.request
import zlib
from pathlib import Path
from PIL import Image, ImageChops

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / 'artifacts' / 'video-editor' / 'frame-proof'
OUT.mkdir(parents=True, exist_ok=True)
spec = importlib.util.spec_from_file_location('frame_ship', ROOT/'tools'/'harbour'/'frame_ship.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)
FFMPEG = Path(shutil.which('ffmpeg')).resolve()
checks, prompts = [], []

def check(name, ok, detail=''):
    checks.append({'name':name,'pass':bool(ok),'detail':detail})
    print(('PASS ' if ok else 'FAIL ')+name+(': '+detail if detail else ''),flush=True)

def fetch(url):
    opener=urllib.request.build_opener(urllib.request.ProxyHandler({}))
    return opener.open(url,timeout=20)

# Real encoded video with changing, asymmetric pixels, not a still-picture fixture.
clip=OUT/'sample.mp4'
subprocess.run([str(FFMPEG),'-nostdin','-v','error','-y','-f','lavfi','-i','testsrc2=size=320x180:rate=2:duration=2',
                '-c:v','libx264','-pix_fmt','yuv420p',str(clip)],check=True)
digest=module.sha256(FFMPEG)
try:
    module.FrameShip(FFMPEG,'0'*64,{'sample':clip})
    check('Cargo hash mismatch refused before serving',False)
except ValueError:
    check('Cargo hash mismatch refused before serving',True)
audit=OUT/'ship-audit.jsonl'
audit.write_text('')
ship=module.FrameShip(FFMPEG,digest,{'sample':clip},audit)
server=module.make_server(ship,('127.0.0.1',0))
Base=server.RequestHandlerClass

class Faults(Base):
    def do_GET(self):
        # Deliberately broken deliveries are proof-only endpoints, never ship features.
        if self.path=='/bad-type': self.respond(200,'image/png',frame0)
        elif self.path=='/bad-bmp': self.respond(200,'image/bmp',b'not a bitmap')
        elif self.path=='/redirect': self.respond(302,'text/plain',b'redirect refused')
        elif self.path=='/encoded':
            self.send_response(200);self.send_header('Content-Type','image/bmp');self.send_header('Content-Length',str(len(frame0)))
            self.send_header('Content-Encoding','gzip');self.send_header('Connection','close');self.end_headers();self.wfile.write(frame0);self.close_connection=True
        elif self.path=='/truncated':
            self.send_response(200);self.send_header('Content-Type','image/bmp');self.send_header('Content-Length',str(len(frame0)))
            self.send_header('Connection','close');self.end_headers();self.wfile.write(frame0[:100]);self.close_connection=True
        else: super().do_GET()

server.RequestHandlerClass=Faults
threading.Thread(target=server.serve_forever,daemon=True).start()
ship_port=server.server_port
base=f'http://127.0.0.1:{ship_port}'
with fetch(base+'/frame?clip=sample&at_ms=0') as r: frame0=r.read()
with fetch(base+'/frame?clip=sample&at_ms=1000') as r: frame1=r.read()
(OUT/'expected.bmp').write_bytes(frame0)
(OUT/'expected-later.bmp').write_bytes(frame1)
reference=subprocess.run([str(FFMPEG),'-nostdin','-v','error','-i',str(clip),'-frames:v','1','-f','rawvideo','-pix_fmt','rgb24','pipe:1'],capture_output=True,check=True).stdout
check('Ship BMP pixels equal independent raw decode of actual H.264',Image.open(io.BytesIO(frame0)).convert('RGB').tobytes()==reference)
check('Different requested video times deliver different real frames',frame0!=frame1)
with fetch(base+'/brace') as r: brace=r.read().decode()
(OUT/'observed-ship-brace.trio').write_text(brace,encoding='utf-8')
check('Brace reports actual cargo and makes no keeper claim',digest in brace and '[keeper]' not in brace)
for path,status in [('/frame?clip=missing&at_ms=0',404),('/frame?clip=../sample&at_ms=0',404),('/frame?clip=sample&at_ms=-1',400),('/frame?clip=sample&clip=sample&at_ms=0',400),('/frame?clip=sample&at_ms=90000',422)]:
    try:
        with fetch(base+path): pass
        check('Ship refuses '+path,False)
    except urllib.error.HTTPError as e: check('Ship refuses '+path,e.code==status,str(e.code))

q=mon=fixture=None
iso=ROOT/'artifacts'/'metal'/'trio-metal.iso'
iso_hash=None
serial=OUT/'serial.txt'
serial.unlink(missing_ok=True)
source=(ROOT/'fields'/'video-editor-frame.trio').read_text(encoding='utf-8')
guest_base=f'http://10.0.2.2:{ship_port}'
with socket.socket() as offline_reservation:
    offline_reservation.bind(('127.0.0.1',0))
    offline_port=offline_reservation.getsockname()[1]

def field_for(suffix,guest=True):
    return source.replace('http://10.0.2.2:8790/frame?clip=sample&at_ms=0',(guest_base if guest else base)+suffix)

class Fields(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        p=self.rfile.read(int(self.headers['Content-Length'])).decode().strip()
        prompts.append(p)
        suffix={'first':'/frame?clip=sample&at_ms=0','later':'/frame?clip=sample&at_ms=1000','badtype':'/bad-type',
                'short':'/truncated','badbmp':'/bad-bmp','redirect':'/redirect','encoded':'/encoded','missing':'/frame?clip=missing&at_ms=0'}.get(p)
        if p=='offline':
            body=field_for('/frame?clip=sample&at_ms=0').replace(f':{ship_port}/',f':{offline_port}/').encode()
            self.send_response(200);self.send_header('Content-Type','text/plain');self.send_header('Content-Length',str(len(body)));self.end_headers();self.wfile.write(body)
            return
        if suffix is None: self.send_error(400);return
        body=field_for(suffix).encode()
        self.send_response(200);self.send_header('Content-Type','text/plain');self.send_header('Content-Length',str(len(body)));self.end_headers();self.wfile.write(body)
    def log_message(self,*args): pass

def wait_for(text,timeout=30):
    end=time.monotonic()+timeout
    while time.monotonic()<end:
        if serial.exists() and text in serial.read_text(errors='replace'): return True
        if q.poll() is not None: return False
        time.sleep(.1)
    return False

def command(text):
    mon.sendall((text+'\n').encode());time.sleep(.08);mon.settimeout(.1)
    try: mon.recv(16384)
    except socket.timeout: pass

def prompt(text):
    for c in text: command('sendkey '+c)
    command('sendkey ret')

def capture(name):
    path=OUT/(name+'.ppm');path.unlink(missing_ok=True);command('screendump '+path.as_posix())
    end=time.monotonic()+5
    while time.monotonic()<end:
        try:
            im=Image.open(path).convert('RGB');im.load();im.save(path.with_suffix('.png'));return im
        except (OSError,FileNotFoundError): time.sleep(.1)
    raise RuntimeError('No complete framebuffer')

def frame_rect(im):
    # Detect the field-defined pane border rather than assuming honesty-strip height.
    top=next((y for y in range(56,500) if im.getpixel((208,y))==(68,68,92)),None)
    if top is None: raise RuntimeError('No preview pane border')
    # First contiguous vertical border only: the timeline's horizontal edge
    # also crosses this column further down the screen.
    bottom=next(y for y in range(top+1,550) if im.getpixel((208,y))!=(68,68,92))
    x,y,w,h=210,top+30,572,bottom-top-32
    dh=180*w//320;dw=w
    if dh>h: dh=h;dw=320*h//180
    return (x+(w-dw)//2,y+(h-dh)//2,dw,dh)

def pixels_match(im,bmp):
    x,y,w,h=frame_rect(im)
    expected=Image.open(io.BytesIO(bmp)).convert('RGB')
    # Use explicit integer nearest-neighbour mapping, matching both receiver contracts.
    got=im.load();ref=expected.load();bad=0;total=0
    for dy in range(h):
        for dx in range(w):
            if 397<=x+dx<=416 and 297<=y+dy<=320: continue # real PS/2 cursor overlay
            total+=1
            if got[x+dx,y+dy]!=ref[dx*expected.width//w,dy*expected.height//h]: bad+=1
    return bad,total

try:
    subprocess.run(['powershell','-NoProfile','-ExecutionPolicy','Bypass','-File',str(ROOT/'tools'/'test-frame.ps1'),'-ShipUrl',base,'-OutputDir',str(OUT)],cwd=ROOT,check=True)
    if '--no-build' not in sys.argv:
        subprocess.run([sys.executable,str(ROOT/'metal'/'make-image.py'),str(ROOT/'fields'/'mother.trio')],check=True)
    iso_hash=module.sha256(iso)
    fixture=http.server.ThreadingHTTPServer(('127.0.0.1',8787),Fields)
    threading.Thread(target=fixture.serve_forever,daemon=True).start()
    with socket.socket() as sock: sock.bind(('127.0.0.1',0));monitor_port=sock.getsockname()[1]
    q=subprocess.Popen([r'C:\Program Files\qemu\qemu-system-x86_64.exe','-cdrom',str(iso),'-boot','d','-m','256','-display','none',
                       '-serial','file:'+str(serial),'-monitor',f'tcp:127.0.0.1:{monitor_port},server,nowait','-netdev','user,id=n0','-device','e1000,netdev=n0'])
    if not wait_for('mother: ready'): raise RuntimeError('Mother failed to boot')
    mon=socket.create_connection(('127.0.0.1',monitor_port),timeout=5);mon.recv(4096)
    prompt('first')
    check('Real frame crosses into already running Mother',wait_for('mother: settled "video-editor-frame": 4 of 4 intentions held'))
    crc=f'CRC32 0x{zlib.crc32(frame0):08X}'
    check('Mother received exactly the host-decoded BMP bytes',wait_for(crc),crc)
    first=capture('metal-first-frame');bad,total=pixels_match(first,frame0)
    check('Every unobscured metal preview pixel matches real video frame',bad==0,f'{bad}/{total} differ')
    prompt('later')
    check('Second requested time crosses without reboot',wait_for(f'CRC32 0x{zlib.crc32(frame1):08X}'))
    later=capture('metal-later-frame');bad,total=pixels_match(later,frame1)
    check('Later frame has correct pixels and orientation',bad==0,f'{bad}/{total} differ')
    for name,reason in [('badtype','frame ship did not deliver image/bmp'),('short','frame HTTP body is incomplete or has extra bytes'),('badbmp','frame is not a complete BMP'),('redirect','frame ship returned non-200 HTTP status'),('encoded','compressed frame HTTP is not held'),('missing','frame ship returned non-200 HTTP status'),('offline','the host refused or never answered the connection')]:
        old=serial.read_text(errors='replace').count('mother: settled "video-editor-frame": 3 of 4')
        prompt(name)
        end=time.monotonic()+30
        while time.monotonic()<end and serial.read_text(errors='replace').count('mother: settled "video-editor-frame": 3 of 4')==old: time.sleep(.1)
        check('Mother refuses '+name,serial.read_text(errors='replace').count('mother: settled "video-editor-frame": 3 of 4')>old and reason in serial.read_text(errors='replace'))
        im=capture('metal-refused-'+name)
        check('Old video pixels cleared after '+name,im.getpixel((500,300))==(0,0,0))
    old=serial.read_text(errors='replace').count('mother: settled "video-editor-frame": 4 of 4')
    prompt('first')
    end=time.monotonic()+30
    while time.monotonic()<end and serial.read_text(errors='replace').count('mother: settled "video-editor-frame": 4 of 4')==old: time.sleep(.1)
    check('Delivery recovers after failures',serial.read_text(errors='replace').count('mother: settled "video-editor-frame": 4 of 4')>old)
    capture('metal-restored')
    check('One frozen Mother binary throughout',module.sha256(iso)==iso_hash)
    check('Zero model calls and only requested fixture fields',prompts==['first','later','badtype','short','badbmp','redirect','encoded','missing','offline','first'])
finally:
    if mon:
        try: command('quit')
        except OSError: pass
        mon.close()
    if q:
        try: q.wait(timeout=5)
        except subprocess.TimeoutExpired: q.kill();q.wait()
    if fixture: fixture.shutdown();fixture.server_close()
    server.shutdown();server.server_close()
    (OUT/'report.json').write_text(json.dumps({'checks':checks,'ffmpeg_sha256':digest,'clip_sha256':module.sha256(clip),'iso_sha256':iso_hash,'model_calls':0,'harbour_docked':False},indent=2))
if any(not c['pass'] for c in checks): sys.exit(1)
