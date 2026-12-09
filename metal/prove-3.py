"""Stage 3 proof in local QEMU: https:// crosses inside TLS 1.3 on bare metal.

Run A boots with `-cpu max` (RDRAND offered) and an e1000 on QEMU's user network:
  - the boot address https://example.com crosses (TLS 1.3, ECDSA chain to a held root),
  - plain http:// to the local test site still crosses (regression),
  - Tab + Enter on the page's https link crosses,
  - a live second host (https://en.wikipedia.org/) is tried and its outcome reported,
  - a local self-signed ECDSA https server is refused by name (tls-*), never read in the clear.
Run B boots with `-cpu qemu64` (no RDRAND): the boot https closes [tls-no-entropy].

Usage: python prove-3.py   (build first: python make-image.py ../fields/browser.trio)"""
import datetime, socket, ssl, subprocess, sys, tempfile, threading, time
from pathlib import Path

QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"
here = Path(__file__).resolve().parent
out = here.parent / "artifacts" / "metal"
site = here.parent / "tests" / "metal" / "site"
iso = out / "trio-metal.iso"

KEYS = {".": "dot", "/": "slash", ":": "shift-semicolon", "-": "minus", "_": "shift-minus", "?": "shift-slash", "=": "equal"}
checks = []


def check(name, ok):
    checks.append((name, ok))
    print(("PASS " if ok else "FAIL ") + name, flush=True)


def free_port():
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def self_signed(dirpath):
    """A self-signed ECDSA P-256 certificate: well-formed TLS 1.3, but from no held root."""
    from cryptography import x509
    from cryptography.hazmat.primitives import hashes, serialization
    from cryptography.hazmat.primitives.asymmetric import ec
    from cryptography.x509.oid import NameOID
    key = ec.generate_private_key(ec.SECP256R1())
    name = x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, "trio-untrusted.test")])
    now = datetime.datetime.now(datetime.timezone.utc)
    cert = (x509.CertificateBuilder().subject_name(name).issuer_name(name).public_key(key.public_key())
            .serial_number(x509.random_serial_number()).not_valid_before(now - datetime.timedelta(days=1))
            .not_valid_after(now + datetime.timedelta(days=30))
            .add_extension(x509.SubjectAlternativeName([x509.DNSName("trio-untrusted.test")]), critical=False)
            .sign(key, hashes.SHA256()))
    c, k = Path(dirpath) / "c.pem", Path(dirpath) / "k.pem"
    c.write_bytes(cert.public_bytes(serialization.Encoding.PEM))
    k.write_bytes(key.private_bytes(serialization.Encoding.PEM, serialization.PrivateFormat.PKCS8,
                                    serialization.NoEncryption()))
    return c, k


def tls_server(port, cert, key, seen):
    """Answers TLS on 127.0.0.1:port; records whether any request ever arrived decrypted."""
    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    ctx.minimum_version = ssl.TLSVersion.TLSv1_3
    ctx.load_cert_chain(cert, key)
    srv = socket.create_server(("127.0.0.1", port))
    srv.settimeout(1)

    def run():
        while not seen.get("stop"):
            try:
                c, _ = srv.accept()
            except OSError:
                continue
            seen["hellos"] = seen.get("hellos", 0) + 1
            try:
                with ctx.wrap_socket(c, server_side=True) as t:
                    t.settimeout(5)
                    data = t.recv(4096)
                    if data:
                        seen["requests"] = seen.get("requests", 0) + 1
                        t.sendall(b"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n\r\n<h1>SHOULD-NOT-BE-READ</h1>")
            except Exception:
                pass
        srv.close()

    threading.Thread(target=run, daemon=True).start()


class Vm:
    def __init__(self, cpu, serial):
        self.serial = serial
        serial.unlink(missing_ok=True)
        mport = free_port()
        self.q = subprocess.Popen([QEMU, "-cpu", cpu, "-cdrom", str(iso), "-m", "512", "-rtc", "base=utc",
                                   "-netdev", "user,id=n0", "-device", "e1000,netdev=n0", "-display", "none",
                                   "-serial", f"file:{serial}", "-monitor", f"tcp:127.0.0.1:{mport},server,nowait"])
        time.sleep(1.5)
        self.mon = socket.create_connection(("127.0.0.1", mport), timeout=5)
        self.mon.recv(4096)

    def text(self):
        return self.serial.read_text(encoding="utf-8", errors="replace") if self.serial.exists() else ""

    def wait_for(self, needle, seconds=25):
        end = time.time() + seconds
        while time.time() < end:
            if needle in self.text():
                return True
            time.sleep(0.3)
        return False

    def line_for(self, prefix):
        for line in reversed(self.text().splitlines()):
            if line.startswith(prefix):
                return line
        return ""

    def cmd(self, c):
        self.mon.sendall((c + "\n").encode())
        time.sleep(0.08)
        try:
            self.mon.recv(65536)
        except socket.timeout:
            pass

    def key(self, k, times=1):
        for _ in range(times):
            self.cmd(f"sendkey {k}")

    def go(self, address):
        self.key("ctrl-l")
        self.key("backspace", 60)
        for ch in address:
            self.key(KEYS.get(ch, ch))
        self.key("ret")

    def shot(self, name):
        p = out / f"browser-stage3-{name}.ppm"
        p.unlink(missing_ok=True)
        self.cmd(f"screendump {p}")
        time.sleep(0.8)
        try:
            from PIL import Image
            Image.open(p).save(p.with_suffix(".png"))
        except Exception as e:
            print("png:", e)

    def stop(self):
        try:
            self.cmd("quit")
        except Exception:
            pass
        try:
            self.q.wait(timeout=5)
        except subprocess.TimeoutExpired:
            self.q.kill()


