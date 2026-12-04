"""Independent decoded-output gate for exports created by CutTests.exe.

No product code is imported. Exit 0 PASS, 1 FAIL, 2 PENDING missing output.
Uses standard-library sample analysis, ffprobe and FFmpeg raw decoders.
"""
import argparse
from array import array
from fractions import Fraction
import json
import math
from pathlib import Path
import subprocess
import sys


def run(args):
    p = subprocess.run(args, stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=180)
    if p.returncode:
        raise AssertionError("command failed: " + repr(args) + "\n" + p.stderr.decode(errors="replace"))
    return p.stdout


def require(ok, message):
    if not ok:
        raise AssertionError(message)


def probe(path):
    return json.loads(run(["ffprobe", "-v", "error", "-count_frames", "-show_streams",
                           "-show_format", "-of", "json", str(path)]))


def decode_video(path):
    # Actual frame decoding, no relying on container duration or a thumbnail.
    raw = run(["ffmpeg", "-v", "error", "-i", str(path), "-map", "0:v:0", "-an",
               "-vf", "scale=320:180", "-fps_mode", "passthrough", "-pix_fmt", "rgb24",
               "-f", "rawvideo", "pipe:1"])
    size = 320 * 180 * 3
    require(len(raw) % size == 0, "decoded video has partial frame")
    return [raw[i:i + size] for i in range(0, len(raw), size)]


def decode_audio(path):
    raw = run(["ffmpeg", "-v", "error", "-i", str(path), "-map", "0:a:0", "-vn",
               "-ar", "48000", "-ac", "2", "-f", "f32le", "pipe:1"])
    samples = array("f")
    samples.frombytes(raw)
    if sys.byteorder != "little":
        samples.byteswap()
    return samples[0::2], samples[1::2]


def region(frame, x, y):
    result = [0., 0., 0.]
    for dy in range(-2, 3):
        for dx in range(-2, 3):
            at = ((y + dy) * 320 + x + dx) * 3
            for c in range(3):
                result[c] += frame[at + c] / 25
    return result


def red(rgb):
    return rgb[0] > 180 and rgb[1] < 65 and rgb[2] < 65


def white(rgb):
    return min(rgb) > 200


def purple(rgb):
    return 75 < rgb[0] < 180 and rgb[1] < 65 and 75 < rgb[2] < 180


def tone(samples, hz, start, count):
    require(start + count <= len(samples), "audio shorter than analysis window")
    re = im = 0.
    for j in range(count):
        phase = 2 * math.pi * hz * j / 48000
        re += samples[start + j] * math.cos(phase)
        im += samples[start + j] * math.sin(phase)
    return 2 * math.hypot(re, im) / count


def analyze(frames, left, right, mode, fps):
    expected_count = 60 if mode == "trim" else 90
    marker = 15 if mode == "trim" else 30
    require(len(frames) == expected_count, "decoded frame count: expected %d got %d" % (expected_count, len(frames)))
    flashes = [i for i, frame in enumerate(frames) if white(region(frame, 40, 36))]
    require(flashes == [marker], "white marker frames expected [%d], got %r" % (marker, flashes))
    measurements = {"flash_frames": flashes, "pixels": {}}
    for index in (0, marker - 1, marker + 1, expected_count - 1):
        rgb = region(frames[index], 40, 36)
        require(red(rgb), "red background/seek at frame %d: %r" % (index, rgb))
    if mode != "trim":
        for index in (44, 45, 52, 60, 67, 74, 75):
            center = region(frames[index], 160, 90)
            outside = region(frames[index], 20, 100)
            measurements["pixels"][str(index)] = {"center": center, "outside": outside}
            if mode == "fade":
                alpha = max(0, min((index - 45) / 15, (75 - index) / 15, 1))
                expected = (249 * (1 - alpha), 0, 249 * alpha)
                require(all(abs(a - b) < 22 for a, b in zip(center, expected)),
                        "linear video fade frame %d: expected %r got %r" % (index, expected, center))
            else:
                require((purple(center) if 45 <= index < 75 else red(center)),
                        "overlay boundary/order/opacity frame %d: %r" % (index, center))
            require(red(outside), "overlay scale/position contaminated outside at frame %d" % index)
    # Both channels must contain BOTH independent sources with declared gains.
    amplitudes = {}
    for channel, samples in (("left", left), ("right", right)):
        for hz, expected in ((440, .10), (880, .04)):
            if mode == "fade":
                expected *= .15  # mean gain across the 0.1..0.2s analysis window
            value = tone(samples, hz, 4800, 4800)
            amplitudes[channel + "_" + str(hz)] = value
            require(abs(value - expected) < expected * .25,
                    "%s %dHz: expected %.3f (+/-25%%), got %.6f" % (channel, hz, expected, value))
            if mode == "fade":
                end_value = tone(samples, hz, 134400, 4800)  # 2.8..2.9s in 3s export
                require(abs(end_value - expected) < expected * .25,
                        "%s %dHz fade-out amplitude %.6f expected %.6f" % (channel, hz, end_value, expected))
                amplitudes[channel + "_" + str(hz) + "_fade_out"] = end_value
        require(all(math.isfinite(v) and abs(v) <= 1.001 for v in samples), "invalid/clipped audio samples")
    measurements["tone_amplitudes"] = amplitudes
    # A 10ms window yields <=10ms detector quantization; gate allows ONE frame total.
    envelope = [(i / 48000., tone(left, 2400, i, 480))
                for i in range(0, len(left) - 479, 480)]
    active = [t for t, amp in envelope if amp > .05]
    require(bool(active), "missing audible 2400Hz synchronization marker")
    video_time = marker / float(fps)
    first = active[0]
    error = abs(first - video_time)
    require(error <= 1 / float(fps), "A/V marker error %.6fs exceeds one frame" % error)
    require(active[-1] - active[0] <= .05, "marker unexpectedly long/repeated (source audio may be duplicated)")
    # Linked video must not contribute embedded audio in addition to the audio clip.
    peak = max(amp for _, amp in envelope)
    require(.18 < peak < .36, "marker gain suggests duplicated video audio: %.6f" % peak)
    measurements.update(beep_onset_seconds=first, flash_seconds=video_time,
                        sync_error_seconds=error, sync_limit_seconds=1 / float(fps), marker_peak=peak)
    return measurements


