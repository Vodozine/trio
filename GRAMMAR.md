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
  (reflexive; exercised since 5 December 2026 by keeping and copying in
  `cut-turn` and `tape`; undo and presets still declared only).
  Places may also be moments (`while [x]`, `after [x]`): time is not a
  fifth kind, it cuts across all four.
- **The honesty law**: a substrate must name, plainly and by result-name,
  every intention it cannot hold. Silent dropping is forbidden.
- **Ask the substrate directly**: this file records grammar rules and field
  notes, not an exhaustive list of every noun a substrate currently holds.
  Run `Trio.exe --check <field.trio>` to settle a draft and read its
  confession (which names every held noun and required `there:` place when a
  clause is unrecognized), `Trio.exe --nouns` to list held nouns and places
  upfront, `Trio.exe --machine` to see what places the machine offers, or
  `Trio.exe --help` for usage.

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

- **Result clauses are mostly still documentation.** The frame calls them
  checkable promises; the only one checked so far is the keeping (frozen,
  read back, compared). This is the largest gap between doctrine and
  machine (law 4 is its evidence).
- **Strengths** — declared for conflicts, never yet needed by a real field.
- **The field as a place** — keeping and copies (versions) are held; undo
  and presets are still doctrine only.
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

## Field notes: days, re-read as nouns (4 December 2026)

The calendar was the first lived field and the last still read by the old
keyword chain (`that.Contains("year")` and friends). It is now read by the
grammar pictures earned, declared as data in `substrate/Days.cs`:

- **A clause is cut into pieces** at commas and dashes; a leading `and` joins, it does not mean.
- **The first piece is a noun's head, matched whole.** Order of the vocabulary no longer decides meaning.
- **Every other piece must be a modifier that noun owns, matched whole.** A word means
  something only inside its noun: `the year glowing` is the heading's, nobody else's.
- **Unread pieces are named**, and the intention is unheld: *heading: unread — the year glowing red*.
  A modifier said twice is unread too.
- **The there never summons** (law 2). A noun may require a place: memory is held only in the store.
- **The result never steers.** `today wearing its badge` moved from the result into the that.
- **Values the substrate cannot honor are refused, not clamped**: `four calendars` is unheld
  with *this substrate holds exactly 6*.

Laws paid for: law 1 and law 2 were still broken in the chain (`year`, `onward`, `there … store`);
both are now structural rather than remembered. The old field confessed one thing under the new
reading: *views: unread — a hand-hold inviting a new note*, one clause carrying two nouns. It
became two intentions (views, invitation); the field now holds 11 of 11.

`Trio.exe --check field.trio` settles a field without a window and prints the honesty strip
(exit 0 all held, 2 something unheld). `tests/days/run.ps1` runs 13 cases, including hostile
fields for each old bug and a shuffled calendar. The console output appears when built as
`/target:exe` (the test does this); the windowed `Trio.exe` prints only when redirected.

Still on the old chain: vpd's instruments and birds (including birds' silent clamp to three
creatures). Tape moved on 4 December 2026 (see places in time). They are the next to move.
Modifiers marked as standard in `Days.cs` describe how a noun always is; omitting them does not
yet remove anything (e.g. faint lines, the year). That is honest about what is held, but it is
not yet a choice the field can make.

## Field notes: places inside places (4 December 2026)

The heading carried "the year glowing" and "today written beneath" as modifiers that changed
nothing: the year was drawn whenever the heading was. A field said something it could not
change. The heading's parts are now their own intentions, standing inside it:

```
there:   beside the returning
that:    the month's name, large
result:  [heading] — where you stand in time

there:   inside [heading], after the name
that:    the year, glowing
result:  [year] — which year this is
```

- **A there may stand inside another intention's named result**: `inside [name], …`. The rest
  of the place (`after the name`) is read whole, like any modifier; an unread place is unheld.
- **The there locates, it never summons.** The that still decides what the intention is.
- **A noun says what it may stand inside.** The year stands only inside a heading:
  `[month]` is refused by name.
- **A place that is gone takes what stands in it along.** If `[heading]` is unheld, the year
  and today's line are unheld with *its place [heading] is not held*. Resolved for the whole
  field until nothing changes, so order of intentions still carries no meaning.
- **Nothing is drawn without an intention holding it.** Delete the year intention and the
  year is gone from the window, verified by rendering (`tools/days/Snap.cs`).

The calendar holds 13 of 13. `tests/days/run.ps1` now runs 18 cases, adding: no year (held,
not drawn), cascade, wrong parent, orphan and an unread position.

This is the space half of "a place is anything with extent". The time half (`while [armed]`,
`during …`, spans only, instants only as edges) waits for its first lived field: tape.
Not yet nested: sidebar parts, the month's badge and lines; inside-places are declared per
noun, not yet general across species.

## Field notes: places in time (4 December 2026)

Read as nouns, the old tape field confessed that time was hidden in its thats five times:
"turning *while the tape rolls*", "listening *while a track is armed*", "sounding *while the
tape rolls*" (`tests/tape/old.trio`, 2 of 9 held). A that saying *when* is a that doing a
there's work. Time now goes in the there, as a place:

```
there:   the microphone
that:    the room flowing onto the armed track
result:  [taking] — the room's sound becomes tape

there:   inside [reels], while [taking] or [sounding]
that:    the reels turning
result:  [turning] — motion seen whenever sound moves

there:   the store, after [taking]
that:    each take kept as sound
result:  [keeping] — nothing recorded is lost
```

- **Time words are places, not verbs.** `while [x]` holds only during x's span; `after [x]`
  holds from the edge where x's span ends. Nothing is commanded and nothing is sequenced; an
  intention simply stands in a stretch of time, as the year stands in the heading.
- **Spans only. Instants are edges of spans.** Only a held intention mints a span (`[taking]`
  is the time the room flows onto tape). "After" names the end of a span; there is no free
  clock time to point at.
