# Trio, explained for an experienced programmer

*Written 7 December 2026, against the sources in this repository.*

## The one-paragraph version

Trio is a **declarative intention language** with no verbs. There are no
statements that *do* anything. A program, called a **field**, is an unordered
set of standing claims about what should be true, and where. A runtime, called
the **substrate**, holds those claims continuously true. It never executes
them in order. The closest familiar ideas are Kubernetes desired state,
React's reconciliation, and a constraint solver, but the surface is English
prose with a strict grammar instead of YAML or code. Trio also follows one
rule more strictly than any of those: **the runtime must name, in plain
sight, every claim it cannot hold.** It may never quietly drop one.

## The unit: a triad

Every statement has exactly three clauses:

```
there:   inside [reels]
that:    [a] for 3 seconds
result:  [opening] — the first reel
```

| clause   | role | programmer's analogy |
|----------|------|----------------------|
| `there:` | **a place**: where the claim stands, in space (`beneath the mini-month`, `inside [heading]`) or in time (`while [taking]`, `between [x] and [y]`) | the mount point / parent / scope |
| `that:`  | **the state held there**: names the thing and its modifiers | the desired state / the component |
| `result:`| **the evidence and a name**: `[opening]` becomes an identifier other intentions can reference; the prose after the dash is the promise it makes | the exported symbol plus its postcondition |

A field is a header plus a set of triads:

```
field: calendar

there:   the workspace, a slim column on the left
that:    the month at a glance, small, steppable
result:  the mini-month — the month's shape in the corner of the eye
...
```

**Order carries no meaning.** You can shuffle a field and get the same
program. The test suite does this on purpose (`tests/tape/shuffled`, a
shuffled calendar). Nothing in the grammar can say what happens first,
because nothing *happens*.

## What's deliberately missing

There is no `if`, no loop, no call, no assignment, no sequencing. Each one
is replaced by something else:

- **Conditions become bindings.** "The reels turning" stands
  `inside [reels], while [taking] or [sounding]`. You don't test whether
  recording is on. The intention only exists during that span.
- **Repetition becomes holding.** "This region shows that sound's shape" is
  held continuously, so no loop redraws it.
- **Sequence becomes geography.** "Then" is a place, not an instruction.
  In the video editor, `[opening], [closing], in turn` is a list whose
  members each start where the previous one ends. No piece states its own
  start time, so the author writes no arithmetic.
- **Algorithms become nouns.** An algorithm is a named thing, `[tape-echo]`,
  that material is held *in relation to* ("shaped by [tape-echo]"). It is
  never invoked.

## Places: the real type system

If you look for where the rigour lives, it's in `there:`.

**Four kinds of place, with three grades of promise** (`SPEC.md`):

1. **The world.** Screen, speakers, store, the hand. Fully held.
2. **The border.** Files and network doors. Held on our side only, so
   results may only speak of what crosses.
3. **Outside.** Other machines and services. Never held. A `there:` starting
   with `outside` may claim nothing beyond the border. The calendar's
   Google sync (`outside — Google's calendar`) is declared and honestly
   reported as unheld.
4. **The field itself.** Reflexive. Saving and copying a field are
   intentions whose place is a field.

**Places form a tree.** `inside [x]` makes an intention a child of the
intention named `[x]`. Trio is the root, fields are its children, and a
result's rooms are its children. Family words use *of* and never a
possessive: `the children of [x]`, with `the parent of`, `the siblings of`
and `the whole family of` reserved. This is deliberate: without
possessives there are no dotted paths, so no `a.b.c` chains can hide
coupling.

**Time is a place, not a fifth kind.** It cuts across all four:

- A **span** is stood *in*: `while [taking]`. Only a held intention mints a
  span. There is no free wall-clock time to point at.
- An **edge** is stood *on*: `after [taking]`, or `between [opening] and
  [closing]`. A plain cut in the video editor is a zero-width edge.
- A **wide edge** is stood *across*: `between [opening] and [closing],
  half a second wide` / `that: a dissolve`. The width belongs to the
  place. The `that` only names the thing. The older form,
  `a dissolve over half a second`, is now refused by name.
- **A clock is a held result too.** `minutes, in turn` is a noun, and
  "once a minute" means standing between one of them and the next.

