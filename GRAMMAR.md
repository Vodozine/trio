# Trio — Grammar, the first page

Harvested 15 September 2026 from six lived fields — calendar, vpd, tape,
birds, icon, cat — on the first substrate (Windows port). Nothing here was
invented ahead of use. Every rule below either survived every field, or was
paid for by a bug.

---

## 1. The frame (frozen)

A Trio program is a **field**: a named, unordered set of intentions.

```
field      = "field:" name  intention+
intention  = "there:"  prose
             "that:"   prose
             "result:" prose
name       = lowercase word ("-" word)*
```

- Order of intentions carries no meaning. There is no sequence, no `if`,
  no loop, no call. Conditions are bindings; repetition is holding.
- **there** — a place. **that** — the state held there. **result** — the
  observable evidence that proves it, and the name the outcome carries.
- A noun is written `[name]`. It is minted by an intention whose result
  names it, and spoken by any later that-clause. The store of nouns grows;
  the frame does not.
- Places come in four kinds: **the world** (held; results guaranteed),
  **the border** (held on our side; results speak only of what crosses),
  **outside** (a there-clause beginning `outside` — witnessed, never held,
  may claim no result beyond the border), and **the field itself**
  (reflexive; declared, not yet exercised).
- **The honesty law**: a substrate must name, plainly and by result-name,
  every intention it cannot hold. Silent dropping is forbidden.

## 2. Values, as actually written

| value       | form                                  | earned by |
|-------------|---------------------------------------|-----------|
| number      | `50`, `0.61078`                       | vpd       |
| range       | `from 10 to 100 %`                    | vpd       |
| count       | `one` … `six`, or digits              | birds     |
| coordinate  | `72,68` (canvas hundredths)           | icon      |
| color       | named ink: `midnight purple gold teal coral pink blue white black gray…` | icon, cat |
| expression  | `+ - * / ^ ( ) exp ln sqrt abs`, variables are slider names | vpd |

## 3. The vocabulary manifest (growing)

Nouns the first substrate holds, by species, with the clause shape that
summons them.

**Days** (calendar): month grid `weeks as rows` (+`sunday first`); heading
`name and year`; returning `returning to today`; views `month and week`;
new note `a new note`; asking `a tap`; memory (there: the store, notes);
marks `beneath the number`; mini-month `at a glance, small`; upcoming
`onward`; palettes `colored dot`.

**Instruments** (vpd): slider `a slider named N — Label, from A to B U,
starting at V`; shaper `a shaper of args — expression` (result mints
`[name]`, `in unit`); readout `the number [n]`; map `a map of [n] — X
across from A to B, Y down from A to B, V following W, painted c below t,
c to t…, c beyond`; crosshair `where X and Y`.

**Tape**: reels `reels turning`; counter `a counter of seconds`; track
`a track named N`; transport `play sounding`; taking (there: the
microphone); sounding (there: the speakers); keeping `kept as sound`.

**Worlds** (birds): world `gravity pulling`; sling `a sling`; queue
`N more birds`; castle `a castle of boxes, N creatures`; popping
`popping when struck`; score `count of creatures`; again `round anew`.

**Pictures** (icon, cat, glass, drawing, glow): face `kept as a picture`;
tile `a rounded tile of C, from x,y to x,y`; bar `a rounded bar of C,
from x,y to x,y`; disc `a disc of C at x,y, spanning s`; wedge `a wedge
of C, at x,y and x,y and x,y`; halo `, with a halo of C extending E
hundredths at S percent strength`.

Amortization observed: icon cost five new nouns; cat cost one; the next
picture is expected to cost zero. A species is mature when new fields in
it stop adding rows.

## 4. Laws paid for by bugs

1. **Match whole words.** `tap` claimed the inside of `tape`, twice.
   Vocabulary matching is on word boundaries, always.
2. **Read the that, not the there.** The heading was swallowed because its
   *place* mentioned the grid. A noun is summoned by the state it holds,
   not by where it stands.
