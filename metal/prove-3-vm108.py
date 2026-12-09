"""Stage 3 proof on live Proxmox VM 108: https:// inside TLS 1.3 with zero operating system.
Stops VM 108, sets cpu=host (so RDRAND reaches the guest) and the Stage 3 ISO, cold-starts it,
reads COM1 through Proxmox's termproxy, and types with Proxmox's sendkey (real PS/2 keys).
Checks: boot https://example.com, https://en.wikipedia.org/, https://mbl.is/ (crosses or closes
by name), plain http://info.cern.ch still crosses, (Stage 3b) island.is and landsbankinn.is
over RSA chains, and (Stage 3c) https://visir.is/ via TLS 1.2 fallback. VM 108 is stopped at
the end, whatever happens.
Usage (from the trio repo root): python ../trio-browser/metal/prove-3-vm108.py"""
import ssl, sys, threading, time, urllib.parse
from pathlib import Path

sys.path.insert(0, r"C:\Users\canna\Documents\trio\artifacts")
from pve_write import call, c, H  # noqa: E402
from websockets.sync.client import connect  # noqa: E402

VM = "/nodes/pve/qemu/108"
iso = Path(__file__).resolve().parent.parent / "artifacts" / "metal" / "trio-metal.iso"
out = iso.parent / "browser-stage3-vm108-serial.txt"
KEYS = {".": "dot", "/": "slash", ":": "shift-semicolon", "-": "minus"}
got = bytearray()
stop = threading.Event()


def text():
    return got.decode("utf-8", errors="replace")


def wait_for(needle, seconds=30, since=0):
    end = time.time() + seconds
    while time.time() < end:
        if needle in text()[since:]:
            return True
        time.sleep(0.3)
    return False


def line_for(prefix, since=0):
    for line in reversed(text()[since:].splitlines()):
        if line.startswith(prefix):
            return line
    return ""


def key(k, times=1):
    for _ in range(times):
        call("PUT", VM + "/sendkey", data={"key": k})


def go(address):
    key("ctrl-l")
    key("backspace", 60)
    for ch in address:
        key(KEYS.get(ch, ch))
    key("ret")


checks = []
def check(name, ok):
    checks.append((name, ok))
    print(("PASS " if ok else "FAIL ") + name, flush=True)


before = call("GET", VM + "/config")
print("BEFORE: cpu =", before.get("cpu"), "| ide2 =", before.get("ide2"),
      "| status =", call("GET", VM + "/status/current")["status"])

with open(iso, "rb") as f:
    print("UPLOAD:", call("POST", "/nodes/pve/storage/local/upload", data={"content": "iso"},
                          files={"filename": ("trio-metal-browser-stage3.iso", f, "application/octet-stream")}))
time.sleep(3)

if call("GET", VM + "/status/current")["status"] != "stopped":
    call("POST", VM + "/status/stop")
    for _ in range(30):
        time.sleep(1)
        if call("GET", VM + "/status/current")["status"] == "stopped":
            break
call("PUT", VM + "/config", data={"cpu": "host", "ide2": "local:iso/trio-metal-browser-stage3.iso,media=cdrom"})
cfg = call("GET", VM + "/config")
print("AFTER CONFIG: cpu =", cfg.get("cpu"), "| ide2 =", cfg.get("ide2"), "| net0 =", cfg.get("net0"))
call("POST", VM + "/status/start")
time.sleep(2)

