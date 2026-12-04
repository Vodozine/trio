# cut — the composition language and model

`cut` describes a video composition as a Trio field. The field is the
document: the UI edits a `CutProject`, preview and export interpret that same
project, and `CutField` moves it between memory and disk without losing
declared meaning. Nothing in the model decodes media or draws pixels.

Owner: model/language (substrate/CutModel.cs, substrate/CutField.cs,
fields/cut*.trio, this document).

## Field shape

A cut field keeps the existing Trio structure — `field:`, then clauses of
`there:` / `that:` / `result:`. The composition lives in `that:` lines as
whitespace-separated `key=value` tokens. `there:` lines are the human
placement and are not interpreted. `result:` lines are the clause's name;
they are never asserted verified. One `result:` form is machine-read: a line
opening with `promise` declares a result check (see Promises).

Any other result prose is **retained**: it is kept on the clause's own model
object (the additive `Note` field on CutProject/CutAsset/CutTrack/CutClip/
CutPromise), survives clone, history, save and reopen verbatim, and is
reported by `CutModel.CheckPromises` as an `unsupported` check named
`result:<place>` — surfaced honestly, never verified, never silently lost.
It does not invalidate the model, so `Validate` (which gates rendering)
ignores it. The one exception: prose that exactly matches this serializer's
own canonical naming (e.g. `asset "a" — video on the shelf`) is derivable
from the model, regenerates identically on save, and is therefore not
retained as a foreign claim.

Long lines may wrap: the substrate's field parser joins continuation lines
with a single space, so tokens must simply stay whole on one line each.

### Values, quoting, escapes

A value is either a bare token (`kind=video`, `start=75`, `fps=30/1`,
`muted=false`) or a quoted string (`id="c1"`, `text="she said \"cut\""`).
Inside quotes the escapes are `\"`, `\\`, `\n`, `\r`, `\t`; anything else
after a backslash is an error. Numbers are invariant-culture and must be
finite — `NaN` and `Infinity` are rejected at the border. Booleans are
`true`/`false`; `fps` is a positive rational `N/D` (a bare `N` means `N/1`).

### Strictness

The parser is strict so nothing is silently lost:

- an unknown leading word (`montage …`) is rejected, naming the clause;
- an unknown key in a known clause is rejected, naming the key;
- malformed numbers, booleans, rationals, unterminated quotes, unknown
  escapes, duplicate keys, duplicate promise names are rejected;
- a second `cut` clause is rejected; a field with no `cut` clause is rejected;
- `cut version=` other than 1 is rejected.

Unknown *values* of `kind=` parse (so they round-trip) but are reported by
`CutModel.Validate` as `unsupported` — retained and named, never dropped.

## Vocabulary

### `cut` — the room (exactly once, first)

```
that:    cut version=1 width=1920 height=1080 fps=30/1 audio-rate=48000
```

| key | type | default | notes |
|---|---|---|---|
| version | int | 1 | must be 1 |
| width, height | int | 1920, 1080 | output contract is 1920x1080 SDR; other sizes parse but `Validate` rejects them explicitly |
| fps | rational | 30/1 | any positive rational parses (30000/1001 tested) |
| audio-rate | int | 48000 | 48000 only; others parse but are rejected by `Validate` |

### `asset` — a source on the shelf

```
that:    asset id="a" path="../tests/cut/fixtures/a.mp4" kind=video
```

Required: `id`, `path`, `kind` (`video` / `audio` / `image`). Optional:
`duration-frames` (long, project frames, 0 = not yet probed) and
`has-audio` (bool) — these mirror probed model fields so a probed project
round-trips; hand-written fields normally omit them.

`path` resolves against the **field file's directory**, never the current
directory. On save, paths are written back relative to the saved file with
forward slashes (a path on another drive stays absolute). Paths with spaces
are fine — they are quoted.

### `track` — a lane

```
that:    track id="v1" kind=video order=0 muted=false
```

Required: `id`, `kind` (`video` / `audio` / `title`). Optional: `order`
(int, default 0 — compositing order, ascending, list order breaking ties),
`muted` (default false).

