"""Local QEMU proof for bare-metal AC'97 sound out (docs/METAL-SOUND-HANDS.md).

Runs three bare-metal checks in local QEMU 11.1:
  1. Positive: tone.trio + shared tests/metal/tone.wav with -device AC97 and pinned
     48 kHz / 16-bit / stereo WAV capture -> checks COM1 witness AND runs the independent
     recording verifier (tests/metal/verify-tone.py) at default tolerance 0.
  2. Negative (no sound card): same ISO with no AC'97 device -> must report
     1 of 2 intentions held, "the machine does not offer sound out", and 0 of 96000 consumed.
  3. Negative (wrong WAV format in image): tone.trio built with a 44.1 kHz WAV -> must
     refuse [tone] ("never converted"), cascade [heard] ("[tone] is not held"), and consume 0.

Usage: python prove-sound.py
"""
import os
import socket
import struct
import subprocess
import sys
import time
from pathlib import Path

QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"
here = Path(__file__).resolve().parent
repo = here.parent
out = repo / "artifacts" / "metal"
out.mkdir(parents=True, exist_ok=True)

tone_field = repo / "tests" / "metal" / "tone.trio"
tone_wav = repo / "tests" / "metal" / "tone.wav"
verify_py = repo / "tests" / "metal" / "verify-tone.py"
iso = out / "trio-metal.iso"


def free_port() -> int:
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def build_image(extra_env=None):
    env = dict(os.environ)
    env.pop("TRIO_TONE_WAV", None)
    if extra_env:
        env.update(extra_env)
    subprocess.run(
        [sys.executable, str(here / "make-image.py"), str(tone_field)],
        cwd=here,
        env=env,
        check=True,
    )


def run_qemu(serial_path: Path, wav_path: Path = None, with_ac97: bool = True, timeout_s: float = 20.0) -> str:
    serial_path.unlink(missing_ok=True)
    if wav_path is not None:
        wav_path.unlink(missing_ok=True)

    mport = free_port()
    cmd = [
        QEMU,
        "-cpu", "max",
        "-cdrom", str(iso),
        "-m", "512",
        "-display", "none",
        "-serial", f"file:{serial_path}",
        "-qmp", f"tcp:127.0.0.1:{mport},server,nowait",
    ]
    if with_ac97:
        cmd += [
            "-audiodev",
            "none,id=a0,out.fixed-settings=on,out.frequency=48000,out.channels=2,out.format=s16,out.mixing-engine=on",
            "-device", "AC97,id=snd0,audiodev=a0",
        ]
    if wav_path is not None:
        cmd.append("-S")

    proc = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    text = ""
    mon = None
    try:
        if wav_path is not None:
            # Connect QMP before starting CPU, arm 48 kHz / 16-bit / stereo WAV capture, then cont.
            for _ in range(30):
                try:
                    mon = socket.create_connection(("127.0.0.1", mport), timeout=3)
                    break
                except OSError:
                    time.sleep(0.1)
            assert mon is not None, "could not connect to QEMU QMP"
            mon.settimeout(3)
            mon.recv(4096)
            mon.sendall(b'{"execute":"qmp_capabilities"}\n')
            mon.recv(4096)
            wav_fwd = str(wav_path).replace("\\", "/")
            mon.sendall(
                f'{{"execute":"human-monitor-command","arguments":{{"command-line":"wavcapture {wav_fwd} a0 48000 16 2"}}}}\n'.encode()
            )
            mon.recv(4096)
            mon.sendall(b'{"execute":"cont"}\n')
            mon.recv(4096)

        deadline = time.time() + timeout_s
        while time.time() < deadline:
            if serial_path.exists():
                text = serial_path.read_text(encoding="utf-8", errors="replace")
                if "consumed:" in text:
                    break
            if proc.poll() is not None:
                break
            time.sleep(0.05)

        time.sleep(0.3)
        try:
            if mon is None:
                mon = socket.create_connection(("127.0.0.1", mport), timeout=3)
                mon.settimeout(3)
                mon.recv(4096)
                mon.sendall(b'{"execute":"qmp_capabilities"}\n')
                mon.recv(4096)
            if wav_path is not None:
                mon.sendall(
                    b'{"execute":"human-monitor-command","arguments":{"command-line":"stopcapture 0"}}\n'
                )
                mon.recv(4096)
            mon.sendall(b'{"execute":"quit"}\n')
            mon.recv(4096)
            proc.wait(timeout=5)
        except (OSError, subprocess.TimeoutExpired):
            if proc.poll() is None:
                proc.terminate()
                proc.wait(timeout=3)
    finally:
        if mon is not None:
            mon.close()
        if proc.poll() is None:
            proc.kill()
            proc.wait()

    if serial_path.exists():
        text = serial_path.read_text(encoding="utf-8", errors="replace")
    return text


