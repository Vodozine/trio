"""Teach Mother proof for trio-desktop: lesson folder creation and GitHub PR handoff.

Checks:
  1. Typing `/teach drum machine` creates `<TRIO_LESSONS_DIR>/drum-machine/` containing
     LESSON.md, lesson.trio, AGENT_PROMPT.txt, and submit-pr.md.
  2. LESSON.md captures the ask ("drum machine") and Mother's live dynamic prompt snapshot.
  3. Typing `/pr` builds the pre-filled GitHub Pull Request handoff URL pointing to
     https://github.com/Vodozine/trio/new/master?filename=fields/drum-machine.trio&...
     and writes pr-url.txt without opening a browser window during scripted runs.
  4. Pressing F9 after typing a topic creates a second lesson folder cleanly.
Usage: python desktop/teach.py [path to trio-desktop binary]
"""
import os
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "artifacts" / "desktop" / "teach"
LESSONS = OUT / "lessons"
shutil.rmtree(LESSONS, ignore_errors=True)
OUT.mkdir(parents=True, exist_ok=True)
EXE = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "desktop" / "target" / "debug" / ("trio-desktop.exe" if os.name == "nt" else "trio-desktop")
FIELD = ROOT / "tests" / "desktop" / "doors.trio"

script = OUT / "run.txt"
script.write_text("\n".join([
    "wait 1500",
    "type /teach drum machine", "key enter", "wait 400",
    "type /pr", "key enter", "wait 400",
    "type midi synth", "key f9", "wait 400",
    "quit",
]) + "\n")
witness = OUT / "witness.txt"
(OUT / "store.img").unlink(missing_ok=True)
env = dict(
    os.environ,
    TRIO_SCRIPT=str(script),
    TRIO_WITNESS_FILE=str(witness),
    TRIO_LESSONS_DIR=str(LESSONS),
)
r = subprocess.run([str(EXE), str(FIELD), "--store", str(OUT / "store.img")], env=env, timeout=60, capture_output=True, text=True, encoding="utf-8", errors="replace")
w = witness.read_text(encoding="utf-8", errors="replace") if witness.exists() else ""

d1 = LESSONS / "drum-machine"
d2 = LESSONS / "midi-synth"
lesson_md = (d1 / "LESSON.md").read_text(encoding="utf-8") if (d1 / "LESSON.md").exists() else ""
lesson_trio = (d1 / "lesson.trio").read_text(encoding="utf-8") if (d1 / "lesson.trio").exists() else ""
agent_txt = (d1 / "AGENT_PROMPT.txt").read_text(encoding="utf-8") if (d1 / "AGENT_PROMPT.txt").exists() else ""
submit_md = (d1 / "submit-pr.md").read_text(encoding="utf-8") if (d1 / "submit-pr.md").exists() else ""
pr_url = (d1 / "pr-url.txt").read_text(encoding="utf-8") if (d1 / "pr-url.txt").exists() else ""

checks = [
    ("run ends cleanly", r.returncode == 0),
    ("lesson folder drum-machine created", d1.is_dir()),
    ("LESSON.md captures topic and Mother's live prompt", "drum machine" in lesson_md and "host trio-desktop" in lesson_md),
    ("lesson.trio starter written", "field: drum-machine" in lesson_trio),
    ("AGENT_PROMPT.txt written", "Read LESSON.md" in agent_txt and "drum machine" in agent_txt),
    ("submit-pr.md points to Vodozine/trio", "https://github.com/Vodozine/trio/new/master?filename=fields/drum-machine.trio" in submit_md),
    ("/pr writes pre-filled GitHub PR URL", pr_url.startswith("https://github.com/Vodozine/trio/new/master?filename=fields/drum-machine.trio") and "value=" in pr_url),
    ("witness logs lesson creation and PR handoff", "mother: lesson created:" in w and "mother: pr handoff: https://github.com/Vodozine/trio/new/master" in w),
    ("F9 creates second lesson folder midi-synth", (d2 / "LESSON.md").exists() and (d2 / "lesson.trio").exists()),
]
for label, ok in checks:
    print(("PASS " if ok else "FAIL ") + label)
passed = sum(ok for _, ok in checks)
print(f"TEACH: {passed} passed, {len(checks) - passed} failed")
if passed != len(checks):
    print("--- witness ---\n" + w + "\n" + r.stderr[-600:])
sys.exit(0 if passed == len(checks) else 1)