try:
    tp = call("POST", VM + "/termproxy", data={"serial": "serial0"})
    url = "wss://%s:%d/api2/json/nodes/pve/qemu/108/vncwebsocket?port=%s&vncticket=%s" % (
        c["host"], c["port"], tp["port"], urllib.parse.quote(tp["ticket"], safe=""))
    ctx = ssl.create_default_context()
    ctx.check_hostname = False
    ctx.verify_mode = ssl.CERT_NONE
    ws = connect(url, ssl=ctx, additional_headers=H, subprotocols=["binary"], open_timeout=10)
    ws.send(("%s:%s\n" % (tp["user"], tp["ticket"])).encode())
    ws.recv(timeout=5)

    def reader():
        while not stop.is_set():
            try:
                m = ws.recv(timeout=1)
            except TimeoutError:
                continue
            except Exception:
                break
            got.extend(m if isinstance(m, bytes) else m.encode())

    threading.Thread(target=reader, daemon=True).start()
    call("POST", VM + "/status/reset")  # same QEMU process (cpu=host kept), from the very start

    check("VM 108: e1000 link up", wait_for("wire: Intel e1000 bc:24:11:1e:63:0e link up", 30))
    check("VM 108: LAN lease", wait_for("wire: lease 192.168.", 40))
    check("VM 108: 6 of 6 intentions held", "6 of 6 intentions held" in text())

    ok = wait_for("nav[boot 1/1]: https://example.com -> HTTP 200", 60)
    check("VM 108: boot https://example.com crosses in TLS 1.3 (HTTP 200)", ok)
    if not ok:
        print("   boot line:", line_for("nav[boot"))
    check("VM 108: example.com body read through TLS", wait_for("documentation examples", 5))

    pos = len(text())
    go("https://en.wikipedia.org/")
    ok = wait_for("nav[go 2/2]: https://en.wikipedia.org/", 60, pos)
    time.sleep(1)
    wl = line_for("nav[go 2/2]", pos)
    print("   wikipedia:", wl)
    check("VM 108: https://en.wikipedia.org/ crosses (HTTP 200)", ok and "-> HTTP 200" in wl)

    pos = len(text())
    go("https://mbl.is/")
    wait_for("nav[go 3/3]: https://mbl.is/", 60, pos)
    time.sleep(1)
    ml = line_for("nav[go 3/3]", pos)
    print("   mbl.is:", ml)
    check("VM 108: https://mbl.is/ crosses or closes by name (never silent)", "-> HTTP " in ml or "border closed [" in ml)

    pos = len(text())
    go("info.cern.ch")
    check("VM 108: plain http://info.cern.ch still crosses", wait_for("nav[go 4/4]: http://info.cern.ch -> HTTP 200", 40, pos))

    # Stage 3b: chains that are RSA end to end (still TLS 1.3).
    for n, site in ((5, "https://island.is/"), (6, "https://landsbankinn.is/")):
        pos = len(text())
        go(site)
        wait_for(f"nav[go {n}/{n}]: ", 90, pos)
        time.sleep(1)
        rl = line_for(f"nav[go {n}/{n}]", pos)
        print(f"   {site}:", rl[:180])
        check(f"VM 108: {site} crosses over an RSA chain in TLS 1.3 (Stage 3b)", "-> HTTP 200" in rl and "| TLS 1.2" not in rl)

    # Stage 3c: TLS 1.2 fallback (visir.is has no TLS 1.3).
    pos = len(text())
    go("https://visir.is/")
    wait_for("nav[go 7/7]: ", 90, pos)
    time.sleep(1)
    vl = line_for("nav[go 7/7]", pos)
    print("   https://visir.is/:", vl[:200])
    check(
        "VM 108: https://visir.is/ crosses HTTP 200 via TLS 1.2 fallback (Stage 3c)",
        "-> HTTP 200" in vl and "www.visir.is" in vl and "| TLS 1.2" in vl,
    )
finally:
    stop.set()
    call("POST", VM + "/status/stop")
    time.sleep(3)
    st = call("GET", VM + "/status/current")
    print("VM108_AFTER:", st["status"], "| cpu =", call("GET", VM + "/config").get("cpu"))
    out.write_text(text(), encoding="utf-8")

print("\n===== VM 108 serial (nav lines) =====")
print("\n".join(l for l in text().splitlines() if l.startswith(("wire:", "nav[", "trio-metal:"))))
bad = sum(1 for _, ok in checks if not ok)
print(f"\nSTAGE3_VM108: {len(checks) - bad} passed, {bad} failed")
sys.exit(1 if bad else 0)
