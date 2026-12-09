"""Generate tests/metal/tone.wav — the shared 48 kHz, 16-bit, stereo PCM test fixture.

Used by both the Windows tone field proof and the bare-metal AC'97 recording proof.
Left channel:  rising linear chirp 330 Hz -> 880 Hz (amp 18000, cosine phase)
Right channel: falling linear chirp 990 Hz -> 440 Hz (amp 14700, cosine phase)

Asymmetric stereo ensures L/R swaps, mono fold-down, channel duplication, dropped slices,
duplicated descriptors, and reordered buffers are all caught immediately.
The envelope ramps smoothly from 0.02 to 1.00 over 10 ms at both ends, keeping first and
last stereo frames strictly non-zero (>= 290) so exact-zero silence trimming never eats
boundary frames.
"""
import hashlib
import math
import struct
import sys
from pathlib import Path

SAMPLE_RATE = 48000
CHANNELS = 2
BITS_PER_SAMPLE = 16
FRAMES = 48000  # 1.000 s -> 96,000 16-bit samples -> 192,000 PCM bytes (>= 2 AC'97 BDL entries)
RAMP_FRAMES = 480  # 10 ms
MIN_ENV = 0.02

L_AMP = 18000.0
L_F0, L_F1 = 330.0, 880.0
R_AMP = 14700.0
R_F0, R_F1 = 990.0, 440.0


def build_wav_bytes() -> bytes:
    dur = FRAMES / float(SAMPLE_RATE)
    l_k = (L_F1 - L_F0) / dur
    r_k = (R_F1 - R_F0) / dur

    pcm = bytearray(FRAMES * CHANNELS * 2)
    for i in range(FRAMES):
        t = i / float(SAMPLE_RATE)
        if i < RAMP_FRAMES:
            env = MIN_ENV + (1.0 - MIN_ENV) * (i / float(RAMP_FRAMES))
        elif i >= FRAMES - RAMP_FRAMES:
            rem = (FRAMES - 1) - i
            env = MIN_ENV + (1.0 - MIN_ENV) * (rem / float(RAMP_FRAMES))
        else:
            env = 1.0

        phase_l = 2.0 * math.pi * (L_F0 * t + 0.5 * l_k * t * t)
        phase_r = 2.0 * math.pi * (R_F0 * t + 0.5 * r_k * t * t)
        s_l = int(round(L_AMP * env * math.cos(phase_l)))
        s_r = int(round(R_AMP * env * math.cos(phase_r)))
        s_l = max(-32768, min(32767, s_l))
        s_r = max(-32768, min(32767, s_r))
        struct.pack_into("<hh", pcm, i * 4, s_l, s_r)

    first_l, first_r = struct.unpack_from("<hh", pcm, 0)
    last_l, last_r = struct.unpack_from("<hh", pcm, (FRAMES - 1) * 4)
    assert abs(first_l) >= 200 and abs(first_r) >= 200, (first_l, first_r)
    assert abs(last_l) >= 200 and abs(last_r) >= 200, (last_l, last_r)

    data_bytes = len(pcm)
    byte_rate = SAMPLE_RATE * CHANNELS * (BITS_PER_SAMPLE // 8)
    block_align = CHANNELS * (BITS_PER_SAMPLE // 8)
    header = struct.pack(
        "<4sI4s4sIHHIIHH4sI",
        b"RIFF",
        36 + data_bytes,
        b"WAVE",
        b"fmt ",
        16,
        1,  # PCM
        CHANNELS,
        SAMPLE_RATE,
        byte_rate,
        block_align,
        BITS_PER_SAMPLE,
        b"data",
        data_bytes,
    )
    return header + bytes(pcm)


def main() -> int:
    out_path = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent / "tone.wav"
    wav = build_wav_bytes()
    out_path.write_bytes(wav)
    digest = hashlib.sha256(wav).hexdigest()
    first = struct.unpack_from("<hh", wav, 44)
    last = struct.unpack_from("<hh", wav, 44 + (FRAMES - 1) * 4)
    print(f"wrote {out_path}")
    print(f"format: {SAMPLE_RATE} Hz, {BITS_PER_SAMPLE}-bit, stereo PCM")
    print(f"frames: {FRAMES}  samples: {FRAMES * CHANNELS}  bytes: {len(wav)}")
    print(f"boundary frames: first={first} last={last}")
    print(f"sha256: {digest}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
