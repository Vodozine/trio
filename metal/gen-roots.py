"""Generates metal/src/roots.rs — a compact no_std static table of trusted ECDSA (P-256/P-384)
and RSA (up to 4096-bit) Root CAs extracted from the Windows Trusted Root Certification Authorities store (or certifi/PEM
if passed via argv). Each entry stores only (name, raw DER subject DN, raw SEC1 uncompressed
public key or RSA modulus + exponent, kind).
Usage: python metal/gen-roots.py"""
import ssl, subprocess, sys
from pathlib import Path

# OIDs in DER TLV form
OID_EC_PUBKEY = bytes([0x06, 0x07, 0x2a, 0x86, 0x48, 0xce, 0x3d, 0x02, 0x01])
OID_P256      = bytes([0x06, 0x08, 0x2a, 0x86, 0x48, 0xce, 0x3d, 0x03, 0x01, 0x07])
OID_P384      = bytes([0x06, 0x05, 0x2b, 0x81, 0x04, 0x00, 0x22])
OID_RSA       = bytes([0x06, 0x09, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01, 0x01])
OID_CN        = bytes([0x06, 0x03, 0x55, 0x04, 0x03])
P256, P384, RSA = 0, 1, 2
KIND_NAMES = {P256: "P256", P384: "P384", RSA: "RSA"}
OID_O         = bytes([0x06, 0x03, 0x55, 0x04, 0x0a])


def read_tlv(buf: bytes, pos: int):
    tag = buf[pos]
    pos += 1
    first = buf[pos]
    pos += 1
    if first < 0x80:
        length = first
    else:
        n = first & 0x7f
        length = int.from_bytes(buf[pos:pos + n], "big")
        pos += n
    return tag, buf[pos:pos + length], pos + length


def extract_cn(subject_der: bytes) -> str:
    _, body, _ = read_tlv(subject_der, 0)
    pos = 0
    cn = None
    org = None
    while pos < len(body):
        _, rdn, pos = read_tlv(body, pos)
        rpos = 0
        while rpos < len(rdn):
            _, atv, rpos = read_tlv(rdn, rpos)
            oid_end = 2 + atv[1]
            oid_tlv = atv[:oid_end]
            _, val, _ = read_tlv(atv, oid_end)
            text = val.decode("utf-8", errors="replace").strip()
            if oid_tlv == OID_CN:
                cn = text
            elif oid_tlv == OID_O and org is None:
                org = text
    return cn or org or "Unknown Root"


def parse_ecc_root(der: bytes):
    tag, cert_seq, _ = read_tlv(der, 0)
    if tag != 0x30:
        return None
    tbs_tag, tbs_body, _ = read_tlv(cert_seq, 0)
    if tbs_tag != 0x30:
        return None
    p = 0
    if tbs_body[p] == 0xA0:  # [0] version
        _, _, p = read_tlv(tbs_body, p)
    _, _, p = read_tlv(tbs_body, p)  # serial
    _, _, p = read_tlv(tbs_body, p)  # sig alg
    _, _, p = read_tlv(tbs_body, p)  # issuer
    _, _, p = read_tlv(tbs_body, p)  # validity
    subj_start = p
    _, _, p = read_tlv(tbs_body, p)  # subject
    subject_der = tbs_body[subj_start:p]
    _, spki, _ = read_tlv(tbs_body, p)  # SubjectPublicKeyInfo
    sp = 0
    _, alg_seq, sp = read_tlv(spki, sp)
    name = extract_cn(subject_der)
    if alg_seq.startswith(OID_RSA):
        bt, bits, _ = read_tlv(spki, sp)
        if bt != 0x03 or len(bits) < 2 or bits[0] != 0:
            return None
        st, rsa_seq, _ = read_tlv(bits[1:], 0)
        if st != 0x30:
            return None
        nt, n, np_ = read_tlv(rsa_seq, 0)
        et, e, _ = read_tlv(rsa_seq, np_)
        if nt != 0x02 or et != 0x02:
            return None
        n = n.lstrip(b"\0")
        e = e.lstrip(b"\0")
        if not n or len(n) > 512 or n[-1] & 1 == 0 or not e or len(e) > 8:
            return None   # larger than this substrate holds, or not a usable key
        return name, subject_der, n, RSA, e
    if not alg_seq.startswith(OID_EC_PUBKEY):
        return None
    curve_tlv = alg_seq[len(OID_EC_PUBKEY):]
    if curve_tlv == OID_P256:
        p384 = False
        want_len = 65
    elif curve_tlv == OID_P384:
        p384 = True
        want_len = 97
    else:
        return None
    bt, bits, _ = read_tlv(spki, sp)
    if bt != 0x03 or len(bits) < 2 or bits[0] != 0:
        return None
    key = bits[1:]
    if len(key) != want_len or key[0] != 0x04:
        return None
    return name, subject_der, key, (P384 if p384 else P256), b""


