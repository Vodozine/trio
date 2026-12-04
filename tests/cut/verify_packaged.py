"""Independent decode of unchanged packaged cut-layers field export."""
from fractions import Fraction
import hashlib
import json
from pathlib import Path
import sys
from datetime import datetime, timezone
from verify_export import probe, decode_video, decode_audio, require, region, red, white, tone


def main():
    path, package, evidence = map(Path, sys.argv[1:4])
    report = {"utc": datetime.now(timezone.utc).isoformat(), "export": str(path.resolve()),
              "package": str(package.resolve()), "field": "fields/cut-layers.trio"}
    try:
        meta = probe(path)
        v = next(s for s in meta["streams"] if s["codec_type"] == "video")
        a = next(s for s in meta["streams"] if s["codec_type"] == "audio")
        require((v["width"], v["height"], v["codec_name"], v["pix_fmt"]) == (1920, 1080, "h264", "yuv420p"), "video format")
        require(Fraction(v["avg_frame_rate"]) == 30 and int(v["nb_read_frames"]) == 120, "fps/frame count")
        require(all(v.get(k) == "bt709" for k in ("color_space", "color_transfer", "color_primaries")), "Rec709")
        require(a["codec_name"] == "aac" and a["sample_rate"] == "48000" and a["channels"] == 2, "audio format")
        frames = decode_video(path)
        require(len(frames) == 120, "decoded count")
        flashes = [i for i, f in enumerate(frames) if white(region(f, 40, 36))]
        require(flashes == [30], "packaged flash frame")
        pixels = {}
        for i in (29, 30, 40, 60, 89, 90):
            center, outside = region(frames[i], 240, 50), region(frames[i], 20, 110)
            alpha = .85 * max(0, min((i - 30) / 10, (90 - i) / 10, 1))
            expected = (249 * (1 - alpha), 0, 249 * alpha)
            require(all(abs(x - y) < 24 for x, y in zip(center, expected)), "position/scale/opacity/fade at frame " + str(i))
            require(red(outside), "outside overlay must remain red")
            pixels[str(i)] = {"inside": center, "outside": outside}
        def title_pixels(frame):
            return sum(1 for y in range(80, 101) for x in range(50, 270)
                       if min(frame[(y * 320 + x) * 3:(y * 320 + x) * 3 + 3]) > 180)
        title_on, title_off = title_pixels(frames[20]), title_pixels(frames[70])
        require(title_on > 20 and title_off == 0, "title appearance/removal")
        left, right = decode_audio(path)
        amplitudes = {}
        for label, samples in (("left", left), ("right", right)):
            for hz, expected in ((440, .2), (880, .056)):
                value = tone(samples, hz, 72000, 4800)
                require(abs(value - expected) < expected * .25, "mixed track amplitude " + label + str(hz))
                amplitudes[label + str(hz)] = value
        envelope = [(i / 48000, tone(left, 2400, i, 480)) for i in range(0, len(left) - 479, 480)]
        active = [t for t, amplitude in envelope if amplitude > .10]
        require(bool(active) and abs(active[0] - 1) <= 1 / 30 and active[-1] - active[0] <= .05, "marker sync/extra embedded audio")
        require(.4 < max(value for _, value in envelope) < .7, "marker amplitude / unwanted embedded audio")
        report.update(state="pass", frames=len(frames), flash_frames=flashes, beep_onset=active[0],
                      sync_error_seconds=abs(active[0] - 1), sync_limit_seconds=1 / 30,
                      pixels=pixels, tone_amplitudes=amplitudes, title_on_pixels=title_on,
                      title_off_pixels=title_off, streams=meta["streams"],
                      executable_sha256=hashlib.sha256((package / "Trio.exe").read_bytes()).hexdigest(),
                      field_sha256=hashlib.sha256((package / "fields/cut-layers.trio").read_bytes()).hexdigest())
        print("PASS independent packaged export:120 frames, layered transforms/title/mixed tracks, sync error=%.6fs" % report["sync_error_seconds"])
        code = 0
    except Exception as e:
        report.update(state="fail", error=str(e)); print("FAIL " + str(e)); code = 1
    evidence.parent.mkdir(parents=True, exist_ok=True)
    evidence.write_text(json.dumps(report, indent=2) + "\n")
    return code


if __name__ == "__main__":
    sys.exit(main())
