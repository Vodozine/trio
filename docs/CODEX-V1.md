# Trio Atomic Codex v1 — design notes and experiments

> **[Phase One · Figuring out how we speak](PHASE-ONE.md)** is the current research phase.
> The 22 atoms below describe the design space. [Desktop chat](../desktop/src/codex_intent.rs)
> offers 14 today. The [shared reader](../metal/src/codex.rs) can recognize
> more than the desktop can execute. The examples and engineering roadmap
> include proposals. For a runnable field start with the [countdown](../fields/codex-countdown.trio).

*Harvested 2026-12-17 from `calendar`, `vpd`, `pong`, `sheet`, `browser`, and `video-editor-razor`, grounded in `metal/src/` and `desktop/src/`.*

---

## 1. The Thesis & Three Non-Negotiable Laws

Trio's job is not to ship pre-made apps disguised as English sentences. Trio is a **lightweight, deterministic decoder** for a small, orthogonal codex that an LLM can hold completely in working memory.

- **The LLM (through Mother)** compiles human intent into a Trio field.
- **The Codex** is the exact, bounded set of domain-blind atoms the machine holds.
- **The Rust Substrate (`metal` + `desktop`)** decodes the field, holds it continuously true, and refuses anything outside the codex by name.

Three laws keep this architecture honest and lightweight:

1. **The No-App-Nouns Law.** No primitive in the core Rust substrate may name an application or domain (`calendar`, `pong`, `sheet`, `browser`, `film`, `turn`, `razor`, `todo`). If a capability is heavy binary/codec work (H.264, MJPEG, PNG, HTML parsing, audio DSP), it lives behind a `ship` or a `border`, never as an app noun in the core language.
2. **One source of truth.** The Rust registry drives the parser and the general Codex prompt. Desktop chat filters that registry to the operations it offers. Check both when changing a rule.
3. **Honest Refusal + Executable Results.** Unrecognized clauses, missing capabilities, or failed live checks never fail silently. `result:` evolves from prose comments into optional live checkable invariants (`check <expr>`) evaluated every settle pass.

---

### Desktop chat: a valid field versus a connected result

The shared reader accepts fields that can be useful without any UI. In contrast,
a full desktop chat reply needs a primary output. Thanos states its interpretation
of the request in one line before the field, for example:

```text
intent: [total_label] edit compute
```

The bracketed name identifies a laid-out label, shape, sampled surface, input or
slider. The remaining words describe what must contribute to that output:
`edit` (input or slider binding), `compute` (expression), `act` (button or
pointer), `time` (tick or clock). A static view needs just its output name.
An optional note after a spaced em dash is not a requirement. The line is a
chat contract, not another atom. It is stripped before saving.
Existing fields, visual-only edits and the standalone syntax checker keep their
own contracts.

The desktop prompt advertises a subset of the registry. Unsupported atoms,
storage and non-set effects are refused even if the general reader accepts them.
After initial evaluation and layout the host traces dependencies backwards
from the named output, including each assignment's own inputs, trigger and
guard. It uses one bit per triad (128 maximum) and visits each reachable triad
at most once. All requested dimensions are checked together at admission, not
per frame. The existing single retry may repair the wiring but cannot weaken
a valid original contract. Failure leaves the previous stage running.

This is structural evidence, not a proof of the user's request. An unrelated
expression cannot satisfy `compute`, but a connected, mathematically incorrect
expression can. A guard may never become true. A visible rectangle can be
occluded. The model can omit a requirement in its initial interpretation.
Behavioral tests and executable result checks still matter.

## 2. Six source fields and a new composition

Every contrasting field in `fields/` reduces to the same small basis when app nouns are stripped away:

| Field | What it did before | Domain-blind atoms it actually needs |
|---|---|---|
| `calendar` | 5 bespoke `Days*` nouns + hardcoded month view | `clock`, `cell` (month/day cursor), `table` in `store` (notes), `box` (grid), `repeat`, `label`, `button`, `input`, `on` |
| `vpd` | Bespoke `slider` / `shaper` / `map` / `crosshair` | `cell` ×3, `slider` ×3, `expr` (formula), `label`, `surface` (2D `sample` of `[vpd]`), `shape` (crosshair bound to `[rh],[air]`) |
| `pong` | Monolithic `PongSpecies` C# class | `cell`s (ball, paddles, score), `tick`, `pointer`, `on` (physics/bounce/reset), `shape` (dynamic coords), `label`, `button` |
| `sheet` | Monolithic `SheetSpecies` C# class | `table` in `store`, `box` (grid), `repeat`, `cell` (selected), `input`, `expr`, `label`, `on` |
| `browser` | 6 bespoke browser nouns (`Trail`, `Address`, `Crossing`, `Page`, `Follow`, `Confession`) | `cell` (`address`), `table` (`history`), `input`, `button`, `http` border, `outside`, `ship` (HTML→blocks) or `repeat`, `on` |
| `video-editor-razor` | 6 bespoke media nouns (`Film`, `Reel`, `Turn`, `Piece`, `Tool`, `Clip`) | `box` ×2, `blob` (`screen.mp4`), `table` (timeline segments), `cell` (`playhead`, `playing`), `tick`, `slider`/`pointer`, `button`, `on` (split/delete row = razor/eraser!), `ship` (`harbour.h264`), `surface` |
| **`pomodoro` (never built before)** | Previously impossible in Mother | `cell`s (`remaining`, `running`, `phase`), `tick`, `expr`, `text`, `label`, `shape` (progress bar), `button`, `on`, `audio`, `result: ... check` |

**Design question:** Can all seven use the same small vocabulary without app-specific Rust structs?

---

## 3. Canonical Triad Syntax (Regular, Zero Bespoke Idioms)

