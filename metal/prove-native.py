"""Native N1 in local QEMU (headless, NO network device). VM 108 is not touched.
Proves the first native environment on metal (docs/HARBOUR-NATIVE-AGREEMENT.md):
  1. Windows half: tools/test-native.ps1 builds the three ships and passes on 64-bit Windows.
  2. Host cargo test (ship.rs rules) passes.
  3. A FRESH TRIOSTOR disk is written holding the same ship files plus a separate keep.ships.
  4. Mother's ISO is built with the N1 hook and contains none of the ships' payload bytes.
  5. Metal boots with -nic none, reads the ships from disk after boot, runs them, and every
     checksum agrees with host zlib.crc32; work allowance changes yields, not results.
  6. Named refusals, the lying ship, release-and-reuse all pass on metal.
Leaves artifacts/metal/trio-metal.iso rebuilt WITHOUT the hook."""
import os, re, socket, struct, subprocess, sys, time, zlib, hashlib
from pathlib import Path

QEMU = r"C:\Program Files\qemu\qemu-system-x86_64.exe"
here = Path(__file__).resolve().parent
root = here.parent
out = root / "artifacts" / "metal"
ships = root / "artifacts" / "harbour"
out.mkdir(parents=True, exist_ok=True)
checks = []


def check(name, ok, detail=""):
    checks.append((name, ok))
    print(("PASS " if ok else "FAIL ") + name + (f"  ({detail})" if detail else ""), flush=True)


def proof_byte(size, i):
    return ((i * 2654435761 + size * 40503) & 0xFFFFFFFF) >> 13 & 0xFF


def triostor(path, entries, sectors=8192):
    disk = bytearray(sectors * 512)
    lba = 16
    for slot, (name, data) in enumerate(entries):
        disk[lba * 512: lba * 512 + len(data)] = data
        e = name.encode().ljust(32, b"\0") + struct.pack("<QQII", lba, len(data), zlib.crc32(data), 1)
        disk[512 + slot * 64: 512 + slot * 64 + 64] = e.ljust(64, b"\0")
        lba += (len(data) + 511) // 512
    sb = bytearray(512)
    sb[0:36] = b"TRIOSTOR" + struct.pack("<IIQQI", 1, len(entries), lba, sectors, 1)
    sb[508:512] = struct.pack("<I", zlib.crc32(bytes(sb[:508])))
    disk[0:512] = sb
    path.write_bytes(disk)


# 1. Windows half (also builds the ship files used below)
w = subprocess.run(["powershell", "-ExecutionPolicy", "Bypass", "-File", str(root / "tools" / "test-native.ps1")],
                   cwd=root, capture_output=True, text=True)
last = [l for l in w.stdout.splitlines() if "Native Windows proof" in l]
check("Windows half passes on 64-bit Windows", w.returncode == 0, last[-1] if last else w.stdout[-300:])

# 2. Host rules
t = subprocess.run(["cargo", "test", "--lib", "--target", "x86_64-pc-windows-msvc"], cwd=here, capture_output=True, text=True)
check("host cargo test passes", t.returncode == 0, next((l.strip() for l in t.stdout.splitlines() if "test result:" in l), ""))

# 3. Fresh disk: the same files the Windows half ran, and a separate Keep record.
kept = dict(l.split() for l in (ships / "kept.txt").read_text().split("\n") if l.strip())
files = {n: (ships / f"{n}.trioshp").read_bytes() for n in ("crc32-le", "crc32-be", "crc32-liar")}
for n, b in files.items():
    assert hashlib.sha256(b).hexdigest() == kept[n], n
keep = "".join(f"{n} {kept[n]}\n" for n in files).encode()
disk = out / "native-n1-disk.img"
triostor(disk, [(f"{n}.trioshp", b) for n, b in files.items()] + [("keep.ships", keep)])
check("fresh TRIOSTOR disk holds three ships + separate keep.ships", disk.exists(), f"{disk.stat().st_size} bytes")

# 4. Mother with the N1 hook; the ships are not inside her.
env = dict(os.environ, TRIO_NATIVE_PROOF="1")
subprocess.run([sys.executable, str(here / "make-image.py")], env=env, check=True, stdout=subprocess.DEVNULL)
iso = (out / "trio-metal.iso").read_bytes()
payload = files["crc32-le"][64:]
check("Mother's ISO contains no ship payload or hash", payload[:256] not in iso and kept["crc32-le"].encode() not in iso
      and bytes.fromhex(kept["crc32-le"]) not in iso)

# 5. Boot, no network
serial = out / "native-n1-serial.txt"
serial.unlink(missing_ok=True)
s = socket.socket(); s.bind(("127.0.0.1", 0)); port = s.getsockname()[1]; s.close()
q = subprocess.Popen([QEMU, "-cdrom", str(out / "trio-metal.iso"), "-boot", "d", "-m", "256", "-nic", "none",
                      "-display", "none", "-serial", f"file:{serial}", "-monitor", f"tcp:127.0.0.1:{port},server,nowait",
                      "-drive", f"file={disk},if=ide,index=0,media=disk,format=raw"])
start = time.time()
text = ""
while time.time() - start < 240:
    time.sleep(2)
    text = serial.read_text(encoding="utf-8", errors="replace") if serial.exists() else ""
    if "native: done" in text:
        break
elapsed = time.time() - start
try:
    m = socket.create_connection(("127.0.0.1", port), timeout=5); time.sleep(0.3); m.recv(4096)
    m.sendall(b"quit\n"); m.close(); q.wait(timeout=10)
except Exception:
    q.kill(); q.wait()
check("metal proof finished with no network device", "native: done" in text, f"{elapsed:.0f}s")
check("no network hand was started", "e1000" not in text.lower() and "dhcp" not in text.lower())

for n in ("crc32-le", "crc32-be"):
    mm = re.search(rf"native: loaded {n} (\d+) bytes from disk, sha256 ([0-9a-f]+)", text)
    check(f"{n}: same package bytes as Windows (read from disk after boot)", bool(mm) and mm.group(2) == kept[n])

rows = re.findall(r"native: crc size=(\d+) chunk=(\d+) budget=(\d+) -> ([0-9a-f]{8}) yields=(\d+)", text)
bad = [r for r in rows if int(r[3], 16) != zlib.crc32(bytes(proof_byte(int(r[0]), i) for i in range(int(r[0]))))]
check("every metal checksum agrees with host zlib.crc32", len(rows) == 42 and not bad, f"{len(rows)} runs, {len(bad)} wrong")
for size in ("1000", "65537"):
    ys = {r[4] for r in rows if r[0] == size}
    check(f"size {size}: work allowance changes yields, not result", len(ys) > 1 and len({r[3] for r in rows if r[0] == size}) == 1)

for name in re.findall(r"native: PASS (.+)", text):
    check("metal: " + name.strip(), True)
for name in re.findall(r"native: FAIL (.+)", text):
    check("metal: " + name.strip(), False)
done = re.search(r"native: done (\d+) passed, (\d+) failed", text)
check("metal reports zero failures", bool(done) and done.group(2) == "0", done.group(0) if done else "")

# Leave the ordinary image behind.
subprocess.run([sys.executable, str(here / "make-image.py")], check=True, stdout=subprocess.DEVNULL)

failed = [n for n, ok in checks if not ok]
print(f"\nNative N1: {len(checks) - len(failed)} of {len(checks)} checks passed.")
sys.exit(1 if failed else 0)
