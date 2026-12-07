# Trio

Trio is a language with no verbs of doing. A program is a **field of standing
intentions** — each one a triad of `there:` (a place), `that:` (the state held
there), and `result:` (the observable evidence that proves it). Nothing
executes; a substrate holds the field continuously true. See `SPEC.md`.

**For engineers:** https://vodozine.github.io/trio/ (source: `docs/index.html`).

Trio runs on two substrates: the Windows one below, and `metal/`, which boots a
bare PC with no operating system and holds the clock and the timer in
`tests/metal/` (see `docs/METAL-HANDS.md`; build with `python metal/make-image.py`).

**How trio was made.** Designed by Vodozine, co-authored with AI.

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
Trio.exe                     (holds fields\calendar.trio by default)
Trio.exe some.trio           (holds any field you point it at)
Trio.exe --check some.trio   (confess what holds and what doesn't, no window)
Trio.exe --machine           (list the places this machine offers)
Trio.exe --nouns             (list the nouns and required places this build holds)
Trio.exe --help              (CLI usage)
```

Conformance suite (`tests/days/run.ps1`): **85 of 85** checks pass.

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

## Experiment 1 — Step 1 pre-flight dry runs (7 December 2026)

Protocol and pre-registered predictions: [`docs/EXPERIMENT.md`](docs/EXPERIMENT.md)
(also summarised on https://vodozine.github.io/trio/).

Before running the full 6-step scored benchmark, we ran externally monitored
**Step 1 pre-flight dry runs** (clock + machine-uptime window, identical clean
briefs, isolated frozen kits — never the live repo) across two cloud models and
one completely local 35B MoE model (`qwen4-35b-a3b-ud-q4_k_xl` via `llamacpp`).
**These are Step 1 dry runs only; full 6-step scored runs are still ahead.**

| Model | Arm | Kit | Checks / Builds | Lines | Fresh In | Cache Read | Output | Wall |
|---|---|---|---:|---:|---:|---:|---:|---:|
| Neon (`gemini-4-neon-medium`) | Trio | `cc16237` | 2 (1 fail, 1 pass) | 9 | 49,445 | 229,830 | 4,844 | 77.0s |
| Neon (`gemini-4-neon-medium`) | C# | — | 1 (0 fails; 2 self-edits) | 219 | 39,672 | 129,678 | 10,995 | 98.2s |
| Grok (`grok-4.7`) | Trio | `cc16237` | 3 (1 fail, 2 pass) | 9 | 127,033 | 2,000,896 | 1,468 | 106.7s |
| Grok (`grok-4.7`) | C# | — | 1 (0 fails) | 87 | 12,322 | 394,880 | 1,136 | 51.0s |
| Grok (`grok-4.7`, solo) | Trio | `7954f6d` | **1 (0 fails)** | 9 | 109,520 | 633,344 | **588** | **32.9s** |
| Qwen 4 35b (local `llamacpp`, solo) | Trio | `7954f6d` | **1 (0 fails)** | 9 | 13,506 | 54,101 | **1,334** | 65.3s |
| Qwen 4 35b (local `llamacpp`, solo) | C# | — | 1 (0 fails; 3 self-edits) | 60 | 1,645 | 19,333 | 1,755 | 43.5s |

**Honest takeaways from Step 1 alone:**
- **Output & size:** Trio used fewer output tokens on every model tested (`−56%` on Neon, `−48%` on Grok `7954f6d`, `−24%` on local Qwen 4 35b) and 9 lines vs 60–219 lines of WinForms.
- **Input cost on Step 1:** C# used fewer fresh input tokens on every model. Every model already knows C#; Trio pays a one-time ~36 KB reading cost (`SPEC.md` + `GRAMMAR.md`) on turn 1 — the exact risk pre-registered in `docs/EXPERIMENT.md`. Full 6-step runs test whether Steps 2–6 (small edits and a refusal) pay back that upfront read.
- **Places in `GRAMMAR.md` + `--help` / `--nouns` (`cc16237` → `7954f6d`):** Grok's wall time fell from `106.7s` to `32.9s` (faster than Grok C# at `51.0s`), output dropped from `1,468` to `588`, total input dropped `65%` (`2.13M → 743k`), and `--check` passed `2 of 2 held` on the first try.
- **Local 35B model:** Qwen 4 35b (`llamacpp`, zero API cost) wrote 9 lines once and passed `2 of 2 held` on its first `--check` (2 commands total, 0 failures). Its C# run compiled after 3 pre-build edits, but introduced a 32-bit signed `Environment.TickCount` wrap bug (negative uptime past 24.9 days) and flashes `00:00:00` until its first tick.
- **Accounting & excluded runs:** Token counts come from external session logs, never self-reported by the model. Neon reports fresh (non-cached) input separately from cache reads; Grok and `llamacpp` report total input including cache reads (`Fresh In = total input − cache read`). An earlier Neon `cc16237` dry run with GUI self-capture (`59,504` fresh in / `8,555` out / `135s`) exposed a screenshot-script confounder and led to tightening both briefs; one `opencode-cli` Deepseek dry run was aborted after its shell tool returned blank output.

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

## License
Apache-2.0. See `LICENSE`.
