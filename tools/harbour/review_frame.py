"""Open the Windows editor against an explicit temporary frame ship.
The adapter stops when the review window closes. It never docks cargo.
"""
import json
import shutil
import subprocess
import threading
from pathlib import Path
from frame_ship import FrameShip, make_server, sha256

ROOT=Path(__file__).resolve().parents[2]
OUT=ROOT/'artifacts'/'video-editor'/'frame-proof'

def main():
    clip=OUT/'sample.mp4'
    if not clip.is_file():
        raise SystemExit('Run the frame proof first to make its diagnostic video')
    ffmpeg=Path(shutil.which('ffmpeg')).resolve()
    ship=FrameShip(ffmpeg,sha256(ffmpeg),{'sample':clip},OUT/'review-audit.jsonl')
    server=make_server(ship,('127.0.0.1',0))
    threading.Thread(target=server.serve_forever,daemon=True).start()
    source=(ROOT/'fields'/'video-editor-frame.trio').read_text(encoding='utf-8')
    source=source.replace('http://10.0.2.2:8790/',f'http://127.0.0.1:{server.server_port}/')
    field=OUT/'review.trio'
    field.write_text(source,encoding='utf-8')
    process=None
    try:
        process=subprocess.Popen([str(ROOT/'Trio.exe'),str(field)],cwd=ROOT)
        (OUT/'review-session.json').write_text(json.dumps({'app_pid':process.pid,'port':server.server_port,
            'ffmpeg_sha256':ship.expected_sha256,'harbour_docked':False,
            'lifetime':'temporary; stops when this review window closes'},indent=2))
        process.wait()
    finally:
        server.shutdown();server.server_close()
        (OUT/'review-session.json').write_text(json.dumps({'app_pid':process.pid if process else None,
            'port':server.server_port,'status':'review closed; temporary adapter stopped','harbour_docked':False},indent=2))

if __name__=='__main__': main()
