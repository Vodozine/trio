# The harbour — paper map

Status: the rules and persistent docking workflow below remain the design.
Built-in sound is proved, and the first development FFmpeg frame adapter now
delivers real video pixels over HTTP to Windows and metal. This does not install
or dock a dependency. Implementation and proof: [frame hands](HARBOUR-FRAME-HANDS.md).
The design was decided with the user on 2026-12-08.

On 2026-12-09 the user chose native modules built for Trio as the direction
for a locally held execution environment. This extends the original external-only
rule 5 below; external HTTP ships remain valid. The native loader/runtime is
not yet built. Proposed first contract and proof:
[native environment agreement](HARBOUR-NATIVE-AGREEMENT.md).

## Why a harbour

Sound and video want codecs — ffmpeg and its kin. What is needed depends on
what the user wants, so it cannot live in Mother, and it cannot live in the
brace: the brace stands around trio and reports; it never holds or fetches.
Dependencies get their own place: **the harbour**.

## Settled rules

1. The brace stays as it is. It reports what is docked; it holds nothing.
2. Dependencies live in the harbour.
3. The harbour is a place, not a service. Nothing runs or sails in by itself.
   Its list is plain Trio text: readable, checkable against hashes, and a
   ship can be thrown out.
4. Only the user's own Keep brings a ship in. The AI may suggest a ship;
   it never docks one.
5. A braced ship runs **beside** Mother, never inside her. It lives on a
   machine with its own OS (the host PC, a VM, a box on the LAN). Its output
   crosses the network border into Mother. No native code runs on Mother;
   no loader is built.
6. Every ship has its own brace, answering three questions:
   **what it asks for, what its cargo is, what it can do.**
7. What a ship cannot do is not a fourth question. It is the confession of
   "what it can do", said by the reader the same way as everywhere in Trio.
8. Cargo is the program itself: name, version, hash, where it is docked,
   who kept it. What the ship delivers belongs under "what it can do".
9. Small codecs (WAV, PNG) are built into Mother, so she plays sound and
   shows pictures offline with no ship docked. Heavy codecs are ships.
10. Harbour building starts after browser Slice 2 (done 2026-12-08).

## First ship: ffmpeg — draft brace

Written in the same there / that / result shape as `fields/brace.trio`.
The words in brackets are the ship's own places. **Draft 2 — shape approved by the user 2026-12-08.**

The three questions are not headings. Trio has no comment lines, so a
heading would be machinery outside the grammar. Each question is answered
by **where** its triads stand, so the `there:` line sorts them on its own:

| question | its triads stand… |
|---|---|
| what the ship asks for | outside Mother: on its machine, at the door, out in the world |
| what its cargo is | in the ship's own hold |
| what it can do | across the gangway, toward Mother |

```
field: ffmpeg — a ship in the harbour

there:   beside Mother, on a machine of its own
that:    a running Windows, Linux or macOS
result:  [berth] — where the ship lies; Mother never holds it

there:   the border — the network door, at [berth]
that:    an address and a port within reach of Mother, on the LAN
result:  [gangway] — the only way anything crosses between ship and Mother

there:   outside, named by a field
that:    a video or sound file, or a stream address
result:  [load] — the work the ship is given

there:   the hold of the ship, at [berth]
that:    ffmpeg, version 7.1, and the hash of its exact program
result:  [cargo] — the program itself, matched against its hash before docking

there:   the hold of the ship, beside [cargo]
that:    its keeper and the day of its keeping
result:  [keeper] — the user's own Keep, with its date; never the AI

there:   across [gangway], toward Mother
that:    frames and pcm, out of [load]
result:  [delivery] — h264, vp9 and av1 as frames for the stage; aac, opus and mp3 as pcm for sound out

there:   across [gangway], toward Mother
that:    one clip, out of the cuts a field describes
result:  [render] — a cut-together clip, arriving like any other [delivery]
```

### What changed from draft 1

- **No `--` headings.** Trio has no comment syntax; the `there:` lines carry the three questions.
- **No verbs in `that:`.** "turned into", "joined into", "who kept it" became noun phrases
  ("frames and pcm, out of [load]", "one clip, out of the cuts…", "its keeper and the day of its keeping").
- **Cargo sits in the ship's hold, not the harbour list.** Draft 1 put [cargo] "in the harbour list",
  which tangled the ship's brace with the list and quietly broke rule 6 (the ship's brace answers all
  three questions). Now the brace is whole, and the harbour list only names which braces are docked.
- **One-line results**, like `brace.trio`.

### Its confession — said by the reader, not written in the brace

What the reader would say when a promise cannot be kept:

- `ship not in harbour` — no [keeper], or the [cargo] hash does not match
- `ship at sea` — [berth] unreachable; the machine is off or the [gangway] is closed
- `cannot fetch youtube` — fetching a stream page is another ship's work
- `cannot touch Mother's places` — a ship never reads or writes Mother's disk or memory

## Settled on review (2026-12-08)

- Draft 2's shape: no headings, the `there:` line carries the three questions, noun-only `that:` lines.
- `harbour.trio` is a bare list naming each docked ship's brace; cargo and keeper stay in each ship's own hold.
- Ships send frames and pcm across the [gangway] as plain HTTP, through the network door Mother already has. No new door.

## Next steps

1. Sound first: Mother plays a WAV she holds herself (built-in, rule 9) through an
   AC'97 card, proved by a QEMU recording compared with the source. Mapped in
   `METAL-SOUND-HANDS.md` before any Rust.
2. Then the first real ship: ffmpeg beside Mother, delivering pcm across
   the gangway.