web = subprocess.Popen([sys.executable, "-m", "http.server", "8088", "--bind", "127.0.0.1", "--directory", str(site)],
                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
tmp = tempfile.TemporaryDirectory()
cert, key = self_signed(tmp.name)
seen = {}
tls_server(8443, cert, key, seen)

# ---- Run A: RDRAND offered ----
a = Vm("max", out / "browser-stage3-serial.txt")
try:
    check("A: lease from QEMU DHCP", a.wait_for("wire: lease 10.0.2.", 30))
    ok = a.wait_for("nav[boot 1/1]: https://example.com -> HTTP 200", 60)
    check("A: boot https://example.com crosses in TLS 1.3 (HTTP 200)", ok)
    if not ok:
        print("   boot line:", a.line_for("nav[boot"))
    check("A: example.com body read through TLS (decrypted paragraph on the witness)", "This domain is for use in documentation examples" in a.text())
    time.sleep(1)
    a.shot("example")

    a.go("10.0.2.2:8088/")
    check("A: plain http:// to the local site still crosses", a.wait_for("nav[go 2/2]: http://10.0.2.2:8088/ -> HTTP 200", 30))

    a.key("ctrl-l")
    a.key("tab", 3)
    a.key("ret")
    ok = a.wait_for("nav[follow 3/3]: https://example.com/ -> HTTP 200", 60)
    check("A: Tab + Enter on the page's https link crosses", ok)
    if not ok:
        print("   follow line:", a.line_for("nav[follow"))

    a.go("https://en.wikipedia.org/")
    a.wait_for("nav[go 4/4]: https://en.wikipedia.org/", 60)
    time.sleep(1)
    wl = a.line_for("nav[go 4/4]")
    print("   wikipedia:", wl)
    check("A: https://en.wikipedia.org/ crosses or closes by name (never silent)", "-> HTTP " in wl or "border closed [tls-" in wl)
    a.shot("wikipedia")

    a.go("https://10.0.2.2:8443/")
    a.wait_for("nav[go 5/5]: https://10.0.2.2:8443/", 60)
    time.sleep(1)
    ul = a.line_for("nav[go 5/5]")
    print("   self-signed:", ul)
    check("A: self-signed ECDSA server is refused by name [tls-*]", "border closed [tls-" in ul)
    check("A: the untrusted server never received a decrypted request", seen.get("hellos", 0) >= 1 and not seen.get("requests"))
    check("A: nothing from the untrusted server was read", "SHOULD-NOT-BE-READ" not in a.text())
    a.shot("untrusted")
finally:
    a.stop()

# ---- Run B: no RDRAND ----
b = Vm("qemu64", out / "browser-stage3-nordrand-serial.txt")
try:
    check("B: lease from QEMU DHCP (qemu64, no RDRAND)", b.wait_for("wire: lease 10.0.2.", 30))
    ok = b.wait_for("nav[boot 1/1]: https://example.com -> border closed [tls-no-entropy]", 30)
    check("B: boot https closes [tls-no-entropy], nothing keyed from guessable numbers", ok)
    if not ok:
        print("   boot line:", b.line_for("nav[boot"))
    b.go("10.0.2.2:8088/")
    check("B: plain http:// still crosses without RDRAND", b.wait_for("nav[go 2/2]: http://10.0.2.2:8088/ -> HTTP 200", 30))
finally:
    b.stop()
    seen["stop"] = True
    web.terminate()

print("\n===== serial A =====\n" + (out / "browser-stage3-serial.txt").read_text(encoding="utf-8", errors="replace").strip())
bad = sum(1 for _, ok in checks if not ok)
print(f"\nSTAGE3_QEMU: {len(checks) - bad} passed, {bad} failed")
sys.exit(1 if bad else 0)
