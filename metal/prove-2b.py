"""Stage 2B proof in local QEMU. Serves tests/metal/site on this PC (127.0.0.1:8088, which the
guest reaches as 10.0.2.2:8088 through QEMU's user network), boots the browser image with an
Intel e1000, and drives it with real PS/2 keys through the QEMU monitor: type an address,
follow links with Tab + Enter, go back with Alt+Left, take a 301 redirect, and (if this PC is
online) cross to http://example.com through QEMU's NAT. Checks the COM1 witness after each
step and saves screens into artifacts/metal/.
Usage: python prove-2b.py   (build first: python make-image.py ../fields/browser.trio)"""
import socket, subprocess, sys, time
from pathlib import Path

QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"
here = Path(__file__).resolve().parent
out = here.parent / "artifacts" / "metal"
site = here.parent / "tests" / "metal" / "site"
iso = out / "trio-metal.iso"
serial = out / "browser-stage2b-serial.txt"

KEYS = {".": "dot", "/": "slash", ":": "shift-semicolon", "-": "minus", "_": "shift-minus", "?": "shift-slash", "=": "equal"}


def free_port():
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def text():
    return serial.read_text(encoding="utf-8", errors="replace") if serial.exists() else ""


def wait_for(needle, seconds=25):
    end = time.time() + seconds
    while time.time() < end:
        if needle in text():
            return True
        time.sleep(0.3)
    return False


serial.unlink(missing_ok=True)
web = subprocess.Popen([sys.executable, "-m", "http.server", "8088", "--bind", "127.0.0.1", "--directory", str(site)],
                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
mport = free_port()
q = subprocess.Popen([QEMU, "-cdrom", str(iso), "-m", "512", "-netdev", "user,id=n0", "-device", "e1000,netdev=n0",
                      "-display", "none", "-serial", f"file:{serial}", "-monitor", f"tcp:127.0.0.1:{mport},server,nowait"])
time.sleep(1.5)
mon = socket.create_connection(("127.0.0.1", mport), timeout=5)
mon.recv(4096)


def cmd(c):
    mon.sendall((c + "\n").encode())
    time.sleep(0.08)
    try:
        mon.recv(65536)
    except socket.timeout:
        pass


def key(k, times=1):
    for _ in range(times):
        cmd(f"sendkey {k}")


def type_(s):
    for ch in s:
        key(KEYS.get(ch, ch))


def shot(name):
    p = out / f"browser-stage2b-{name}.ppm"
    p.unlink(missing_ok=True)
    cmd(f"screendump {p}")
    time.sleep(0.8)
    try:
        from PIL import Image
        Image.open(p).save(p.with_suffix(".png"))
    except Exception as e:
        print("png:", e)


def go(address):
    key("ctrl-l")
    key("backspace", 40)
    type_(address)
    key("ret")


checks = []
def check(name, ok):
    checks.append((name, ok))
    print(("PASS " if ok else "FAIL ") + name, flush=True)

try:
    check("lease from QEMU DHCP", wait_for("wire: lease 10.0.2.", 30))
    check("boot https -> honest [no-tls]", wait_for("nav[boot 1/1]: https://example.com -> border closed [no-tls]", 20))
    check("6 of 6 intentions held with the wire", "6 of 6 intentions held" in text())

    go("10.0.2.2:8088/")
    check("typed address crosses: HTTP 200 text/html", wait_for("nav[go 2/2]: http://10.0.2.2:8088/ -> HTTP 200 | text/html", 20))
    t = text()
    check("first page line is the h1 nav/heading text", "page[1/" in t)
    check("links read: page2, sub, https example (mailto refused)", "link[1]: http://10.0.2.2:8088/page2.html" in t and "link[2]: http://10.0.2.2:8088/sub" in t and "link[3]: https://example.com/" in t and "mailto" not in t)
    check("confession names unheld scripts, styles, image, form", "2 scripts" in t and "2 styles" in t and "1 image" in t and "1 form" in t)
    check("hidden text and script text never read", "SECRET" not in t)
    time.sleep(1)
    shot("index")

    key("tab")
    key("ret")
    check("Tab + Enter follows link 1 to page two", wait_for("nav[follow 3/3]: http://10.0.2.2:8088/page2.html -> HTTP 200", 20))
    time.sleep(1)
    shot("page2")

    key("alt-left")
    check("Alt+Left goes back and re-crosses", wait_for("nav[back 2/3]: http://10.0.2.2:8088/ -> HTTP 200", 20))

    key("ctrl-l")
    key("tab", 2)
    key("ret")
    check("following 'sub' takes the 301 to sub/", wait_for("nav[follow 3/3]: http://10.0.2.2:8088/sub/ -> HTTP 200", 20) and "1 redirect" in text())

    key("alt-left")
    wait_for("nav[back 2/3]", 20)
    key("ctrl-l")
    key("tab", 3)
    key("ret")
    check("https link is refused by name, nothing sent", wait_for("nav[follow 3/3]: https://example.com/ -> border closed [no-tls]", 20))

    go("example.com")
    ok = wait_for("nav[go 4/4]: http://example.com -> HTTP 200", 30)
    check("live internet through NAT: http://example.com crosses (DNS + TCP)", ok)
    time.sleep(1)
    shot("example")
finally:
    try:
        cmd("quit")
    except Exception:
        pass
    try:
        q.wait(timeout=5)
    except subprocess.TimeoutExpired:
        q.kill()
    web.terminate()

print("\n===== serial =====\n" + text().strip())
bad = sum(1 for _, ok in checks if not ok)
print(f"\nSTAGE2B_QEMU: {len(checks) - bad} passed, {bad} failed")
sys.exit(1 if bad else 0)