Keep Trio's core frame intact:
- Unordered set of triads (`there:` / `that:` / `result:`) under `field: <name>`.
- No imperative loops, no statements-in-sequence, no hidden APIs.
- References written `[name]` (or `[mother.name]` for Mother's shared definitions). Match the declared case. Forward references are valid.
- The shared reader checks trigger, value and writable-cell references before execution, including guards, effects and result checks. A refusal identifies the consuming triad and offending reference. Only cells can be targets of `set` or `bind`.
- External territory marked `there: outside`.

Replace ad-hoc English phrase parsers (`from x,y to x,y, with radius 6, washing into teal across`) with **one dead-regular clause shape**:

```text
field: <name>

there:  <place>
that:   <atom> [key=value ...]
result: [<name>] [check <bool-expr>] [strength <1..100>]
```

Why this change matters:
- A shared tokenizer can distinguish exact words such as `tap` and `tape`.
- We can measure whether models need fewer repair turns with regular clauses.
- **Still human-readable at a glance.**

### Places (`there:`)

| Place form | Meaning |
|---|---|
| `memory` | Volatile state held while the field lives |
| `store` | Persistent state held across restarts |
| `field` | Pure reactive computation, queries, or transition rules (`on`) |
| `workspace` | Root display area (`0,0..100,100`) |
| `inside [<box>]` | Placed inside a parent `box` (auto-laid out by parent `layout=row\|col\|grid`, or explicit `rect=x1,y1..x2,y2`) |
| `border` | Host boundary (clock, network, files, audio, native ships) |
| `outside` | Unheld external world (witnessed only; may not claim held results) |

---

## 4. The Complete v1 Codex — 22 Orthogonal Atoms

### Family 1 — State & Store (3 atoms)
Held at `memory` or `store`.

1. **`cell`** — Typed mutable scalar.
   `that: cell type=num|text|bool init=<val>`
   Result: `[name]` (holds current value).
2. **`table`** — Bounded typed record list (rows with named columns).
   `that: table cols="a:num,b:text,c:bool" [max=64] [seed="row1;row2"]`
   Result: `[name]` (row collection; supports `push`, `set`, `delete`, `clear` via `on`).
3. **`blob`** — Bounded binary asset or file handle (`store` or `memory`).
   `that: blob file="screen.mp4"` or `that: blob bytes=65536`
   Result: `[name]`.

> Persistence rule (explicit in prompt): `there: memory` is volatile; `there: store` persists `cell` and `table` automatically across restarts (no manual file `blob` needed for structured state).

### Family 2 — Compute & Time (5 atoms)
Held at `field` (except `clock` / `tick` at `border`).

4. **`clock`** — Live wall time and monotonic uptime.
   `that: clock`
   Result: `[now]` with fields `[now.year]`, `[now.month]`, `[now.day]`, `[now.weekday]`, `[now.hour]`, `[now.min]`, `[now.sec]`, `[now.ms]`.
5. **`tick`** — Periodic monotonic pulse.
   `that: tick ms=100 [when=<bool-expr>]`
   Result: `[t]` fires every `ms`. Use `on [t]` or `on [t.pulse]` to trigger a transition. Neither event is a number. Read `[t.dt]` for the interval in seconds and keep accumulated or remaining time in a cell.
6. **`expr`** — Pure reactive math & logic value.
   `that: expr <expression>`
   Operators: `+ - * / % ^ == != < <= > >= and or not`
   Built-ins: `if(c,a,b)`, `min`, `max`, `clamp`, `abs`, `floor`, `ceil`, `round`, `sqrt`, `exp`, `ln`, `sin`, `cos`, `len`.
   Result: `[name]`.
7. **`text`** — Pure reactive text formatting & joining.
   `that: text "<template with [ref] or [ref:02] or [ref:.2]>"`
   Result: `[name]`.
8. **`query`** — Pure reactive table view, lookup, or aggregate.
   `that: query from=[tbl] [where=<expr>] [sort=<col>[:desc]] [limit=<n>] [agg=count|sum:col|min:col|max:col] [at=<index-expr>]`
   Result: `[name]` (a derived table view, row, or scalar).

### Family 3 — Layout & Surface (6 atoms)
Held at `workspace` or `inside [<box>]`. All numeric layout/shape params accept literals OR `[ref]` bindings.

9. **`box`** — Container region.
   `that: box [rect=x1,y1..x2,y2] [layout=none|row|col|grid] [cols=N] [gap=N] [fill=<ink>] [border=<ink>] [scroll=true] [title="..."]`
   Layout rule: under `layout=none`, children place by explicit `rect` (`0..100` of parent). Under `layout=row|col|grid`, `rect` is optional — children flow automatically, and any explicit child `rect` acts as a proportional size hint rather than causing overlap.
   Result: `[name]`.
10. **`label`** — Rendered text.
    `that: label value=[ref]|"..." [size=1..8] [ink=<ink>] [align=left|center|right]`
    Result: `[name]`.
11. **`shape`** — Dynamic vector primitive.
    `that: shape kind=tile|bar|disc|wedge|line|crosshair ink=<ink> [rect=...] [at=x,y] [d=N] [to=x,y] [r=N] [alpha=0..100] [wash=<ink>,across|down]`
    Result: `[name]`.
12. **`surface`** — Pixel framebuffer view (from a `ship`, `blob`, or 2D `sample` of an expression).
    `that: surface from=[ref] [w=N] [h=N]`
    Or sampled 2D field:
    `that: surface sample=[expr] x=[var]:a..b y=[var]:c..d stops="0.4:blue,0.8:teal,1.2:green,1.6:yellow,red"`
    Result: `[name]`.
13. **`repeat`** — Stamps child UI per row of a `[table]` or `[query]`.
    `that: repeat over=[tbl_or_query] as=item`
    Inside `[repeat_name]`, expressions may reference `[item.col]` and `[item.index]`.
    Result: `[name]`.
14. **`embed`** — Hosts another saved field inside a `box` (preserves Mother's workspace composition).
    `that: embed field="clock"`
    Result: `[name]`.

#### Desktop experiment: visual edits without replacing the field

In the live chat dock, Shift+Enter asks for appearance only. The model gets a short
description of available bindings (labels, templates, numeric values, formulas and
slider ranges), not the current program. It can decline or return one declaration:

```text
visual: a thin gold ring around [readout] showing [remaining] of [duration]
```

This example fits `fields/codex-countdown.trio`. The same grammar works with a
level readout: `visual: a thin teal ring around [meter] showing [level] of 100`.
The target is a label. The numerator is a numeric cell or expression. The
denominator is another such reference or a positive finite number. The ring
starts at twelve o'clock and fills clockwise, clamped to zero through one.
Text centers and scales down to fit within the existing label rectangle.

The reader treats the declaration as a label modifier, not another atom or
layout child. Saved fields put these lines after the triads, one per decorated
label. A visual edit replaces only that label's previous ring. Invalid bindings,
insufficient space or a whole program in place of a declaration cannot replace
the running field through this route. Visual undo restores the previous decoration
without rewinding the program. Saving captures the declaration, not live cell values.

Ordinary Enter still permits full field replacement, which restarts the runtime.
Only the single-line visual response preserves state. This experiment supports
thin progress rings, not arbitrary natural-language styling.

### Family 4 — Hand & Declarative Transitions (5 atoms)
Controls live at `inside [<box>]` (or `border` for global keys). Transitions live at `field`.

15. **`button`** — Clickable trigger (optional keyboard shortcut).
    `that: button label="..." [key="space"]`
    Result: `[btn]` (event pulse).
16. **`input`** — Editable text or numeric field bound to a `[cell]`.
    `that: input bind=[cell] [placeholder="..."]`
    Result: `[inp]` (emits pulse on submit/Enter; updates `[cell]`).
17. **`slider`** — Numeric range control bound to a `[cell]`.
    `that: slider bind=[cell] min=A max=B [step=S] [label="..."]`
    Result: `[sld]`.
18. **`pointer`** — Live hand state inside a `[box]` (normalized `0..100` coords).
    `that: pointer in=[box]`
    Result: `[ptr]` with `[ptr.x]`, `[ptr.y]`, `[ptr.down]`, `[ptr.click]`.
19. **`on`** — Declarative state transition binding (no imperative scripts).
    `that: on [trigger] [when <bool-expr>] -> <effect> [; <effect> ...]`
    Effects:
    - `set [cell] = <expr>`
    - `push [table] col1=<expr>, col2=<expr>`
    - `update [table] at=<idx> col1=<expr>`
    - `delete [table] at=<idx>`
    - `clear [table]`
    Row-scoped dispatch rule: when `[trigger]` (e.g. a `button`) is declared inside a `repeat over=[tbl] as=var`, firing it binds that row's `[var.<col>]` and `[var.index]` into the `on` rule's evaluation scope automatically.
    Tick trigger rule: a `tick` result `[t]` triggers via `on [t]` (and accepts `[t.pulse]` as a harmless alias).
    Result: `[rule_name]`.

### Family 5 — Borders & Native Ships (3 atoms)
Held at `border`.

20. **`http`** — Network crossing (explicitly bounded, paired with `outside`).
    `that: http url=[ref] [method=GET|POST] [body=[ref]] [on=[trigger]]`
    Result: `[res]` with `[res.status]`, `[res.url]`, `[res.type]`, `[res.body]`, `[res.error]`, `[res.pending]`.
21. **`audio`** — Sound output (tone or buffer).
    `that: audio freq=<expr>|blob=[ref] play=<bool-expr> [gain=0..100]`
    Result: `[snd]`.
22. **`ship`** — Invoke a verified `harbour-native` binary module inside a granted room.
    `that: ship room=[mother.h264-room] mod=[harbour.h264] in=[blob] arg=<expr>`
    Result: `[out]` (decoded frame/bytes/record according to ship ABI).

### Built into the Frame (Not Extra Nouns)
- **Executable `result:` checks:** `result: [remaining] check [remaining] >= 0` — evaluated after every settle/transition. A failed check never crashes; it lights up the honesty strip naming `[remaining]`.
- **Conflict `strength:`:** optional `strength 1..100` on `on` rules (and overlapping `box` constraints). When two `on` rules fire on the same `[cell]` in the same tick, higher strength wins deterministically; equal strength is confessed as a conflict.
- **Named inks (shared palette):** `midnight`, `black`, `gray`, `white`, `purple`, `blue`, `teal`, `green`, `yellow`, `gold`, `coral`, `red`, `pink`.

---

## 5. Candidate rewrites in the proposed vocabulary

### A — `pomodoro`

```text
field: pomodoro

there:  memory
that:   cell type=num init=1500
result: [remaining] check [remaining] >= 0

there:  memory
that:   cell type=bool init=false
result: [running]

there:  memory
that:   cell type=bool init=false
result: [ringing]

there:  border
that:   tick ms=1000 when=[running]
result: [sec]

there:  field
that:   expr floor([remaining] / 60)
result: [mm]

there:  field
that:   expr [remaining] % 60
result: [ss]

there:  field
that:   text "[mm:02]:[ss:02]"
result: [clock_str]

there:  field
that:   expr clamp((1500 - [remaining]) / 1500 * 92, 0, 92)
result: [bar_w]

there:  workspace
that:   box rect=2,2..98,98 layout=col gap=4 fill=midnight
result: [root]

there:  inside [root]
that:   label value=[clock_str] size=6 ink=white align=center
result: [readout]

there:  inside [root]
that:   box rect=4,45..96,53 fill=gray
result: [track]

there:  inside [track]
that:   shape kind=bar ink=teal rect=0,0..[bar_w],100 r=4
result: [progress]

there:  inside [root]
that:   box layout=row gap=4
result: [controls]

there:  inside [controls]
that:   button label="Start / Pause" key="space"
result: [toggle]

there:  inside [controls]
that:   button label="Reset"
result: [reset]

there:  field
that:   on [toggle] -> set [running] = not [running]; set [ringing] = false
result: [toggle_rule]

there:  field
that:   on [sec] when [remaining] > 1 -> set [remaining] = [remaining] - 1
result: [count_rule]

there:  field
that:   on [sec] when [remaining] <= 1 -> set [remaining] = 0; set [running] = false; set [ringing] = true
result: [finish_rule]

there:  field
that:   on [reset] -> set [running] = false; set [ringing] = false; set [remaining] = 1500
result: [reset_rule]

there:  border
that:   audio freq=660 play=[ringing] gain=40
result: [chime]
```

**19 triads. Zero timer/pomodoro nouns in Rust. Live executable invariant on `[remaining]`.**

---

### B — `vpd` (scientific reactive tool)

```text
field: vpd

there:  memory
that:   cell type=num init=50
result: [rh] check [rh] >= 10 and [rh] <= 100

there:  memory
that:   cell type=num init=25
result: [air]

there:  memory
that:   cell type=num init=23
result: [leaf]

there:  field
that:   expr 0.61078*exp(17.27*[leaf]/([leaf]+237.3)) - 0.61078*exp(17.27*[air]/([air]+237.3))*[rh]/100
result: [vpd]

there:  field
that:   text "[vpd:.2] kPa"
result: [vpd_text]

there:  workspace
that:   box rect=2,2..98,20 layout=row gap=3
result: [top]

there:  inside [top]
that:   slider bind=[rh] min=10 max=100 step=1 label="Air RH %"
result: [rh_sld]

there:  inside [top]
that:   slider bind=[air] min=5 max=45 step=0.5 label="Air C"
result: [air_sld]

there:  inside [top]
that:   slider bind=[leaf] min=5 max=45 step=0.5 label="Leaf C"
result: [leaf_sld]

there:  inside [top]
that:   label value=[vpd_text] size=3 ink=gold
result: [readout]

there:  workspace
that:   box rect=2,22..98,98
result: [map_box]

there:  inside [map_box]
that:   surface sample=[vpd] x=[rh]:100..10 y=[air]:5..45 stops="0.4:blue,0.8:teal,1.2:green,1.6:yellow,red"
result: [map]

there:  field
that:   expr (100 - [rh]) / 90 * 100
result: [cx]

there:  field
that:   expr ([air] - 5) / 40 * 100
result: [cy]

there:  inside [map_box]
that:   shape kind=crosshair ink=white at=[cx],[cy] d=6
result: [marker]
```

**15 triads. Same exact atoms.**

---

### C — `video-editor-razor` (proposed timeline and H.264 ship)

```text
field: video-editor-razor

there:  store
that:   blob file="screen.mp4"
result: [reel]

there:  memory
that:   table cols="start:num,dur:num" max=64 seed="0,15.3"
result: [clips]

there:  field
that:   query from=[clips] where=([playhead] >= start and [playhead] < start + dur) limit=1
result: [active_seg]

there:  memory
that:   cell type=num init=0
result: [playhead] check [playhead] >= 0

there:  memory
that:   cell type=bool init=false
result: [playing]

there:  border
that:   tick ms=100 when=[playing]
result: [frame_tick]

there:  workspace
that:   box rect=2,2..98,68 title="Preview"
result: [preview]

there:  workspace
that:   box rect=2,70..98,98 layout=col gap=2 title="Timeline"
result: [timeline]

there:  inside [timeline]
that:   box layout=row gap=2
result: [bar]

there:  inside [bar]
that:   button label="Play / Stop" key="space"
result: [play_btn]

there:  inside [bar]
that:   button label="Split at playhead" key="r"
result: [razor_btn]

there:  inside [bar]
that:   slider bind=[playhead] min=0 max=15.3 step=0.1 label="Time"
result: [scrubber]

there:  inside [timeline]
that:   box layout=row gap=1
result: [lane]

there:  inside [lane]
that:   repeat over=[clips] as=seg
result: [seg_views]

there:  inside [seg_views]
that:   shape kind=bar ink=teal rect=0,10..100,90 r=3
result: [seg_bar]

there:  field
that:   on [play_btn] -> set [playing] = not [playing]
result: [toggle_play]

there:  field
that:   on [frame_tick] -> set [playhead] = [playhead] + 0.1
result: [advance]

there:  field
that:   on [razor_btn] when [playhead] > [active_seg.start] -> update [clips] at=[active_seg.index] dur=([playhead] - [active_seg.start]); push [clips] start=[playhead], dur=([active_seg.start] + [active_seg.dur] - [playhead])
result: [split_rule]

there:  border
that:   ship room=[mother.h264-room] mod=[harbour.h264] in=[reel] arg=[playhead]
result: [frame]

there:  inside [preview]
that:   surface from=[frame]
result: [shown_frame]
```

**Notice what happened:** `Film`, `Reel`, `Turn`, `Piece`, `Razor`, and `Eraser` disappeared from the Rust substrate completely. A timeline is just a `table`, a razor is an `on` rule splitting a row, and H.264 stays cleanly isolated inside `harbour.h264` via `ship`.

---

## 6. Historical prompt experiment on Thanos / Qwen4-35B

The sample below is an earlier prompt. Use `--codex-prompt` for the current general registry prompt. Live desktop chat uses its own narrower prompt and may include field context and repair messages.

Prompt lessons verified empirically on Thanos (`qwen4-35b-a3b`, 2026-12-17):
- **Never use `[...]` or `->` as meta-notation in docs** — they collide with real `[ref]` and `on ... ->` syntax.
- **Always include one 5-triad worked example** — raised strict triad compliance from 0/4 to 3/4 (+ 19/20 on the 4th) on first shot.
- **Avoid placeholder names in property docs** (write `.x .y .down .click` instead of `[p.x ...]`) so models never emit `[p.click]` when they named the pointer `[ptr]`.
- **State `memory = volatile, store = persisted` and `Coords: 0..100` explicitly.**

```text
TRIO CODEX v1 — Compose ONLY from the 22 atoms below. Never invent atoms or fake missing capabilities.

TWO MODES:
1) Composable ask: output ONLY raw Trio field text starting with 'field: <name>'. No markdown, no code fences, no commentary before or after.
2) Impossible ask (e.g., 3D/WebGL, camera, printing, Bluetooth, STL export): reply in 2-4 plain-English sentences naming what is not held and what can be composed instead.

STRICT FORMAT RULES:
- Every item is its OWN 3-line triad separated by a blank line:
  there: <place>
  that: <atom> <args>
  result: [<name>]
- NEVER put multiple that: lines under one there:. NEVER use indentation blocks.
- Every result: MUST start with [<name>]. Optional live check: result: [<name>] check <bool-expr>
- Coords are 0..100 (percent of canvas/parent). Put math in an expr triad, NOT inside rect= or at=.
- Separate multiple effects in on with semicolons `;`. Never put brackets around when.

PLACES: memory (volatile) | store (persisted across restarts) | field | workspace | inside [<box>] | border | outside
INKS: midnight, black, gray, white, purple, blue, teal, green, yellow, gold, coral, red, pink

ATOMS (22):
STATE (there: memory for volatile, store for persisted — no blob needed to persist cell/table):
  cell type=num|text|bool init=<val>
  table cols="c1:num,c2:text" max=64 (optional: seed="r1;r2")
  blob file="<name>" (or bytes=<n>)

COMPUTE (there: field; clock and tick at border):
  clock                              (props on result: .year .month .day .weekday .hour .min .sec .ms)
  tick ms=<n> (optional: when=<expr>) (on [name] fires; [name] is NOT a value. Read [name.dt] for interval seconds; keep changing state in a cell.)
  expr <expression>                  (ops: + - * / % ^ == != < <= > >= and or not; fn: if(c,a,b) clamp min max abs floor ceil round sqrt exp ln sin cos len)
  text "<template with [ref], [ref:02], or [ref:.2]>"
  query from=[tbl] (optional: where=<expr> sort=<col> limit=<n> agg=count|sum:<col>|min:<col>|max:<col> at=<expr>)

LAYOUT & SURFACE (there: workspace | inside [<box>]):
  box layout=none|row|col|grid (optional: rect=x1,y1..x2,y2 cols=<n> gap=<n> fill=<ink> border=<ink> scroll=true title="...")
  label value=[ref]|"..." size=1..8 ink=<ink> (optional: align=left|center|right)
  shape kind=tile|bar|disc|wedge|line|crosshair ink=<ink> (optional: rect=x1,y1..x2,y2 at=x,y d=<n> to=x,y r=<n> alpha=0..100)
  surface from=[ref] (or: sample=<expr> x=[v]:a..b y=[v]:c..d stops="t:ink,...,ink")
  repeat over=[tbl_or_query] as=<var> (children placed at: inside [<repeat_name>]; read [var.<col>] and [var.index])
  embed field="<saved_name>"

HAND & TRANSITIONS (controls at inside [<box>]; on at field):
  button label="..." (optional: key="...")
  input bind=[cell] (optional: placeholder="...")
  slider bind=[cell] min=<a> max=<b> step=<s> label="..."
  pointer in=[box]                   (props on result: .x .y .down .click)
  on [trigger] (optional: when <expr>) -> <effect>; <effect>
    effects: set [c]=<expr> | push [t] k=<expr>,... | update [t] at=<i> k=<expr> | delete [t] at=<i> | clear [t]

BORDERS (there: border):
  http url=[ref] method=GET|POST (optional: body=[ref] on=[trigger])
  audio freq=<expr> play=<expr> (optional: gain=0..100)
  ship room=[mother.<r>] mod=[harbour.<m>] in=[blob] arg=<expr>

MINI EXAMPLE:
field: counter

there: memory
that: cell type=num init=0
result: [n] check [n] >= 0

there: workspace
that: box rect=2,2..98,98 layout=col gap=4 fill=midnight
result: [root]

there: inside [root]
that: label value=[n] size=6 ink=white align=center
result: [out]

there: inside [root]
that: button label="Add 1" key="space"
result: [inc]

there: field
that: on [inc] -> set [n] = [n] + 1
result: [add_rule]
```

**Size check:** ~3.5 KB — fits comfortably inside `AI_PROMPT_MAX = 5120`, and verified empirically on Thanos (`qwen4-35b-a3b`).

---

## 7. Rust Substrate Roadmap (`metal/` + `desktop/`)

Freeze C# `substrate/` as the v0 historical reference. Build v1 solely on the shared Rust core (`metal/src/` compiled directly into `desktop/`):

### Stage 1 — Clean Foundation & Safety Fixes
- Replace ad-hoc prefix parsing with a single zero-heap `key=value` triad parser driven by a static `ATOMS` table that also generates `Mother::build_ai_prompt()`.
- Raise intention capacity (`MAX: 24 → 128`) and move Mother's large room buffers out of the desktop thread stack (eliminate the 256 MB stack hack in `desktop/src/main.rs`).
- Fix `desktop/src/arena.rs` from `RWX` (`PAGE_EXECUTE_READWRITE` / `PROT_RWX`) to `W^X` (allocate `RW`, copy ship code, flip to `RX` before entry).

### Stage 2 — Reactive Core + Executable Honesty (First Proof Milestone)
- Generalize `metal/src/bindings.rs` into the Stage 2 evaluator: `cell`, `clock`, `tick`, `expr`, `text`, `on`, plus `result: [name] check <expr>` and `strength`.
- Add dynamic `[ref]` coordinates to `shape`, plus `box`, `label`, `button`, `slider`, `pointer`, `surface` (`sample`).
- **Exit gate:** `pomodoro`, `vpd`, and `pong` all run live on `trio-desktop` and `trio-metal` with **zero** app-specific Rust nouns, and intentionally breaking a `check` clause triggers a named confession.

### Stage 3 — Tables, Repeat & Persistence (deferred during Phase One)
- Implement `table` (in `memory` and `TRIOSTOR` `store`), `query`, and `repeat`. Desktop already offers scalar `input`.
- **Exit gate:** `calendar` and `sheet` run purely from v1 atoms; delete `DaysMonth`/`DaysHeading`/`DaysYear`/`DaysTodayLine`/`DaysReturning` from `metal/src/field.rs`.

### Stage 4 — Borders & Ships Unification
- Wire `blob`, `surface(from=...)`, `http`, `audio`, and `ship` cleanly to existing `store.rs`, `net.rs`, and `native.rs`.
- **Exit gate:** `browser` and `video-editor-razor` run purely from v1 atoms + `harbour-native` ships; delete `Film`/`Turn`/`Piece`/`Tool`/`Trail`/`Address`/`Page`/`Follow` app nouns from `metal/src/field.rs`.

---

## 8. Explicit Non-Goals for v1 (Keep the Substrate Small)

- **No arbitrary scripting / user-defined functions inside fields.** Complex binary transforms belong in `harbour-native` ships; shared pure expressions belong in Mother's `definitions`.
- **No CSS engine or full DOM.** `box` (`row`/`col`/`grid`) + `label` + `shape` + `surface` is the whole layout model; HTML stays a border/ship transform into rows/blocks.
- **No hardware MMU sandboxing on bare metal yet.** `harbour-native` remains a verified-signature cooperative ABI on metal (with W^X enforced on desktop); true paging/ring-3 isolation is a separate metal milestone.
- **No backwards-compatibility shims for v0 C# WinForms jukebox species.** Those stay untouched in `substrate/` as v0 archaeology.
