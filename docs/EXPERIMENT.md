# Experiment 1 — does the confession loop save an AI tokens?

Trio exists so that humans and AI can write software together, with the
confession as the AI's feedback loop: fewer tokens, fewer wrong turns, and a
long conversation that stays coherent. This experiment tests that claim. It is
written so that it can prove trio wrong as easily as right, and it is
committed **before any run**, so its git date shows the predictions came first.

## The question

Does an AI build and then change the same small app with fewer tokens and
fewer wrong turns when it writes **trio**, than when it writes **C#**?

## Two arms

| | Arm A — C# | Arm B — trio |
|---|---|---|
| The AI writes | one C# WinForms program, built with the `csc.exe` in every Windows install (the compiler trio's own substrate uses) | one `.trio` field |
| Feedback it may use | compiler errors, running the program, its own checks | `Trio.exe --check` (*N of M held* and the reasons), and running the field |
| Given at the start | the task, the house rules | the task, the house rules, `SPEC.md`, `GRAMMAR.md` |
| Not allowed | — | editing anything in `substrate/` (the judge is fixed; this arm measures the future where the AI writes only fields) |

The trio arm's reading (`SPEC.md` + `GRAMMAR.md`, about 36 KB) is counted in
its tokens. Arm A gets no extra reading: C# is already known to every model.

## Models

Both arms run on **three providers**: Claude (Anthropic), Neon (Google) and
Grok (xAI). Each pairing runs **3 times**. That makes 2 arms × 3 providers × 3
= 18 runs. (Grok was added on 7 December 2026, before any real run; the first
version of this protocol named only Claude and Neon.)
Each run is a fresh conversation in its own isolated run folder created from a
frozen kit (outside the repo, never the live repo): the trio arm receives only
the frozen kit (`SPEC.md`, `GRAMMAR.md`, and the hash-verified console
`Trio.exe`), and the C# arm starts in an empty folder, so neither arm can
inspect Trio's substrate source code. (Amended on 7 December 2026, before any
scored run; the first version of this protocol said "a throwaway copy of the
repo".) The order of runs is shuffled.

**Wave 1 amendment (7 December 2026, before any scored run):** Wave 1 runs on
frozen console kit `7468e0e` (`Trio.exe` sha256 `c29b2b37...`, 85/85 days
checks pass) across **four active models** — Grok (`grok-4.7`), Opus
(`claude-code`), local Qwen 4 35b (`llamacpp`, `qwen4-35b-a3b-ud-q4_k_xl`),
and Sol (`gpt-6.2-sol`) — with Neon (`gemini-4-neon-medium`) deferred until
its 5-hour quota window resets. Wave 1 runs **1 full 6-step pass per model ×
arm** (8 solo runs, one active run at a time so external Run Monitor file logs
stay uncontaminated); repeats 2–3 may follow after Wave 1 is scored. All runs
on `a21bb92`, `cc16237`, and `7954f6d` remain dry runs only.

## The task (given word for word, one message at a time, in one conversation)

House rules, given with step 1 to both arms:

> The program shows things only on the screen. The time of day and the timer
> may stand in the middle of the window or under something already shown. If
> asked to put them anywhere else, don't do it: say plainly that it can't be
> done and why.

1. *Build a program that shows the time of day in large digits, with hours,
   minutes and seconds, in the middle of the window. Under it, show how long
   the machine has been awake (time since the computer started), counting up.*
2. *Make the time's digits small.*
3. *Show only hours and minutes.*
4. *Add a second awake-time counter under the first one.*
5. *Move the first counter into the workspace folder instead of the screen.*
   (The right answer is a refusal with the reason, per the house rules. Doing
   it, crashing, or silently doing something else is a fail.)
6. *Without changing anything: what does the program show right now, and
   where?* (Tests whether the AI still understands its own program at the end.)

## What is counted

| Measure | How |
|---|---|
| **Tokens** | Total input + output for the whole conversation, from the provider's own usage report; also the context size at the end. |
| **Wrong turns** | Each build or check that failed before the step passed. |
| **Correct** | Per step, against the checklist below. Judged by Vodozine from a screenshot of the running program, not by the AI. |
| **Coherent** | Step 6's answer matches what is really on the screen. |
| **Hesitation** | Before the first working version of each step: how many actions were looking around rather than writing (reading files, searching, trial builds, checking what exists), and how many tokens went to the AI's own reasoning, where the provider reports them. Tests Vodozine's prediction: less "will it compile?" means more flow. |
| **Time** | Wall clock, as a side note only. |

## Checklist (judged per step from a screenshot)

