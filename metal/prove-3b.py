"""Stage 3b proof in local QEMU: RSA certificate chains cross inside TLS 1.3 on bare metal.

Boots the browser image with `-cpu max` (RDRAND) and an e1000 on QEMU's user network:
  - boot https://example.com still crosses (ECDSA chain, regression),
  - five live sites whose chains are RSA end to end each cross (any HTTP status means the
    TLS 1.3 crossing held; the status is the server's own answer, reported as it is),
  - https://en.wikipedia.org/ still crosses (ECDSA, regression),
  - a local TLS 1.3 server whose RSA certificate really names 10.0.2.2 but chains only to a
    CA made here (in no root table) closes [tls-untrusted]: the path Stage 3 left unproven.
Usage: python prove-3b.py   (build first: python make-image.py ../fields/browser.trio)"""
import datetime, socket, ssl, subprocess, sys, tempfile, threading, time
from pathlib import Path

QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"
here = Path(__file__).resolve().parent
out = here.parent / "artifacts" / "metal"
iso = out / "trio-metal.iso"
serial = out / "browser-stage3b-serial.txt"
KEYS = {".": "dot", "/": "slash", ":": "shift-semicolon", "-": "minus", "_": "shift-minus", "?": "shift-slash", "=": "equal"}
RSA_SITES = ["https://island.is/", "https://landsbankinn.is/", "https://www.bbc.co.uk/",
             "https://www.amazon.com/", "https://www.rust-lang.org/"]
checks = []


def check(name, ok):
    checks.append((name, ok))
    print(("PASS " if ok else "FAIL ") + name, flush=True)


def free_port():
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def untrusted_rsa_chain(dirpath):
    """A CA made here and a leaf it signs for 10.0.2.2 (as a DNS name and an IP), both RSA."""
    from cryptography import x509
    from cryptography.hazmat.primitives import hashes, serialization
    from cryptography.hazmat.primitives.asymmetric import rsa
    from cryptography.x509.oid import NameOID
    import ipaddress
    now = datetime.datetime.now(datetime.timezone.utc)
    ca_key = rsa.generate_private_key(public_exponent=65537, key_size=2048)
    ca_name = x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, "trio test CA (in no root table)")])
    ca = (x509.CertificateBuilder().subject_name(ca_name).issuer_name(ca_name).public_key(ca_key.public_key())
          .serial_number(x509.random_serial_number()).not_valid_before(now - datetime.timedelta(days=1))
          .not_valid_after(now + datetime.timedelta(days=30))
          .add_extension(x509.BasicConstraints(ca=True, path_length=None), critical=True)
          .sign(ca_key, hashes.SHA256()))
    key = rsa.generate_private_key(public_exponent=65537, key_size=2048)
    leaf = (x509.CertificateBuilder().subject_name(x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, "10.0.2.2")]))
            .issuer_name(ca_name).public_key(key.public_key()).serial_number(x509.random_serial_number())
            .not_valid_before(now - datetime.timedelta(days=1)).not_valid_after(now + datetime.timedelta(days=30))
            .add_extension(x509.SubjectAlternativeName([x509.DNSName("10.0.2.2"),
                                                        x509.IPAddress(ipaddress.ip_address("10.0.2.2"))]), critical=False)
            .sign(ca_key, hashes.SHA256()))
    c, k = Path(dirpath) / "chain.pem", Path(dirpath) / "k.pem"
    c.write_bytes(leaf.public_bytes(serialization.Encoding.PEM) + ca.public_bytes(serialization.Encoding.PEM))
    k.write_bytes(key.private_bytes(serialization.Encoding.PEM, serialization.PrivateFormat.PKCS8,
                                    serialization.NoEncryption()))
    return c, k


def tls_server(port, cert, key, seen):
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
                    if t.recv(4096):
                        seen["requests"] = seen.get("requests", 0) + 1
                        t.sendall(b"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n\r\n<h1>SHOULD-NOT-BE-READ</h1>")
            except Exception:
                pass
        srv.close()

    threading.Thread(target=run, daemon=True).start()


def text():
    return serial.read_text(encoding="utf-8", errors="replace") if serial.exists() else ""


def wait_for(needle, seconds, since=0):
    end = time.time() + seconds
    while time.time() < end:
        if needle in text()[since:]:
            return True
        time.sleep(0.3)
    return False


def last_go_line(since):
    lines = [l for l in text()[since:].splitlines() if l.startswith("nav[go ")]
    return lines[-1] if lines else ""


tmp = tempfile.TemporaryDirectory()
cert, key = untrusted_rsa_chain(tmp.name)
seen = {}
tls_server(8443, cert, key, seen)

serial.unlink(missing_ok=True)
mport = free_port()
q = subprocess.Popen([QEMU, "-cpu", "max", "-cdrom", str(iso), "-m", "512", "-rtc", "base=utc",
                      "-netdev", "user,id=n0", "-device", "e1000,netdev=n0", "-display", "none",
                      "-serial", f"file:{serial}", "-monitor", f"tcp:127.0.0.1:{mport},server,nowait"])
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


def go(address, seconds=90):
    """Types the address and waits for its nav line; returns that line."""
    pos = len(text())
    cmd("sendkey ctrl-l")
    for _ in range(60):
        cmd("sendkey backspace")
    for ch in address:
        cmd(f"sendkey {KEYS.get(ch, ch)}")
    cmd("sendkey ret")
    end = time.time() + seconds
    while time.time() < end:
        l = last_go_line(pos)
        if l and ("-> HTTP " in l or "border closed" in l):
            time.sleep(0.5)
            return last_go_line(pos)
        time.sleep(0.3)
    return last_go_line(pos)


try:
    check("lease from QEMU DHCP", wait_for("wire: lease 10.0.2.", 30))
    check("boot https://example.com still crosses (ECDSA chain)", wait_for("nav[boot 1/1]: https://example.com -> HTTP 200", 60))

    for site in RSA_SITES:
        l = go(site)
        print("   ", l[:200])
        check(f"{site} crosses in TLS 1.3 over an RSA chain", "-> HTTP " in l and "border closed" not in l)

    l = go("https://en.wikipedia.org/")
    print("   ", l[:200])
    check("https://en.wikipedia.org/ still crosses (ECDSA chain)", "-> HTTP 200" in l)

    l = go("https://10.0.2.2:8443/")
    print("   ", l[:200])
    check("named-but-unrooted RSA cert closes [tls-untrusted]", "border closed [tls-untrusted]" in l)
    check("the untrusted server never received a decrypted request", seen.get("hellos", 0) >= 1 and not seen.get("requests"))
    check("nothing from the untrusted server was read", "SHOULD-NOT-BE-READ" not in text())
finally:
    try:
        cmd("quit")
    except Exception:
        pass
    try:
        q.wait(timeout=5)
    except subprocess.TimeoutExpired:
        q.kill()
    seen["stop"] = True

bad = sum(1 for _, ok in checks if not ok)
print(f"\nSTAGE3B_QEMU: {len(checks) - bad} passed, {bad} failed")
sys.exit(1 if bad else 0)