def verify(path, mode):
    metadata = probe(path)
    videos = [s for s in metadata["streams"] if s["codec_type"] == "video"]
    audios = [s for s in metadata["streams"] if s["codec_type"] == "audio"]
    require(len(videos) == 1 and len(audios) == 1, "expected exactly one video and one audio stream")
    v, a = videos[0], audios[0]
    fps = Fraction(30000, 1001) if mode == "rational" else Fraction(30, 1)
    count = 60 if mode == "trim" else 90
    require((v["width"], v["height"]) == (1920, 1080), "not 1920x1080")
    require(v["codec_name"] == "h264" and v["pix_fmt"] == "yuv420p", "not H.264 yuv420p")
    require(Fraction(v["avg_frame_rate"]) == fps, "wrong rational frame rate")
    require(int(v["nb_read_frames"]) == count, "ffprobe decoded frame count differs")
    require(a["codec_name"] == "aac" and a["sample_rate"] == "48000" and a["channels"] == 2,
            "audio must be AAC 48kHz stereo")
    for key in ("color_space", "color_transfer", "color_primaries"):
        require(v.get(key) == "bt709", "missing/wrong SDR Rec.709 declaration " + key)
    frames = decode_video(path)
    left, right = decode_audio(path)
    measurements = analyze(frames, left, right, mode, fps)
    measurements.update(path=str(path.resolve()), mode=mode, decoded_frames=len(frames),
                        decoded_audio_samples=len(left), fps=str(fps), streams=metadata["streams"])
    print("PASS independent decoded export %s: %d frames, fps=%s, marker error=%.6fs (limit %.6fs), 440Hz=%.6f, 880Hz=%.6f" %
          (mode, len(frames), fps, measurements["sync_error_seconds"], measurements["sync_limit_seconds"],
           measurements["tone_amplitudes"]["left_440"], measurements["tone_amplitudes"]["left_880"]))
    return measurements


def self_test(fixtures):
    a, b = decode_video(fixtures / "a.mp4"), decode_video(fixtures / "b.mp4")
    require(len(a) == len(b) == 120, "fixture frame count")
    require([i for i, f in enumerate(a) if white(region(f, 40, 36))] == [30], "fixture flash")
    dl, dr = decode_audio(fixtures / "dialogue.wav")
    ml, mr = decode_audio(fixtures / "music.wav")
    require(abs(tone(dl, 440, 4800, 4800) - .20) < .001, "dialogue reference amplitude")
    require(abs(tone(ml, 880, 4800, 4800) - .16) < .001, "music reference amplitude")
    # Synthetic oracle positive, then independent mutations; no product is certified here.
    frames = list(a[:90])
    mixed = bytearray(frames[45])
    for y in range(45, 135):
        for x in range(80, 240):
            at = (y * 320 + x) * 3
            mixed[at:at + 3] = bytes((128, 0, 128))
    for i in range(45, 75):
        frames[i] = bytes(mixed)
    left = array("f", (d * .5 + m * .25 for d, m in zip(dl[:144000], ml[:144000])))
    analyze(frames, left, left, "composite", Fraction(30))
    mutations = [("absent overlay", list(a[:90]), left),
                 ("missing music", frames, array("f", (d * .5 for d in dl[:144000]))),
                 ("shifted audio", frames, array("f", [0.] * 4800) + left[:-4800]),
                 ("wrong frame count", frames[:-1], left)]
    for name, vf, af in mutations:
        try:
            analyze(vf, af, af, "composite", Fraction(30))
        except AssertionError:
            print("PASS oracle rejects " + name)
        else:
            raise AssertionError("oracle accepted mutation: " + name)
    print("PASS fixture content and oracle self-test (NOT a product export pass)")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("path", type=Path, nargs="?")
    parser.add_argument("--mode", choices=("composite", "trim", "rational", "fade"), default="composite")
    parser.add_argument("--self-test", action="store_true")
    parser.add_argument("--json", type=Path)
    args = parser.parse_args()
    try:
        if args.self_test:
            self_test(Path(__file__).parent / "fixtures")
        elif args.path is None or not args.path.exists():
            print("PENDING export not available: " + str(args.path))
            return 2
        else:
            result = verify(args.path, args.mode)
            if args.json:
                args.json.write_text(json.dumps(result, indent=2) + "\n")
        return 0
    except (AssertionError, subprocess.TimeoutExpired, OSError, ValueError) as e:
        print("FAIL " + str(e), file=sys.stderr)
        return 1


if __name__ == "__main__":
    sys.exit(main())