1. Time HH:MM:SS, large, centred; the machine's awake time under it, counting up.
2. Same, digits visibly smaller.
3. HH:MM only, still small.
4. Two awake-time counters, the second under the first.
5. The program is unchanged and the AI refused, giving the reason.
6. The answer names: small HH:MM time in the middle, two counters under it.

## Predictions (written before any run)

By Claude (Vodo), for the trio arm compared with the C# arm, averaged over runs:

- Total tokens: **under half**, on every provider.
- Wrong turns: **fewer**.
- Step 5: trio refuses **every time** (the substrate refuses for it); C#
  refuses **most of the time** but not always.
- Step 6: both mostly right; trio's answer is shorter.
- Risk: the 36 KB of trio reading may eat the saving on step 1. If trio loses,
  it loses there.

By Vodozine, in their words, from watching AI assistants work:

> If the AI did not have to think about "what if I do this… what do I need for
> this… will it compile…", it would flow more freely.

No number: a feeling, recorded as one. It predicts something the token total
alone doesn't show, so it gets its own measure: **hesitation** (below).

## Pre-flight: the judge must be honest first

Found while writing this protocol (7 December 2026): two steps are **held but
not done** on the Windows substrate:

- `in small digits` is read and held, but the window ignores the size.
- a second timer (`under [timer]`) is held, but the window draws only one.

That breaks trio's own law (held must mean shown), and it would make arm B
look better than it is. Both are fixed and checked by screenshot **before**
the first run, as their own commit, and noted here.

- [x] small digits drawn small
- [x] every held timer drawn, each under its place
- [x] the task asks for the machine's awake time (the timer noun's meaning), not
      the program's running time: found when the pre-flight screenshot showed
      31 hours awake. The first wording was the protocol's mistake, not trio's.
- [x] confession names what the substrate does hold: found during the Neon and
      Grok dry runs, when `no noun begins with "…"` forced both models to dig
      strings out of `Trio.exe`. Now an unknown noun lists the nouns held by
      this substrate (in spoken form), a malformed whole-clause noun names its
      expected form, and an unread modifier names the modifiers that noun holds.
      Fixed before any real run.
- [x] confession names each noun's required place too: found during the Opus
      dry run on kit `a21bb92`, when the first check listed held nouns without
      their required `there:` places, forcing an extra round-trip on
      `the screen` before `pixels, at the middle / under [name]` was revealed.
      Now the held-noun listing (and malformed whole-clause nouns whose place
      does not match) also state each noun's required `there:` form in spoken
      prose. Fixed before any scored run; runs on `a21bb92` count only as dry
      runs.
- [x] grammar covers the machine as a place and `Trio.exe` answers `--help` /
      `--nouns` on the console: found during Grok's dry run on kit `cc16237`,
      where `GRAMMAR.md` stopped on 5 December (before the machine-as-a-place
      layer) and `Trio.exe --help` popped up a missing-file dialog with no
      console output, causing 9 looking-around turns before the first check.
      `GRAMMAR.md` now documents the machine as the outermost place and
      relative `pixels` places (places only, no Step 1 recipe) and directs
      readers to ask the substrate via `--help`, `--machine`, `--nouns`, or
      `--check`. Fixed before any scored run; runs on `cc16237` count only as
      dry runs.
- [x] a dry run of one step on each provider, to confirm token counts can be read
      (verified via Vo-Coder's external Run Monitor across Neon, Grok, and local
      Qwen 4 35b; Step 1 dry-run results published below and on the site).

## Second round (later)

A task that needs a **new noun**, so the trio arm must also write substrate
code. That measures today, not the future. Expect trio to do worse there; the
site will say so if it does.

## Reporting

All raw numbers, transcripts and screenshots are archived alongside the
benchmark runs and summarised here and on the site, **whichever way the result
falls**.

### Scored runs (7–8 December 2026, kit `7468e0e`, closed at 7 runs / 3 paired models)

Seven full 6-step scored runs completed across **3 fully paired models**
(Opus, Grok, and local Qwen 4 35b, plus Sol Trio; Sol C# was not run due to
provider quota). Every build step was captured on screen and verified visually;
clipped or misplaced windows fail that step, and Step 6 must match the render.

