# Picture substrate: glow contract and UI field backlog

Opening proposal, 26 September 2026. Owner: Hemmi Gunn Astra. Status block, G0
acceptance framing, the P0 row and the next-field section were brought up to the
delivered state at assembly; the contract and the acceptance cases themselves
are unchanged.

**Status: G0 delivered; final review and root release build passed.**
`fields/glow.trio` holds 6 of 6 intentions, `Keep = true`, `Animated = false`.
Its four halo intentions and keeping were correctly unheld before
implementation; that opening limit is historical. The halo lives in the shared
`ShapeSpec`/holder/painter path, and the clip/transform/state repair that this
status block previously waited on has landed (explicit
`PicturePainter.Draw(Bitmap …)`, caller clip and world transform honored). On
sources `substrate/Picture.cs` `67CDBC48…` and `substrate/Substrate.cs`
`6E001DDC…`: 101 picture checks pass, and 71 independent G0 contract checks
pass — written against this document, not against the implementation. UI
inspected the four silhouettes, the unchanged opaque cores and the native
capture; an independent recheck withdrew its earlier pre-repair clip, hole,
translation, scale and page-unit failures.

Bonham passed the final review as the authorized substitute for Gissur. Bob's
authoritative [release record](../artifacts/pictures/release/20260926-200722/result.json)
has `Mode=RELEASE`, `Built=true`, root binary SHA-256
`471757BE66141B0D556FAA27320E6E13F2A3736A79B8AE112CC9397954F8F3E7`,
and all three suites. The [complete console](../artifacts/pictures/release/20260926-200722/console.log)
records picture 101/0, glow 71/0, host 15, Matter 10 and Species 50 passing
checks. The actual root executable opened a visible responsive glow window,
kept matching PNG/ICO files and exited 0; original store state was restored.
See the [release window](../artifacts/pictures/release/20260926-200722/window.png).
This is automated visible startup/capture/close, not a manual interaction pass
or non-96-DPI session. Earlier isolated rehearsal evidence is not the release
record. Result prose is
documentation; passing clause and pixel checks are not proof of a sentence.
Known residual limits — the private `backingImage` bridge on the `Graphics`
overload, premultiplied caller surfaces, and coarse per-clause rejection
wording — are recorded in [PICTURES](PICTURES.md); none of them affects
`Render` or keeping.

## What the existing fields establish

`glass.trio` visibly places a sharp coral disc behind a translucent purple-to-
teal card. The white bars and gold wedge sit above the card. Its round corners,
alpha overlap, and small previews agree with `PICTURES.md`. It establishes
translucent ink; it does not demonstrate backdrop blur or refraction.

`drawing.trio` visibly supplies a straight, closed diamond outline with a
vertical wash, a still coral wedge, and a gold accent sampled along the route.
The 0-second, 2-second, and last sampled circuit frames show the expected
positions. The native capture includes the large, 32-pixel and 16-pixel views.
These are inspected renderer artifacts, not a manual native interaction pass.

The shared path is `PictureWords.Read` -> `PictureSpec.Read` -> `ShapeSpec` ->
`PicturePainter.Draw` / `Render`; `SubstrateForm.DrawingPaint` and `KeepPicture`
consume it. The existing four filled shapes are tile, bar, disc, and wedge.
Drawing additionally has a straight stroke. Result prose remains documentation;
checking supported clauses does not prove every sentence in a result.

## G0: exact minimal static halo contract

Append **one** modifier to an existing static tile, bar, disc, or wedge:

```text
, with a halo of INK extending E hundredths at S percent strength
```

The concrete field uses:

| Result | Existing core | Halo ink | Extent E | Strength S | Complete effect bounds |
|---|---|---|---:|---:|---|
| beacon | white disc, center 26,32; span 12 | teal | 9 | 70 | 11,17 to 41,47 |
| signal | white bar, 54,28 to 78,34; radius 3 | purple | 7 | 60 | 47,21 to 85,41 |
| badge | coral tile, 24,65 to 36,77; radius 3 | coral | 7 | 60 | 17,58 to 43,84 |
| pointer | gold wedge, 58,59 / 76,71 / 58,79 | gold | 6 | 60 | 52,53 to 82,85 |

