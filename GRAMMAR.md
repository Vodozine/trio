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

**Pictures** (icon, cat): face `kept as a picture`; tile `a rounded tile
of C, from x,y to x,y`; bar `a rounded bar of C, from x,y to x,y`; disc
`a disc of C at x,y, spanning s`; wedge `a wedge of C, at x,y and x,y
and x,y`.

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
