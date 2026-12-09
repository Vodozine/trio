"""Stage 3c proof in local QEMU: TLS 1.2 fallback on bare metal (visir.is + honest guards).

Boots the browser image with `-cpu max` (RDRAND) and an e1000 on QEMU's user network:
  - boot https://example.com still crosses HTTP 200 in TLS 1.3 (no TLS 1.2 tag),
  - live https://visir.is/ falls back from TLS 1.3 to TLS 1.2, follows redirect to
    https://www.visir.is/, returns HTTP 200, confesses `| TLS 1.2`, and renders page lines,
  - live https://island.is/ still crosses in TLS 1.3 (RSA chain regression, no TLS 1.2 tag),
  - a local TLS 1.2-only server with a validly-named 10.0.2.2 cert from an untrusted CA
    closes [tls-untrusted] with zero decrypted requests,
  - a local TLS 1.2-only server with a wrong-host cert closes [tls-cert-name] with zero
    decrypted requests,
  - a local MITM-downgrade server (rejects TLS 1.3 with protocol_version alert, then serves
    TLS 1.2 from a TLS 1.3-capable context carrying RFC 8446 DOWNGRD\\x01) closes
    [tls-downgrade] with zero decrypted requests.

Usage: python prove-3c.py   (build first: python make-image.py ../fields/browser.trio)"""
import datetime, ipaddress, socket, ssl, subprocess, sys, tempfile, threading, time
from pathlib import Path

QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"
here = Path(__file__).resolve().parent
out = here.parent / "artifacts" / "metal"
iso = out / "trio-metal.iso"
serial = out / "browser-stage3c-serial.txt"
KEYS = {
    ".": "dot",
    "/": "slash",
    ":": "shift-semicolon",
    "-": "minus",
    "_": "shift-minus",
    "?": "shift-slash",
    "=": "equal",
}
checks = []


def check(name, ok):
    checks.append((name, ok))
    print(("PASS " if ok else "FAIL ") + name, flush=True)


def free_port():
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def make_rsa_chain(dirpath, prefix, cn_name, dns_names, ip_str=None):
    from cryptography import x509
    from cryptography.hazmat.primitives import hashes, serialization
    from cryptography.hazmat.primitives.asymmetric import rsa
    from cryptography.x509.oid import NameOID

    now = datetime.datetime.now(datetime.timezone.utc)
    ca_key = rsa.generate_private_key(public_exponent=65537, key_size=2048)
    ca_name = x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, f"trio test CA {prefix}")])
    ca = (
        x509.CertificateBuilder()
        .subject_name(ca_name)
        .issuer_name(ca_name)
        .public_key(ca_key.public_key())
        .serial_number(x509.random_serial_number())
        .not_valid_before(now - datetime.timedelta(days=1))
        .not_valid_after(now + datetime.timedelta(days=30))
        .add_extension(x509.BasicConstraints(ca=True, path_length=None), critical=True)
        .sign(ca_key, hashes.SHA256())
    )
    key = rsa.generate_private_key(public_exponent=65537, key_size=2048)
    sans = [x509.DNSName(n) for n in dns_names]
    if ip_str:
        sans.append(x509.IPAddress(ipaddress.ip_address(ip_str)))
    leaf = (
        x509.CertificateBuilder()
        .subject_name(x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, cn_name)]))
        .issuer_name(ca_name)
        .public_key(key.public_key())
        .serial_number(x509.random_serial_number())
        .not_valid_before(now - datetime.timedelta(days=1))
        .not_valid_after(now + datetime.timedelta(days=30))
        .add_extension(x509.SubjectAlternativeName(sans), critical=False)
        .sign(ca_key, hashes.SHA256())
    )
    c = Path(dirpath) / f"{prefix}-chain.pem"
    k = Path(dirpath) / f"{prefix}-key.pem"
    c.write_bytes(
        leaf.public_bytes(serialization.Encoding.PEM)
        + ca.public_bytes(serialization.Encoding.PEM)
    )
    k.write_bytes(
        key.private_bytes(
            serialization.Encoding.PEM,
            serialization.PrivateFormat.PKCS8,
            serialization.NoEncryption(),
        )
    )
    return c, k


def tls12_only_server(port, cert, key, seen):
    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    ctx.minimum_version = ssl.TLSVersion.TLSv1_2
    ctx.maximum_version = ssl.TLSVersion.TLSv1_2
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
                        t.sendall(
                            b"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n\r\n<h1>NO</h1>"
                        )
            except Exception:
                pass
        srv.close()

    threading.Thread(target=run, daemon=True).start()


