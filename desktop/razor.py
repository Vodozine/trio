"""The razor and the eraser on the desktop, with no verbs: the hand over the pieces, and the
field's own words change. Mother is asked for the 256 KB room and fields/video-editor-razor.trio
(a film, a reel of screen.mp4, one piece in turn). The hand holds a razor and presses at about
4.2 s: an edge on the film's frame under the hand, two pieces in turn where one was, the second
standing that far into the reel. F7 gives the hand the eraser; a press on the second piece
leaves black of its length. F2 keeps the field: its words are read back from the store. Played,
every frame before the edge is the Windows ship's frame for its time (tests/native/clip/
screen-mp4.crc) and every frame after is black. A second field holds two pieces out of the reel's
order, each with its in-point, so film time and reel time differ.
Usage: python desktop/razor.py [path to trio-desktop binary]
"""
import http.server, struct, sys, threading
from pathlib import Path

import editor as E

OUT = E.OUT
check = E.check
razor = E.field("video-editor-razor.trio")
E.answers["razor"] = razor
E.answers["order"] = razor.replace("that: [whole], in turn", "that: [late], [early], in turn").replace(
    "there: inside [reels]\nthat: [screen] for 15.3 seconds\nresult: [whole]",
    "there: inside [reels], 10 seconds into [screen]\nthat: [screen] for 2 seconds\nresult: [late]\n\n"
    "there: inside [reels], 2 seconds into [screen]\nthat: [screen] for 2 seconds\nresult: [early]")
E.answers["stray"] = razor.replace("result: [whole]", "result: [whole]\n\nthere: inside [reels]\nthat: black for 2 seconds\nresult: [stray]")
E.answers["other"] = razor.replace("there: inside [reels]\nthat: [screen] for 15.3 seconds",
                                   "there: inside [reels], 1 second into [sample]\nthat: [screen] for 15.3 seconds")
E.answers["mixed"] = E.answers["order"].replace("that: [screen] for 2 seconds\nresult: [early]", "that: [avi] for 1 second\nresult: [early]").replace(
    "2 seconds into [screen]", "0 seconds into [avi]") + '\nthere: the shelf\nthat: a reel from "sample.avi"\nresult: [avi]\n'
E.answers["verbs"] = razor.replace("that: a razor\n", "that: a razor cutting [reels], carried by the pointer\n")
SCREEN = {int(a): b.upper().removeprefix("0X") for a, b in (l.split() for l in (E.CLIPS / "screen-mp4.crc").read_text().splitlines() if l.strip())}
START = ["wait 1500", "type h264room", "key enter", "wait 2500", "type /define", "key enter", "wait 1500"]
BAND = (86, 120, 170)


def band(ppm):
    """The pieces' band in a dumped frame: its left edge, width and middle row."""
    data = Path(ppm).read_bytes()
    parts, at = [], 0
    while len(parts) < 4:
        while data[at:at + 1].isspace():
            at += 1
        end = at
        while not data[end:end + 1].isspace():
            end += 1
        parts.append(data[at:end])
        at = end
    w, h = int(parts[1]), int(parts[2])
    px = data[at + 1:]
    xs, ys = [], []
    for y in range(h):
        row = px[y * w * 3:(y + 1) * w * 3]
        for x in range(0, w, 1):
            if tuple(row[x * 3:x * 3 + 3]) == BAND:
                xs.append(x)
                ys.append(y)
    if not xs:
        return None
    return min(xs), max(xs) - min(xs) + 1, (min(ys) + max(ys)) // 2


def kept(store, name="video-editor-razor.trio"):
    """The field F2 kept, read from the store file."""
    disk = store.read_bytes()
    count = struct.unpack_from("<I", disk, 12)[0]
    for slot in range(count):
        e = disk[512 + slot * 64: 576 + slot * 64]
        if e[:32].rstrip(b"\0").decode(errors="replace") == name:
            lba, length = struct.unpack_from("<QQ", e, 32)
            return disk[lba * 512: lba * 512 + length].decode("utf-8", errors="replace").replace("\r\n", "\n")
    return ""


def frames(text):
    """(film ms, piece, reel ms, CRC) for each frame a ship showed; black as (ms, piece, None, None)."""
    out = []
    for l in text.splitlines():
        p = l.split()
        if l.startswith("transport: frame at ") and " is " in l:
            out.append((int(p[3]), p[9].strip("[]"), int(p[13]), p[6].removeprefix("0x")))
        elif l.startswith("transport: black at "):
            out.append((int(p[3]), p[5].strip("[]"), None, None))
    return out


server = http.server.ThreadingHTTPServer(("127.0.0.1", 8789), E.Mock)
threading.Thread(target=server.serve_forever, daemon=True).start()

# First, where the pieces are drawn.
r, w = E.run(START + ["type razor", "key enter", "wait 4000", f"dump {OUT / 'razor-0.ppm'}"], "razor-open")
check("The razor field holds 13 of 13", 'settled "video-editor-razor": 13 of 13' in w, w[-600:])
check("It opens on screen.mp4's frame 0, the Windows ship's bytes", f"CRC32 0x{SCREEN[0]}" in w)
check("The hand holds a razor over [reels]", "mother: the hand holds a razor over [reels]" in w)
b = band(OUT / "razor-0.ppm")
check("The pieces are drawn along the playhead", b is not None and b[1] > 300, str(b))
BX, BW, BY = b if b else (33, 733, 520)


