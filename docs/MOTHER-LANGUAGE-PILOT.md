# Mother holds the language: first pilot

Status: original proposal, narrowed by the user to an existing clock on
9 December 2026. The numeric-control demonstration and its input/state SDK
below are superseded as the first step. The implemented clock subset and its
successful one-boot proof are recorded in `MOTHER-CLOCK-LANGUAGE.md`.

The clock now composes named time values, digit formatting and reusable text
in Trio. Generic Rust mechanisms read those definitions and project their
values. Both clock examples loaded after boot in the same Mother binary;
36 host tests and 11 local QEMU checks passed for that original clock pilot.
Shared numeric/text references into Mother were subsequently implemented and
verified with 40 host tests and 23 live checks; see `MOTHER-SHARED-DEFINITIONS.md`.
Parameterized definitions and broader libraries remain future work; the kit below is a design
direction, not a claim of completed functionality.

## The question

Can a running Mother accept a reusable definition written in Trio, then hold
new interactive fields made from that definition without changing Rust,
rebuilding the image, or rebooting?

The bench experiments are scrapped. This pilot does not depend on their
replacement, model comparisons, an AI service, networking, images, or video.
Handwritten Trio must be sufficient to exercise the language.

## What exists and what is missing

- `metal/src/field.rs` reads the triad but dispatches to Rust noun readers;
  `Noun` is a closed Rust enum with application-specific variants.
- `metal/src/mother.rs` can receive field text and read it while running.
  It also contains application-specific rendering and input paths. Loading
  new text is already possible; loading new meanings is the missing step.
- `substrate/Words.cs` offers a shared Windows vocabulary reader, but noun
  patterns and their behavior are still supplied by host code.
- `fields/glass.trio`, `fields/glow.trio`, and the grammar's picture notes
  already describe transparency, washes (gradients), and halos. They do not
  establish bare-metal support: Mother's prompt explicitly excludes those
  modifiers and its basic Shape representation lacks those properties.
- The grammar explicitly acknowledges that most result prose is not checked.
  Recognition of a noun is not evidence that its promised result happened.

## The smallest language kit

This is a primitive SDK in the sense of an authoring and verification kit,
not another application framework. It needs:

1. A small, explicit list of substrate primitives and their value types,
   places, limits, input observations, and observable results.
2. One reader and resolver for user-defined compositions. A definition has
   parameters, local result names, and an expansion into existing intentions.
   Resolving it must preserve the unordered field and the triad.
3. Generic state and bindings: bounded numbers, text/readouts, a pointer or
   keyboard observation, and the relation that keeps an output following a
   value. State transition semantics must be explicit, not hidden in a new
   application-specific Rust handler.
4. A loader for definitions with field-local names first. Persistence and
   wider library scope follow only after local loading and reuse work.
5. A checker that reports unknown words, unresolved references, conflicting
   definitions, invalid types, cycles, and exhausted capacity by result name.
6. Small examples and a repeatable verifier using the same core as Mother.
   Host checks help development; the bare-metal interaction remains required.

Do not invent a second programming language inside that-clauses. Exact
definition and binding forms remain to be designed against the triad before
implementation. Do not claim arbitrary English is executable.

## First demonstration

Use a bounded numeric control with a visible readout. Pointer position while
held determines its value; the readout follows it. This exercises live
relations without first requiring increment/event-counting semantics.

Build only the generic primitive mechanisms needed for that interaction.
Define a named reusable control in Trio from those mechanisms. Instantiate
two independent controls with different bounds, initial values, and labels.
Use the same definition in a second field with a different arrangement and
a derived numeric readout. The layouts and behavior belong in Trio text.

Freeze the binary after the generic mechanisms are ready. Only then author
and load the reusable definition and both fields. Record the binary hash.
If either example needs a new noun enum variant, app-name dispatch, or a
Rust handler specific to that control, the pilot has not met its target.

This demonstrates compositional expressiveness over a finite set of hands.
It does not demonstrate that Trio can invent an unsupported hardware
capability or that every proposed language feature is complete.

## Acceptance evidence

- One Mother boot; identical binary hash throughout the definition/reuse test.
- Definition and both fields loaded as text after boot.
- Real input changes the bounded values and the matching visible readouts.
- Instances retain separate state; changing bounds or layout requires text only.
- Permuting intentions preserves behavior for equivalent fields.
- A missing word and a cyclic definition produce named refusals, without a
  hang, silent truncation, or fabricated successful result.
- Trace the finite numeric and binding checks actually implemented. Keep
  arbitrary result prose separate from machine-checked predicates.
- Record actual image-size, memory, settling-time, and input-to-display costs.
  Small overhead is a measurement to obtain, not a conclusion in advance.

## Implementation order

1. Settle the definition, scope, value, binding, and cycle rules on this one
   example; publish the supported subset and explicit refusals.
2. Implement and check the hardware-independent resolver and bounded state
   mechanism, with explicit capacity and settling limits.
3. Connect that same mechanism to Mother's existing drawing and input hands.
4. Freeze the binary and perform the post-boot definition/reuse demonstration.
5. Harvest the exercised rules into the grammar. Extend the kit only for the
   next concrete field that cannot yet be expressed.

Existing calendar, browser, and sound implementations remain available.
Migrating all existing fields, visual parity with Windows, global library
versioning, a package manager, and a full editor are outside this pilot.