def downgrade_mitm_server(port, cert, key, seen):
    """Simulates a MITM forcing TLS 1.3 -> 1.2 against a TLS 1.3-capable server.
    Conn 1: replies with fatal protocol_version alert.
    Conn 2+: wraps with a TLS 1.2..1.3 server context (which embeds RFC 8446 DOWNGRD\\x01)."""
    ctx = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    ctx.minimum_version = ssl.TLSVersion.TLSv1_2
    ctx.maximum_version = ssl.TLSVersion.TLSv1_3
    ctx.load_cert_chain(cert, key)
    srv = socket.create_server(("127.0.0.1", port))
    srv.settimeout(1)

    def run():
        while not seen.get("stop"):
            try:
                c, _ = srv.accept()
            except OSError:
                continue
            n = seen.get("hellos", 0) + 1
            seen["hellos"] = n
            try:
                if n == 1:
                    c.settimeout(5)
                    c.recv(4096)
                    # Fatal protocol_version alert (level=2, desc=70=0x46)
                    c.sendall(b"\x15\x03\x03\x00\x02\x02\x46")
                    c.close()
                else:
                    with ctx.wrap_socket(c, server_side=True) as t:
                        t.settimeout(5)
                        if t.recv(4096):
                            seen["requests"] = seen.get("requests", 0) + 1
                            t.sendall(
                                b"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n\r\n<h1>DOWNGRADED</h1>"
                            )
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
c_untrusted, k_untrusted = make_rsa_chain(tmp.name, "untrusted", "10.0.2.2", ["10.0.2.2"], "10.0.2.2")
c_wrong, k_wrong = make_rsa_chain(tmp.name, "wrong", "wrong.example.test", ["wrong.example.test"])

p_untrusted = free_port()
p_wrong = free_port()
p_downgrade = free_port()
seen_untrusted, seen_wrong, seen_downgrade = {}, {}, {}
tls12_only_server(p_untrusted, c_untrusted, k_untrusted, seen_untrusted)
tls12_only_server(p_wrong, c_wrong, k_wrong, seen_wrong)
downgrade_mitm_server(p_downgrade, c_untrusted, k_untrusted, seen_downgrade)

serial.unlink(missing_ok=True)
mport = free_port()
q = subprocess.Popen(
    [
        QEMU,
        "-cpu",
        "max",
        "-cdrom",
        str(iso),
        "-m",
        "512",
        "-rtc",
        "base=utc",
        "-netdev",
        "user,id=n0",
        "-device",
        "e1000,netdev=n0",
        "-display",
        "none",
        "-serial",
        f"file:{serial}",
        "-monitor",
        f"tcp:127.0.0.1:{mport},server,nowait",
    ]
)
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
            return last_go_line(pos), text()[pos:]
        time.sleep(0.3)
    return last_go_line(pos), text()[pos:]


try:
    check("lease from QEMU DHCP", wait_for("wire: lease 10.0.2.", 30))
    check(
        "boot https://example.com crosses in TLS 1.3 (no TLS 1.2 tag)",
        wait_for("nav[boot 1/1]: https://example.com -> HTTP 200", 60)
        and "| TLS 1.2" not in text(),
    )

    l_visir, chunk_visir = go("https://visir.is/")
    print("   ", l_visir[:220])
    check(
        "https://visir.is/ crosses HTTP 200 via TLS 1.2 fallback",
        "-> HTTP 200" in l_visir and "border closed" not in l_visir and "| TLS 1.2" in l_visir,
    )
    check(
        "visir.is renders real page content after redirect",
        "www.visir.is" in l_visir and "page[1/" in chunk_visir,
    )

    l_island, _ = go("https://island.is/")
    print("   ", l_island[:220])
    check(
        "https://island.is/ still crosses in TLS 1.3 (no TLS 1.2 tag)",
        "-> HTTP " in l_island and "border closed" not in l_island and "| TLS 1.2" not in l_island,
    )

    l_un, _ = go(f"https://10.0.2.2:{p_untrusted}/", seconds=45)
    print("   ", l_un[:220])
    check(
        "TLS 1.2 untrusted RSA chain closes [tls-untrusted]",
        "border closed [tls-untrusted]" in l_un,
    )
    check(
        "untrusted TLS 1.2 server never decrypted a request",
        seen_untrusted.get("hellos", 0) >= 2 and seen_untrusted.get("requests", 0) == 0,
    )

    l_wr, _ = go(f"https://10.0.2.2:{p_wrong}/", seconds=45)
    print("   ", l_wr[:220])
    check(
        "TLS 1.2 wrong-host cert closes [tls-cert-name]",
        "border closed [tls-cert-name]" in l_wr,
    )
    check(
        "wrong-host TLS 1.2 server never decrypted a request",
        seen_wrong.get("hellos", 0) >= 2 and seen_wrong.get("requests", 0) == 0,
    )

    l_dg, _ = go(f"https://10.0.2.2:{p_downgrade}/", seconds=45)
    print("   ", l_dg[:220])
    check(
        "RFC 8446 downgrade sentinel closes [tls-downgrade]",
        "border closed [tls-downgrade]" in l_dg,
    )
    check(
        "downgraded server never decrypted a request",
        seen_downgrade.get("hellos", 0) >= 2 and seen_downgrade.get("requests", 0) == 0,
    )
finally:
    seen_untrusted["stop"] = True
    seen_wrong["stop"] = True
    seen_downgrade["stop"] = True
    try:
        cmd("quit")
        mon.close()
    except Exception:
        pass
    q.wait(timeout=10)
    tmp.cleanup()

passed = sum(1 for _, ok in checks if ok)
print(f"\nStage 3c: {passed}/{len(checks)} passed")
if passed < len(checks):
    print("\n--- serial tail ---\n" + text()[-2000:])
sys.exit(0 if passed == len(checks) else 1)