All four are above the existing midnight ground. Their effect bounds are
disjoint, so no accidental declaration order determines their appearance.
There is no new shape, canvas kind, effect intention, timer, or output format.

### Recognition and holding

- INK uses exactly the existing named-ink vocabulary. It is independent of the
  core ink and any core wash. Hex colors, arbitrary style fragments, and unknown
  ink names are unheld.
- E and S use the existing nonnegative decimal number form (digits, optionally
  followed by a decimal fraction), with finite values. Require `0 < E <= 100`
  and `0 <= S <= 100`. E is outward distance in canvas hundredths, not pixels,
  diameter, blur sigma, or a percentage of the shape. No implicit defaults.
- Existing radius, core strength and wash modifiers retain their meanings and
  may appear in any order with one halo modifier. Core strength does not scale
  halo strength. `at half strength` remains a core modifier; halo strength must
  use the explicit `S percent strength` form.
- A duplicate or incomplete halo, an unsupported suffix, a nonfinite value,
  or halo on a stroke/traveling disc makes the whole intention unheld. Do not
  quietly keep its core. Static glow does not earn a pulse, motion combination,
  shadow offset, blur control, curve, group, or transform.
- A halo sets the same extended-picture ordering requirement as radius/wash.
  Its conservative bounds are the core bounds inflated by E on all four sides,
  including when S is zero. Require those bounds to fit in the 0..100 canvas;
  reject rather than silently crop them. Halo-only overlaps require an above
  relation. Reuse duplicate-name, cycle, dependency, and keep-withholding rules.
- Fully held `glow.trio` has 6 of 6 intentions held, `Keep = true`, and
  `Animated = false`. Keeping is withheld whenever any halo is unheld, including
  an otherwise valid dependent field. The existing PNG/ICO write-failure rule
  also applies. Provisional result wording is removed only after verification.

### Visible equation and shared rendering

Use a **finite-support quadratic distance falloff**, evaluated from each
existing filled silhouette. This is the implemented rendering contract: the
independent suite distinguishes it from a linear wash and from a bounding-box
blur at the same pixels. A few expanded translucent shapes are not evidence of
this effect.

For a canvas point p, let d be its shortest Euclidean distance to the **filled
core silhouette**: d is zero inside, and measures outward from its true edge
outside. Rounded corners use the declared/default radius; wedge distance uses
the triangle, not its bounding rectangle. Define:

```text
h(p) = (S / 100) * max(0, 1 - d / E)^2
```

Paint named halo ink with alpha h, then the unchanged core, as one shape's
contribution in the existing above order. Thus the underlay is constant inside
the silhouette, fades continuously outside it, and reaches zero at E with no
hard outer ring. An opaque core hides its own underlay; a translucent or zero-
strength core can reveal it. This interior behavior is explicit, not a hidden
coupling between the two strengths.

Use source-over composition, including the halo below its own core and below
every later shape. Do not paint all halos in a separate global pass: an upper
shape's halo must also cover lower shapes according to the same layer relation.
Halo bounds must not stretch the core geometry, radius, or wash endpoints.

Calculate in canvas units, then rasterize at the caller's origin and scale.
Pixel-center distance evaluation, with antialiasing at boundaries, is a small
deterministic implementation option. Equivalent sampling must pass the probes
below. Use the same `ShapeSpec` and shared painter for native preview and kept
output, preserve Graphics state, and dispose temporary resources. Do not add
`Look.cs`, a styling parser, or a separate exporter effect implementation.

## G0 acceptance: implementation and evidence gate

These seven cases were written as proposals and are now implemented as
executable checks, split across `tests/PictureTests.cs` (101 checks, backend)
and `tests/GlowContractTests.cs` (71 checks, independent). Both suites pass on
the hashes named in the status block above. Two cases are honestly narrower
than the wording below: Windows DPI scaling is covered only as caller scale at
256/500/1000 (case 3), and the native evidence is a harness capture of a shown
window, not a manual desktop interaction pass (case 7). UI review inspected the
resulting images as well as the counts. The final review passed, and the release
record above additionally proves actual root-executable startup and keeping;
counts alone were not used to close the gate.