**References are checked like a typed linker.** A `[name]` must resolve to
exactly one intention, of a kind the noun accepts, which is itself held.
Otherwise the referencing intention is unheld, *with a reason*:

> *its place [heading] is not held*
> *its time [taking] is not held*

**Failure cascades, and the cascade has a fixed point.** If `[heading]`
falls, the year and today's line, which stand inside it, fall with it. The
resolver re-runs until nothing changes, so declaration order still can't
matter.

## Reading a `that`: nouns with owned modifiers

The shared reader (`substrate/Words.cs`, about 290 lines) works like this:

1. Cut the `that` into pieces at commas and dashes. A leading `and` joins
   pieces and carries no meaning.
2. **The first piece must match a noun's head exactly**, as an anchored,
   whole-word match.
3. **Every other piece must be a modifier that this noun owns**, also
   matched whole. A word only has meaning inside its noun: "glowing" means
   something to the year and to nothing else.
4. Any piece nobody claims is **unread**. The whole intention is unheld, and
   the strip says why:
   > *heading: unread — the year glowing red*
5. **Values the substrate can't honour are refused, never clamped.**
   `four calendars` is unheld with *this substrate holds exactly 6*.

Two rules were "paid for by bugs" and are now structural:

- **Match whole words.** `tap` once matched inside `tape`, twice.
- **Read the `that`, not the `there`.** A place never summons a noun. The
  heading was once swallowed because its *place* mentioned the grid.

And the `result:` **never steers behaviour.** It is evidence and a name.
If moving a phrase from `result` to `that` would change the program, the
phrase was in the wrong clause.

## The honesty strip

Every running field shows a status line along the lines of
**"N of M intentions held / not holdable: …"**, naming each unheld
intention and its reason. Headless: `Trio.exe --check field.trio` settles
without a window and exits **0** if everything is held, or **2** if
something is unheld. That makes it CI-able.

The strip also drives development. The working protocol is:

1. Write the field you *want*, in prose.
2. Run it against the current substrate.
3. Read the confession: what it couldn't hold, and why.
4. Add only the primitive the confession asks for. Nothing speculative.

The grammar file (`GRAMMAR.md`) is therefore *harvested*, never designed
ahead of use. Every row in its vocabulary table was earned by a real
field, and the doc records which one.

## The substrate

- **Language:** C# 5, WinForms, about 9,800 lines across `substrate/*.cs`.
- **Build:** `build.cmd` uses the `csc.exe` that ships inside every Windows
  (.NET Framework 4). There's no SDK, no NuGet and no web engine. The
  output is one `Trio.exe`, wearing an icon that Trio drew itself from
  `fields/icon.trio`.
- **Hosted, not bare metal.** On Windows, the "world" is rented: a window is
  the workspace, `store/` is the store, the mouse is the hand, winmm/MCI is
  the tape deck, and FFmpeg is the video backend. The doctrine says
  promises held at the landlord's mercy must be reported as such.
- **Species.** The vocabulary is grouped into domains: Days (calendar),
  Instruments (vpd), Tape, Worlds (physics), Pictures, Matter (sand and
  water), Games, Desktop, Media, Labs, and Cut (video). Newer domains
  declare their nouns *as data* (`Noun`, `Modifier`, `Ref` in `Words.cs`).
  Older ones (vpd, birds) still use a legacy keyword chain and are next to
  migrate.
- **Portability claim.** A field never mentions a CPU, an API or a file
  format. Only substrates get ported. That's the design intent. With one
  Windows substrate, it hasn't yet been tested against a second one.

## What actually runs today

About 35 fields in `fields/`, including:

- **calendar.** 13/13 intentions held, notes persisted.
- **tape.** A two-track recorder. 11/11 held, with a level needle fed by
  a second waveIn handle (`Ear.cs`) because MCI refuses `status level`.
- **cut / cut-turn.** A bounded 1080p video editor on FFmpeg. The prose
  version (`cut-turn.trio`) builds the *identical* model to the token
  version (`cut-first.trio`), and every decoded export frame and the
  audio track hash identically.
- **pictures** (icon, cat, glass, drawing, glow). Declarative vector
  drawing in canvas hundredths, with rounded tiles, washes, strokes,
  traveling discs and halos with a specified falloff equation.
  PNG/ICO export.