def main() -> int:
    assert tone_wav.exists(), f"missing fixture {tone_wav}; run tests/metal/make-tone.py first"
    failed = 0

    def check(label: str, cond: bool, detail: str):
        nonlocal failed
        if not cond:
            failed += 1
        print(f"{'pass' if cond else 'FAIL'}  {label}: {detail}")

    # 1. Positive run: AC'97 + pinned WAV recording
    print("=== 1. Building tone.trio with shared tone.wav ===")
    build_image()
    ser_ok = out / "sound-serial.txt"
    heard_wav = out / "heard.wav"
    txt_ok = run_qemu(ser_ok, wav_path=heard_wav, with_ac97=True)
    print(txt_ok.strip())

    check(
        "ac97 witness strip",
        "2 of 2 intentions held" in txt_ok
        and "of all the machine offers, this field uses sound out — nothing more" in txt_ok,
        "strip matched" if "2 of 2 intentions held" in txt_ok else txt_ok.strip(),
    )
    check(
        "ac97 consumed count",
        "consumed: 96000 samples of 96000" in txt_ok,
        next((l for l in txt_ok.splitlines() if "consumed:" in l), "missing consumed line"),
    )
    check(
        "recorded WAV non-empty",
        heard_wav.exists() and heard_wav.stat().st_size > 44,
        f"{heard_wav.stat().st_size if heard_wav.exists() else 0} bytes",
    )

    vr = subprocess.run(
        [sys.executable, str(verify_py), str(tone_wav), str(heard_wav), "--tolerance", "0"],
        capture_output=True,
        text=True,
    )
    vmsg = (vr.stdout + vr.stderr).strip()
    check("recording verifier (tol=0)", vr.returncode == 0, vmsg)

    # 2. Negative run: same ISO with NO AC'97 card
    print("\n=== 2. Negative run: no AC'97 card ===")
    ser_nocard = out / "sound-nocard-serial.txt"
    txt_nc = run_qemu(ser_nocard, wav_path=None, with_ac97=False)
    print(txt_nc.strip())
    check(
        "no-card refusal",
        "1 of 2 intentions held" in txt_nc
        and "the machine does not offer sound out" in txt_nc
        and "consumed: 0 samples of 96000" in txt_nc,
        txt_nc.strip().replace("\n", " | "),
    )

    # 3. Negative run: wrong-format (44.1 kHz) WAV embedded in image
    print("\n=== 3. Negative run: 44.1 kHz WAV embedded ===")
    bad_wav = out / "bad-44100.wav"
    pcm = b"\x00\x00" * 400
    bad_wav.write_bytes(
        struct.pack(
            "<4sI4s4sIHHIIHH4sI",
            b"RIFF", 36 + len(pcm), b"WAVE", b"fmt ", 16,
            1, 2, 44100, 176400, 4, 16, b"data", len(pcm),
        )
        + pcm
    )
    build_image({"TRIO_TONE_WAV": str(bad_wav)})
    ser_bad = out / "sound-badwav-serial.txt"
    txt_bad = run_qemu(ser_bad, wav_path=None, with_ac97=True)
    print(txt_bad.strip())
    check(
        "bad-wav refusal + cascade",
        "0 of 2 intentions held" in txt_bad
        and "never converted" in txt_bad
        and "[tone] is not held" in txt_bad
        and "consumed: 0 samples of 0" in txt_bad,
        txt_bad.strip().replace("\n", " | "),
    )

    # Restore clean tone.trio ISO in artifacts/metal/
    build_image()

    total = 6
    print(f"\n{total - failed} of {total} bare-metal sound proof checks pass")
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    raise SystemExit(main())
