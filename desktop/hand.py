"""The hand on the bar: clicks on Mother's top bar reach the button drawn there.

With two doors the bar reads "[F2 Keep] [F3 Shelf] [F4 Chat] [F6 Door]"; with one AI it
reads "[F2 Keep] [F3 Shelf] [F4 Chat]". Each button is clicked through the PS/2 pointer
path (the same packets the window makes from the real mouse) and its effect is checked:
the door changes, the chat dock opens and closes, the shelf opens, Keep answers.
Usage: python desktop/hand.py [path to trio-desktop binary]
"""
import os
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "artifacts" / "desktop" / "hand"
OUT.mkdir(parents=True, exist_ok=True)
EXE = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "desktop" / "target" / "debug" / ("trio-desktop.exe" if os.name == "nt" else "trio-desktop")


def run(name, field, lines):
    script = OUT / f"{name}.txt"
    script.write_text("\n".join(lines) + "\n")
    witness = OUT / f"{name}-witness.txt"
    store = OUT / f"{name}.img"
    store.unlink(missing_ok=True)
    env = dict(os.environ, TRIO_SCRIPT=str(script), TRIO_WITNESS_FILE=str(witness))
    r = subprocess.run([str(EXE), str(field), "--store", str(store)], env=env, timeout=90,
                       capture_output=True, text=True, encoding="utf-8", errors="replace")
    return r.returncode, witness.read_text(encoding="utf-8", errors="replace") if witness.exists() else ""


def ppm(path):
    data = path.read_bytes()
    parts = data.split(maxsplit=4)
    w, h = int(parts[1]), int(parts[2])
    return w, h, parts[4][: w * h * 3] if len(parts) > 4 else b""


def dock_open(path):
    """The chat dock covers the right of the stage; closed, that stretch is the black stage."""
    w, h, px = ppm(path)
    lit = 0
    for y in range(120, 500, 7):
        for x in range(w - 300, w - 20, 7):
            i = (y * w + x) * 3
            if px[i:i + 3] != b"\x00\x00\x00":
                lit += 1
    return lit > 200


def banner(path):
    """The status banner's rows, under the top bar."""
    w, h, px = ppm(path)
    return px[24 * w * 3: 42 * w * 3]


doors_field = ROOT / "tests" / "desktop" / "doors.trio"
one_field = ROOT / "tests" / "desktop" / "mother.trio"

code1, w1 = run("doors", doors_field, [
    "wait 1500",
    "click 750 15", "wait 300",          # [F6 Door]
    "click 750 15", "wait 300",          # [F6 Door] again: back to the first
    f"dump {OUT / 'closed.ppm'}",
    "click 670 15", "wait 400",          # [F4 Chat]
    f"dump {OUT / 'chat.ppm'}",
    "click 670 15", "wait 400",          # [F4 Chat] again: closed
    f"dump {OUT / 'chat-closed.ppm'}",
    "click 590 15", "wait 300",          # [F3 Shelf]
    "key esc", "wait 200",
    f"dump {OUT / 'before-keep.ppm'}",
    "click 505 15", "wait 300",          # [F2 Keep]
    f"dump {OUT / 'keep.ppm'}",
    "quit",
])
code2, w2 = run("one", one_field, [
    "wait 1500",
    "click 750 15", "wait 400",          # [F4 Chat] stands last when there is one AI
    f"dump {OUT / 'one-chat.ppm'}",
    "quit",
])

checks = [
    ("the doors run ends cleanly", code1 == 0),
    ("[F6 Door] chooses the next door", "mother: click (750, 15)" in w1 and "mother: door [openrouter] chosen" in w1),
    ("[F6 Door] again comes back to the first", w1.count("mother: door [local] chosen") == 2),
    ("the dock is closed before [F4 Chat]", not dock_open(OUT / "closed.ppm")),
    ("[F4 Chat] opens the chat dock", dock_open(OUT / "chat.ppm")),
    ("[F4 Chat] again closes it", not dock_open(OUT / "chat-closed.ppm")),
    ("[F3 Shelf] opens the shelf", "mother: click (590, 15)" in w1 and "mother: shelf (0 fields)" in w1),
    ("[F2 Keep] answers in the banner (nothing live to keep)", "mother: click (505, 15)" in w1 and banner(OUT / "before-keep.ppm") != banner(OUT / "keep.ppm")),
    ("with one AI the run ends cleanly", code2 == 0),
    ("with one AI, [F4 Chat] stands last and opens the dock", dock_open(OUT / "one-chat.ppm") and "door [" not in w2),
]
for label, ok in checks:
    print(("PASS " if ok else "FAIL ") + label)
passed = sum(ok for _, ok in checks)
print(f"HAND: {passed} passed, {len(checks) - passed} failed")
if passed != len(checks):
    print("--- doors witness ---\n" + w1)
    print("--- one witness ---\n" + w2)
sys.exit(0 if passed == len(checks) else 1)