1. **Recognition and honesty.** Parse the exact field and shuffled declarations.
   Both must hold all six and render identical pixels after implementation.
   Before implementation, name beacon/signal/badge/pointer unheld, withhold
   glow-study keeping, and emit no new kept partial glow image. Exercise the
   rejected cases above, including duplicate halo, `extending 0`, strength 101,
   unknown ink, missing units, a trailing `pulsing`, stroke and traveling disc.
   Zero strength is valid and must match the otherwise identical no-halo pixels.

2. **Actual soft halo, independent color.** Isolate a fixture: opaque white
   disc at 50,50 spanning 20; teal halo E=10, S=80; transparent background;
   render at 500 x 500. At pixel centers use p=((x+.5)/5,(y+.5)/5),
   d=max(0,hypot(p.x-50,p.y-50)-10), and expected A=round(255*h(p)).
   Probe (310,250), (320,250), (330,250), (340,250): approximately
   A=127,71,31,7, each within 3. They must strictly decrease. At (351,250),
   A=0. For samples with A>=25, straight RGB must remain within 3 of teal
   (79,209,197); the center stays opaque white. Scan the exterior ray for at
   least 25 distinct nonzero alpha levels and no outward alpha increase beyond
   a 1-unit rounding tolerance. Hard rings, a larger opaque disc, and a linear
   wash across the bounding box fail this case.

3. **Extent, strength, and scale.** In the same fixture, E=5 must give zero
   alpha at (330,250), where E=10 remains visible. S=40 must halve the halo
   alpha of S=80 within 2 alpha units away from core boundaries. Core pixels
   stay unchanged in both edits. Repeat normalized probes at 256 and 1000
   pixels using each size's pixel centers and the same equation/tolerance.
   Compare distances in canvas units, never identical raw pixel offsets.

4. **All four silhouettes.** Render the real field at 500 and 256 pixels and
   inspect each isolated shape on transparency. The bar must have rounded
   halo ends; the tile must retain its rounded corners; the wedge must light
   its sloping edges and tips. For a square tile 40,40 to 60,60 (radius 0),
   E=10, the point 66,66 is within support but 68,68 is outside. For a wedge
   40,40 / 60,50 / 40,60, E=5, point 59,41 lies inside the inflated bounding
   box but beyond halo support: alpha must be zero. Probe actual pixel centers
   on either side with at least a half-pixel margin. A rectangular blur of the
   bounds fails. Check a declared rounded corner against its arc distance.

5. **Layers and bounds.** Two disjoint cores with overlapping effect bounds
   but no above relation must be unheld. Add the relation, reverse declarations,
   and require identical held pixels. A front opaque shape must hide a lower
   halo; an upper halo must tint a lower opaque shape at a pixel outside the
   upper core. Cover missing/unheld anchors and cycles with halos. A disc at
   10,50 spanning 10 with E=6 exceeds the canvas and must be unheld; E=5 fits.
   Missing dependency must also withhold keeping, not merely erase the halo.

6. **Core and painter fidelity.** The radius, alpha, and directional wash of
   a core must be byte-identical where opaque to its halo-free version. For
   translucent cores, verify the documented underlay source-over equation.
   Compare `Render` against `Draw` onto a cleared bitmap at the same size,
   including a translated origin, and check Graphics state restoration. There
   must be no dark fringe when the transparent result is composed over white
   and midnight. Repeat time 0 and 2: static glow pixels must be identical.

7. **Keeping and visible host.** Kept 256-pixel PNG and the PNG payload in ICO
   must match `Render` at 256. Failed PNG and ICO writes must name the failure.
   A native capture must show the full field and 6/6 held plus successful
   keeping. Review large, 32-pixel and 16-pixel views: cores should stay crisp;
   halo visibility will diminish with resolution but must follow the same
   equation. There must be no glow timer. Legacy icon/cat pixels and existing
   glass/drawing checks remain unchanged unless a separately reported audit
   correction explains the difference.

