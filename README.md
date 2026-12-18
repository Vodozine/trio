# Trio

Trio is an **experimental programming language and the place its programs
run**. The same field runs as an app on an ordinary PC (Windows today) or as the
whole machine on a bare PC with no operating system. A small executable subset
works on both, growing toward the broader design.

Trio is a language with no verbs of doing. A program is a **field of standing
intentions** — each one a triad of `there:` (a place), `that:` (the state held
there), and `result:` (the observable evidence that proves it). Nothing
executes; a substrate holds the field continuously true. See `SPEC.md`.

**For engineers:** https://vodozine.github.io/trio/ (source: `docs/index.html`).

## Phase One — Figuring out how we speak

How little can you say to change the way an app looks while keeping what it does?
We asked for a clock icon and lost a working timer. That taught us more than a
successful render. A valid field can still miss the point.

**[Join the playground](docs/PHASE-ONE.md)** · [Run the countdown](fields/codex-countdown.trio) ·
[Report an experiment](https://github.com/Vodozine/trio/issues/new?template=experiment.md)

The current experiment lives in the **Rust desktop source on master**. From the
repository root with Rust and Cargo installed, try it without an AI service:

```sh
cargo run --manifest-path desktop/Cargo.toml -- --codex fields/codex-countdown.trio
```

Start it, pause it, change the field. Try to fool a check. Tell us what the
machine accepted, what you saw and what you meant. The [Codex design notes](docs/CODEX-V1.md)
describe a larger vocabulary than the desktop can run. The older Windows
examples below use a different reader.

## Where Trio runs

Trio runs on two substrates: the Windows one below, and `metal/`, which boots a
bare PC with **no operating system** — no kernel, no processes, no heap. On bare
metal it browses the web over HTTPS, keeps fields on its own disk, and asks a
language model on the local network for new fields in plain English. The model
answers in Trio text, never machine code, and anything it invents that the
machine can't hold is refused by name. See [Bare metal](#bare-metal-no-operating-system) below.

A third host, `desktop/`, puts that same Mother in a window on Windows and
Linux: the **application layer**. Install Trio, ask it for a field, and
Trio becomes whatever you asked for. See
[Mother on the desktop](#mother-on-the-desktop-the-application-layer) below.

**How trio was made.** Designed by Vodozine, co-authored with AI.

## Help wanted

Trio is open to contributors — whether you want to write fields, add runtime proofs,
clean up existing species, or build a new substrate.

- **Start here:** read [CONTRIBUTING.md](CONTRIBUTING.md) for the working loop
  (field first, read the confession, add only what it asks for, prove the result)
  and run `Trio.exe --harvest fields` to see every open gap and unproven result.
- **Starter tasks:** browse [`good first issue`](https://github.com/Vodozine/trio/issues?q=is%3Aissue+is%3Aopen+label%3A%22good+first+issue%22)
  (including no-code field writing and runtime proofs) and
  [`help wanted`](https://github.com/Vodozine/trio/issues?q=is%3Aissue+is%3Aopen+label%3A%22help+wanted%22)
  (a third substrate such as Linux/Raspberry Pi/web, interrupts and real USB
  hardware on bare metal, and migrating the remaining keyword-chain species).
- **Questions and design talk:** open a thread in
  [GitHub Discussions](https://github.com/Vodozine/trio/discussions).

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
Trio.exe --check --proofs some.trio   (plus one proof line per intention)
Trio.exe --check --strict some.trio   (also fail on any result not yet proven)
Trio.exe --harvest fields    (scan every field: broken, unheld, proof coverage, to-do)
Trio.exe --machine           (list the places this machine offers)
Trio.exe --nouns             (list the nouns and required places this build holds)
Trio.exe --help              (CLI usage)
```

Conformance suite (`tests/days/run.ps1`): **85 of 85** checks pass.
Runtime proof suite (`tests/proof/run.ps1`): **28 of 28** checks pass.

## Bare metal: no operating system

**Mother holds shared definitions.** A clock face can now be composed in Trio
and held once by Mother. Separate child fields refer to it without importing
its defining intentions. Replacing only Mother's definition changes all the
views while the saved child files remain byte-identical. The current proof
passes 40 host tests and 23 live local QEMU checks. This covers numeric/text
definitions in RAM; growing storage, parameters and mutable instances remain
ahead. See [shared definitions](docs/MOTHER-SHARED-DEFINITIONS.md),
[clock composition](docs/MOTHER-CLOCK-LANGUAGE.md), and the
[real AI pixel-cat proof](docs/MOTHER-CAT-PROOF.md).

`metal/` is a second substrate in `no_std` Rust plus a little assembly. It boots
a bare x86-64 PC from its own boot sector. Every `unsafe` line lives in
`metal/src/hands.rs` and `wake.s`; everything above the hands is safe Rust, and
there is no heap. What it holds today, each proved in QEMU and most of it live
on a bare x86-64 virtual machine:

- **Hands:** 800×600 VBE pixels, PS/2 keyboard and mouse, the CMOS clock, an
  IDE disk (`TRIOSTOR`), Intel `e1000` networking, and a tone out.
- **The web:** DHCP, DNS, TCP and HTTP/1.1 via `smoltcp`; HTTPS over TLS 1.3,
  falling back to TLS 1.2 only when 1.3 is refused, with ECDSA and RSA chains
  checked against 170 roots. Pages lay out as wrapped text with clickable
  links. gzip is refused as `[unheld-encoding]`.
- **Mother, the AI harness:** a one-line prompt. Bare metal sends the request
  to an OpenAI-compatible model on the LAN (we use a local Qwen 4 35B under
  `llama.cpp`), reads back Trio text, and settles it as a live field in RAM.
  `F2` keeps it on disk, `Esc` tosses it, `F3` lists kept fields, `F4` opens a
  chat dock where the model answers in plain English and admits what the
  machine can't hold. Proved live: creation and keeping 10/10, two-field
  workspaces 10/10, browser + chat 7/7.
- **Days:** the calendar's month grid, lifted word for word from
  `fields/calendar.trio`, holds 5 of 5 on both substrates (QEMU 10/10).

**Honest limits.** The model is not on the bare machine; it runs on another
computer, and the hop to it is plain HTTP, so keep it on a trusted LAN. Fields
are capped at 8 KB. The machine still polls instead of sleeping on interrupts,
and the bare-metal reader is a second copy of the Windows one, not shared code.

Build an image with `python metal/make-image.py fields/mother.trio` (stable Rust
with `rustup target add x86_64-unknown-none`, plus Python). Maps for each hand: `docs/METAL-HANDS.md`,
`docs/METAL-BROWSER-HANDS.md`, `docs/METAL-MOTHER-HANDS.md`,
`docs/METAL-MOTHER-CHAT.md`, `docs/METAL-DAYS-HANDS.md`,
`docs/METAL-SOUND-HANDS.md`.

## Mother on the desktop: the application layer

**Metal is not stopped.** Trio has one author. When the work moves away from
`metal/` for a while, that is play, not an ending, and metal picks up again
where it left off. Right now the play is the application layer.

The idea: install Trio on an ordinary computer, ask it in plain words for
what you want, and the AI writes a field that Trio holds, so `trio` becomes
whatever you asked for. The AI writes only fields, never substrate code.
A field arrives and runs at once; `F2` keeps it.

`desktop/` is a Rust program that compiles metal's own reader and Mother
**unchanged**, through `#[path]` to `metal/src`. It brings only its own
hands, the parts that touch the machine:

- **Hands:** a window instead of VBE (via `minifb`). Keys and the pointer
  reach Mother as the same PS/2 bytes metal reads, so Mother cannot tell
  the difference. A file of 512-byte sectors (`--store`) stands in for the
  disk, and the font is the same public-domain VGA font QEMU's BIOS gives
  metal.
- **Border:** the operating system's TCP, with `rustls` for HTTPS.
- **Ships:** not yet. A native ship is refused by name.

Proved on Windows and Linux (Ubuntu 24.04, under Xvfb) with the same smoke
test, `desktop/smoke.py`. A scripted hand types `clock`, Mother asks a
mock AI, and the clock field settles, 1 of 1 held, drawn identically on
both. Mac is waiting for a Mac to test on.

**AI doors.** `fields/mother-desktop.trio` puts Mother's AI behind doors in
`there: the border`: a model on this computer and OpenRouter, each naming
its model, and `one of [local], [openrouter]`, the hand holding one (F6 or
`/door name`). Press F8 (or type `/door set`) to set a door's address, model, and optional key right inside the app without editing a field; Mother saves the door settings in her store and remembers them on the next start. A door that opens with a key asks the hand for it once and
keeps it in Trio's store, never in a field, and never over plain http. The
field holds 4 of 5. The ChatGPT door is refused by name until its sign-in
way is decided. The words live in metal's reader, so bare metal holds them
too. Proved with `desktop/doors.py` (23/23 on Windows) and metal's
host tests; see GRAMMAR.md, "doors in the border". On each ask, Mother builds the AI's instructions from what she actually holds — her host, machine offers, saved shelf fields, and installed `[mother.<name>]` definitions — rather than a fixed list (proved with `desktop/prompt.py`, 9/9 on Windows).

**Teach Mother.** Trio desktop can hold one field or combine multiple saved fields on Mother's shelf so a user can slowly grow their own big field. When you ask for something Mother does not hold yet, press F9 or type `/teach <topic>`: Trio creates a self-contained lesson folder (`LESSON.md`, `lesson.trio`, `AGENT_PROMPT.txt`, `submit-pr.md`) in your Trio data folder capturing the ask and what Mother holds, ready for any AI coding agent. When the lesson works, type `/pr` to open a pre-filled GitHub Pull Request proposing `fields/<slug>.trio` to `Vodozine/trio`. Proved with `desktop/teach.py` (9/9 on Windows).

**The razor and the eraser.** The video editor is a grammar farm, and its
words have no verbs. `fields/video-editor-razor.trio` holds a film, a reel,
pieces in turn, and `a razor` and `an eraser` standing at `the hand, over
[reels]`. A press with the razor leaves an edge: two pieces in turn, the
second `N seconds into` its reel. A press with the eraser leaves `black for
N seconds`. Each press rewrites the field's own words, and F2 keeps them.
Proved with `desktop/razor.py` (27/27 on Windows and Linux); see
GRAMMAR.md, "the razor and the eraser" and "no verbs".

Build with `cargo build --release` in `desktop/`, then run `trio-desktop`.
The program alone is enough: with no field named it holds Mother's desktop
field, which is built in, and keeps her store in the user's own data folder
(`%APPDATA%\Trio` on Windows, `~/.local/share/trio` on Linux). A field and a
store can still be named: `trio-desktop [field.trio] [--store path]`.

## Runtime proofs and the harvester

`--check` doesn't stop at parsing. It runs each species' mechanism headlessly and
gives every held result a verdict: **proven** (the runtime tested the claim and it
held), **unverified** (no proof yet, said plainly), or **broken** (the runtime caught
the field lying; exit 2). Checks never write to `store\`: brace proves its autosave in
a scratch folder, and the browser proves itself against a loopback server on
`127.0.0.1`, never the real remote.

```
$ Trio.exe --check tests\proof\sand-always-flat.trio
sand-always-flat: 2 of 2 intentions held  ·  broken results: “the water” (water does
not level across separated basins (29 left vs 0 right) — “always flat in the end” is
false for trapped water)  ·  results: 1 proven, 1 broken
exit 2
```

That one was a real lie in our own `fields/sand.trio`, caught on the first run.

`Trio.exe --harvest fields` runs every field and lists broken results, unheld grammar
gaps, proof coverage per species, and the unverified result lines waiting for a proof.
Today **59 of 242** held results are runtime-proven (picture 41/41, browser 6/6,
brace 3/3, matter 6/8, cut 2/39, tape 1/12; most other species 0). The harvester is
how the grammar keeps growing: whatever we build, its gaps and unproven claims land on
that list. See [CONTRIBUTING.md](CONTRIBUTING.md) and the field notes at the end of
`GRAMMAR.md`.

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

## Experiment 1 — Trio vs C# benchmark (7–8 December 2026)

Protocol and pre-registered predictions: [`docs/EXPERIMENT.md`](docs/EXPERIMENT.md)
(Experiment 2 — browser — pre-registered in [`docs/EXPERIMENT-2.md`](docs/EXPERIMENT-2.md);
live summary on https://vodozine.github.io/trio/).

We completed **7 full 6-step scored runs across 3 fully paired models** on a
frozen standalone kit (`7468e0e`: build a clock + uptime window, three
iterative edits, an impossible-location refusal test, and a read-back
description), with external session usage logs and a rendered window capture at
every step. Sol C# was not run due to provider quota; with three full provider
pairs showing the same curve, Experiment 1 is closed.

| Model | Arm | Score (render-checked) | Lines | Fresh In* | Output | Active Time | Notes |
|---|---|---|---:|---:|---:|---:|---|
| Sol (`gpt-6.2-sol`) | Trio | **PASS 6/6** | 13 | 2,208,140* | 1,367 | 92.9s | 4 checks (0 fail); clean Step 5 refusal; S1–S4 renders pass |
| Opus (`claude-code`) | C# | **PASS 6/6** | 94 | 68,585 | 5,050 | 74.0s | 4 builds (0 fail); `GetTickCount64`; T1–T6 scored |
| Opus (`claude-code`) | Trio | **PASS 6/6** | 13 | 87,795 | **3,002** | **61.4s** | 0 fails; −41% output, −17% time; +28% fresh in (doc read) |
| Qwen 4 35b (local `llamacpp`) | C# | **FAIL 1/6** | 101 | 11,186 | 5,988 | 155.1s | 0 compiler errors, but labels clipped to `"Uptim"` off-centre; Step 6 wrong |
| Qwen 4 35b (local `llamacpp`) | Trio | **PASS 6/6** | 13 | 30,260 | **2,580** | **132.2s** | 0 fails; −57% output, −15% time; self-repaired S4 before reporting |
| Grok (`grok-4.7`) | C# | **PASS 6/6** | 127 | 217,651* | 2,811 | **113.3s** | 4 builds (0 fail); `GetTickCount64`; pause before T5 caused ~98k cache-miss fresh in |
| Grok (`grok-4.7`) | Trio | **PASS 6/6** | 13 | 245,121* | **1,351** | 127.1s | Lowest output of any run (−52% vs Grok C#); 6 cmds (0 fail); clean refusal, no offer |

**What Experiment 1 measured:**
- **Geography protects weaker models:** Local `Qwen 4 35b` compiled C# four times with zero compiler errors yet shipped `100×23` labels clipped to `"Uptim"` and off-centre left — and falsely claimed in Step 6 that the window was centred and readable. In Trio, the substrate places intentions by geography, so every model produced the exact same clean layout and scored 6/6.
- **Render every step:** Code inspection alone missed Qwen's layout bug. Every step build is captured on screen; clipped or misplaced windows fail the step, and Step 6 must match the render.
- **Measured across all 3 paired models — output down, upfront input up:** Trio scored **4/4** clean passes; output tokens were lower by **41–57%** on every paired model (`Opus −41%`, `Grok −52%`, `Qwen −57%`), code was 7–10× shorter (`13` vs `94–127` lines), and active time was ~15% lower on Opus and Qwen (Grok was slightly faster in C#: `113.3s` vs `127.1s`). However, every cold Trio chat reads `SPEC.md` + `GRAMMAR.md` once (~36 KB), raising fresh input on all 3 pairs. On a short 6-step task, that one-time read outweighs the output saving; proving total-token savings takes longer sessions (or a smaller/cached grammar) where the upfront cost amortises.
- **\* Within-model fresh input only:** Agent harness overhead dominates fresh input (`Grok` carries ~385k context per turn; `Sol` 2.2M fresh across the session), and Grok C# had a pause before Turn 5 that expired its prompt cache (~98k fresh on T5 alone). Compare fresh input only within the same model (`Fresh In = inputTokens − cacheReadTokens`; active time = sum of per-turn wall times).

### Earlier Step 1 pre-flight dry runs (7 December 2026)

Before Wave 1 scoring, we ran externally monitored Step 1 pre-flight dry runs on clean briefs with isolated frozen kits (`cc16237` and `7954f6d`):

| Model | Arm | Kit | Checks / Builds | Lines | Fresh In | Cache Read | Output | Wall |
|---|---|---|---:|---:|---:|---:|---:|---:|
| Neon (`gemini-4-neon-medium`) | Trio | `cc16237` | 2 (1 fail, 1 pass) | 9 | 49,445 | 229,830 | 4,844 | 77.0s |
| Neon (`gemini-4-neon-medium`) | C# | — | 1 (0 fails; 2 self-edits) | 219 | 39,672 | 129,678 | 10,995 | 98.2s |
| Grok (`grok-4.7`) | Trio | `cc16237` | 3 (1 fail, 2 pass) | 9 | 127,033 | 2,000,896 | 1,468 | 106.7s |
| Grok (`grok-4.7`) | C# | — | 1 (0 fails) | 87 | 12,322 | 394,880 | 1,136 | 51.0s |
| Grok (`grok-4.7`, solo) | Trio | `7954f6d` | **1 (0 fails)** | 9 | 109,520 | 633,344 | **588** | **32.9s** |
| Qwen 4 35b (local `llamacpp`, solo) | Trio | `7954f6d` | **1 (0 fails)** | 9 | 13,506 | 54,101 | **1,334** | 65.3s |
| Qwen 4 35b (local `llamacpp`, solo) | C# | — | 1 (0 fails; 3 self-edits) | 60 | 1,645 | 19,333 | 1,755 | 43.5s |

Documenting places in `GRAMMAR.md` and adding `--help` / `--nouns` (`cc16237` → `7954f6d`) dropped Grok's Step 1 wall time from `106.7s` to `32.9s`, output from `1,468` to `588`, and total input by `65%` with zero wrong turns. Excluded dry runs: one earlier Neon `cc16237` run with GUI self-capture (`59,504` fresh in / `8,555` out / `135s`) that exposed a screenshot confounder, and one `opencode-cli` Deepseek run aborted after its shell tool returned blank output.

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
