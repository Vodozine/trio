"""Razor and Delete on the desktop: the hand edits a track and the field's own prose changes.
Mother is asked for the 256 KB room and fields/video-editor-razor.trio (one piece, the whole of
screen.mp4). The pointer takes up the razor and cuts at about 4.2 s; the cut lands on the frame
there (4.1 s). The second piece is chosen and Delete turns it to black of its own length. F2 keeps
the field: its prose is read back from the store. Played, every frame before the cut is the
Windows ship's frame for its time (tests/native/clip/screen-mp4.crc) and every frame after is black.
A second field plays two pieces out of the clip's order, so track time and clip time differ.
Usage: python desktop/razor.py [path to trio-desktop binary]
"""
import http.server, struct, sys, threading
from pathlib import Path

import editor as E

OUT = E.OUT
check = E.check
razor_field = E.field("video-editor-razor.trio")
E.answers["razor"] = razor_field
E.answers["order"] = razor_field.replace("a track of [whole], in turn", "a track of [late], [early], in turn").replace(
    "that: [screen] from 0 to 15.3 seconds\nresult: [whole]",
    "that: [screen] from 10 to 12 seconds\nresult: [late]\n\nthere: inside [track]\nthat: [screen] from 2 to 4 seconds\nresult: [early]")
E.answers["stray"] = razor_field.replace("result: [whole]", "result: [whole]\n\nthere: inside [track]\nthat: black for 2 seconds\nresult: [stray]")
E.answers["mixed"] = E.answers["order"].replace("that: [screen] from 2 to 4 seconds", "that: [avi] from 0 to 1 seconds") + '\nthere: the store\nthat: a clip "sample.avi"\nresult: [avi]\n'
SCREEN = {int(a): b.upper().removeprefix("0X") for a, b in (l.split() for l in (E.CLIPS / "screen-mp4.crc").read_text().splitlines() if l.strip())}

# The window is 800 x 600; these are the field's rectangles there.
RAZOR, DELETE, PLAY = (292, 460), (399, 460), (78, 460)
TRACK_X, TRACK_W, TRACK_Y = 33, 733, 510
START = ["wait 1500", "type h264room", "key enter", "wait 2500", "type /define", "key enter", "wait 1500"]


def at_x(ms, total=15300):
    return TRACK_X + TRACK_W * ms // total


def kept(store, name="video-editor-razor.trio"):
    """The field F2 kept, read from the store file."""
    disk = store.read_bytes()
    count = struct.unpack_from("<I", disk, 12)[0]
    for slot in range(count):
        e = disk[512 + slot * 64: 576 + slot * 64]
        if e[:32].rstrip(b"\0").decode(errors="replace") == name:
            lba, length = struct.unpack_from("<QQ", e, 32)
            return disk[lba * 512: lba * 512 + length].decode("utf-8", errors="replace")
    return ""


def frames(text):
    """(track ms, piece, clip ms, CRC) for each frame a ship showed; black as (ms, piece, None, None)."""
    out = []
    for l in text.splitlines():
        p = l.split()
        if l.startswith("transport: frame at ") and " reads " in l:
            out.append((int(p[3]), p[9].strip("[]"), int(p[13]), p[6].removeprefix("0x")))
        elif l.startswith("transport: black at "):
            out.append((int(p[3]), p[5].strip("[]"), None, None))
    return out


server = http.server.ThreadingHTTPServer(("127.0.0.1", 8789), E.Mock)
threading.Thread(target=server.serve_forever, daemon=True).start()

r, w = E.run(START + ["type razor", "key enter", "wait 4000", f"dump {OUT / 'razor-0.ppm'}",
    "click 399 460", "wait 300",                                   # Delete with nothing chosen
    f"click {RAZOR[0]} {RAZOR[1]}", "wait 300", f"click {at_x(4200)} {TRACK_Y}", "wait 1500",
    "key f2", "wait 800", f"dump {OUT / 'razor-cut.ppm'}",
    f"click {RAZOR[0]} {RAZOR[1]}", "wait 300", f"click {at_x(9000)} {TRACK_Y}", "wait 300",
    f"click {DELETE[0]} {DELETE[1]}", "wait 1500", f"click {DELETE[0]} {DELETE[1]}", "wait 300",
    "key f2", "wait 800", f"dump {OUT / 'razor-black.ppm'}",
    "key space", "wait 6000", "key space", "wait 500", f"dump {OUT / 'razor-played.ppm'}"], "razor")