The delivered evidence should include exact command/output, source hashes,
full-field PNG, transparent isolated samples, native capture, and numeric
probe output. Raw counts alone do not close this gate. No glow image in this
opening has been substituted with an illustration or a browser-only mockup.

## Field-driven capability backlog

Except for the existing glass, drawing and glow fields, filenames below name
**future experiments**, not files or capabilities already delivered.
The order earns one capability from a visible need and keeps unsupported
intentions unheld. Priority is within this backlog, not authorization to build
an entire UI framework. Each new row needs its own field and review contract.

### P0 — close the picture foundation

**G0, `glow.trio`: static light around four shapes. Delivered after review and
release verification.** Delivered through `ShapeSpec`, the holder and the
shared painter, with no `Look.cs`, styling parser or separate exporter effect.
Its dependencies were met: the glass/drawing audit fixed layer honesty and the
"drawing incomplete" misreport; parser and bounds honesty reject rather than
crop; alpha composition is deterministic and measured rather than assumed; and
keeping is field-local. Exit evidence — pixel probes, source hashes, kept image
and native view — is under `artifacts/pictures/checks/` and
`artifacts/pictures/glow-contract/`. The review passed; rebuilt root executable,
actual startup, keeping and graceful exit evidence are preserved in the
[authoritative release record](../artifacts/pictures/release/20260926-200722/result.json).

The two issues the opening UI review raised for the backend audit are fixed:
picture canvas clauses now validate their place as well as their state, and the
window title, honesty strip and `KeepPicture` output names bind to
`FieldParser.NameOf(field)` instead of the mutable global `FieldParser.FieldName`,
with a regression check that parses a second field and confirms the first one's
name is still used. Existing dirty cut work remains untouched.

Deliberately left open in P0, each small and each named honestly rather than
fixed quietly: per-clause rejection reasons (every geometry rejection still
reads "unsupported picture clause or geometry"), the private `backingImage`
bridge on the `Draw(Graphics …)` overload, and locking a caller's
premultiplied bitmap as straight alpha. None of the three affects `Render`,
keeping or the checks above; all three are recorded in [PICTURES](PICTURES.md).

### P1 — readable and operable surfaces

**L1, `responsive-readout.trio`: three measured values in a resizable panel.**
Use the existing VPD field's air/leaf/RH readings as the concrete content, with
a primary reading, units, and secondary values. Earn minimal width/height,
padding, gap, alignment and available-space behavior through this field. At
320x480, 768x600, and 1280x800 client sizes, including 150% DPI, every value and
label must remain visible without overlap; field order must not change layout.
Define the overflow policy explicitly before implementation. Current gap:
`DrawingPaint` assumes a 100x100 canvas, a fixed 90-pixel reserve and fixed
16/32-pixel side previews; `ShapeSpec` carries absolute geometry, with no
intrinsic measurement or layout constraints. The main picture can scale, but
that is not a reusable responsive layout system. Pair with T1 measurement.

**T1, `text-specimen.trio`: real labels and a wrapping explanatory paragraph.**
Start from glass's two white bars and replace their illustrative role with
actual title/body content in a future field. Include long labels, Icelandic
letters, combining characters, an unbroken token, and an RTL sample. Earn a
small explicit font/size/line/wrap/alignment contract, a named missing-font
policy, and deterministic text measurement. Exit: text fits the L1 bounds,
baseline and wrapping agree between view and kept image at a fixed environment,
and truncation never silently drops required information. Text expansion and
200% text sizing must expose overflow honestly. Current gap: picture parsing
has no text shape or text measurement. `TextRenderer` elsewhere in
`Substrate.cs`, and the hard-coded title in `Media.cs:ComposePanel.PaintFrame`,
do not provide a declarative picture text contract. Do not retrofit compose.

