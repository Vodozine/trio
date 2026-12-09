"""Standalone recording verifier for the tone field proof.

Compares a recorded WAV against the reference tests/metal/tone.wav under an a priori,
candidate-independent pass rule:
  1. Recording WAV header must be 48 kHz, 16-bit, stereo PCM (format 1).
  2. Leading and trailing silence (frames with max(|L|, |R|) <= tolerance) are allowed
     outside the tone, and trimmed to find [start, end].
  3. Active span length (end - start + 1) must equal the exact source frame count
     (no truncation, no dropped slices, no duplicated slices, no interior silence gaps).
  4. Every frame i in [0, N-1] must satisfy |rec_L[start+i] - src_L[i]| <= tolerance AND
     |rec_R[start+i] - src_R[i]| <= tolerance (independently per channel).

Default tolerance is 0 (exact bit-for-bit PCM match). Any non-zero tolerance must be
established by a separate calibration run before judging a candidate driver, never
derived from the candidate recording itself.

Run with --self-test to verify 12 positive and negative synthetic controls.
"""
import argparse
import struct
import sys
import tempfile
from pathlib import Path
from typing import List, Tuple

EXPECTED_RATE = 48000
EXPECTED_CHANNELS = 2
EXPECTED_BITS = 16


def parse_strict_wav(data: bytes) -> Tuple[List[Tuple[int, int]], str]:
    if len(data) < 12 or data[0:4] != b"RIFF" or data[8:12] != b"WAVE":
        return [], "not a RIFF/WAVE file"
    off = 12
    fmt = None
    pcm = None
    while off + 8 <= len(data):
        cid = data[off : off + 4]
        size = struct.unpack_from("<I", data, off + 4)[0]
        body_start = off + 8
        body_end = body_start + size
        if body_end > len(data):
            return [], f"truncated chunk {cid!r}"
        if cid == b"fmt ":
            if size < 16:
                return [], f"fmt chunk too short ({size} bytes)"
            fmt = struct.unpack_from("<HHIIHH", data, body_start)
        elif cid == b"data":
            pcm = data[body_start:body_end]
        off = body_end + (size & 1)
    if fmt is None:
        return [], "missing fmt chunk"
    if pcm is None:
        return [], "missing data chunk"
    audio_fmt, channels, rate, byte_rate, block_align, bits = fmt
    if audio_fmt != 1:
        return [], f"unsupported WAV format {audio_fmt} (expected PCM 1)"
    if rate != EXPECTED_RATE or bits != EXPECTED_BITS or channels != EXPECTED_CHANNELS:
        return [], f"wrong WAV format: {rate} Hz, {bits}-bit, {channels} ch (expected 48000 Hz, 16-bit, 2 ch)"
    if block_align != 4 or byte_rate != EXPECTED_RATE * 4:
        return [], f"inconsistent block_align={block_align} / byte_rate={byte_rate}"
    if len(pcm) == 0 or (len(pcm) % 4) != 0:
        return [], f"invalid PCM byte length {len(pcm)}"
    frames = list(struct.iter_unpack("<hh", pcm))
    return frames, ""