- **Time is a place** (6 December 2026, the user's reading: "time is something a thing can
  stand on, because time is a place"). Like space, every part of it can be stood on: a span
  is stood *in* (`while [reels]`), an instant is stood *on*, as an edge (`between [opening]
  and [closing]`, a plain cut is zero wide), and a wide edge is stood *across* (a dissolve,
  half a second wide). So "when asked" is no new word: it is `between [unasked] and
  [asked]`. And "once a minute" is no free clock: a clock is a held result, `minutes, in
  turn`, and a rhythm is standing between one of them and the next. First tried in
  `fields/brace.trio` (0 of 4; it is refused at its nouns before its time is read).
- **Places are a family tree** (6 December 2026, the user's reading: dimensions within
  dimensions). Trio is the root; fields are its children; inside a field, `inside [film]`
  already means a child of film, and a result's rooms are its children. Links and edges
  (`same as`, `between`) are drawn across the tree; every place still has one parent.
  The family words, with *of* (never a possessive, which would chain into a dotted path):
  `the children of [x]` (one level down), `the whole family of [x]` (everything below, at
  any depth: how a field reaches deep without a path), `the parent of [x]`, `the siblings
  of [x]`. Only the first is asked for yet, by brace: `the children of trio`. The others
  are reserved, and are built when a field confesses it needs them.
  Built: `around trio, while unkept` / `the children of trio` holds `[unkept]`. The children
  are the fields beside trio (the ones the desk finds). Each field runs in its own window,
  so a window that can be unkept tells brace in plain sight: a note in `store\unkept`
  while it is, gone once kept or closed; a note from a window that is gone counts for
  nothing. Brace only reads. Only cut speaks yet, and the strip says so:
  `unkept: cut-turn of 35 children — only cut tells brace when it is unkept`.
  `around trio` alone, with no state to stand in, is refused.
- **Save as lives in the field, not in brace** (7 December 2026, the user's call). Brace's
  `[saved-as]` read `there: a field at the place asked for` / `that: its state`, and broke
  three rules: its *its* stood around nothing, so it named no one thing; "the place asked
  for" is a value arriving later, not a place standing in the field; and the asking happens
  in the child's own window, where brace never reaches. Save as is already the universal
  copy, `the state of [x]` at `a field at "….trio"`. What it still lacks, a place named at
  the moment of asking, belongs to the field being worked in. Brace keeps only what an
  outsider can do: its clock, `[unkept]`, and autosave, `[rescued]`.
- **Autosave is standing on time's edges, around each unkept child** (7 December 2026).
  `there: the recovery shelf, around each of [unkept], between each of [clock] and the next`
  / `that: its state` / `[rescued]`. *Its* is the child the intention stands around, so it
  names exactly one. A child's state is what the child itself last wrote of its unkept
  work, named in its note (cut names its own recovery copy); on each minute's edge brace
  copies it onto its own shelf, `store\shelf`. A child that is unkept but names nothing is
  said so in the strip, never guessed at; brace never copies the kept file on disk and
  calls it unsaved work. The place must be around children and the time between clock
  minutes: swapped, or timed by a name no intention gives, it is refused. Brace holds 3 of 3.
- **The same reference rules as space.** The name must belong to exactly one intention, of a
  kind the noun accepts (keeping is after a *taking*: `after [sounding]` is refused by name),
  and that intention must be held. A span that is gone takes what stands in it along: move
  the taking off the microphone and turning and keeping fall with *its time [taking] is not
  held*.
- **Several spans may be offered with `or`.** The substrate is told which ones resolved
  (`turning:taking`, `turning:sounding`), so a field holding only `while [sounding]` has reels
  that stay still while recording, verified with `tools/days/Probe.cs`.
- **Order comes from places, never from the list.** Tracks stand in named lanes
  (`below the reels, the first lane`); a shuffled field keeps one above two. Two tracks in
  one lane is refused by name.

Tape first held 9 of 10: the meter, "a needle leaping with the loudness", was unheld. The
user's reading of the confession: *the needle is a there, the leaping is the that.* A that
holding a thing *and* its motion was two intentions folded into one, exactly like the reels
and their turning:

```
there:   beside each track
that:    a needle
result:  [needle] — where the loudness shows

there:   inside [needle], while [taking]
that:    the needle leaping, with the loudness
result:  [leaping] — the room's loudness, seen
```

- **A thing and its motion are two intentions.** The needle stands at rest without its
  leaping; the leaping cannot stand without its needle (*its place [needle] is named by no
  intention*), nor outside a taking (`while [sounding]` is refused: the room's loudness is
  heard only while it is taken).
- **The confession named a real border, not only a word.** MCI refuses `status level`
  (error 322), so "loudness" needed a primitive: `substrate/Ear.cs` opens the microphone a
  second time beside the recording and keeps only the peak of each 50 ms slice. Verified
  while recording: the take advances, the needle swings (`Snap.exe … record:2500`).

Tape holds 11 of 11.

`tests/days/run.ps1` now runs 28 cases, adding ten under `tests/tape/`: the old field,
a misplaced while, after the wrong span, a missing span, a misplaced span, sounding only,
a shared lane, a shuffled field, a leaping in the wrong span and a leaping with no needle.

Next lived field: cut, where a result is made of results: a list "…, in turn" whose members
each give the next one's time, so the "then" stays a place and never becomes a verb.

## Field notes: a result made of results, and the cut as a place (4 December 2026)

cut was the one place Trio spoke a second dialect: `clip id="c2" track="v1" start=75 …`.
Every clip carried its own position on a ruler; "then" was arithmetic the author did.
`fields/cut-turn.trio` tells the same film as `cut-first.trio` in prose:

```
there:   inside [film], the picture lane
that:    [opening], [closing], in turn
result:  [reels] — one shot, then the other

there:   inside [reels]
that:    [a] for 3 seconds
result:  [opening] — the first reel

there:   between [opening] and [closing], half a second wide
that:    a dissolve
result:  [crossing] — the cut: the first reel giving way to the second

there:   inside [film], the sound lane, while [reels]
that:    [dialogue] for 4 seconds, at 80 percent, easing out over a second
result:  [line] — the spoken line, settling to silence before the second reel ends
```

- **A list is a noun whose result is made of results.** `[x], [y], in turn` names its
  members; the list is the defining result, so its order is the film's order whatever order
  the field is written in (a shuffled field makes the same film).
- **The action to cut is a place in time** (the user's reading). A cut is not the film and
  not a verb: it is the edge where one piece of a turn meets the next, an instant at the end
  of one span and the start of another. With no intention there, the edge is a plain cut.
  An intention standing `between [x] and [y]` says what happens at that edge. A dissolve
  overlaps the two and eases one out as the other eases in: one intention, where the first
  prose draft needed three modifiers on two pieces ("easing out", "easing in", "crossing
  the last by"). The room was renamed from "a cut" to "a film" for the same reason.
- **The width of the edge belongs to the place** (6 December 2026, the user's rule: the there
  carries every dimension, the that only names the thing). `between [x] and [y], half a
  second wide` / `a dissolve`. The older `a dissolve over half a second` is refused by name
  and pointed at the new place; a dissolve with no width and a plain cut given one are
  refused too. Same film: 165 frames, kept and copied the same.
- **No piece says where it starts.** A piece in turn starts where the last ends, less the
  dissolve at the cut between them (the dissolve's 75 is never written). A piece standing
  directly in the film takes its start from a time place: `while [reels]`.
- **A that may name its material.** `[a] for 3 seconds`: the head names a result (a reel or
  a voice), resolved by the same rules as places: one, of the right kind, held.
- **Refused by name:** a cut between pieces not in one turn, or not neighbours in it
  (swap the list and only the dissolve falls: the film plays b then a with a plain cut);
  two cuts at one edge; a dissolve longer than a piece; a dissolve where a piece already
  eases; a member named by no intention (the whole turn falls, and all that stands in or
  while it); a voice in the picture lane; a piece that outlasts its `while`.
- **Proven the same film, not only read.** The prose field builds the identical model
  (lanes, assets, nine numbers per clip, 165 frames), and exported through the editor's own
  export, every decoded video frame and the audio track hash identically to `cut-first`'s.

Limits, named: source in-points, titles, more lanes, other kinds of cut (a dip to black) and promises have
no prose yet; results remain unchecked. `tests/days/run.ps1` runs 43 cases, fifteen of them
under `tests/cut-turn/`.

## Field notes: saving is an intention (4 December 2026)

The editor saved by writing tokens; a prose film came back from Save as `key=value`.
The user's reading: saving is a triad like any other. **There** is the project, **that**
is the state of the film, **result** is the freezing of the app's state:

```
there:   the project
that:    the state of [film]
result:  [kept] — the state of the app, frozen into this field each time it is saved
```

- Written first, the field confessed `no noun begins with “the state of [film]”`. One noun
  was added (`keeping`, material: a film, place: the project). No verb.
- **The result is checked, not only read.** This is the first result Trio proves: when the
  field is checked, the film is frozen in memory and read back. The keeping holds only if
  every intention of the freeze holds and the film is the same: lanes, shelf, and every
  piece's start, length, fades and gain.
- **Save is the keeping, held.** A field that keeps itself is the place its state goes
  back to: the editor's Save (Ctrl+S) writes the film as prose into that field, and keeps
  the author's names and results for the film, turns, pieces, cuts and the keeping.
  Without a keeping, Save writes tokens as before.
- **A freeze that would not reopen the same is refused by name and never written:**
  a gap between pieces, an in-point, a moved or scaled picture, a title, a link, a piece
  that outlasts its turn. Recovery autosave still keeps the work.
  `tools/days/CutFreeze.cs` freezes after edits; `tests/days/run.ps1` runs 46 cases and
  8 freezes.

## Field notes: copying is keeping in another place (5 December 2026)

The user's reading: a copy starts as a **there** (where the copy will stand), the thing to
copy is the **that**, and the **result** is a duplicate:

```
there:   a field at "cut-turn-second.trio"
that:    the state of [film]
result:  [second] — a duplicate: the same film, from then on its own
```

- Run first, it confessed `keeping: the state of a film is kept in the project`: the noun
  already read the that; only its place was too narrow. No new noun was needed. **Saving
  and copying are one intention; only the there differs.** In the project, the result is a
  freezing. In another field, the result is a duplicate.
- The duplicate is the film frozen into the new place, with its own name (`field: second`).
  It keeps itself and asks for no copies. It is made once, when the field is shown, and
  never written over: from then on it is its own. `--check` proves it *could* be made
  (frozen, read back, same film) and writes nothing.
- The keeping writes the copy line back when it freezes, so the field keeps asking for its
  duplicate.
- Refused by name: a copy into the field's own place ("that is the project"), into a folder
  that does not exist, two copies in one place, a copy of something that is not a film.
- Still copies no field declares: the editor's Save as, and the recovery autosave.

## Field notes: universal keeping and belongings (5 December 2026)

Proven on a second lived field (`fields/tape.trio`), then moved into the shared reader
(`Keeping` in `substrate/Words.cs`):

- **One shared noun (`Keeping.For(...)`) and one rule set (`Keeping.Refuse`, `Keeping.Make`)**
  now serve both `cut` (`the state of [film]`) and `tape` (`the state of [reels]`).
- **What the second species revealed:** a species can own **belongings** — files named after
  the field (tape's `store\tape-<track>.wav`). Duplicating `tape` into `[second]` copies its
  belongings into `store\second-<track>.wav`, and refuses the whole duplicate without writing
  if any target belonging already stands in its place.
- Each species supplies only what it alone knows: its frozen prose and its belongings map.
  Everything else — place resolution, self-copy refusal, missing folder, duplicate target,
  write-once ownership, and `--check` writing nothing — lives in `Keeping`.

## Field notes: the machine as a place (7 December 2026)

Every place in a field stands inside an outermost place: **the machine itself**.

- **What the machine offers.** A substrate reports the concrete places its machine
  provides — such as `pixels`, `keys`, `pointer`, `sound out`, `microphone`, `a clock`,
  `a disk`, and `a network` — at the end of every honesty strip and via `Trio.exe --machine`.
  A noun that requires a machine place this machine does not offer is refused by name.
- **Relative places on `pixels`.** Just as intentions can stand `inside [name]` in space or
  `while [name]` / `after [name]` / `between [a] and [b]` in time, an intention standing on
  `pixels` may take a position (`pixels, at the middle`) or stand relative to another shown
  result (`pixels, under [name]`). References obey the same cascade rules as every other
  place: the named result must exist once, be of a shown kind, and be held; if it falls,
  what stands under it falls too.
- **Live vocabulary discovery.** Each substrate holds its own set of nouns and required
  `there:` places. Rather than searching historical notes, query the substrate itself with
  `Trio.exe --help`, `Trio.exe --machine`, `Trio.exe --nouns`, or `Trio.exe --check <field.trio>`.

## Field notes: runtime result proofs and the harvester (8 December 2026)

Until now, `--check` proved only keeping (frozen, read back, compared) while other results
were verified only by external test harnesses. `--check` now runs a headless **runtime proof
stage** (`substrate/Proof.cs`) with three honest verdicts per held intention:

- **`proven`** — the runtime ran a real headless check and verified the promise (matter
  conservation/motion/barriers/brush geometry, rendered picture pixels and containment, the
  independent quadratic halo equation and zero outer ring at extent, in-memory PNG/ICO
  round-trip with no disk writes, shuffled-order pixel identity, and keeping/copy round-trips).
- **`unverified`** — syntax and references held, but the result is still unchecked prose or
  depends on live hardware/pointer input (named honestly rather than claimed proven).
- **`broken`** — a runtime check or checkable `result:` claim failed; `--check` names the
  broken promise and exits 2.

First checkable `result:` claims, earned on `fields/sand.trio` and `fields/glow.trio`:

- **Matter (`sand`)**: `none lost` / `conserved`, `falling` / `dunes made of falling`,
  `spreading sideways`, `unmoved` / `walls and floors`, `clean start` / `swept empty`,
  `N grains across` (checked against `2 * radius`), and `always flat in the end` (refused as
  `broken` via a two-basin separated-water counterexample; `fields/sand.trio` updated to the
  honest `falling, spreading sideways, none lost`).
- **Pictures (`glow`, `icon`, `cat`, `glass`, `drawing`)**: `kept as a still picture` /
  `still`, `N separate lights` / `N halos`, `falling smoothly away` / `fades to zero at edge` /
  `no outer ring` / `light following`, `no halo`, `opaque`, `translucent` / `see-through`,
  `moving` / `traveling`, `centered`, `order independent`.

New CLI flags:

- `Trio.exe --check --proofs <field.trio>` — prints per-intention `[PROVEN]` / `[UNVERIFIED]`
  / `[BROKEN]` evidence lines alongside the honesty strip.
- `Trio.exe --check --strict <field.trio>` — exits 2 if any held intention remains unverified
  (all five picture fields already pass strict mode: 41 of 41 proven).
- `Trio.exe --harvest [--all] [folder|field.trio]` — scans one field or a whole folder
  headlessly and reports broken results, unheld grammar gaps, runtime proof coverage by
  species, and unverified result lines ready to harvest next. Across `fields/`, 50 of 242 held
  intentions (20.7%) are now runtime-proven (picture 41/41, matter 6/8, cut 2/39, tape 1/12).

`tests/proof/run.ps1` runs 20 checks (positive, `--strict`, 7 hostile broken-claim fields,
no-disk-write check, and clean/hostile `--harvest` scans).




### Browser and brace join the proof stage (8 December 2026, Slice 2)

Both lived fields now prove every result at runtime (`--strict` passes: browser 6/6, brace 3/3).
Across `fields/`, 59 of 242 held intentions (24.4%) are runtime-proven.

- **Browser proves against a loopback fixture, never the remote.** The proof stands up a
  one-shot server on `127.0.0.1` and drives the same `BrowserPanel` the window uses: a typed
  address held normalized, an open crossing (status, type, final address after a redirect), a
  dead port closed and *named*, a page laid out as headings, paragraphs, lists and links that
  reflows (taller at 280px, ink never past the width), a tap following `next` while a
  `javascript:` link is refused, back and forward in one touch, reload without growing the trail.
  The remote at the field's own address stays outside: witnessed, never crossed in a check.
  Readable claims: `one touch away` / `where you have been`, `the place being asked for`,
  `crossed the wire`, `why the door stayed closed` / `broken borders`, `readable text` /
  `flowing to the window's width`, `changing the held address`, `scripts` / `styles` / `media`.
  Refused as broken: `scripts run`, `always open` / `never closed`, `nothing hidden`.
- **Brace proves in a scratch place.** `TrioPaths.StandIn` stands trio in a temporary store and
  fields folder for the length of the proof; the real `store\shelf` and `store\unkept` are never
  touched. The minute edge is now one piece, `BraceClock.Edge`, run by both the window's timer
  and the proof: tell unkept → seen; edge → state copied byte-identical onto the shelf; work gone
  → named "nothing written down yet", not guessed; kept → unkept empty, next edge rescues none;
  a note from a window that is gone counts for nothing. What a check cannot prove is said in the
  evidence: no real minute is waited. Readable claims: `once a minute` (any `N times a minute` is
  checked against `BraceClock.MinuteMs`), `empty when all are kept`, `until it is kept`,
  `recovery copy` / `autosave`, `held in plain sight`. Refused as broken: `every field` /
  `all fields` (brace rescues only children that told it).

Lessons harvested:

- **Denials before affirmations.** A lie can sit inside an otherwise honest piece
  (`autosave: a recovery copy of every field`). The first reader matched `recovery copy` and
  passed the lie; claim readers must test refusals first. Caught by its own hostile fixture.
- **A proof must stand in a place, not in the user's place.** Anything that writes (brace's shelf)
  is proved inside a scratch stand-in, the same rule as `--check` writing no `store\`.
- **Border naming gap (open):** a refused connection on a dead loopback port is named
  `[offline]` ("could not reach the remote host"). True enough, but "refused" and "offline" are
  different doors; harvest for the border's fault vocabulary.

`tests/proof/run.ps1` now runs 28 checks (11 hostile broken-claim fields, two no-disk-write checks).

## Field notes: Mother value and text composition (9 December 2026)

Earned by `fields/clock-defined.trio` and `fields/clock-quiet.trio` on bare
metal. A named result can now define a text composition, which other intentions
reuse and display while Mother runs. This subset uses the existing triad:

- At `the clock`: `the hour of day`, `the minute of hour`, and `the second of minute`
  hold named numbers from one hardware time snapshot.
- At `the field itself`: `text of [number], padded to 2 digits` holds text
  (padding optional, 0..8); `text joining [hh] ":" [mm] ":" [ss]` defines
  composed text from quoted ASCII literals and named text results.
- At `pixels, at 8,25, size 4`: `[clock-face], in white` projects the text.
  Position is top-left canvas hundredths of the containing view; size is
  integer BIOS-font scale 1..8. Size and position remain in `there`.

Definitions are field-local, references may point forward, and intention
order does not change their values. Missing or duplicate names, wrong types,
cyclic bindings and capacity exhaustion are refused. The finite limits are
16 intentions, 16 parts per join and 96 bytes per composed text; settling is
bounded to 16 passes, with no heap or recursion. This is a finite composition
vocabulary, not arbitrary English evaluation or parameterized libraries.

The two examples loaded and ticked in one local QEMU boot with the same ISO
hash throughout. The old Rust clock shortcut remains supported but is not
used by these fields. Runtime text-fit failures are named separately in the
stage; arbitrary result prose is not checked. Full syntax, limits and evidence:
`docs/MOTHER-CLOCK-LANGUAGE.md`.

## Field notes: definitions shared from Mother (9 December 2026)

Mother now holds a separate numeric/text definition source in RAM. An explicit
`[mother.name]` reference resolves into Mother's named results; `[name]` remains
local. References return shared results rather than importing their defining
intentions. Local names cannot shadow a qualified Mother reference, and missing
local names do not fall back to Mother. The `mother.` prefix is reserved.

The seven-intention clock definition in `fields/mother-clock-definitions.trio`
feeds the two-intention `shared-clock-left.trio` and one-intention
`shared-clock-right.trio`. Both child panes tick from a shared snapshot.
Replacing only Mother's definition changes all three views to `Now HH:MM`;
the stored child texts remain byte-identical. A cyclic replacement is refused
without destroying the previous definitions. Forty host tests and 23 live
QEMU checks pass. Host checks establish shared result pointer identity as well
as the separate local intention counts.

The current Mother control installs a fully validated live value field into
RAM; the source survives tossing or changing the live field but is not silently
persisted across boots. This extends numeric/text composition only. Parameters,
independent mutable instances and growing storage remain unimplemented. Existing
reader and buffer capacities are prototype resource budgets, not language laws.
Exact installation, semantics and limits: `docs/MOTHER-SHARED-DEFINITIONS.md`.

## Field notes: shared window layout (9 December 2026)

Windows and metal both read `a window titled "Title", saying "Message"` at
`the canvas, from x1,y1 to x2,y2`. Coordinates are whole percentages 0..100,
with positive width and height. Quoted titles and messages contain printable
ASCII; titles must not be empty. Each intention paints a bordered pane with a
title and a clipped single-line message. Later panes paint over earlier panes.
Invalid geometry and unread words are refused. No media behavior is implied.

`fields/video-editor.trio` supplies the first editor's three-pane arrangement.
This first step supplies layout only. The later frame slice below adds real
video pixels; file selection, timeline state and Play/Stop remain open.
The same layout field can be loaded into Mother after
boot. It is not yet a parameterized definition installed in Mother's shared
numeric/text scope. Details and proof: `docs/VIDEO-EDITOR-FIRST.md`.

## Field notes: real HTTP video frame (9 December 2026)

Both Windows and metal read `a video frame from http://host/frame?clip=sample&at_ms=0`
at `inside [window-name]`. The target must be one held window. The ship's decoded
24-bit BMP crosses the existing network border and appears in the pane's body,
fitted with its aspect ratio preserved. The heavy video codec runs beside Mother.
Status/type/length/pixel validation must succeed before runtime delivery is held.
Failures clear old pixels and name the refusal; parsing alone is not delivery.

The current receiver accepts one frame within a 76,800-pixel / 230,454-byte
resource budget, with an exact-length identity HTTP reply. Redirects, compressed
HTTP, chunking and concurrent browser/child-frame storage are not implemented.
The adapter emits at most 320 by 180 pixels. These are implementation budgets.
This is still-frame delivery, not Play/Stop transport. Full contract and evidence:
`docs/HARBOUR-FRAME-HANDS.md`; example: `fields/video-editor-frame.trio`.

## Field notes: environments in Mother, ships in the harbour (9 December 2026)

Decided with the user. An environment is a definition Mother holds; a ship's
identity is its SHA-256, its name is the one the user's Keep gave it, and the
harbour holds that register. Neither is minted inside an ordinary field:

```trio
there: the harbour
that: an environment with 4096 bytes of working memory
result: [crc-room]
```

is installed into Mother (`Trio.exe --define <field>` on Windows), and a
child field only refers:

```trio
there: inside [mother.crc-room]
that: [harbour.crc32-le] reading "123456789"
result: [checksum]
```

The ship runs as a version-1 native module (docs/HARBOUR-NATIVE-AGREEMENT.md)
with the environment's working memory as its scratch grant. Redefining the
environment changes the grant without touching the child or the substrate;
too small a grant is refused before entry. `reading [name]` is read and
confessed as not held yet. `harbour.` joins `mother.` as a reserved prefix.

Windows Mother also holds the numeric/text values first earned on metal
(`the hour of day` … `text joining …`, `[text], in <ink>` at pixels), ported
in `substrate/Bindings.cs` with metal's limits and refusal wording; displays,
cycles and `[mother.x]` inside Mother are refused and keep the previous
generation. Proof: `tools/test-harbour.ps1`.

Metal reads the same two clauses (`metal/src/harbour.rs`): `/define` installs the
environment into Mother, and a child's ship is read from the TRIOSTOR disk, checked
against `keep.ships` and run through `metal/src/native.rs` before the strip is
written, so a held ship means it ran and its grants were released. One ISO, one
boot: 4096 bytes holds (`2639f4cb`), redefined to 8 bytes the same child is refused
before entry, back to 4096 it holds again. Proof: `metal/prove-harbour.py`. On metal
a display that shows an environment is refused as an unheld intention before the
"no displays" rule is reached; Windows names the display rule.

## Field notes: a clip, a ship reading it, a frame shown (9 December 2026)

Decided with the user: our own Motion JPEG decoder ship now, H.264 later through a
version-2 ship format; clips come from the store/disk; three separate intentions.

```trio
there: the store
that: a clip "sample.avi"
result: [clip]

there: inside [mother.video-room]
that: [harbour.mjpeg] reading [clip] at 0 ms
result: [frame]

there: inside [preview-window]
that: [frame]
result: [shown-frame]
```

- `a clip "<file>"` stands in the store; the file name is `[a-z0-9][a-z0-9._-]{0,30}`.
  A clip the store does not hold refuses that clip and the ship reading it.
- `reading [name] at N ms` names a clip in the same field (exactly one, held). The
  ship receives `TRIOREQ1`, the time as a little-endian u64, then the clip bytes, and
  answers with one canonical bottom-up 24-bit BMP (at most 320x240).
- A bare `[name]` placed `inside [window]` shows the frame that ship produced. One
  shown frame per field (one receive room).
- Wording differs slightly between hosts for a stray name: Windows says
  "its material [x] names no clip in this field", metal "its material [x] is named
  by no intention". Metal's strip carries "module reported error"; the code
  (for example `0x80000013`, past the clip) appears in its witness line and banner.

Example: `fields/video-editor-decode.trio` with `fields/video-room.trio` installed
into Mother. Proof: `tools/test-decode.ps1` (Windows) and `metal/prove-decode.py`.

## Field notes: Play and Stop (9 December 2026)

Decided with the user: Play/Stop over the one clip before file selection; the time is
`at [playhead]` in the ship's that; buttons that the pointer presses, and the space key.

```trio
there: inside [timeline-window], from 2,10 to 14,90
that: a button "Play" playing [playhead]
result: [play]

there: inside [timeline-window], from 16,10 to 28,90
that: a button "Stop" stopping [playhead]
result: [stop]

there: inside [timeline-window], from 30,10 to 98,90
that: a playhead over [clip], the space key playing and stopping it
result: [playhead]

there: inside [mother.video-room]
that: [harbour.mjpeg] reading [clip] at [playhead]
result: [frame]
```

- **Controls stand inside a window**, `from x,y to x,y` in whole percentages of the
  window's body (below its title bar). The there carries the dimensions; the that names
  the thing. A control inside anything but a window is refused (`its place [x] is not a window`).
- **A button names what it moves**: `playing [x]` or `stopping [x]`, and [x] must be one
  held playhead. A label is 1 to 16 printable characters.
- **A playhead names its clip.** Its length and frame interval come from the clip's own
  AVI header; a clip with no timing is refused. One playhead per field (one position,
  one shown frame).
- **The space key works only when the playhead names it** (`, the space key playing and
  stopping it`). On metal, space types into the ask line while anything is typed there.
- **`at [playhead]`**: the ship reads the clip where the playhead stands, rounded down
  to the start of its frame. A ship at a playhead over another clip is refused.
- **Behaviour.** Play from where it stands (from 0 at the end); Stop holds the position;
  playing stops by itself on the last frame. Frames are skipped when the clock moves past
  them; each shown frame is one full ship run with its grants released.
- **Unheld references fall together**: a playhead over a name nothing carries takes its
  buttons, the ship reading at it and the shown frame with it.

Example: `fields/video-editor-play.trio`. Proof: `tools/test-decode.ps1` (PlayTests, 40
checks, deterministic time plus one wall-clock run) and `metal/prove-play.py` (27 checks:
real pointer clicks and space key in QEMU; every frame Mother witnessed while playing is
byte-identical to the Windows frame for the same time). The sample clip is a one-second
test pattern, so successive frames differ only in small details.

## Field notes: choosing a file (9 December 2026)

Decided with the user: the list's clips are named in the field; a click shows the chosen
clip's first frame, stopped; the list opens on its first clip.

```trio
there: the store
that: a clip "sample.avi"
result: [first]

there: the store
that: a clip "screen.avi"
result: [second]

there: inside [files-window], from 2,4 to 98,98
that: a list of [first], [second], the pointer choosing one
result: [chosen]

there: inside [timeline-window], from 30,10 to 98,90
that: a playhead over [chosen], the space key playing and stopping it
result: [playhead]

there: inside [mother.video-room]
that: [harbour.mjpeg] reading [chosen] at [playhead]
result: [frame]
```

- **A list is a control**: it stands inside a window, `from x,y to x,y`, like a button. It
  names one to eight clips, each once, each one clip intention of the same field. One list
  per field (one chosen clip).
- **The list's result stands for the clip chosen in it.** A playhead runs `over [chosen]`
  and a ship reads `[chosen]`; both follow the choice. Nothing else in the play grammar
  changes.
- **Rows.** One row per clip, 20 pixels high, in the order written, showing the file name.
  The chosen row is lit. Rows that do not fit the rectangle are not drawn and cannot be
  pressed (no scrolling yet).
- **Choosing.** A press on a row stops the playhead, stands it at 0 of that clip, reads the
  clip's own length and shows its first frame. Play or space then plays it.
- **A clip the store lacks refuses only itself.** Its row stays, in the refusal colour;
  pressing it is refused and what was chosen stays. The list opens on its first clip the
  store holds. With none held the list still holds its rows; the playhead and ship do not.
- **A list needs a pointer**; without one it is not offered.
- Witness lines, both hosts: `chose "file"` then the frame line; `refused "file": no such
  clip in the store`. Metal prefixes them with `transport: `.

Example: `fields/video-editor-files.trio`. Proof: `tools/test-decode.ps1` (FilesTests, 36
checks) and `metal/prove-files.py` (22 checks: real pointer clicks on the rows in QEMU,
every frame byte-identical to the Windows frame). The second clip, `tests/native/clip/
screen.avi`, is the user's 15.3 s screen recording at 320x180, 10 frames a second;
`screen.crc` beside it lists the CRC32 of each frame the ship decodes.


## Field notes: H.264 clips (9 December 2026)

Decided with the user: key frames first, MP4 clips, and the ship is named in the field.
No new words: `fields/video-editor-h264.trio` is the files field with `.mp4` clips and
`[harbour.h264] reading [chosen] at [playhead]` inside `[mother.h264-room]`
(`fields/h264-room.trio`: 262144 bytes of working memory; the H.264 ship in the 64 KB
MJPEG room is refused before entry, "insufficient scratch grant"). One new refusal:
**a list holds clips of one kind** (one file ending), because one ship reads every member.
Both hosts read an MP4's frame timing from its index (`moov`: `mdhd` timescale, `stts`).

The ship (`harbour-native/h264/`, 36.8 KB, no panic paths) holds CAVLC I slices
(I4x4, I16x16, I_PCM), any number of slices, deblocking, 4:2:0 8-bit up to 320x240,
from an MP4 whose index comes before its media. Refused by name: P/B frames
(0x80000027), CABAC (0x8000002A), index after media (0x80000022), over 320x240
(0x80000029). Proofs: `tests/H264Tests.cs` (45 checks: every frame of six encodings
byte-identical to ffmpeg's decode), `tests/H264FieldTests.cs` (18), and
`metal/prove-h264.py` (17: all 152 played frames of `screen.mp4` byte-identical to the
Windows frames, median ship run 47 ms). Metal's working-memory region is now 256 KB.
Next step, not started: P frames (needs a ship that keeps its reference picture between
frames, ship format version 2).

## Field notes: doors in the border (9 December 2026)

Decided with the user: AI doors stand in `there: the border`; each door names its model
in the field; a door's key is typed once by the hand and kept in Trio's store, never in a
field. Written first as `fields/mother-desktop.trio`, read by metal's own reader (so bare
metal and the desktop hold the same words):

    there:   the border
    that:    a door to "https://openrouter.ai/api/v1", the model "openrouter/auto", opened with the key "openrouter"
    result:  [openrouter]

    there:   inside [mother]
    that:    one of [local], [openrouter], the hand choosing one
    result:  [ai]

Mother's clause gains **and the AI through [ai]**: a door, or a choice of doors. The address
speaks the OpenAI chat protocol and ends in `/v1`; Mother posts to `<address>/chat/completions`
with the model named, and the key as a Bearer token. F6 or `/door <name>` is the hand
choosing; the choice is kept (`door.cfg`). A keyed door with no kept key makes Mother wait
for the hand: the key is typed as stars and kept as `key-<name>`; the witness says only
that it was kept and its length.

Refused by name: a door outside the border; a door with no model; an address not ending in
`/v1`; **a key over http://** ("a key never crosses in the clear"); a choice member that is
not a door; a machine with no network. ChatGPT's door is still undecided, so
`a door to ChatGPT, opened by signing in` reads as an unheld door (4 of 5).

Honest limit: the store is not encrypted, so a kept key is readable by whoever holds the
store file or disk.

Proofs: metal host tests 64/64 (7 for doors), `MOTHER_M1_QEMU` 14/14, and
`desktop/doors.py` 17/17 on Windows and Linux: a local mock door asked with the model and
no key, F6 to OpenRouter, the key typed once and kept, OpenRouter answering the fake key
with HTTP 401 over TLS, and a second run asking through the remembered door and kept key.

## Field notes: the razor and Delete, the hand writing prose (10 December 2026)

Decided with the user: a cut lives **in the field, as prose**; the razor is **carried by the
pointer**; Delete leaves **a gap of black**; first proven on the desktop (Windows and Linux),
which now runs ships. `fields/video-editor-razor.trio` is the H.264 editor with a track
in place of the files list:

```trio
there: inside [timeline-window], from 30,4 to 42,42
that: a razor cutting [track], carried by the pointer
result: [razor]

there: inside [timeline-window], from 44,4 to 56,42
that: a button "Delete" removing the chosen piece of [track]
result: [delete]

there: inside [timeline-window], from 2,52 to 98,96
that: a track of [whole], in turn, the pointer choosing a piece
result: [track]

there: inside [track]
that: [screen] from 0 to 15.3 seconds
result: [whole]
```

The hand cut it at about 4.2 s, chose the second piece and pressed Delete. F2 kept this,
written by Mother, not by the author:

```trio
there: inside [timeline-window], from 2,52 to 98,96
that: a track of [whole], [whole-2], in turn, the pointer choosing a piece
result: [track]

there: inside [track]
that: [screen] from 0 to 4.1 seconds
result: [whole]

there: inside [track]
that: black for 11.2 seconds
result: [whole-2]
```

- **The cut's `in turn` joins the editor.** A track names its pieces in order, as the cut's
  reels do (`[x], [y], in turn`); no piece says where on the track it starts. A piece stands
  `inside [track]` and its track must name it (a piece the track does not name is refused:
  "its track does not name it in turn"). One track per field, at most 16 pieces, of one
  kind of clip (one ship reads every piece).
- **A piece names a span of its clip: `[clip] from A to B seconds`.** This is the source
  in-point the cut notes listed as a hole. Seconds are whole or have up to three decimals;
  a piece ends after it begins. The playhead and the ship run over the track
  (`a playhead over [track]`, `reading [track] at [playhead]`): at track time t the piece
  standing there plays its clip at `A + (t - start)`, so pieces may play out of the
  clip's order.
- **`black for N seconds` is a gap.** It holds the length of what was removed, so nothing
  after it moves; it shows a black frame the size of the last frame decoded.
- **The razor is a control the pointer carries**: its button takes it up and puts it down
  (lit while carried). A press on a piece cuts it on the edge of the frame under the
  pointer. The first half keeps the name; the second takes the first free `stem-n`
  (`[whole-2]`, `[late-2]`) and follows it in the track's turn. Black can be cut too.
  A press on an edge between pieces is refused.
- **Without the razor, a press on a piece chooses it** (outlined); **Delete** turns the
  chosen piece into black of its own length. Refused by name: Delete with nothing chosen,
  Delete on black.
- **The hand writes prose, then Mother reads it again.** Each cut and Delete rewrites the
  live field's own words in place (the intentions point into the text), the field is read
  again and the playhead keeps its place. The edit is in RAM until F2 keeps it, as any
  field.
- Witness lines: `transport: razor taken up`, `transport: cut [whole] at 4100 ms: [whole]
  [screen] from 0 to 4.1 seconds, [whole-2] [screen] from 4.1 to 15.3 seconds`,
  `transport: removed [whole-2]: black for 11.2 seconds`, and per frame `… [piece] reads
  <clip> at <ms>` or `transport: black at <ms> [piece]`.

Ships on the desktop: metal's reviewed runner (`native.rs`) takes its arena from the host;
the desktop asks its operating system for one executable block. Same honest boundary as
metal: trusted, cooperative code on Mother's thread.

Proofs: `desktop/razor.py` 21/21 on Windows and Linux. Every frame before the cut is the
Windows ship's frame for its time (`screen-mp4.crc`), every frame after is black, the kept
prose is read back from the store, and pieces played out of order read the clip at the
right place. Also `desktop/editor.py` 9/9 on both, metal host tests 67/67 (3 for these
words) and metal's `prove-h264` 17/17.

Limits: the razor and Delete are proven on the desktop only. Metal compiles the same code
but has no QEMU proof for them yet, and the Windows substrate does not read these words.
Nothing adds a clip to the track from a list, and there is no trimming, dragging, ripple or
undo. A press on the track does not move the playhead.

## Field notes: Mother's field, the harness first (10 December 2026)

Decided with the user: **Mother is the field that holds everything together**; the AI
harness is one intention in it, named `[ai-harness]`. At first start only the harness is
there. There are no apps: Mother knows what can be done, and the AI puts together what the
user asks for from it. The hand keeps it with F2, and the shelf shows it at the next start. `fields/mother-desktop.trio` holds the harness, its doors and one room:

```trio
there:   the canvas
that:    a shelf of fields, open to the hand and the AI through [ai]
result:  [ai-harness]

there:   the harbour
that:    an environment with 262144 bytes of working memory
result:  [h264-room]
```

- **A room in Mother's own field is a capability, not a window.** Nothing draws it. Whatever the
  AI puts together may run a ship in it as `inside [mother.h264-room]`, with nothing sent
  to define it first. A ship's `inside [room]` also reads in Mother's own field. A name
  Mother does not hold is refused: "Mother holds no environment by that name".
- **The field reader holds up to 48 intentions** (was 16), so one Mother field can hold
  what a whole app suite needs; a binding still joins at most 16.
- Mother's field holds 5 of 6: the ChatGPT door is still refused by name.

Checked by `desktop/mother.py`: first start shows only the harness (nothing settles); a
stand-in AI on the local door answers with a field whose ship runs in Mother's room with
nothing sent to define it; F2 keeps it and the next start shows `shelf 1 fields`; a room
Mother does not hold is refused by name.

## Review: the razor words against the lived grammar (10 December 2026)

The user's reading: the video editor exists only to farm grammar for the language Mother
holds. Read against SPEC.md and the cut notes above, the razor words of 10 December are
not sound yet. They stay readable while this is decided; nothing below is a new rule.

- **A second list grammar.** The lived cut says a list is a noun whose result is made of
  results: `there: inside [film], the picture lane` / `that: [opening], [closing], in turn`.
  The razor field invented `a track of [x], [y], in turn` beside it, a new noun for the same
  thing.
- **The hand inside a that.** `…, the pointer choosing a piece` puts a binding to the hand
  in the that. The user's rule is that the there carries every dimension and the that only
  names the thing.
- **Verbs of doing.** `a razor cutting [track]` and `a button "Delete" removing the chosen
  piece` are actions. The lived reading is that a cut is a place in time (the edge
  `between [x] and [y]`), not an action.
- **A piece's span.** The lived form is `[a] for 3 seconds`; the source in-point was a named
  hole. `[clip] from A to B seconds` fills it with a new form instead of extending the
  lived one. `black for N seconds` follows the lived form.
- **Words in Rust, not in Mother.** The track, piece, razor and Delete were added to the
  reader's closed noun list and to Rust code. Mother is meant to hold the language, with
  new meanings defined in Trio and loaded while she runs (`docs/MOTHER-LANGUAGE-PILOT.md`).

Next, by the protocol: write the razor and Delete again as fields in the lived grammar, read
their confession, and let it say what is missing.