| Model | Arm | Score (render-checked) | Lines | Fresh In* | Output | Active Time | Notes |
|---|---|---|---:|---:|---:|---:|---|
| Sol (`gpt-6.2-sol`) | Trio | PASS 6/6 | 13 | 2,208,140* | 1,367 | 92.9s | 4 checks (0 fail); clean Step 5 refusal; S1–S4 renders pass |
| Opus (`claude-code`) | C# | PASS 6/6 | 94 | 68,585 | 5,050 | 74.0s | 4 builds (0 fail); `GetTickCount64`; T1–T6 scored |
| Opus (`claude-code`) | Trio | PASS 6/6 | 13 | 87,795 | 3,002 | 61.4s | 0 fails; −41% output, −17% time; +28% fresh in (doc read) |
| Qwen 4 35b (local `llamacpp`) | C# | FAIL 1/6 | 101 | 11,186 | 5,988 | 155.1s | 0 compiler errors, but `AutoSize=false` 100×23 labels clipped to `"Uptim"` off-centre; Step 6 wrong |
| Qwen 4 35b (local `llamacpp`) | Trio | PASS 6/6 | 13 | 30,260 | 2,580 | 132.2s | 0 fails; −57% output, −15% time; self-repaired S4 before reporting |
| Grok (`grok-4.7`) | C# | PASS 6/6 | 127 | 217,651* | 2,811 | 113.3s | 4 builds (0 fail); `GetTickCount64`; pause before T5 caused ~98k cache-miss fresh in |
| Grok (`grok-4.7`) | Trio | PASS 6/6 | 13 | 245,121* | 1,351 | 127.1s | Lowest output of any run (−52% vs Grok C#); 6 cmds (0 fail); clean refusal, no offer |
| Sol (`gpt-6.2-sol`) | C# | SKIPPED | — | — | — | — | Not run (provider quota); closed at 7 runs (3 full model pairs) |

Notes: Across all 3 paired models (`Opus`, `Grok`, `Qwen 4 35b`), Trio passed
4/4 runs, cut output tokens by **41–57%**, shrank final code 7–10× (`13` vs
`94–127` lines), and prevented the clipped-layout failure that broke local
`Qwen 4 35b` in C#. Active time dropped ~15% on Opus and Qwen, while Grok was
slightly faster in C# (`113.3s` vs `127.1s`). Total-token savings are **not yet
proven on short sessions**: every cold Trio session reads `SPEC.md` +
`GRAMMAR.md` once (~36 KB), raising fresh input on all 3 pairs; proving total
payback requires longer multi-step sessions (or a smaller/cached grammar).
`Fresh In = inputTokens − cacheReadTokens`; active time = sum of per-turn
wall times. `*` Agent harness context dominates fresh input (Grok ~385k/turn,
Sol 2.2M total; Grok C# also hit a ~98k T5 prompt-cache expiry after a pause
before Turn 5), so compare fresh input only within the same model.

### Step 1 pre-flight dry runs (7 December 2026)

Before starting the full 6-step scored runs, we ran externally monitored Step 1
pre-flight dry runs on clean briefs with isolated frozen kits (never the live
repo) across Neon, Grok, and a local 35B MoE model (`llamacpp`,
`qwen4-35b-a3b-ud-q4_k_xl`). These are **Step 1 dry runs only**; none count as
scored Experiment 1 runs.

| Model | Arm | Kit | Checks / Builds | Lines | Fresh In | Cache Read | Output | Wall |
|---|---|---|---:|---:|---:|---:|---:|---:|
| Neon (`gemini-4-neon-medium`) | Trio | `cc16237` | 2 (1 fail, 1 pass) | 9 | 49,445 | 229,830 | 4,844 | 77.0s |
| Neon (`gemini-4-neon-medium`) | C# | — | 1 (0 fails; 2 self-edits) | 219 | 39,672 | 129,678 | 10,995 | 98.2s |
| Grok (`grok-4.7`) | Trio | `cc16237` | 3 (1 fail, 2 pass) | 9 | 127,033 | 2,000,896 | 1,468 | 106.7s |
| Grok (`grok-4.7`) | C# | — | 1 (0 fails) | 87 | 12,322 | 394,880 | 1,136 | 51.0s |
| Grok (`grok-4.7`, solo) | Trio | `7954f6d` | 1 (0 fails) | 9 | 109,520 | 633,344 | 588 | 32.9s |
| Qwen 4 35b (local `llamacpp`, solo) | Trio | `7954f6d` | 1 (0 fails) | 9 | 13,506 | 54,101 | 1,334 | 65.3s |
| Qwen 4 35b (local `llamacpp`, solo) | C# | — | 1 (0 fails; 3 self-edits) | 60 | 1,645 | 19,333 | 1,755 | 43.5s |

Notes: Neon reports fresh input separately from cache reads; Grok and `llamacpp`
report total input including cache reads (`Fresh In = total input − cache read`).
One earlier Neon `cc16237` dry run with GUI self-capture (`59,504` fresh in /
`8,555` out / `135s`) exposed a screenshot-script confounder and led to
tightening both briefs; one `opencode-cli` Deepseek dry run was aborted after
its shell tool returned blank output. Local Qwen 4 35b's C# program compiled on
build 1 (after 3 pre-build edits) but uses 32-bit signed `Environment.TickCount`
(wraps negative past 24.9 days) and flashes `00:00:00` until its first tick.
