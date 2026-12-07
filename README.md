# Trio

Trio is a language with no verbs of doing. A program is a **field of standing
intentions** — each one a triad of `there:` (a place), `that:` (the state held
there), and `result:` (the observable evidence that proves it). Nothing
executes; a substrate holds the field continuously true. See `SPEC.md`.

**For engineers:** https://vodozine.github.io/trio/ (source: `docs/index.html`).

Trio runs on two substrates: the Windows one below, and `metal/`, which boots a
bare PC with no operating system and holds the clock and the timer in
`tests/metal/` (see `docs/METAL-HANDS.md`; build with `python metal/make-image.py`).

**How trio was made.** Trio was designed by Vodozine: the language, its laws and
the direction. The code was written with AI assistants from several providers,
working inside Vo-Coder; `CREDITS.md` lists them.

This folder is the first living test:

- `SPEC.md` — the seed specification of the language.
- `fields/calendar.trio` — a calendar, written purely as five intentions.
  It contains no code.
- `substrate/Substrate.cs` — the first Windows port of the settling engine.
  It parses a field and holds it true using what Windows rents us: a window
  as the workspace, a folder (`store/`) as the store, the mouse as the hand.
- `build.cmd` — compiles `Trio.exe` using the C# compiler that ships inside
  every Windows (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`).
  No SDK or web engine required for compilation. A Windows .NET Framework .exe.
  The cut media editor additionally needs FFmpeg and ffprobe at runtime.

## Run

```
build.cmd
Trio.exe            (holds fields\calendar.trio by default)
Trio.exe some.trio  (holds any field you point it at)
```

In the calendar: click a day to give it a note ("the asking"), right-click a
day to release its notes. Notes persist in `store\calendar-memory.tsv`
("the memory — nothing written is lost").

## Experiment

Edit `fields/calendar.trio` and restart. Delete the store intention — notes
become session-only and the status strip says so. Delete the heading — the
month can no longer be stepped. The field genuinely drives the substrate;
intentions it cannot hold are named honestly in the status strip, never
silently dropped.

This substrate's vocabulary is bootstrap-sized (a handful of nouns). The
language above it is the permanent part; substrates grow, fields never
need retargeting.

## Glass, spoken drawing and static glow

`Trio.exe fields\glass.trio` holds a card with spoken radius, see-through ink,
and a two-ink linear wash. The static picture is kept in `store\glass.png`
and `store\glass.ico`.

`Trio.exe fields\drawing.trio` holds a drawing made from the four picture
shapes and a straight, closed stroke. A gold disc travels the stroke at its
declared speed. Marks live in the field; this window needs no mouse drawing.

`Trio.exe fields\glow.trio` holds four still lights above one midnight ground:
a white disc, a white rounded bar, a coral tile and a gold wedge, each with a
named halo spoken as `, with a halo of teal extending 9 hundredths at 70 percent
strength`. The light fades outward from the filled silhouette by a finite
quadratic — rounded ends stay round, the wedge lights its edges and tips — and
reaches zero at the declared extent. The picture is kept in `store\glow.png`
and `store\glow.ico`. Nothing moves and no timer runs.

All three use the callable holder and painter in `substrate/Picture.cs`.
Unsupported clauses, oversized halos and unresolved overlaps are named in the
honesty strip rather than quietly dropped or cropped. See
[PICTURES](docs/PICTURES.md) for the shared API, exact halo syntax, checks, and
limits. The test run below writes a local preview page beside its own images at
`artifacts\pictures\checks\index.html`; `docs/pictures-preview.html` is the
template it copies, and shows nothing on its own.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/test-pictures.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/test-glow-contract.ps1
```

The first runs 101 picture checks; the second runs 71 independent glow-contract
checks written against the written contract rather than the implementation.
Both pass on the current sources. Independent review of this delivery and a
rebuilt `Trio.exe` for it are still outstanding, so the executable in this
folder is not yet the glow build.

## Matter experiment: sand and water

Run `Trio.exe fields\sand.trio` for the shared sand-and-fluid bed.
Choose Sand, Water, Stone, or Air; hold and drag inside the bed to paint.
Right-drag erases. The wheel adjusts brush radius (1–20 grains). Pause lets
material be placed without settling; Resume continues; Clear empties the bed.
The initial brush radius is declared in the field. Added material fills only
empty cells; use Air to remove an existing wall or material first.

The bed has 400 × 250 cells and closed edges. Sand falls and piles, water
falls and moves sideways, sand displaces water, and stone stays fixed.
This is a cellular fluid approximation: no pressure, momentum, viscosity,
surface tension, or waves. Water in disconnected basins need not have equal
levels. Contents live only for this session. Resizing preserves the bed.

`substrate/Matter.cs` contains the vocabulary, simulation, and controls.
To run the deterministic physics and recognition checks:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/cut-media/test-host.ps1
```


## Twenty original species (15 September 2026)

Each is a field in `fields\` plus a take-out module. Open the catalog:

```
Trio.exe fields\desk.trio
```

Click a door to hold that field in its own window. Or pass a field directly: `Trio.exe fields\pong.trio`.

### Games — `substrate\Games.cs`
- **pong** — mouse is the left paddle; the right paddle keeps the ball in play.
- **breakout** — mouse moves the paddle; click to serve; three lives.
- **platform** — arrows or A/D to run, space/W to jump; gold door on the right.
- **defense** — click grass to raise a tower (25 gold); keep strangers off the end of the path.
- **life** — click/drag to seed; Run, Step, Scatter. Conway's rule.

### Desktop — `substrate\Desktop.cs`
- **editor** — a page of words; Keep writes `store\editor-page.txt`.
- **board** — waiting / doing / done; drag cards between columns; kept in `store\board-memory.tsv`.
- **sheet** — A1..H16; a cell beginning with `=` is a shaper of other cells; kept in `store\sheet-memory.tsv`.
- **files** — the store, listed; open, copy, release; walking stays inside `store\`.
- **desk** — every `.trio` as a door.

### Multimedia — `substrate\Media.cs`
- **draw** — line, disc, or bar; Keep writes `store\draw.png`.
- **synth** — sine / square / saw; Play a phrase; Keep writes `store\synth.wav`.
- **mix** — two sine lanes mixed to the speakers.
- **anim** — click marks; Run sends a disc along them.
- **compose** — midnight ground, sliding title, a gold disc; Run / Rest.

### Scientific — `substrate\Labs.cs`
- **orbit** — click to seed a mass; Scatter starts a small system; trails show the path.
- **waves** — click a pebble; walls reflect; two rings interfere. No viscosity.
- **heat** — click to heat; edges insulated; hottest and average are written.
- **eco** — plants, grazers, hunters; paint a kind; Run the meadow.
- **spring** — drag the mass; k and damping are sliders; stretch and speed are written.

New species are claimed by `SpeciesHost` in `substrate\Species.cs`. Calendar, vpd, tape, birds, pictures, and sand still settle in `SubstrateForm`. The door in `Program.Main` is the only new hook in the original substrate.

To run the species checks:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/cut-media/test-host.ps1
```

## cut: field-driven video editing

`cut` adds a Windows desktop editor whose `.trio` files describe assets, tracks,
source ranges, clips, titles, transforms, fades, links and named promises.
Preview, prepared playback and export interpret the same composition. Existing
apps and their fields remain available.

```powershell
build.cmd
python tests/cut/generate_fixtures.py
.\Trio.exe fields\cut-layers.trio
```

Install matching FFmpeg and ffprobe on PATH before generating fixtures or using
media operations. The tested backend is FFmpeg 8.1.2 with libx264/AAC. Python is
needed for fixture generation and verification, not for editing. Alternative
examples are `cut-first.trio` and `cut-broken.trio`; the latter deliberately names
an unmet duration promise. Loading a field does not certify its rendered output.

Create the local runtime package with:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/package-cut.ps1
.\dist\cut\launch-cut.cmd
```

The package includes Trio.exe, fields and generated synthetic fixtures. It copies
no personal store and redistributes no FFmpeg binary. See [CUT-RUN](docs/CUT-RUN.md)
for prerequisites, evidence and remaining release gates, [CUT-LANGUAGE](docs/CUT-LANGUAGE.md)
for field semantics, and [CUT-MEDIA](docs/CUT-MEDIA.md) for media/licensing bounds.
This is a bounded 1080p SDR editor; the verification documents distinguish passing
automated checks from pending desktop interaction and playback measurements.

For the concise handoff, see [CUT-STATUS](docs/CUT-STATUS.md). The local
[screenshot preview](docs/cut-preview.html) shows the genuine native editor;
run `dist\cut\launch-cut.cmd` to use the application itself.