**C1, `level-control.trio`: one bound value, a toggle, and a reset action.**
Use a volume-like 0..100 value with a text readout, mute state, and reset to a
declared starting value. Earn control identity, single state ownership, enabled,
disabled, pressed, hover and focused presentations only as this field needs
them. Exit: one activation causes one state transition, disabled activation
causes none, and the readout and visible state never diverge. Reset repeats
deterministically. Current gap: `ShapeSpec` is geometry/ink/reference/motion;
the picture host attaches painting and optional timer, no control bindings or
events. Existing VPD slider handlers and native `Ui.Pill` controls are useful
precedents but are species-specific. Depends on L1/T1 and ships with I1/A1,
not as a pointer-only control declared complete.

**I1, `keyboard-level.trio`: operate C1 without a pointer.** Earn stable focus
order, visible focus, Tab/Shift-Tab, Enter/Space activation, arrow and Home/End
value changes, pointer capture/release, and cancellation when capture/focus is
lost. Disabled controls must be skipped according to a documented policy.
Exit: a recorded input sequence yields the same value via keyboard or pointer;
dragging outside and releasing cannot leave a pressed control; repeated key
events cannot duplicate discrete activation. Focus survives harmless redraws
and field declaration reordering. Current gap: `BuildDrawing` wires Paint and
an animation timer only; picture shapes have no hit-test identity, focus model,
or keyboard route. Existing `InstrMouseDown/Move/Up` is not a general input
contract. Requires C1 state and layout-derived hit regions, not color sampling.

**A1, `accessible-level.trio`: C1 with semantic evidence.** Earn accessible
role/name/value/state and action for each control, a logical reading order,
announcements for value changes, text alternatives for meaningful pictorial
marks, and a way to mark decoration. Exit: inspect the Windows accessibility
tree and operate the same controls through it; names, range and disabled state
match the live model. Add visible focus, non-color state cues, text sizing and
high-contrast checks; a PNG is not semantic accessibility evidence. Current
gap: the picture model has no accessible metadata or per-shape accessible
objects; a painted panel and an honesty-strip label cannot supply them. Native
controls elsewhere have some OS behavior, but that has not earned reusable
field semantics. This is a C1/I1 release gate, not cosmetic work after effects.

### P2 — bounded content and restrained effects

**S1, `long-notes.trio`: fifty notes in a five-row viewport.** Earn a declared
scroll viewport, offset/range, wheel and keyboard scrolling, visible scroll
affordance, and focus-into-view. Exit: reach first and last rows with keyboard
and pointer, preserve selected identity while scrolling, clamp after content
shrinks, and never activate a hidden row through its former screen position.
Current gap: picture host has no document extent, scroll offset, or viewport
model. `AutoScroll` in Desktop/Cut controls is application-specific; it is not
a picture field capability. Depends on L1/T1/I1/A1. Nested scrolling and
virtualization remain separate experiments until this field needs them.

**K1, `clipped-notes.trio`: the S1 viewport beside a fixed inspector.** Put one
glowing selected-row mark against the viewport edge and a fixed sibling beyond
it. Earn rectangular clipping and its hit-test/semantic counterpart. Exit:
neither ink nor halo escapes the viewport; clipped-off rows cannot receive
pointer activation; focus scrolling exposes required content without hiding
its semantic identity. The inspector remains unchanged. Current gap:
`PicturePainter.Draw` respects a caller's Graphics state but supplies no named
per-field viewport or clipping declaration. Canvas-fit rejection is not a
scroll clip. Depends on G0 bounds and S1. Rounded masks and nested clip syntax
are not automatically earned by this experiment.

**E1, `focus-signal.trio`: a focus indication that survives backgrounds.**
Reuse G0 as decoration around a focus mark, alongside an explicit shape/outline
cue, on both light and dark surfaces. Exit: focused identity is recognizable
without color or glow, core/text legibility survives, and disabled states do
not suggest activation. Current gap: static halo alone supplies no state
binding; radius/alpha/wash are the other earned picture effects. Depends on
C1/I1/A1. If a later `overlapping-glass.trio` genuinely needs backdrop blur or
an offset shadow, define separate sampling/order/bounds/export contracts there.
Glass today earns neither. Do not call stacked alpha a blur implementation.