- **Twenty smaller "species."** Pong, breakout, Conway's Life, a kanban
  board, a spreadsheet, a synth, an n-body orbit, waves, heat, an
  ecosystem, and others. A launcher field (`desk.trio`) lists every
  field as a door.
- **brace.** A field *about* Trio: its own clock, `the children of trio`
  while unkept, and autosave as an intention instead of a hidden service.
  It's an ordinary field with no privileged layer, and it writes only to
  its own places. It is mid-construction.

**Saving and copying are the same intention with a different place.**

```
there:   the project
that:    the state of [film]
result:  [kept] — the state of the app, frozen into this field each time it is saved

there:   a field at "cut-turn-second.trio"
that:    the state of [film]
result:  [second] — a duplicate: the same film, from then on its own
```

Ctrl+S in the editor writes the film back *as prose* into the field. If
the current state can't be said in prose (gaps, in-points, titles), the
save is refused by name rather than written lossily. This keeping is the
first `result` that is genuinely **checked**: frozen in memory, read
back, and compared.

## How to think about it, from things you know

| you know | Trio is like it in that… | but differs in that… |
|---|---|---|
| Kubernetes / Terraform | desired state, continuously reconciled | prose, not schemas; unholdable claims are first-class output, not errors in a log |
| React / Elm | the view is a function of declared state; no imperative drawing | no code at all in the program; behaviour lives in the substrate's nouns |
| Prolog / Datalog | unordered clauses; meaning from relations | no query/answer; resolution is about *holdability*, not truth search |
| CSS | places, stacking (`above [card]`), modifiers | no cascade by order or specificity; ambiguous overlap is refused, not guessed |
| Inform 7 | English-shaped syntax with a strict parser | not about interactive fiction; whole-phrase matching, no fuzzy NLP |
| a DSL over a framework | vocabulary is domain-specific per species | the frame (triad, places, honesty) is fixed across every domain |

## Honest limits

These are stated in the repo, not inferred:

- **Most `result:` clauses are still documentation.** The doctrine calls
  them checkable promises. Only the keeping is actually checked. This is
  the largest gap between doctrine and machine.
- **Strengths** (declared conflict resolution) exist in the spec, but no
  field has needed them yet.
- **Undo and presets** (the field as a place) are doctrine only. Keeping
  and copying are real.
- **The border outward** is missing: nothing talks to a network yet.
- **Expressiveness is bounded by the substrate's vocabulary.** A new kind
  of app usually costs C# primitives the first time. The bet is
  amortisation: icon cost five nouns, cat cost one, the next picture was
  expected to cost zero. A species is mature when new fields in it stop
  adding vocabulary.
- **The prose is a closed grammar, not natural language.** That's a
  feature (determinism, refusal by name), but you are writing in a
  dialect, and unknown phrasing is unheld, not guessed.
- **One substrate, one OS.** The portability claim hasn't been tested.

## Why bother

Three things that are unusual, and worth a professional's attention:

1. **Honesty as a language law.** "Can't do that, and here's which promise
   I'm breaking, by name" is a runtime contract, not a logging
   convention. Silent degradation is a spec violation.
2. **Order-free programs with structural scoping.** Space and time are
   both expressed as places in one tree, with typed references and
   fixed-point failure propagation. That removes whole classes of
   sequencing bugs by construction.
3. **A language shaped for humans and AI to co-author.** Prose triads are
   readable by both. The confession loop (write the wish, read what's
   missing, add exactly that) is a disciplined way to grow a system
   without speculative abstraction.

The long-term aim is an AI-native OS where the substrate is the only
mechanism and all software is fields. Today it's a working Windows
prototype with a calendar, a tape deck, a video editor, a drawing system
and twenty toys, all running on the same frame.

## Where to read next

- `SPEC.md`: the seed doctrine (68 lines).
- `GRAMMAR.md`: the harvested grammar and the field notes, with every law
  and the bug that paid for it.
- `fields/cut-turn.trio` and `fields/calendar.trio`: the two best examples.
- `substrate/Words.cs`: the shared reader, readable in one sitting.
- `docs/PICTURES.md`, `docs/CUT-LANGUAGE.md`: deep dives on two species.
