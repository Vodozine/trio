"""What the razor proofs share: where the editor's controls stand in the 800 x 600 window,
the clip's frame CRCs, and reading a kept field back from a store file."""
import struct
import editor as E

RAZOR, DELETE, PLAY = (292, 460), (399, 460), (78, 460)
TRACK_X, TRACK_W, TRACK_Y = 33, 733, 510


def at_x(ms, total=15300):
    return TRACK_X + TRACK_W * ms // total


def screen_crc():
    return {int(a): b.upper().removeprefix("0X") for a, b in (l.split() for l in (E.CLIPS / "screen-mp4.crc").read_text().splitlines() if l.strip())}


def kept(store, name):
    """The newest generation of a kept field, read from the store file."""
    disk = store.read_bytes()
    count = struct.unpack_from("<I", disk, 12)[0]
    best = (-1, "")
    for slot in range(count):
        e = disk[512 + slot * 64: 576 + slot * 64]
        if e[:32].rstrip(b"\0").decode(errors="replace") == name:
            lba, length, _, gen = struct.unpack_from("<QQII", e, 32)
            if gen > best[0]:
                best = (gen, disk[lba * 512: lba * 512 + length].decode("utf-8", errors="replace"))
    return best[1]