def load_ders():
    ders = []
    # Windows Root store via Python's built-in ssl.enum_certificates
    for der, enc, _ in ssl.enum_certificates("ROOT"):
        if enc == "x509_asn":
            ders.append(der)
    # Also include Python's default CA bundle / certifi if present
    for p in ssl.get_default_verify_paths():
        if p and Path(p).is_file():
            txt = Path(p).read_text(encoding="ascii", errors="ignore")
            cur = []
            inside = False
            for line in txt.splitlines():
                if "BEGIN CERTIFICATE" in line:
                    inside = True; cur = [line]
                elif "END CERTIFICATE" in line and inside:
                    cur.append(line); inside = False
                    ders.append(ssl.PEM_cert_to_DER_cert("\n".join(cur)))
                elif inside:
                    cur.append(line)
    # Also try Mozilla bundle from Git for Windows if installed
    git_ca = Path(r"C:\Program Files\Git\mingw64\etc\ssl\certs\ca-bundle.crt")
    if git_ca.is_file():
        txt = git_ca.read_text(encoding="ascii", errors="ignore")
        cur = []
        inside = False
        for line in txt.splitlines():
            if "BEGIN CERTIFICATE" in line:
                inside = True; cur = [line]
            elif "END CERTIFICATE" in line and inside:
                cur.append(line); inside = False
                ders.append(ssl.PEM_cert_to_DER_cert("\n".join(cur)))
            elif inside:
                cur.append(line)
    return ders


def fmt_bytes(b: bytes) -> str:
    return "&[" + ",".join(f"0x{x:02x}" for x in b) + "]"


def main():
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")  # root names are not all Latin-1
    seen = set()
    roots = []
    for der in load_ders():
        parsed = parse_ecc_root(der)
        if not parsed:
            continue
        name, subj, key, kind, e = parsed
        sig = (subj, key)
        if sig in seen:
            continue
        seen.add(sig)
        roots.append((name, subj, key, kind, e))
    roots.sort(key=lambda r: (r[3] == RSA, r[0].lower()))

    total_bytes = sum(len(s) + len(k) + len(e) for _, s, k, _, e in roots)
    counts = {k: sum(1 for r in roots if r[3] == k) for k in (P256, P384, RSA)}
    out = Path(__file__).resolve().parent / "src" / "roots.rs"
    lines = [
        "//! roots — trusted ECDSA (P-256, P-384) and RSA (up to 4096-bit) Root CAs for bare-metal TLS 1.3.",
        "//! Generated by metal/gen-roots.py from the system/Mozilla CA bundle.",
        f"//! {len(roots)} root CAs ({counts[P256]} P-256, {counts[P384]} P-384, {counts[RSA]} RSA), {total_bytes} bytes of raw subject+key data.",
        "",
        "/// `name` is kept for people reading this table; the verifier matches on `subject`.",
        "#[allow(dead_code)]",
        "pub struct Root {",
        "    pub name: &'static str,",
        "    pub subject: &'static [u8],",
        "    /// SEC1 point for P-256/P-384; the modulus for RSA.",
        "    pub key: &'static [u8],",
        "    /// 0 P-256, 1 P-384, 2 RSA.",
        "    pub kind: u8,",
        "    /// The RSA public exponent (empty for ECDSA roots).",
        "    pub e: &'static [u8],",
        "}",
        "",
        "pub const P256: u8 = 0;",
        "pub const P384: u8 = 1;",
        "pub const RSA: u8 = 2;",
        "",
        "pub static ROOTS: &[Root] = &[",
    ]
    for name, subj, key, kind, e in roots:
        safe = name.replace("\\", "\\\\").replace('"', '\\"')
        lines.append(f'    Root {{ name: "{safe}", subject: {fmt_bytes(subj)}, key: {fmt_bytes(key)}, kind: {kind}, e: {fmt_bytes(e)} }},')
    lines.append("];")
    lines.append("")
    out.write_text("\n".join(lines), encoding="utf-8")
    print(f"Wrote {out}: {len(roots)} roots ({counts[P256]} P-256, {counts[P384]} P-384, {counts[RSA]} RSA), {total_bytes} raw bytes")
    for name, _, _, kind, _ in roots:
        print(f"  [{KIND_NAMES[kind]}] {name}")


if __name__ == "__main__":
    main()