check("Mother ends cleanly", r.returncode == 0, f"exit {r.returncode} {r.stderr[-300:]}")
check("The razor field holds 12 of 12", 'settled "video-editor-razor": 12 of 12' in w)
check("It opens on screen.mp4's frame 0, the Windows ship's bytes", f"CRC32 0x{SCREEN[0]}" in w)
check("Delete with no piece chosen is refused by name", "transport: refused: choose a piece first" in w)
check("The pointer takes up the razor", "transport: razor taken up" in w)
check("The razor cuts on the frame under it: [whole] at 4100 ms",
      "transport: cut [whole] at 4100 ms: [whole] [screen] from 0 to 4.1 seconds, [whole-2] [screen] from 4.1 to 15.3 seconds" in w)
check("The field is read again: 13 of 13", 'settled "video-editor-razor": 13 of 13' in w)
store = OUT / "razor.img"
check("F2 keeps the edited field, twice", w.count("mother: kept video-editor-razor.trio") == 2, str(w.count("mother: kept video-editor-razor.trio")))
text = kept(store)
check("The kept prose names both pieces in turn", "a track of [whole], [whole-2], in turn, the pointer choosing a piece" in text, text[:200])
check("The kept prose holds the first piece's new span", "that: [screen] from 0 to 4.1 seconds\nresult: [whole]" in text.replace("\r\n", "\n"))
check("Delete turned the second piece to black of its own length",
      "transport: removed [whole-2]: black for 11.2 seconds" in w and "there: inside [track]\nthat: black for 11.2 seconds\nresult: [whole-2]" in text.replace("\r\n", "\n"), text[-300:])
check("Delete on black is refused by name", "transport: refused: the chosen piece is already black" in w)
f = frames(w[w.find("transport: play at"):])
shown = [x for x in f if x[2] is not None]
bad = [x for x in shown if x[1] != "whole" or x[0] != x[2] or SCREEN.get(x[2]) != x[3]]
check("Played: every frame before the cut is the Windows frame for its time", len(shown) >= 35 and not bad, f"{len(shown)} shown, bad {bad[:3]}")
check("Played: from 4.1 s on, black", all(x[2] is not None for x in f if x[0] < 4100) and any(x[0] >= 4100 for x in f)
      and all(x[2] is None and x[1] == "whole-2" for x in f if x[0] >= 4100), str([x for x in f if x[0] >= 4000][:4]))
with open(OUT / "razor-kept.trio", "w", encoding="utf-8") as fh:
    fh.write(text)

r, w = E.run(START + ["type order", "key enter", "wait 4000", "key space", "wait 4500", "key space", "wait 300",
    f"click {RAZOR[0]} {RAZOR[1]}", "wait 300", f"click {at_x(1050, 4000)} {TRACK_Y}", "wait 1500", "key f2", "wait 800",
    f"dump {OUT / 'order.ppm'}"], "order")
check("Two pieces out of the clip's order hold 13 of 13", 'settled "video-editor-razor": 13 of 13' in w)
f = frames(w)
late = [x for x in f if x[1] == "late"]
early = [x for x in f if x[1] == "early"]
check("Track 0 to 2 s plays the clip from 10 s", late and all(x[2] == 10000 + x[0] and SCREEN.get(x[2]) == x[3] for x in late if x[0] < 2000), str(late[:3]))
check("Track 2 to 4 s plays the clip from 2 s", early and all(x[2] == x[0] and SCREEN.get(x[2]) == x[3] for x in early), str(early[:3]))
check("A cut inside a piece that starts at 10 s splits the clip's own time",
      "transport: cut [late] at 1000 ms: [late] [screen] from 10 to 11 seconds, [late-2] [screen] from 11 to 12 seconds" in w)
text = kept(store_path := OUT / "order.img")
check("Its kept prose: [late], [late-2], [early], in turn", "a track of [late], [late-2], [early], in turn" in text, text[:300])

r, w = E.run(START + ["type stray", "key enter", "wait 3000"], "stray")
check("A piece its track does not name is refused by name", "its track does not name it in turn" in w)
r, w = E.run(START + ["type mixed", "key enter", "wait 3000"], "mixed")
check("A track of an MP4 and an AVI is refused: one ship reads every piece", "a track holds clips of one kind" in w)

server.shutdown()
print(f"RAZOR: {sum(E.checks)} passed, {len(E.checks) - sum(E.checks)} failed")
sys.exit(0 if all(E.checks) else 1)