### `clip` — a span of borrowed time

```
that:    clip id="c1" track="v1" asset="a" start=0 in=0 length=90 fade-in=0
         fade-out=15 gain=1 opacity=1 x=0 y=0 scale=1 link="" text=""
```

Required: `id`, `track`, `length`. Everything else defaults from the model:
`asset=""`, `start=0`, `in=0`, `fade-in=0`, `fade-out=0`, `gain=1`,
`opacity=1`, `x=0`, `y=0`, `scale=1`, `link=""`, `text=""`.

A clip with an empty `asset` and non-empty `text` is a title clip and belongs
on a `title` lane. A `video` lane holds `video`/`image` assets. An `audio`
lane holds `audio` assets — or a `video` asset, meaning its audio stream:
**source video audio is silent unless represented by an audio-lane clip.**
`link` is an editing relationship only (see Edits); it never changes what is
rendered.

### Promises — named result checks

Two accepted forms, one meaning:

```
result:  promise name="duration" metric=duration-frames expected=165 tolerance=0
```
(on any clause, the blueprint's workspace-result form), or a clause of its own:
```
that:    promise name="duration" metric=duration-frames expected=165 tolerance=0
```

Required: `name`, `metric`, `expected`; `tolerance` defaults 0. Duplicate
names are rejected. `CutField.Save` writes the first promise as the cut
clause's result and any further promises as their own clauses.

Metric vocabulary, answered by `CutModel.CheckPromises`:

- `duration-frames` — answered now: satisfied iff
  |`CutModel.Duration` − expected| ≤ tolerance; the unmet check names the
  promise and states the actual frame count.
- `output-*` (reserved for the export gate, e.g. `output-frames`) — stays
  `pending` with an honest detail until a rendered output exists; verified
  during/after export, never before.
- anything else — `unsupported`, named, never faked.

## Timing

Frame intervals are half-open: a clip covers `[Start, Start+Length)`.
`Start`, `In`, `Length`, fades are all **project frames** (source `in` too).
Frame seconds = `frame * FpsDen / FpsNum`, computed from integers each time —
never accumulate floating-point frame steps. Converting a source timestamp to
frames rounds to the **nearest frame, halves away from zero**
(`CutModel.SecondsToFrame`). No speed changes exist in this vocabulary.

## Compositing meaning (shared by preview and export)

Video: tracks by `order` ascending, then clip list order; later paints over
earlier. Each source frame is aspect-fit centered into 1920x1080, then
`scale`, then pixel offsets `x`,`y`. `opacity` multiplies linear `fade-in` /
`fade-out` ramps. A dissolve is two overlapping clips with complementary
fades. Audio: `gain` multiplies the same linear fade ramps; independent lanes
sum (the engine documents clipping protection). Muted lanes contribute
nothing.

## Model API (substrate/CutModel.cs)

Blueprint contract: `CutModel.Clone`, `CutModel.Duration`,
`CutModel.Validate`, `CutModel.CheckPromises`, `CutHistory`, `CutEdits`,
and the data types `CutProject`, `CutAsset`, `CutTrack`, `CutClip`,
`CutPromise`, `CutCheck`, `CutProbe` — public, mutable, plain fields.

Additive helpers (safe to ignore): `CutModel.FindAsset/FindTrack/FindClip`,
`CutModel.CloneClip`, `CutModel.FrameToSeconds`, `CutModel.SecondsToFrame`.

`Validate` returns named checks; every finding is `unmet` (invalid value,
nonfinite number, frame-arithmetic overflow, dangling reference, missing
media file, duplicate id, unsupported output settings) or `unsupported`
(unknown kind/metric vocabulary), each with a plain-language detail. A clean
project yields one `satisfied` check named `model`. Missing media is the
check `asset-path:<id>`. Nonfinite Gain/Opacity/X/Y/Scale and promise
Expected/Tolerance are unmet, never silently accepted. Timeline and source
sums are guarded: `Start+Length` or `In+Length` past `Int64.MaxValue` is
named an overflow, and `CutModel.Duration` saturates rather than wrapping,
so corrupt values can never overflow into a valid-looking state.

`CutHistory` holds cloned snapshots: `Apply` clones, `Undo`/`Redo` return
false at the ends, a new `Apply` clears the redo branch, and no snapshot
aliases a caller's object. Treat `Current` as read-only — edits go through
`CutEdits`, which never mutate their input.

## Edits, links, ripple

Every `CutEdits` operation validates, then returns a **changed clone**; the
input project is untouched. Invalid intentions throw `ArgumentException` with
the reason named.

- **Split(p, clipId, frame)** — `frame` strictly inside the clip. Left part
  keeps id, `fade-in`, and loses `fade-out`; right part gets a fresh id
  (`<id>.2`, `.3`, …), `in` advanced by the cut offset, `fade-in=0`, and the
  original `fade-out`. A cut is clean; fades stay at the outer edges.
- **Trim(p, clipId, sourceIn, length)** — sets `in`/`length` in place
  (`start` unchanged); fades clamp to the new length; the source range must
  fit a probed asset. Overflowing source ranges are rejected.
- **Move(p, clipId, start, trackId)** — `start ≥ 0`; empty `trackId` keeps
  the lane; a lane change must fit the clip's content kind.
- **Remove(p, clipId, ripple)** — removes the clip.

Link policy: clips sharing a non-empty `link` are one editing group.
**Split** cuts every linked clip the frame passes through; the right-hand
parts share a fresh link id. **Move** slides linked companions by the same
delta (refused if any would start before zero); the lane change touches only
the named clip. **Trim** is atomic across the group: every linked companion
takes the same source-in delta and the same length delta, so relative source
offsets between linked clips are preserved (a companion holding `in=10`
stays 10 frames ahead). If any member would fall before its media begins,
keep no frames, or overrun its own probed asset, the **whole edit is
refused** with the offending clip named, and nothing moves. **Remove** takes
the whole linked group. All edit arithmetic is overflow-checked; a clip
holding frame numbers past countable time is refused with an actionable
message rather than wrapped.

Ripple policy: with `ripple=true`, each lane that lost a clip closes its gap
— clips at or after the removed clip's start slide left by the removed
length, clamped so nothing crosses the removed clip's start. Other lanes are
untouched; because a linked A/V pair is removed together, both its lanes
shift equally and sync is preserved. Cross-lane ripple beyond the removed
group is deliberately not attempted (documented limitation; the UI can offer
it explicitly later).

## Persistence

`CutField.Load(path)` reads a field file (throws `FileNotFoundException` when
absent, `FormatException` naming the offending clause otherwise) and takes the
project `Name` from the `field:` header. `CutField.Parse(intentions, baseDir)`
does the same from parsed intentions and marks understood clauses `Held`.
`CutField.Save(project, path)` writes a canonical field **atomically**: the
text goes to `<path>.tmp` beside the target, then swaps in via `File.Replace`
(falling back to delete+move where replace is unsupported), so a crash never
leaves a half-written project. Save → Load returns an equal project — all
declared composition meaning (settings, assets, tracks, clips, promises,
links, text, transforms, rational fps) round-trips; this is exercised by the
owner's harness and open to the verification owner's independent tests.

Canonicalisation: `there:` prose is regenerated deterministically on save.
Non-promise `result:` prose is written back **verbatim** from the retained
`Note` (folded to one line; a note whose exact leading word is `promise` is
set apart with a `prose —` marker so it cannot masquerade as a promise on
reload); a clause without retained prose gets the serializer's canonical
naming, which the parser recognizes and does not treat as a foreign claim.

## Example fields

- `fields/cut-first.trio` — the small editor's shape: one picture lane, one
  sound lane, two reels joined by a 15-frame dissolve (complementary fades),
  four seconds of dialogue fading out beneath them; promise `duration` = 165
  frames, satisfied.
- `fields/cut-layers.trio` — the multitrack shape, same vocabulary, no new
  C#: two overlapping picture lanes (scaled, offset, translucent window), a
  title lane with fading caption, dialogue and music mixed independently, a
  linked video+voice pair; promise `duration` = 120, satisfied.
- `fields/cut-broken.trio` — a promise it cannot keep: 90 frames where
  `two-seconds` expects 60. `CheckPromises` returns `unmet`, naming
  `two-seconds` and the actual count. Deliberate; do not "fix" it.

All three reference the verification fixtures
`tests/cut/fixtures/{a.mp4, b.mp4, dialogue.wav, music.wav}` relative to the
field file. The fixtures are generated (not committed):
`python tests/cut/generate_fixtures.py`. On a checkout where they have not
been generated yet, `Validate` honestly reports `asset-path:*` unmet — that
is the expected state, not an error in the field. Every source clip fits its
fixture's four-second duration (checked by the verification gate).

## Known deviations from the blueprint letter

- `CutField` is an **internal** static class (public members): its `Parse`
  takes `List<Intention>`, and `Intention` is internal in Substrate.cs, which
  C# forbids on a public signature. Everything compiles into the single Trio
  assembly, so all owners can call it unchanged. Accepted by the coordinator
  (fix round 1).
- `asset` accepts/writes optional `duration-frames` and `has-audio` so probed
  projects round-trip; omitted means unprobed. Additive, defaults preserved.
- Additive `Note` string field on CutProject/CutAsset/CutTrack/CutClip/
  CutPromise carries retained result prose (defaults to `""`; safe to
  ignore). Prose claims are reported by `CheckPromises` as `unsupported`
  checks named `result:<place>`, deliberately not by `Validate`, so honest
  prose never blocks rendering or export.

## Vocabulary audit against the meeting scope

What the meeting asked the *language* to carry, checked against what the
vocabulary actually expresses and retains today. Everything in the first
list is expressible, saved, and reopened without losing declared meaning;
everything in the second is stated candidly as not expressible — nothing is
silently accepted, because the strict parser rejects tokens it does not
hold.

**Expressed and retained**: project settings (1920x1080, rational fps
including 30000/1001, 48 kHz); assets by relative path (spaces, other
drives); multitrack lanes with compositing `order` and `muted`; clip
timeline/source ranges in frames; source in/out via `in`/`length`; splits,
trims, reorders and lane moves (as resulting state); the dissolve as two
overlapping clips with complementary linear fades; per-clip `gain`,
`opacity`, `x`/`y`/`scale` transforms; titles as text clips with escaped
arbitrary text; linked picture/sound via `link`; named result promises with
expected/tolerance, including a deliberately failing one; retained result
prose; probed `duration-frames`/`has-audio`.

**Not expressible / not carried — candidly**:

- **Fade shape**: fades are linear only. No easing/curve vocabulary; the
  dissolve is the single transition, built from complementary linear fades.
  Other transition types (wipes, pushes) have no tokens — deferred by the
  meeting, rejected by the parser rather than approximated.
- **Title appearance**: only text, position, scale, opacity and fades. Font
  family, size, colour and alignment are the renderer's fixed style; a field
  cannot ask for them.
- **Audio placement**: `gain` only. No pan/balance vocabulary; stereo
  placement and the mixdown's clipping protection are engine policy, not
  declarable.
- **Image assets**: `kind=image` parses, validates and round-trips, but no
  image fixture exists and no render/export test exercises one — declared,
  unproven end-to-end. Treat as untested until the verification owner adds
  a fixture.
- **Session state**: playhead, selection, snap toggle, zoom and panel layout
  have no field vocabulary. Deliberate: a field holds composition meaning
  only; reopening restores the cut, not the view.
- **Edit history**: `CutHistory` is session-only. The field stores one
  composition, not its undo chain; ripple is an edit-time parameter, not a
  persisted timeline mode.
- **Output settings**: the 1080p SDR / H.264+AAC contract is fixed; a field
  cannot request another size, codec or rate — other values parse but are
  rejected explicitly by `Validate` as unsupported output settings.
- **Output promises**: only `duration-frames` is answerable by the model;
  `output-*` metrics stay `pending` until the independent export gate
  measures a render. The language never asserts an output verified.
- **Deferred by the meeting** (and genuinely absent, not half-present):
  magnetic timeline, keyframes, speed changes, colour tooling, multicam,
  plugins, collaboration.
