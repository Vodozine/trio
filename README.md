# Trio

Trio is a language with no verbs of doing. A program is a **field of standing
intentions** — each one a triad of `there:` (a place), `that:` (the state held
there), and `result:` (the observable evidence that proves it). Nothing
executes; a substrate holds the field continuously true. See `SPEC.md`.

This folder is the first living test:

- `SPEC.md` — the seed specification of the language.
- `fields/calendar.trio` — a calendar, written purely as five intentions.
  It contains no code.
- `substrate/Substrate.cs` — the first Windows port of the settling engine.
  It parses a field and holds it true using what Windows rents us: a window
  as the workspace, a folder (`store/`) as the store, the mouse as the hand.
- `build.cmd` — compiles `Trio.exe` using the C# compiler that ships inside
  every Windows (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`).
  No installs, no SDK, no web engine. One small native .exe.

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
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:exe /main:MatterTests /out:tests\MatterTests.exe substrate\Substrate.cs substrate\Matter.cs tests\MatterTests.cs
.\tests\MatterTests.exe
```


## Twenty species (15 September 2026)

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
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:exe /main:SpeciesTests /out:tests\SpeciesTests.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll substrate\*.cs tests\SpeciesTests.cs
.\tests\SpeciesTests.exe
```