3. **The preview and the world must share one equation.** The aiming dots
   told the truth about an unreachable castle only because they ran the
   same numbers as the flight.
4. **What the field cannot say, it cannot fix.** The sling's strength was
   a bare substrate number and it was wrong; no intention could see it.
   Every quantity that shapes the felt experience belongs in the field, or
   in a result the substrate must prove.

## 5. Known holes, named honestly

- **Result clauses are still documentation.** The frame calls them
  checkable promises; no substrate yet checks one. This is the largest gap
  between doctrine and machine (law 4 is its evidence).
- **Strengths** — declared for conflicts, never yet needed by a real field.
- **The field as a place** — undo, versions, presets: doctrine only.
- **The border outward** — no door yet; `the joining` stands unheld.
- **The meter** — known unholdable noun, waiting on capture-level access.
- **Unexplored species**: text, two fields sharing one workspace, sound
  synthesis, the conversation itself as a field.

---

*Second page when: a field exercises strengths, a substrate proves a
result clause, or two fields share the screen — whichever happens first.*

## Field notes: matter (15 September 2026)

The `sand` field exercises sand and water in one shared bed. Its supported
that-clauses are matched exactly (case-insensitive), independent of intention
order. Unknown clauses stay unheld; outside intentions are never claimed.

- `a bed of a hundred thousand grains — empty air until poured into`
- `sand falling and piling in heaps, resting at its own angle`
- `water falling, slipping sideways, finding its level`
- `stone standing where placed, unmoved by anything`
- `the chosen matter pouring where the hand presses`
- `hand-holds choosing the matter — sand, water, stone, or air to erase`
- `a hand-hold sweeping the bed empty`
- `a round brush of radius N grains` (integer 1–20)

The bed is 400 × 250 cells. Each move swaps cells; sand can swap with water,
water with air. Deterministic checks establish conservation during settling,
fixed stone barriers, downward motion, sideways spread, and sand sinking.
These tests are implementation checks, **not executable result clauses**.
The honesty strip still reports recognized capabilities, not proved prose.

Limits learned: cellular water has no pressure or waves; "always flat in the
end" is too broad for separated basins or trapped water. Brush radius now
belongs to the field, while timing (two steps per nominal 16 ms timer tick)
and the grid aspect ratio still belong to this substrate. Pause, wheel sizing,
and right-button erasing are host controls. The bed is not persisted.

## Field notes: glass and drawing (26 September 2026)

Earned by `fields/glass.trio` and `fields/drawing.trio`, after recognition,
pixel, export, and window checks passed. Complete supported picture clauses
are matched; an unknown suffix or ink leaves the entire intention unheld.

| vocabulary | spoken form | meaning |
|------------|-------------|---------|
| radius | `, with radius 6` | Tile/bar corner radius in canvas hundredths; zero is square, maximum half the smaller dimension. Omitted radius preserves existing defaults. Disc/wedge/stroke radius is unheld. |
| see-through ink | `, at half strength` or `, at 80 percent strength` | Alpha from 0 to 100 percent, applied to both inks of a wash. |
| linear wash | `, washing into teal across` or `down` | The shape's named ink into a second named ink, left-to-right or top-to-bottom over its bounds. |
| stacking | `there: the canvas, above [card]` | Above the shape whose result-name is `[card]`; independent of declaration order, including transitive relations. |
| stroke | `a stroke of teal through 20,20 and 40,20 and 40,60, open, with width 2` | Straight segments through at least two points; `closed` needs at least three and joins last to first. Named ink and width in hundredths; no fill. Strength and wash may follow. |
| travel | `a disc of gold spanning 5, traveling [orbit] at 18 hundredths per second` | A disc centered on a named held stroke, at constant distance per second. |
| live drawing canvas | `a square, one hundred to a side, holding a drawing as time runs` | A live picture whose geometry and travel are declared in the field. |

