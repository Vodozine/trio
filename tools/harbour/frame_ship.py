"""Explicitly started development FFmpeg ship. No install, docking, discovery or autostart.

The caller supplies the exact executable hash and an allowlist of clip aliases.
Only frame pixels cross the HTTP border; Mother never receives executable code.
"""
import argparse
import hashlib
import http.server
import json
import re
import subprocess
import threading
import time
import urllib.parse
import zlib
from pathlib import Path

MAX_BYTES = 54 + 320 * 240 * 3


def sha256(path):
    with open(path, 'rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()


class ShipError(Exception):
    def __init__(self, status, reason):
        self.status, self.reason = status, reason
        super().__init__(reason)


class FrameShip:
    def __init__(self, ffmpeg, expected_sha256, clips, audit=None):
        self.ffmpeg = Path(ffmpeg).resolve(strict=True)
        self.expected_sha256 = expected_sha256.lower()
        if not re.fullmatch(r'[a-f0-9]{64}', self.expected_sha256):
            raise ValueError('An exact FFmpeg SHA-256 is required')
        if sha256(self.ffmpeg) != self.expected_sha256:
            raise ValueError('FFmpeg cargo hash does not match')
        self.clips = {}
        for alias, path in clips.items():
            if not re.fullmatch(r'[A-Za-z0-9_-]+', alias):
                raise ValueError('Clip aliases use letters, digits, underscore and hyphen')
            path = Path(path).resolve(strict=True)
            self.clips[alias] = (path, sha256(path))
        if not self.clips:
            raise ValueError('At least one explicitly named clip is required')
        self.version = subprocess.run([str(self.ffmpeg), '-version'], capture_output=True, text=True, check=True, timeout=10).stdout.splitlines()[0]
        self.audit = Path(audit) if audit else None
        self.events = []
        self.lock = threading.Lock()

    def note(self, event):
        event = {'observed_at': time.strftime('%Y-%m-%dT%H:%M:%SZ', time.gmtime()), **event}
        self.events.append(event)
        if self.audit:
            with self.audit.open('a', encoding='utf-8') as out:
                out.write(json.dumps(event) + '\n')

    def frame(self, alias, at_ms):
        if alias not in self.clips:
            raise ShipError(404, 'clip is not in this ship\'s explicit allowlist')
        if not isinstance(at_ms, int) or not 0 <= at_ms <= 86_400_000:
            raise ShipError(400, 'at_ms must be a whole millisecond from 0 through 86400000')
        with self.lock:
            path, media_hash = self.clips[alias]
            if sha256(self.ffmpeg) != self.expected_sha256:
                raise ShipError(409, 'FFmpeg cargo hash changed; no decoder started')
            if sha256(path) != media_hash:
                raise ShipError(409, 'clip bytes changed; configure the clip again')
            args = [str(self.ffmpeg), '-nostdin', '-hide_banner', '-loglevel', 'error',
                    '-threads', '1', '-filter_threads', '1', '-protocol_whitelist', 'file,pipe',
                    '-ss', f'{at_ms / 1000:.3f}', '-i', str(path), '-an', '-sn', '-dn',
                    '-frames:v', '1', '-vf', 'scale=320:180:force_original_aspect_ratio=decrease',
                    '-c:v', 'bmp', '-pix_fmt', 'bgr24', '-f', 'image2pipe', 'pipe:1']
            started = time.monotonic()
            try:
                result = subprocess.run(args, capture_output=True, timeout=15)
            except subprocess.TimeoutExpired as error:
                self.note({'clip': alias, 'at_ms': at_ms, 'status': 'decode-timeout'})
                raise ShipError(504, 'decoder exceeded 15-second frame budget') from error
            body = result.stdout
            if result.returncode or not body or len(body) > MAX_BYTES or body[:2] != b'BM':
                self.note({'clip': alias, 'at_ms': at_ms, 'status': 'no-frame', 'decoder_exit': result.returncode})
                raise ShipError(422, 'decoder returned no supported frame at that time')
            event = {'clip': alias, 'at_ms': at_ms, 'status': 'delivered',
                     'ffmpeg_sha256': self.expected_sha256, 'clip_sha256': media_hash,
                     'frame_sha256': hashlib.sha256(body).hexdigest(),
                     'frame_crc32': f'0x{zlib.crc32(body):08X}', 'bytes': len(body),
                     'decode_ms': round((time.monotonic() - started) * 1000)}
            self.note(event)
            return body

    def brace(self):
        # Only observed facts; deliberately no fabricated keeper or harbour membership.
        return '\n'.join([
            'field: ffmpeg-frame-ship', '',
            'there: beside Mother, on a machine of its own',
            'that: a host process, explicitly started for frame delivery',
            'result: [berth]', '',
            'there: the border, at [berth]',
            'that: a plain HTTP frame gangway',
            'result: [gangway]', '',
            'there: outside, named by a field',
            'that: an allowlisted local video file and a time in milliseconds',
            'result: [load]', '',
            'there: the hold of the ship, at [berth]',
            f'that: {self.version}, SHA-256 {self.expected_sha256}',
            'result: [cargo]', '',
            'there: across [gangway], toward Mother',
            'that: one uncompressed 24-bit BMP frame, within 320 by 180 pixels, out of [load]',
            'result: [delivery]', '',
        ])


def make_server(ship, address=('127.0.0.1', 8790)):
    class Handler(http.server.BaseHTTPRequestHandler):
        protocol_version = 'HTTP/1.1'

        def respond(self, status, kind, body):
            self.send_response(status)
            self.send_header('Content-Type', kind)
            self.send_header('Content-Length', str(len(body)))
            self.send_header('Cache-Control', 'no-store')
            self.send_header('Connection', 'close')
            self.end_headers()
            self.close_connection = True
            try:
                self.wfile.write(body)
            except (BrokenPipeError, ConnectionResetError):
                pass

        def do_GET(self):
            try:
                u = urllib.parse.urlsplit(self.path)
                if u.path == '/brace' and not u.query:
                    self.respond(200, 'text/plain; charset=utf-8', ship.brace().encode())
                    return
                if u.path != '/frame':
                    raise ShipError(404, 'this ship serves only /frame and /brace')
                params = urllib.parse.parse_qs(u.query, strict_parsing=True, keep_blank_values=True)
                if set(params) != {'clip', 'at_ms'} or any(len(v) != 1 for v in params.values()):
                    raise ShipError(400, 'frame needs exactly one clip alias and at_ms')
                raw_ms = params['at_ms'][0]
                if not re.fullmatch(r'[0-9]{1,8}', raw_ms):
                    raise ShipError(400, 'at_ms must be a whole millisecond')
                self.respond(200, 'image/bmp', ship.frame(params['clip'][0], int(raw_ms)))
            except ShipError as error:
                self.respond(error.status, 'text/plain; charset=utf-8', error.reason.encode())
            except ValueError:
                self.respond(400, 'text/plain', b'invalid frame query')
            except OSError:
                self.respond(503, 'text/plain', b'configured cargo or clip unavailable')

        def log_message(self, *args):
            pass

    return http.server.ThreadingHTTPServer(address, Handler)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--ffmpeg', required=True)
    parser.add_argument('--sha256', required=True, help='exact executable hash, verified before decoding')
    parser.add_argument('--clip', action='append', required=True, help='explicit alias=local-file')
    parser.add_argument('--bind', default='127.0.0.1')
    parser.add_argument('--port', type=int, default=8790)
    parser.add_argument('--audit', type=Path)
    args = parser.parse_args()
    clips = {}
    for item in args.clip:
        alias, path = item.split('=', 1)
        if alias in clips:
            parser.error('duplicate clip alias')
        clips[alias] = path
    ship = FrameShip(args.ffmpeg, args.sha256, clips, args.audit)
    with make_server(ship, (args.bind, args.port)) as server:
        print(json.dumps({'status': 'explicit development ship running; not docked',
                          'port': server.server_port, 'ffmpeg_sha256': ship.expected_sha256,
                          'clips': list(clips)}), flush=True)
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            pass


if __name__ == '__main__':
    main()
