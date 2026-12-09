# A clock defined inside Mother

Implemented and locally verified on 9 December 2026. This is a small bare-metal
language subset. It does not add a compiler or another app-specific clock
renderer. (Since 9 December 2026 Windows holds the same clauses too:
`substrate/Bindings.cs`, same limits and refusal wording; see GRAMMAR.md.)

## What moved into Trio

The old clock shortcut remains for compatibility. New fields can instead
compose a clock from numeric observations, generic digit formatting, generic
text joining, and generic text projection. The clock's separators, inclusion
of seconds, text labels, names, positions, font sizes and inks live in Trio.
There is no special recognition of `clock-defined`, `clock-face`, or any other
user-chosen definition name in the runtime.

`fields/clock-defined.trio` defines three numeric results and their text
forms, then defines `[clock-face]` by joining those text results. Two pixel
intentions reuse that definition. `fields/clock-quiet.trio` defines a different
format and layout, with forward references to definitions written later.

## Supported subset

Each row is the content of a normal triad, not a new outer syntax.

| there | that | result / meaning |
|---|---|---|
| `the clock` | `the hour of day` | A named number, 0..23 |
| `the clock` | `the minute of hour` | A named number, 0..59 |
| `the clock` | `the second of minute` | A named number, 0..59 |
| `the field itself` | `text of [hour], padded to 2 digits` | A named text value; padding may be omitted, or set to 0..8 |
| `the field itself` | `text joining [hh] ":" [mm] ":" [ss]` | A named reusable text composition |
| `pixels, at 8,25, size 4` | `[clock-face], in white` | A view of the named text, using an existing named ink |

Time is the hardware clock's time, with no timezone conversion. All values
in a settling pass use one snapshot. Formatting and joining have no hardware
access. Positions are top-left coordinates in percentages of the containing
view; font size is an integer scale of the existing BIOS 8x16 font, from 1
through 8. Dimensions stay in `there`. Text is drawn after canvas shapes.

For this initial subset, use the literal lowercase clause spellings above.
References match result names case-insensitively. Referenced names consist of
ASCII letters, digits, underscores and hyphens. Result descriptions after the
normal dash do not steer behavior. Quoted literals hold printable ASCII;
escaping quotes and Unicode text rendering are not implemented here.

In the original clock pilot, definitions have field-local scope. A text definition can refer to other text
definitions and can be displayed repeatedly. This is composition of values,
not yet parameterized templates, a library/import system, arbitrary arithmetic,
or a general constraint solver. Numeric inputs in this subset come from the
three clock observations. Other existing noun readers remain available.

## Bounded and honest

The existing limit is 16 intentions per field. A text composition has at most
16 parts and 96 output bytes. Settling takes at most 16 passes over those
intentions, with no allocation or recursive evaluation. Forward references and
reordering are supported; a cyclic dependency is refused rather than iterated
forever. Missing/duplicate names, invalid types, unsupported syntax, unavailable
hardware and text capacity failures are named on the honesty strip.

Pixel projections check their full bounds. A projection that does not fit is
not partially drawn: its result name and runtime failure appear in the stage.
The reader's held count describes the value graph; runtime projection failures
are reported separately. Arbitrary result prose is still not a machine-checked
promise. This pilot does not establish that the whole language's result law is
implemented.

## Evidence

Host validation: 36 tests pass, including five new groups checking live values
and midnight, shared definition reuse, reordered/forward references, non-steering
result prose, invalid graphs and bounds, and actual output pixel changes. The
existing sound, browser, calendar, storage and other library checks also pass.

`metal/prove-language.py` builds Mother and runs a deterministic local QEMU
proof. A loopback HTTP fixture supplies handwritten field files through the
existing loader; it makes no model calls and starts no agent chats. Networking
is a delivery mechanism for this proof, not part of clock evaluation. The test
uses a separate scratch disk and stops its QEMU process afterward.

The final run passed 11 checks in one boot:

- The first definition loads after boot, with 9/9 intentions held.
- Both views change actual framebuffer pixels as seconds advance.
- The alternate format/layout loads with 6/6 held and paints its chosen gold ink.
- Missing references and cycles produce named refusals.
- Mother accepts the valid clock again after both refusals.
- The ISO hash remains identical throughout the run.

The image is 591,872 bytes and the ISO is 638,976 bytes. These are absolute
sizes, not a measured incremental cost against the previous revision. The
loader's banner reports HTTP response timing; it is not a resolver benchmark.
No new hardware access, heap allocation or unsafe blocks were added by this
pilot. Detailed memory and latency comparisons remain unmeasured.

Screenshots, serial witness and a JSON report are generated under
`artifacts/metal/language-pilot/`. They are local artifacts, excluded from Git.
The final report contains the exact ISO SHA-256. The example definitions are
loaded as text after boot; neither example is compiled into executable logic.

## Next boundary

Shared numeric/text references into Mother have subsequently been implemented
and proved with two child fields. See `MOTHER-SHARED-DEFINITIONS.md` for the
explicit `mother.` namespace, RAM installation and replacement, ownership proof,
and prototype capacity limits. Parameters and independent instance state remain
future work; the original clock proof alone did not establish them.