Coordinates are decimal canvas hundredths, within 0–100. Strokes include
their half-width in the bounds check; a traveling disc must fit along its
entire route. Stroke ends are flat and joins bevelled; repeated consecutive
points are unheld. Closed strokes do not repeat their first point in prose.
Radius, strength, and wash modifiers may appear in any order, once each.

In pictures using these additions, overlapping **bounding boxes** require an
explicit above relation. This is deliberately conservative even when the
actual painted shapes do not intersect. Missing/duplicate names, cycles,
ambiguous overlaps, and dependencies on unheld marks are reported by name.
Overlap order is demanded only among shapes that can still paint: an unheld
shape keeps its own failure reason and never unholds a valid neighbor.
Original unmodified pictures retain their earlier paint order and pixels.

Travel starts at the first spoken point. Closed strokes circulate; open
strokes return along the same segments at each endpoint. The substrate uses
elapsed monotonic time; its callable painter can render an explicit time
without running a timer. Preview sizes share one sampled time per frame.
These endpoint rules are substrate behavior, not a repetition/easing grammar.

The existing static canvas clause keeps PNG and ICO. Keeping is withheld for
incomplete pictures or motion; a failed write is named unheld. Live drawing
does not promise an animation export. Tests verify implemented behavior;
arbitrary result prose remains documentation, not executable proof.

Glow is the next separate field; its notes follow. Curves, smoothing, groups,
transforms, easing, timelines, SVG import/export, and compose/cut UI retrofits
are absent.

## Field notes: static glow (26 September 2026)

Earned by `fields/glow.trio`: four lights above one midnight ground, in the
same `ShapeSpec`, holder and painter as glass and drawing. One new row.

| vocabulary | spoken form | meaning |
|------------|-------------|---------|
| halo | `, with a halo of teal extending 9 hundredths at 70 percent strength` | Named ink painted beneath this shape's own core, fading outward from the filled silhouette over E canvas hundredths with peak alpha S percent. Independent of the core ink, wash and strength. |

The equation is a finite quadratic on shortest distance to the silhouette:
`h = (S/100) * max(0, 1 - d/E)^2`, with `d = 0` inside. Tiles and bars measure
from their rounded corner arcs, wedges from the triangle's edges and tips, so
the light follows the shape rather than its box. It reaches exactly zero at E:
no outer ring. Painted source-over as that shape's underlay in the existing
above order — never as a separate global pass — so an upper halo tints lower
shapes and a front opaque core hides a halo behind it. An opaque core hides its
own underlay; a translucent core reveals it.

One halo per shape, on static tiles, bars, discs and wedges only. Require
`0 < E <= 100` and `0 <= S <= 100`, finite, with no defaults. Radius, core
strength, wash and one halo may appear in any order. `at half strength` remains
the core form; halo strength must be written as `S percent strength`. A
duplicate halo, a missing unit word, an unknown ink, a trailing word such as
`pulsing`, or a halo on a stroke or traveling disc leaves the whole intention
unheld — never a quietly kept core.

A halo inflates the shape's bounding box by E on all four sides, strength zero
included. Those effect bounds drive overlap arbitration and must fit inside the
0..100 canvas: an oversized light is rejected, never cropped. Keeping is
withheld whenever any halo intention, or anything depending on one, is unheld.

Limits learned while paying for this row:

- **An effect is not a bigger shape.** Expanded translucent geometry looks like
  light and is not. The halo keeps its own bounds and its own equation, and the
  core stays byte-identical where opaque.
- **Law 3 again, at the pixel.** GDI+ shifts low-alpha ink through its
  premultiplied round trip, so the painter composes halo pixels itself on owned
  bitmaps and blits only onto opaque window surfaces. The preview and the kept
  PNG share one composition because that was measured, not assumed. The exact
  paths, the private `backingImage` bridge on the `Graphics` overload, and the
  premultiplied-surface caveat are in [PICTURES](docs/PICTURES.md).

Static glow earns no pulse, blur radius, shadow offset, gradient stop, curve,
group or transform vocabulary. Result prose here is still documentation: the
suites check supported clauses and pixels, not sentences.