def pack_wav(frames: List[Tuple[int, int]], rate: int = EXPECTED_RATE, channels: int = EXPECTED_CHANNELS, bits: int = EXPECTED_BITS) -> bytes:
    pcm = bytearray()
    for l, r in frames:
        pcm += struct.pack("<hh", l, r)
    data_bytes = len(pcm)
    block_align = channels * (bits // 8)
    byte_rate = rate * block_align
    header = struct.pack(
        "<4sI4s4sIHHIIHH4sI",
        b"RIFF",
        36 + data_bytes,
        b"WAVE",
        b"fmt ",
        16,
        1,
        channels,
        rate,
        byte_rate,
        block_align,
        bits,
        b"data",
        data_bytes,
    )
    return header + bytes(pcm)


def verify_recording(src_bytes: bytes, rec_bytes: bytes, tolerance: int = 0) -> Tuple[bool, str]:
    if tolerance < 0 or tolerance > 100:
        return False, f"refusing unreasonable tolerance {tolerance} (must be 0..100)"
    src_frames, err = parse_strict_wav(src_bytes)
    if err:
        return False, f"invalid source WAV: {err}"
    rec_frames, err = parse_strict_wav(rec_bytes)
    if err:
        return False, f"invalid recording WAV: {err}"

    # Find first and last active frame above silence threshold.
    start = None
    for i, (l, r) in enumerate(rec_frames):
        if abs(l) > tolerance or abs(r) > tolerance:
            start = i
            break
    if start is None:
        return False, f"recording is silent ({len(rec_frames)} frames <= tolerance {tolerance})"

    end = start
    for i in range(len(rec_frames) - 1, start - 1, -1):
        l, r = rec_frames[i]
        if abs(l) > tolerance or abs(r) > tolerance:
            end = i
            break

    active_len = end - start + 1
    if active_len != len(src_frames):
        return (
            False,
            f"active span length mismatch: recorded {active_len} frames (start={start}, end={end}), expected {len(src_frames)} frames",
        )

    max_err_l = 0
    max_err_r = 0
    first_bad = None
    swap_exact = True
    for i, (sl, sr) in enumerate(src_frames):
        rl, rr = rec_frames[start + i]
        el = abs(rl - sl)
        er = abs(rr - sr)
        if el > max_err_l:
            max_err_l = el
        if er > max_err_r:
            max_err_r = er
        if (el > tolerance or er > tolerance) and first_bad is None:
            first_bad = (i, sl, sr, rl, rr, el, er)
        if abs(rl - sr) > tolerance or abs(rr - sl) > tolerance:
            swap_exact = False

    if first_bad is not None:
        i, sl, sr, rl, rr, el, er = first_bad
        hint = " (channels are swapped L<->R!)" if swap_exact else ""
        return (
            False,
            f"sample mismatch at frame {i}: src=({sl},{sr}) rec=({rl},{rr}) err=({el},{er}) > tol={tolerance}; "
            f"max_err=({max_err_l},{max_err_r}){hint}",
        )

    return (
        True,
        f"PASS: {len(src_frames)} frames ({len(src_frames)*2} samples) matched at offset {start} "
        f"(lead_silence={start}, trail_silence={len(rec_frames)-1-end}, max_err_L={max_err_l}, max_err_R={max_err_r}, tol={tolerance})",
    )


def run_self_test(src_path: Path, tolerance: int) -> int:
    src_bytes = src_path.read_bytes()
    src_frames, err = parse_strict_wav(src_bytes)
    if err:
        print(f"FAIL source invalid: {err}")
        return 1

    mid = len(src_frames) // 2
    silence_lead = [(0, 0)] * 12000
    silence_trail = [(0, 0)] * 14400

    corrupt_one = list(src_frames)
    l0, r0 = corrupt_one[mid]
    corrupt_one[mid] = (l0 + tolerance + 1 if l0 < 30000 else l0 - tolerance - 1, r0)

    cases = [
        ("exact-copy", src_bytes, True),
        ("padded-silence", pack_wav(silence_lead + src_frames + silence_trail), True),
        ("channel-swap", pack_wav([(r, l) for (l, r) in src_frames]), False),
        ("mono-folddown", pack_wav([((l + r) // 2, (l + r) // 2) for (l, r) in src_frames]), False),
        ("left-duplicated", pack_wav([(l, l) for (l, r) in src_frames]), False),
        ("dropped-slice-64", pack_wav(src_frames[:mid] + src_frames[mid + 64 :]), False),
        ("duplicated-slice-64", pack_wav(src_frames[:mid] + src_frames[mid : mid + 64] + src_frames[mid:]), False),
        ("interior-gap-32", pack_wav(src_frames[:mid] + [(0, 0)] * 32 + src_frames[mid:]), False),
        ("truncated-tail-100", pack_wav(src_frames[:-100]), False),
        ("single-sample-spike", pack_wav(corrupt_one), False),
        ("wrong-header-44100", pack_wav(src_frames, rate=44100), False),
        ("all-silence", pack_wav([(0, 0)] * len(src_frames)), False),
    ]

    failed = 0
    for name, rec_bytes, want_pass in cases:
        ok, msg = verify_recording(src_bytes, rec_bytes, tolerance=tolerance)
        matched = ok == want_pass
        if not matched:
            failed += 1
        tag = "pass" if matched else "FAIL"
        expect = "expect-PASS" if want_pass else "expect-FAIL"
        print(f"{tag}  [{name}] ({expect}): {msg}")

    print(f"{len(cases) - failed} of {len(cases)} verifier self-tests pass (tol={tolerance})")
    return 0 if failed == 0 else 1


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("source", nargs="?", default=str(Path(__file__).resolve().parent / "tone.wav"))
    ap.add_argument("recording", nargs="?")
    ap.add_argument("--tolerance", type=int, default=0, help="A priori max abs sample error (default 0)")
    ap.add_argument("--self-test", action="store_true", help="Run 12 positive and negative control tests")
    args = ap.parse_args()

    src_path = Path(args.source)
    if args.self_test:
        return run_self_test(src_path, args.tolerance)
    if not args.recording:
        ap.error("provide a recording WAV path, or use --self-test")
    ok, msg = verify_recording(src_path.read_bytes(), Path(args.recording).read_bytes(), tolerance=args.tolerance)
    print(msg)
    return 0 if ok else 2


if __name__ == "__main__":
    raise SystemExit(main())
