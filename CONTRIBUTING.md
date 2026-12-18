# Contributing to trio

Trio is built one way, and it's not the usual way: **nothing is designed ahead.** Every
word in the grammar, every noun in the substrate and every runtime proof was asked for
by a real field first. This page explains that loop, the tools that drive it, and how
to pick something to work on.

If you read nothing else, read **The loop** and **Before you open a pull request**.

## Phase One welcomes experiments

**[Figuring out how we speak](docs/PHASE-ONE.md)** is the current research
phase. Bring an awkward request, a smaller way to say something, a misleading
success or a refusal that helped you try again. A reproducible observation is a
contribution in its own right. [Share one here](https://github.com/Vodozine/trio/issues/new?template=experiment.md).

For the Rust Codex playground use the desktop commands in that guide. The
classic Windows loop below uses a different reader. When proposing a change
to Codex, show the field that needed it and try the same rule in a second,
unrelated field. Keep application names out of the primitives.

---

## The fixed frame

A few things never change, whatever you build:

- **Triads.** A program is a field of intentions, each one `there:` (a place),
  `that:` (what is held there) and `result:` (the evidence it holds).
- **No verbs of doing.** Order, time and control flow are written as places
  (`after [x]`, `between [a] and [b]`, `inside [x]`), never as steps.
- **The runtime confesses.** Anything a substrate can't hold is named in the honesty
  strip, in a sentence. Silent degradation is a bug, never a fallback.
- **Results are claims the runtime should prove**, and it says plainly when it hasn't.

Everything else (nouns, phrasing, substrates, proofs) is open, as long as a field asked for it.

---

## The loop

This is how every piece of trio has been made, and how we expect contributions to be made:

1. **Write the field you wish existed.** Plain triads, no code. Put a draft anywhere
   (`tests/<area>/` is fine). Don't bend the prose to fit what the substrate can do
   today; write what you mean.
2. **Run it and read the confession.**
   ```
   Trio.exe --check my.trio
   ```
   The strip says `N of M intentions held` and names every gap: an unknown noun, a
   place that isn't allowed, a reference that doesn't resolve.
3. **Add only what the confession asks for.** A new noun, a new modifier, a new place
   rule, in the smallest form that makes that one intention hold. If the confession
   didn't ask for it, it doesn't go in.
4. **Make the result checkable.** Write the `result:` line as a promise someone could
   test (`none lost`, `once a minute`, `flowing to the window's width`).
5. **Make the runtime prove it.** Add a runtime proof so `--check --proofs` marks the
   result `PROVEN` (see *Runtime proofs* below). Then write a **hostile field**, a copy
   that tells a lie, and show the runtime catches it as `BROKEN`.
6. **Record the law.** Add a short entry to `GRAMMAR.md`: which field earned the word,
   what it means, what it refuses, and the bug or surprise that paid for it.
7. **Run the suites** and open a pull request.

A second, very different field should stress any new rule before it moves into shared
code (`substrate/Words.cs`, `substrate/Proof.cs`). One field earns a word; two fields
make it general.

---

## Three verdicts: proven, unverified, broken

`Trio.exe --check` doesn't just parse a field. For every held intention it gives the
result one of three verdicts:

| Verdict | Meaning |
|---|---|
| **proven** | The runtime ran the mechanism and the claim in `result:` held. |
| **unverified** | The intention holds, but no runtime proof exists yet, or the prose isn't a claim we can read. Honest, not a failure. |
| **broken** | The runtime tested the claim and caught a lie. Exit code 2. |

```
Trio.exe --check field.trio             strip only; exit 0 ok, 2 unheld or broken
Trio.exe --check --proofs field.trio    one evidence line per intention
Trio.exe --check --strict field.trio    also fails (exit 2) on any unverified result
```

The first run of this stage caught a real lie in our own sand field. `fields/sand.trio`
said water is "always flat in the end", but in a basin split by a stone wall it isn't
(29 grains trapped on one side, 0 on the other). The runtime marked it broken; the field
now claims what the physics actually does, and the old claim lives on as a hostile test.

---

## The harvester: finding something to do

```
Trio.exe --harvest fields            scan every field
Trio.exe --harvest my-draft.trio     scan one draft
Trio.exe --harvest --all fields      list every unverified line, not just the first 15
```

It runs every field headlessly and prints four lists. Each one is a to-do list:

1. **Broken results.** A field claims something the runtime disproved. Fix the field's
   claim, or fix the substrate if the claim is right. Should always be empty on `master`.
2. **Unheld grammar gaps**, grouped by confession. Each distinct confession is a word
   or rule some field wants. This is where grammar comes from.
3. **Proof coverage by species.** How many results each species proves. A species at
   `0/7` is an open invitation.
4. **Unverified results to harvest.** The exact `result:` lines waiting for a proof,
   field by field.

At the time of writing, 59 of 242 held results in `fields/` (24.4%) are runtime-proven:
picture 41/41, browser 6/6, brace 3/3, matter 6/8, cut 2/39, tape 1/12. Most other
species are 0. Run the harvester yourself for the current numbers.

**The habit we want:** run `--harvest` on whatever you're working on, as you work.
Building a browser feature, a brace rule or a new game? Its gaps and unverified results
show up here, and they become the next grammar and the next proofs, instead of being
noticed months later.

---

## Runtime proofs

Proofs live in `substrate/Proof.cs` (matter, pictures, keeping, the harvester) and
`substrate/ProofBrowserBrace.cs` (browser, brace). Each species has one check function
that runs its mechanism once, then reads each `result:` piece against what happened.

Rules every proof follows:

- **No side effects.** A check never writes to `store\`, never starts a timer, never
  touches the network beyond this machine. Brace proves its autosave inside a scratch
  folder (`TrioPaths.StandIn`); the browser proves itself against a one-shot loopback
  server on `127.0.0.1`, never the real remote.
- **Run the code the window runs.** Drive the real panel or engine, not a copy of its
  logic. If the logic is buried in a UI event, lift it into one small shared piece
  (as `BraceClock.Edge` is now), and let the window and the proof both call it.
- **Denials before affirmations.** Check refusals first. "A recovery copy of every
  field" contains the honest words "recovery copy", and a reader that matched those
  first let the lie through. Its hostile fixture caught that bug.
- **Say what isn't proven.** If a proof can't wait a real minute or can't reach the real
  remote, the evidence line says so.
- **Deterministic.** Fixed seeds, fixed fixtures, no timing races.
- **Every new readable claim gets a hostile fixture** in `tests/proof/` that must exit 2.

---

## Before you open a pull request

Everything builds on Windows with the C# compiler that ships with Windows. No SDK needed.

```powershell
build.cmd
powershell -NoProfile -ExecutionPolicy Bypass -File tests/days/run.ps1      # conformance (always)
powershell -NoProfile -ExecutionPolicy Bypass -File tests/proof/run.ps1     # proofs + harvester (always)
```

Then the suites for what you touched:

| You touched | Also run |
|---|---|
| pictures, glow | `tools/test-pictures.ps1`, `tools/test-glow-contract.ps1` |
| browser, border, flow | `tools/test-browser.ps1`, `tools/test-border.ps1`, `tools/test-flow.ps1` |
| species, sand, games | `tools/cut-media/test-host.ps1` |
| cut | see `docs/CUT-VERIFICATION.md` |

Checklist:

- [ ] The field came first, and the change is only what its confession asked for.
- [ ] `--check` on your field: everything held, or the gaps named honestly.
- [ ] New readable claims have a proof **and** a hostile fixture that exits 2.
- [ ] `Trio.exe --harvest fields` shows **0 broken**.
- [ ] `--check` still writes nothing to `store\`.
- [ ] A short `GRAMMAR.md` entry if you added a word, a rule or a proof.
- [ ] Your description says what is proven, what is unverified, and what you didn't test.

---

## Ways to help, easiest first

- **Write fields that break things.** No C# needed. Write a field that says something
  true in a way the grammar refuses, or a hostile field whose result lies and isn't
  caught yet. Either one is a bug report the harvester can read.
- **Prove an unverified species.** Pick one from the harvester at `0/N` (calendar,
  tape, the games, the labs) and give its results runtime proofs.
- **Grow a noun** that a real field is asking for in harvester list 2.
- **Substrates.** A third substrate (web, WebGPU), and the bare-metal hands in `metal/`
  (see `docs/METAL-HANDS.md`).

Not sure where something fits? Open an issue with the field and its confession pasted
in. That's the most useful issue you can write here.

---

## Where things live

| Path | What |
|---|---|
| `SPEC.md` | the seed doctrine (short; read first) |
| `GRAMMAR.md` | every harvested word and rule, with the field that earned it |
| `fields/` | the living fields (the apps) |
| `substrate/Words.cs` | the shared grammar reader |
| `substrate/Proof.cs`, `ProofBrowserBrace.cs` | runtime proofs and the harvester |
| `substrate/*.cs` | species: their nouns, places and engines |
| `tests/days/` | conformance: a field plus the exact confession it must give |
| `tests/proof/` | proof and harvester checks, including hostile fixtures |
| `metal/` | the bare-metal substrate (Rust, no OS) |

---

## AI-assisted work

Trio is designed by Vodozine and co-authored with AI, and AI-assisted contributions
are welcome. The confession and the proofs exist so that a person can judge the work
without reading all the code. You are still responsible for it: read the confession,
read the evidence lines, and say in your pull request what you checked yourself.

## License

By contributing, you agree your contribution is licensed under Apache-2.0, the same as
the project (see `LICENSE`).
