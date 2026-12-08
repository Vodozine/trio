"""AC'97 smoke check on live Proxmox VM 108 (strip + serial consumed witness ONLY).

Not a listening or audio-fidelity test (Proxmox VNC carries no audio); local QEMU
bit-for-bit verification lives in metal/prove-sound.py.

Uploads artifacts/metal/trio-metal.iso as trio-metal-tone.iso, configures VM 108 with
ide2=local:iso/trio-metal-tone.iso,media=cdrom and audio0=device=AC97,driver=none
(preserving prior config values in output), boots VM 108, captures COM1 via termproxy,
verifies held strip + consumed: 96000 samples of 96000 + ac97 completion registers,
and stops VM 108 cleanly afterward.
"""
import ssl
import sys
import threading
import time
import urllib.parse
from pathlib import Path

sys.path.insert(0, r"C:\Users\canna\Documents\trio\artifacts")
from pve_write import call, c, H  # noqa: E402
from websockets.sync.client import connect  # noqa: E402

VM = "/nodes/pve/qemu/108"
root = Path(__file__).resolve().parent.parent
out = root / "artifacts" / "metal"
iso = out / "trio-metal.iso"
serial_out = out / "sound-vm108-serial.txt"

checks = []


def check(name: str, ok: bool, detail: str = ""):
    checks.append((name, ok))
    suffix = f"  ({detail})" if detail else ""
    print(("PASS " if ok else "FAIL ") + name + suffix, flush=True)


def stop_vm():
    if call("GET", VM + "/status/current")["status"] != "stopped":
        call("POST", VM + "/status/stop")
    for _ in range(20):
        st = call("GET", VM + "/status/current")
        if st["status"] == "stopped":
            return st
        time.sleep(0.5)
    return call("GET", VM + "/status/current")


def run_boot(ssl_ctx) -> str:
    stop_vm()
    call("POST", VM + "/status/start")
    time.sleep(1.2)
    got = bytearray()
    stop_evt = threading.Event()

    tp = call("POST", VM + "/termproxy", data={"serial": "serial0"})
    turl = "wss://%s:%d/api2/json/nodes/pve/qemu/108/vncwebsocket?port=%s&vncticket=%s" % (
        c["host"],
        c["port"],
        tp["port"],
        urllib.parse.quote(tp["ticket"], safe=""),
    )
    tws = connect(turl, ssl=ssl_ctx, additional_headers=H, subprotocols=["binary"], open_timeout=10)
    try:
        tws.send(("%s:%s\n" % (tp["user"], tp["ticket"])).encode())
        tws.recv(timeout=5)

        def reader():
            while not stop_evt.is_set():
                try:
                    m = tws.recv(timeout=1)
                except TimeoutError:
                    continue
                except Exception:
                    break
                got.extend(m if isinstance(m, bytes) else m.encode())

        threading.Thread(target=reader, daemon=True).start()
        end = time.time() + 5.0
        while time.time() < end:
            if b"ac97:" in got:
                break
            time.sleep(0.2)
        if b"ac97:" not in got:
            got.clear()
            call("POST", VM + "/status/reset")
            end = time.time() + 20.0
            while time.time() < end:
                if b"ac97:" in got:
                    break
                time.sleep(0.2)
        time.sleep(0.5)
    finally:
        stop_evt.set()
        try:
            tws.close()
        except Exception:
            pass
        st = stop_vm()
        print(f"VM 108 AFTER: {st['status']}", flush=True)
    return got.decode("utf-8", errors="replace")


def main() -> int:
    assert iso.exists(), f"missing {iso}; run python metal/make-image.py tests/metal/tone.trio first"

    stop_vm()
    prior = call("GET", VM + "/config")
    print("PRIOR IDE2:", prior.get("ide2"), "| PRIOR AUDIO0:", prior.get("audio0"), flush=True)

    print("Uploading tone ISO to Proxmox local storage...", flush=True)
    with open(iso, "rb") as f:
        up = call(
            "POST",
            "/nodes/pve/storage/local/upload",
            data={"content": "iso"},
            files={"filename": ("trio-metal-tone.iso", f, "application/octet-stream")},
        )
    print("UPLOAD:", up, flush=True)
    time.sleep(1.5)

    call(
        "PUT",
        VM + "/config",
        data={
            "ide2": "local:iso/trio-metal-tone.iso,media=cdrom",
            "audio0": "device=AC97,driver=none",
        },
    )
    cfg = call("GET", VM + "/config")
    print("ACTIVE IDE2:", cfg.get("ide2"), "| ACTIVE AUDIO0:", cfg.get("audio0"), flush=True)

    ssl_ctx = ssl.create_default_context()
    ssl_ctx.check_hostname = False
    ssl_ctx.verify_mode = ssl.CERT_NONE

    txt = ""
    try:
        txt = run_boot(ssl_ctx)
        serial_out.write_text(txt, encoding="utf-8")
    finally:
        stop_vm()

    check(
        "VM 108 smoke: 2 of 2 intentions held (sound out — nothing more)",
        "2 of 2 intentions held" in txt
        and "of all the machine offers, this field uses sound out — nothing more" in txt,
    )
    check(
        "VM 108 smoke: consumed 96000 samples of 96000",
        "consumed: 96000 samples of 96000" in txt,
        next((l.strip() for l in txt.splitlines() if "consumed:" in l), "missing"),
    )
    check(
        "VM 108 smoke: AC'97 completion registers (civ=1 lvi=1 picb=0)",
        "civ=1 lvi=1 picb=0" in txt,
        next((l.strip() for l in txt.splitlines() if "ac97:" in l), "missing"),
    )
    check("VM 108 smoke: stopped cleanly afterward", call("GET", VM + "/status/current")["status"] == "stopped")

    print("\n===== VM 108 SMOKE SERIAL (not a listening test) =====\n" + txt.strip())
    bad = sum(1 for _, ok in checks if not ok)
    print(f"\nSOUND_VM108_SMOKE: {len(checks) - bad} passed, {bad} failed")
    return 0 if bad == 0 else 1


if __name__ == "__main__":
    raise SystemExit(main())
