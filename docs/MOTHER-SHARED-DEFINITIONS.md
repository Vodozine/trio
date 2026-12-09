# Shared definitions held by Mother

Implemented and verified on 9 December 2026. Mother now owns a separate
numeric/text definition scope. Fields can refer to its named results without
inserting the definition's intentions into their own field.

## Meaning and ownership

`[clock-face]` means a local result. `[mother.clock-face]` explicitly means
the result held by Mother. There is no implicit fallback from a missing local
name to a shared name, and a local name cannot shadow a qualified shared
reference. `mother.` is a reserved, lowercase namespace prefix. Result names
after it match case-insensitively using the existing reference rules.

For example, a child can contain only:

```trio
field: shared-right

there: pixels, at 15,35, size 3
that: [mother.clock-face], in gold
result: [main-face]
```

Mother separately holds the seven intentions in
`fields/mother-clock-definitions.trio`. They observe hours, minutes and
seconds, format them as digits, and define a joined clock face. The child
does not receive those seven intentions, their source clauses, or a parsed
copy of their graph. Its own reader sees just one intention.

`bindings::Scope` borrows Mother's parsed definition field and its settled
snapshot. `bindings::resolve` returns a reference to the shared result object.
A host test checks pointer identity: references from two different child
fields point to that same canonical result. During each Mother draw, one
live shared snapshot is evaluated from a single time observation and passed
to both child panes. Reader validation separately checks the graph; this is
not a claim that parsing or all validation is cached between frames.

Each projection still has local placement, ink and size. The current renderer
also uses local output-value buffers, so displayed text bytes can be copied
as output. The shared definition source and intentions are never expanded
into those local fields. This is shared live material; it is not yet a
parameterized definition with independently mutable instance state.

## Installation and replacement

Mother's existing live loader accepts the definition field as normal Trio
text after boot. The new `/define` Mother control validates that live field
and installs its source into Mother's own RAM storage. Only numeric/text
definitions are accepted, with no displays, application effects, outside
intentions or unresolved dependencies. Definitions within that source refer
to each other by ordinary local names.

Installation validates the complete candidate before changing the active
source. Failed candidates retain the prior source and generation. A
successful replacement increments the generation; subsequent field reads
and renders use the replacement. The UI and serial witness report installation
or refusal. The original live field can be tossed, other fields loaded, and
saved child fields paired without losing Mother's definition scope.

Installation is RAM-only. It does not silently change saved child files or
persist a global dictionary across reboots. The source can be kept as a normal
field using the existing disk workflow, but must be explicitly installed again
after boot. Missing shared definitions produce named refusals instead of
empty displays. Child refusal counts and reasons also appear in the workspace
strip. The AI authoring request does not yet automatically include a dynamic
manifest of Mother's installed names.

## Proof

`metal/prove-shared.py` uses one local QEMU boot, deterministic field delivery,
no models, and a new scratch disk. The proof:

1. Loads a child before definitions exist and confirms the named refusal.
2. Loads seven clock definitions, installs them into Mother, and tosses the
   original live field.
3. Loads and keeps `shared-clock-left.trio` (two local intentions) and
   `shared-clock-right.trio` (one local intention).
4. Pairs the saved children and observes both actual framebuffers ticking.
5. Refuses a cyclic replacement, then reloads the same children successfully.
6. Replaces only Mother's clock face with a `Now HH:MM` composition. The same
   child files show the new shared material in all three views.
7. Compares child disk bytes captured immediately after saving with disk bytes
   after both replacement attempts. They are identical.

All 40 host tests and all 23 final live checks pass. The host tests also cover
shared pointer identity, a full 16-intention local field referencing a separate
seven-intention shared graph, namespace isolation, unavailable or wrong-type
shared values, failed installation, and local composition of shared material.
The screenshots were inspected: three clock views in two panes change from
`HH:MM:SS` to `Now HH:MM` without changing the child files.

The first verifier compared saved text against raw fixture files and failed
because Mother's existing reply classifier trims outer whitespace, including
the final newline. The corrected verifier compares actual before/after disk
bytes and separately checks the loader-accepted fixture text. The initial
comparison report is retained alongside the final evidence.

Evidence is generated under `artifacts/metal/shared-proof/`: real screenshots,
serial witness, scratch disk and report with ISO and child-file hashes. The
same ISO is used throughout each live proof. No user disk or remote VM is
changed, and no model calls are made.

## Remaining implementation boundaries

There is no language-level definition-count ceiling in the intended design.
This change implements sharing, not the resource manager needed for that
unbounded design. It retains the current reader's explicit 16-intention budget,
adds an 8,192-byte Mother source buffer, and retains 96-byte composed text and
16-part joins. Exhaustion is refused; definitions are not silently truncated
or expanded into a child's allowance. The fixed reader arrays still reserve
their capacity even when few intentions are used. Do not claim measured memory
savings merely from the smaller local intention count.

Growing storage, multiple library scopes, parameterized definitions, mutable
instance state, drawing definitions and incremental dependency scheduling
remain future work. The implementation uses no new heap allocation or hardware
access. Absolute image and ISO sizes remain 591,872 and 638,976 bytes at the
current loader's 32-KiB padding granularity; that does not establish zero
incremental code or memory cost.