def at_x(ms, total=15300):
    return BX + BW * ms // total + 1


r, w = E.run(START + ["type razor", "key enter", "wait 4000",
    f"click {at_x(4200)} {BY}", "wait 1500", "key f2", "wait 800", f"dump {OUT / 'razor-edge.ppm'}",
    "key f7", "wait 300", f"click {at_x(9000)} {BY}", "wait 1500", f"click {at_x(9000)} {BY}", "wait 300",
    "key f2", "wait 800", f"dump {OUT / 'razor-black.ppm'}",
    "key space", "wait 6000", "key space", "wait 500", f"dump {OUT / 'razor-played.ppm'}"], "razor")
check("Mother ends cleanly", r.returncode == 0, f"exit {r.returncode} {r.stderr[-300:]}")
EDGE = (at_x(4200) - BX) * 15300 // BW // 100 * 100     # the film's frame under the press (10 a second)
check(f"The razor leaves an edge on the frame under the hand: [whole] at {EDGE} ms",
      f"transport: the razor: an edge in [whole] at {EDGE} ms: [whole] then [whole-2]" in w, w[-800:])
check("The field is read again: 14 of 14", 'settled "video-editor-razor": 14 of 14' in w)
check("F7 gives the hand the eraser", "mother: the hand holds an eraser over [reels]" in w)
REST = (15300 - EDGE) / 1000
REST = f"{REST:g} second" + ("" if REST == 1 else "s")
check("The eraser leaves black of the piece's length", f"transport: the eraser: [whole-2] is black for {REST}" in w)
check("The eraser on black is refused by name", "transport: refused: the eraser stands on black already" in w)
store = OUT / "razor.img"
check("F2 keeps the field, twice", w.count("mother: kept video-editor-razor.trio") == 2, str(w.count("mother: kept video-editor-razor.trio")))
text = kept(store)
check("The kept words: both pieces in turn", "that: [whole], [whole-2], in turn" in text, text[:400])
check("The kept words: the first piece, shorter", f"there: inside [reels]\nthat: [screen] for {EDGE / 1000:g} seconds\nresult: [whole]" in text)
check("The kept words: black where the second stood, with its in-point",
      f"there: inside [reels], {EDGE / 1000:g} seconds into [screen]\nthat: black for {REST}\nresult: [whole-2]" in text, text[-500:])
words = text.lower()
check("No verb in the kept field", not any(v in words for v in ("cutting", "removing", "choosing", "playing", "stopping", "reading")))
f = frames(w[w.find("transport: play at"):])
shown = [x for x in f if x[2] is not None]
bad = [x for x in shown if x[1] != "whole" or x[0] != x[2] or SCREEN.get(x[2]) != x[3]]
check("Played: every frame before the edge is the Windows frame for its time", len(shown) >= 35 and not bad, f"{len(shown)} shown, bad {bad[:3]}")
check("Played: from the edge on, black", any(x[0] >= EDGE for x in f) and all(x[2] is None and x[1] == "whole-2" for x in f if x[0] >= EDGE),
      str([x for x in f if x[0] >= EDGE - 100][:4]))
with open(OUT / "razor-kept.trio", "w", encoding="utf-8") as fh:
    fh.write(text)

r, w = E.run(START + ["type order", "key enter", "wait 4000", "key space", "wait 4500", "key space", "wait 300",
    f"click {at_x(1050, 4000)} {BY}", "wait 1500", "key f2", "wait 800", f"dump {OUT / 'order.ppm'}"], "order")
check("Two pieces out of the reel's order hold 14 of 14", 'settled "video-editor-razor": 14 of 14' in w, w[-600:])
f = frames(w)
late = [x for x in f if x[1] == "late"]
early = [x for x in f if x[1] == "early"]
check("Film 0 to 2 s shows the reel from 10 s", late and all(x[2] == 10000 + x[0] and SCREEN.get(x[2]) == x[3] for x in late if x[0] < 2000), str(late[:3]))
check("Film 2 to 4 s shows the reel from 2 s", early and all(x[2] == x[0] and SCREEN.get(x[2]) == x[3] for x in early), str(early[:3]))
check("An edge inside a piece 10 seconds into the reel", "transport: the razor: an edge in [late] at 1000 ms: [late] then [late-2]" in w)
text = kept(OUT / "order.img")
check("Its kept words: [late], [late-2], [early], in turn", "that: [late], [late-2], [early], in turn" in text, text[:400])
check("Its kept words: the second half stands 11 seconds into the reel",
      "there: inside [reels], 11 seconds into [screen]\nthat: [screen] for 1 second\nresult: [late-2]" in text, text[-600:])

for name, want, what in [("stray", "it stands inside its turn but is not one of its pieces", "A piece its turn does not name is refused by name"),
                         ("other", "a piece's in-point names its own reel", "An in-point in another reel is refused by name"),
                         ("mixed", "a turn holds reels of one kind", "A turn of an MP4 and an AVI is refused: one ship takes every piece"),
                         ("verbs", "no noun begins with", "The old razor with verbs is not read")]:
    r, w = E.run(START + [f"type {name}", "key enter", "wait 3000"], name)
    check(what, want in w, w[-500:])

server.shutdown()
print(f"RAZOR: {sum(E.checks)} passed, {len(E.checks) - sum(E.checks)} failed")
sys.exit(0 if all(E.checks) else 1)
