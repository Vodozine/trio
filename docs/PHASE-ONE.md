# Phase One — Figuring out how we speak

We asked for a clock icon beside a working timer. We got the icon and lost the
countdown. The picture looked convincing. Waiting one second told a different story.

That is the kind of experiment we want here. **What can we learn about the way
we ask, the way a model expresses an idea, and the way the machine answers?**

Trio's application layer is the idea that one installation can host many apps.
Each app is a *field*, a description of what should hold and where. Mother is
the host that talks to the model and reports what the runtime can hold. The
longer-term goal is to save and reopen fields like ordinary apps. This playground
explores the language they share.

## Rules of play

1. **Follow a question.** A hunch is enough. Pick an experiment that could
   teach us something even if the answer surprises us.
2. **Keep the original ask.** Put it beside the model's interpretation. A
   field can be valid and still fail the person who asked for it.
3. **Look for evidence.** A triad names a place (`there`), what belongs
   there (`that`) and observable evidence (`result`). Try an interaction
   that could expose a false claim. Say which parts remain unverified.
4. **Listen to Mother.** A specific refusal is useful feedback. Try another
   phrasing or another composition. Record where a refusal was missing, wrong
   or too vague to help.
5. **Keep the language small.** Before adding a primitive, try composing what
   exists. Look for relationships that work across different apps. A ring can
   show seconds remaining or the level of a slider. Neither requires a timer
   or a gauge built into the language.

These are the experiment rules for this phase. We'll revisit them when it ends.
The engineering stages track implementation separately. Stage 3 is on hold.

## First experiment · keep the beat

Use a checkout of master, a graphical desktop and a current stable Rust
toolchain with Cargo. On Linux, minifb needs the native development packages
for your window system. Run from the repository root. The first run fetches
dependencies. The countdown itself needs no model.

```sh
cargo run --manifest-path desktop/Cargo.toml -- --codex fields/codex-countdown.trio
```

Start the timer. Pause it and check that the digits stay put. Reset it.
Now make a copy of [the field](../fields/codex-countdown.trio), append this
line after the last triad and open your copy with the same command using its filename.

```text
visual: a thin gold ring around [readout] showing [remaining] of [duration]
```

Does the ring agree with the digits? What if you swap the two values?
Reopening a file starts a fresh run. To test an edit **during** a countdown,
the offline regression below applies the declaration at 02:30, checks the
painted pixels and advances the clock through the next tick.

```sh
cargo test --manifest-path desktop/Cargo.toml compact_visual_preserves_live_state_and_round_trips
```

The [test source](../desktop/src/codex_chat.rs) also uses a slider to drive
the same ring. Try describing a different relationship as briefly. Where do
you need another word? Which details could Mother infer from the field?

## Try a model

The experimental chat client uses an OpenAI-compatible HTTP chat completions
endpoint without authentication. Use a trusted local server. Replace the
example port and model identifier with yours. Ordinary requests send the ask
and active field source to the server. Keep private material out of fields.

```sh
cargo run --manifest-path desktop/Cargo.toml -- --codex-live --ai http://127.0.0.1:8080/v1 --model local fields/codex-countdown.trio
```

Start the countdown, click the chat dock and ask for a thin gold ring around the
digits showing the fraction of time left. Send with **Shift+Enter**. The model
gets a compact description of available bindings. It can return one ring
declaration or decline. Watch the next tick. Try **/undo** while it runs.

**Enter** allows a whole field replacement, which restarts state. **/new**
returns to the starter field. **/save name** writes field source in the
repository's fields directory, including decorations but excluding live values.
Use a fresh name. The Windows launcher uses an existing debug executable.
Both chat and the optional live tests read `TRIO_AI_URL` and `TRIO_MODEL`.
Explicit command-line flags take precedence in chat.

## What can the machine actually tell us?

| Question | Evidence | What could still be wrong? |
| --- | --- | --- |
| Can the reader understand it? | The shared reader checks triads and reference roles. | An accepted atom might have no desktop implementation. |
| Is the output connected? | For a full chat field, Mother traces the named output back to the dimensions the model declared. | The model could have missed part of the ask, or a guard might never fire. |
| Does it behave correctly? | Change an input, advance time, check the output and any live invariants. | A formula can be wired correctly and calculate the wrong answer. |
| Did we get what we wanted? | Compare the behavior with the original ask and listen to the user. | The intention itself can change as we learn. |

One output can depend on **edit** (input or slider), **compute** (expression),
**act** (button or pointer) and **time** (tick or clock) together. This is the
first experiment in describing several dimensions at once. The host checks
connections once when accepting a field. It does not run four models.

For a counterexample, ask for a spreadsheet where you can enter formulas.
Then ask for two editable numbers and their product. Desktop chat can compose
the latter. It should decline editable formulas. Try both and see what it says.
The [22-atom registry](../metal/src/codex.rs) is broader than the
[14 atoms offered by desktop chat](../desktop/src/codex_intent.rs).
Tables, repeated rows and persistent data are outside this experiment.

### An open question from a live trial

In one Celsius-to-Fahrenheit trial the model got the arithmetic right and put
`[fahrenheit:.1]` directly in a label. The reader refused it even after the
repair turn. Today the format suffix belongs in a `text` template whose
result feeds the label. The model also named the field instead of the visible
readout in its intent line. Would a better example be enough? Should a label
and a text template understand the same formatting? Try changing one thing
at a time and compare the replies.

## Bring back a finding

[Share an experiment](https://github.com/Vodozine/trio/issues/new?template=experiment.md)
with the request, the smallest reproduction, Mother's response and what you
observed. A failed attempt counts. If you compare token use, include the
grammar, field context and repair turns as well as the final answer.

For changes to the implementation, see [Contributing](../CONTRIBUTING.md)
and the [Codex design notes](CODEX-V1.md). Run the offline desktop suite with
`cargo test --manifest-path desktop/Cargo.toml`. The live model trials are
ignored by default.