**M1, `motion-status.trio`: an optional traveling status accent with a still
equivalent.** Start from drawing's one fixed-speed traveler; add a declared
resting state and user/OS reduced-motion behavior only when the field needs
it. Exit: the same explicit time produces the same frame, all views share one
clock sample, rest/reduced motion preserves information, and closing stops
timers. Current gap: `PicturePainter.Position` earns fixed-distance travel and
the host uses a Stopwatch, but the picture field cannot request rest or reduced
motion. The HTML evidence viewer already respects reduced motion; that is not
native field behavior. Depends on C1 state and A1 preferences. Pulse, easing,
timelines and general transforms remain unearned.

## Proposed next field after G0 — not implemented, not authorized here

Independent audit of this backlog against the actual host recommends
**`keyboard-level.trio` (I1) as the next usable field**, drawing the minimum of
L1, T1 and C1 that it needs rather than delivering those rows in full. C1 alone
would be pointer-only and is not a complete field; glow closed an effects row,
not a usable one. This is a recommendation with acceptance criteria, so that the
next opening starts from a contract instead of a wish. No clause below is spoken
vocabulary, and nothing in this section authorizes implementation.

The field: one bound level from 0 to 100 with its units and live readout, a mute
toggle, and a reset action — all operable with no pointer at all.

Three capabilities it is missing today, with the code gap:

1. **Layout.** No measured panel, padding, gap or resize contract.
   `ShapeSpec` (`substrate/Substrate.cs`, `ShapeSpec`) is absolute canvas
   geometry, and `DrawingPaint` derives its own `side = min(client) - 90` plus
   0.32/0.16 side previews in pixel units, which is not a DIP contract.
2. **Text.** No picture text shape, wrap or measurement, so a label cannot be
   real content and a readout cannot show its own value.
3. **Input identity.** No hit identity, focus order, visible focus, key route,
   role, name, value or state. `BuildDrawing` wires Paint and an optional timer;
   `InstrMouseDown` is slider-specific, not a picture input contract.

Five observable acceptance checks, in dependency order:

1. At 320×480, 768×600 and 1280×800, including 150% DPI, the value, units, mute
   and reset stay visible without overlap. This is the DPI case G0 did not
   cover: caller scale at 256/500/1000 is not Windows DPI.
2. The readout text matches the live value after every change; a long label
   wraps or reports overflow rather than disappearing.
3. Tab and Shift-Tab move through level, mute and reset in one stable order,
   with a visible focus mark that survives redraw and declaration reordering.
4. Enter or Space activates the focused mute or reset exactly once; arrows,
   Home and End change the level; disabled controls are skipped and cannot
   change state; releasing a drag outside cannot leave a control pressed.
5. The Windows accessibility tree exposes the same name, role, value, range and
   disabled state, and the same actions work through it. A PNG is not evidence
   for this check.

Effects rows (E1 focus signalling, M1 restrained motion) stay behind the
operable rows. A glow image closes no P1 row.

## How capabilities enter the Code gang pipeline

Vodo owns dispatch and scope; this roadmap is input to that coordination. A
field author supplies a complete intention set, visible outcome and rejection
cases. Backend maps only those clauses onto the shared substrate and supplies
deterministic checks. UI review inspects actual renderer output and interaction
evidence. Each branch reports exact changed files, commands/results and open
dependencies before assembly/review/build gates proceed.

Opening ownership remains narrow: UI owns `glow.trio`, this roadmap, and its
team handoff; backend owns picture code/tests. Vodo assigns disjoint ownership
before seating Jimmy page worker 3 / Hulk worker 4 and Jimmy Hendrix Grok
worker 1 / Bonham worker 2. Hawk combines, Gissur reviews independently, and
Bob builds after a pass. The clarified review-fail route is **Gissur -> Vodo**;
Vodo returns concrete defects to the responsible owner and arranges re-review
(at most three gate cycles). Final-build evidence must include an actual window
start tied to that build. An unrun step or failed acceptance cannot be called done.

No general UI kit, curves/groups/easing, SVG, arbitrary appearance grammar,
compose/cut retrofit, commit, remote publication, or final executable replacement
is authorized by this opening. Future controls may need a state/semantics layer;
they should reuse earned picture rendering without pretending a painted shape
is already an interactive or accessible control.
