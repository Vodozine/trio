"""Reproducible cut fixtures; Python standard library + FFmpeg, no downloads.

Decoded content is deterministic; encoded hashes are only stable on the same
FFmpeg/libx264 build. Generate into the fixed fixtures directory by default.
"""
import argparse
import hashlib
import json
import math
from pathlib import Path
import struct
import subprocess
import wave

RATE = 48000
FPS = 30
FRAMES = 120


def run(args):
    return subprocess.run(args, check=True, stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE).stdout


def write_wave(path, kind):
    with wave.open(str(path), "wb") as w:
        w.setparams((2, 2, RATE, 0, "NONE", "not compressed"))
        buf = bytearray()
        for i in range(RATE * 4):
            t = i / RATE
            v = 0.20 * math.sin(2 * math.pi * 440 * t) if kind == "dialogue" else 0
            if kind == "music":
                v = 0.16 * math.sin(2 * math.pi * 880 * t)
            elif RATE <= i < RATE + RATE // FPS:
                v += 0.55 * math.sin(2 * math.pi * 2400 * t)
            sample = round(v * 32767)
            buf += struct.pack("<hh", sample, sample)
        w.writeframes(buf)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, default=Path(__file__).parent / "fixtures")
    args = parser.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    for kind in ("dialogue", "music", "marker"):
        write_wave(args.out / (kind + ".wav"), kind)
    for name, color in (("a", "red"), ("b", "blue")):
        # The white flash occupies x16..79,y16..63 for exactly frame 30.
        vf = ("drawbox=x=16:y=16:w=64:h=48:color=white:t=fill:enable='eq(n,30)'"
              if name == "a" else "drawbox=x=256:y=128:w=48:h=36:color=cyan:t=fill")
        run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi",
             "-i", "color=c=" + color + ":s=320x180:r=30:d=4", "-i",
             str(args.out / "marker.wav"), "-vf", vf, "-map", "0:v:0", "-map", "1:a:0",
             "-frames:v", str(FRAMES), "-c:v", "libx264", "-threads", "1", "-crf", "12",
             "-pix_fmt", "yuv420p", "-color_primaries", "bt709", "-color_trc", "bt709",
             "-colorspace", "bt709", "-c:a", "aac", "-b:a", "192k", "-ar", "48000",
             "-ac", "2", "-map_metadata", "-1", "-fflags", "+bitexact", "-flags:v",
             "+bitexact", str(args.out / (name + ".mp4"))])
    (args.out / "marker.wav").unlink()
    names = ("a.mp4", "b.mp4", "dialogue.wav", "music.wav")
    manifest = {"schema": 1, "seconds": 4, "fps": "30/1", "frames": FRAMES,
                "audio_rate": RATE, "flash_frame": 30, "beep_sample": RATE,
                "beep_length_samples": RATE // FPS, "beep_hz": 2400,
                "dialogue_hz": 440, "music_hz": 880,
                "ffmpeg": run(["ffmpeg", "-version"]).decode().splitlines()[0],
                "sha256": {n: hashlib.sha256((args.out / n).read_bytes()).hexdigest() for n in names}}
    (args.out / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n")
    print("PASS generated four deterministic-content fixtures in " + str(args.out.resolve()))


if __name__ == "__main__":
    main()
