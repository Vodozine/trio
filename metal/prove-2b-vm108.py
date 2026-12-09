"""Stage 2B proof on live Proxmox VM 108. Uploads the built ISO as trio-metal-browser-stage2b.iso,
boots VM 108, reads its COM1 witness through Proxmox's termproxy, and types into it with
Proxmox's sendkey (real PS/2 keys): http://example.com and http://neverssl.com through the
LAN router's DNS, a followed link and Alt+Left back, then the router's own page on the LAN.
VM 108 is stopped at the end, whatever happens.
Usage (from the trio repo root): python ../trio-browser/metal/prove-2b-vm108.py"""
import ssl, sys, threading, time, urllib.parse
from pathlib import Path

sys.path.insert(0, r"C:\Users\canna\Documents\trio\artifacts")
from pve_write import call, c, H  # noqa: E402
from websockets.sync.client import connect  # noqa: E402

VM = "/nodes/pve/qemu/108"
iso = Path(__file__).resolve().parent.parent / "artifacts" / "metal" / "trio-metal.iso"
out = iso.parent / "browser-stage2b-vm108-serial.txt"
KEYS = {".": "dot", "/": "slash", ":": "shift-semicolon", "-": "minus"}
got = bytearray()
stop = threading.Event()


def text():
    return got.decode("utf-8", errors="replace")


def wait_for(needle, seconds=30):
    end = time.time() + seconds
    while time.time() < end:
        if needle in text():
            return True
        time.sleep(0.3)
    return False


def key(k, times=1):
    for _ in range(times):
        call("PUT", VM + "/sendkey", data={"key": k})


def type_(s):
    for ch in s:
        key(KEYS.get(ch, ch))


def go(address):
    key("ctrl-l")
    key("backspace", 40)
    type_(address)
    key("ret")


with open(iso, "rb") as f:
    print("UPLOAD:", call("POST", "/nodes/pve/storage/local/upload", data={"content": "iso"},
                          files={"filename": ("trio-metal-browser-stage2b.iso", f, "application/octet-stream")}))
time.sleep(3)
call("PUT", VM + "/config", data={"ide2": "local:iso/trio-metal-browser-stage2b.iso,media=cdrom"})
cfg = call("GET", VM + "/config")
print("NET0:", cfg["net0"], "| IDE2:", cfg["ide2"])

if call("GET", VM + "/status/current")["status"] != "running":
    call("POST", VM + "/status/start")
    time.sleep(2)

checks = []
def check(name, ok):
    checks.append((name, ok))
    print(("PASS " if ok else "FAIL ") + name, flush=True)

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
    call("POST", VM + "/status/reset")  # from the very start, so the strip is seen

    check("VM 108: e1000 link up", wait_for("wire: Intel e1000 bc:24:11:1e:63:0e link up", 30))
    check("VM 108: LAN lease", wait_for("wire: lease 192.168.", 40))
    check("VM 108: 6 of 6 intentions held", "6 of 6 intentions held" in text())
    check("VM 108: boot https crosses in TLS 1.3 (Stage 3, needs cpu=host)", wait_for("nav[boot 1/1]: https://example.com -> HTTP 200", 60))

    go("example.com")
    check("VM 108: http://example.com crosses (router DNS + TCP + HTTP)", wait_for("nav[go 2/2]: http://example.com -> HTTP 200", 40))
    check("VM 108: reads the Example Domain text", wait_for("page[1/", 5) and "documentation examples" in text())

    go("info.cern.ch")
    ok = wait_for("nav[go 3/3]: http://info.cern.ch -> HTTP 200", 40)
    check("VM 108: http://info.cern.ch crosses (second live host)", ok)

    has_link = ok and wait_for("link[1]: http://info.cern.ch/", 5)
    check("VM 108: info.cern.ch links parsed", has_link)
    if has_link:
        key("tab")
        key("ret")
        check("VM 108: Tab + Enter follows real web link", wait_for("nav[follow 4/4]: http://info.cern.ch/", 40))
        key("alt-left")
        check("VM 108: Alt+Left goes back and re-crosses", wait_for("nav[back 3/4]: http://info.cern.ch -> HTTP 200", 40))

    before_len = len(text())
    go("192.168.1.1")
    end = time.time() + 40
    lan = False
    while time.time() < end:
        tail = text()[before_len:]
        if "from 192.168.1.1" in tail and "page[1/" in tail:
            lan = True
            break
        time.sleep(0.3)
    tail = text()[before_len:]
    print("LAN router crossing:\n" + tail.strip())
    check("VM 108: LAN router crosses (redirect + honest gzip confession)", lan and "-> HTTP " in tail and "compressed (gzip): not shown" in tail and "Compressed reply [unheld-encoding]" in tail)
finally:
    stop.set()
    call("POST", VM + "/status/stop")
    time.sleep(3)
    st = call("GET", VM + "/status/current")
    print("VM108_AFTER:", st["status"], "UPTIME:", st.get("uptime"))
    out.write_text(text(), encoding="utf-8")

print("\n===== VM 108 serial =====\n" + text().strip())
bad = sum(1 for _, ok in checks if not ok)
print(f"\nSTAGE2B_VM108: {len(checks) - bad} passed, {bad} failed")
sys.exit(1 if bad else 0)
