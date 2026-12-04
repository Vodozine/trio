# Glass, spoken drawing and static glow

**Delivered, 26 September 2026:** the review gate passed and the root executable
was rebuilt and verified. See the [release record](../artifacts/pictures/release/20260926-200722/result.json),
[complete console log](../artifacts/pictures/release/20260926-200722/console.log)
and [actual release window](../artifacts/pictures/release/20260926-200722/window.png).

Run `Trio.exe fields\glass.trio`, `Trio.exe fields\drawing.trio` or
`Trio.exe fields\glow.trio` from the workspace. Glass keeps a 256 × 256 PNG and
PNG-backed ICO in the executable's store. Drawing stays live: four shape kinds,
a closed straight stroke, and one traveling accent. Glow is static: four lights
with named halo ink above one midnight ground, kept as `store\glow.png` and
`store\glow.ico`. There is still no animation export.

Author the same `.trio` vocabulary for every caller. [Glass](../fields/glass.trio),
[drawing](../fields/drawing.trio) and [glow](../fields/glow.trio) are complete
examples; the earned rows and exact endpoint behavior are in
[GRAMMAR](../GRAMMAR.md#field-notes-glass-and-drawing-26-september-2026) and
[the glow notes](../GRAMMAR.md#field-notes-static-glow-26-september-2026).
The bracketed names in these fields are local picture result names, not cut's
scoped `where` declarations.

## Callable holder and painter

All methods below are available within the substrate assembly. Recognition
does not create a window, write the store, start a timer, or mutate the input
intentions. The window projects `Holds` onto `Intention.Held` for its strip.

```csharp
var field = FieldParser.Parse(path);
var picture = PictureSpec.Read(field); // null if no picture clause claims it
if (picture != null)
{
    foreach (var it in field)
        if (!SpeciesBase.Outside(it) && !picture.Holds(it))
            Console.WriteLine(it.ShortName() + ": " + picture.Unheld[it]);

    // Existing Graphics, canvas origin in pixels, pixels per hundredth,
    // elapsed seconds. One time value can be reused by several views.
    PicturePainter.Draw(graphics, picture.Shapes, 0, 0, 5, 2.0);

    // The explicit owned-surface path. Prefer this when you hold the bitmap:
    // halo ink then keeps exact straight-alpha bytes with no reflection.
    PicturePainter.Draw(bitmap, picture.Shapes, 0, 0, 5, 2.0);

    // Owned bitmap: dispose after use. This is a frame, not an animation file.
    using (var frame = PicturePainter.Render(picture, 500, 2.0))
        frame.Save("frame.png", System.Drawing.Imaging.ImageFormat.Png);
}
```

`ShapeSpec` remains the single geometry description. Its original tile/bar/
disc/wedge members now also carry radius, ink strength, wash, explicit above
references, straight stroke points/width, a bound traveling disc, and the halo
triple (`Halo`, `HaloExtent`, `HaloStrength`). `PictureWords.Read` recognizes
complete supported clauses; a shape's name comes from its result sentence only.
`PictureSpec.Read` resolves names, validates places, layers and travel, and
withholds invalid shapes. `PicturePainter.Bounds` is core geometry;
`PicturePainter.EffectBounds` is that rectangle inflated by the halo extent and
is what layer arbitration and the canvas-fit check use. `PicturePainter` paints
both the window and the kept PNG, restores Graphics state (clip, transform,
smoothing, interpolation, pixel offset) after use, and honors the caller's clip
and world transform. The caller owns the Graphics and any returned bitmap.

The host samples a monotonic Stopwatch once per repaint. All three preview
sizes receive the same elapsed time. Closing the window disposes its timer;
a static picture such as glass or glow starts none. The window title, honesty
strip and kept PNG/ICO names bind to `FieldParser.NameOf(field)`, so parsing a
second field cannot rename the first one's output. There is no procedural
animation syntax, keyframe timeline, or UI styling parser. Compose, the
mouse-driven draw/anim tools, and cut retain their existing implementations.

## The static halo

One halo modifier may be appended to a static tile, bar, disc or wedge:

```text
, with a halo of INK extending E hundredths at S percent strength
```

`INK` is one existing named ink, independent of the core ink and wash.
`E` is outward distance in canvas hundredths, `0 < E <= 100`. `S` is
`0 <= S <= 100`. There are no defaults: an incomplete, duplicated or
non-finite halo leaves the whole intention unheld rather than keeping its core.

For a canvas point p, let d be the shortest Euclidean distance to the filled
core silhouette — zero inside, measured outward from the true edge outside,
using the declared or default corner radius for tiles and bars and the actual
triangle for wedges. The halo alpha is

```text
h(p) = (S / 100) * max(0, 1 - d / E)^2
```

painted in the named halo ink beneath that shape's own unchanged core, in the
existing above order, source-over. The underlay is therefore constant inside
the silhouette, fades continuously outward, and reaches exactly zero at E with
no outer ring. An opaque core hides its own underlay; a translucent core
reveals it. Halos are not painted in a separate global pass, so an upper
shape's halo tints lower shapes according to the same layer relation.

Distances are computed in canvas units and rasterized at the caller's origin
and scale at pixel centers, so the same equation holds at 16, 32, 256, 500 and
1000 pixels. Visibility, not the equation, is what collapses in the small
previews: at scale 0.16 an extent of 9 hundredths is about 1.4 pixels.

## Limits that are actually enforced

- Named inks only; unknown inks and unsupported trailing words are unheld.
  This applies to halo ink exactly as to core ink.
- Radius applies to tiles and bars. It does not round wedges or smooth paths.
- An above relation has one target. Transitive relations are supported;
  cycles, duplicate names, and missing/unheld anchors are unheld.
- Extended pictures require order for overlapping bounding boxes, even when
  the painted geometry might not overlap. A halo widens that box by its extent
  on all four sides, including when strength is zero. Moving bounds cover the
  full route. Only shapes that can still paint contend for overlap order: an
  unheld shape keeps its own first recorded reason and does not unhold its
  neighbors, independent of declaration order. The original unmodified picture
  clauses retain legacy paint order.
- Effect bounds must fit inside the 0..100 canvas. An oversized halo is
  rejected, never silently cropped.
- Core strength, wash, radius and one halo may appear in any order, once each.
  `at half strength` stays a core modifier; halo strength must be written as
  `S percent strength`. Core strength does not scale halo strength.
- A halo on a stroke or on a traveling disc is rejected. Static glow earns no
  pulse, shadow offset, blur control, curve, group or transform vocabulary.
- Straight strokes have flat ends and bevelled joins. Closed strokes are
  outlines, not filled polygons. No curves, groups, transforms, or SVG.
- Motion here is a disc traveling a named stroke at a positive declared speed.
  Open strokes return along themselves; closed strokes circulate. No easing.
- A canvas clause is checked for its place as well as its state: a keeping or
  drawing canvas placed anywhere but the canvas is unheld.
- Static keeping requires a fully held local picture without motion; any unheld
  halo intention withholds it. Failed PNG/ICO writes leave the keeping
  intention unheld and name the failure, and previously kept files are left as
  they were. Result prose itself is still documentation, not a general
  executable promise system.
- Today every geometry rejection reads "unsupported picture clause or
  geometry". Per-clause rejection reasons are a known, deliberately deferred
  gap: rejection is honest, its wording is coarse.

## Compositing limits of the halo path

Low-alpha halo ink cannot survive the GDI+ premultiplied round trip on a
transparent surface, so the painter composes halo pixels itself in straight
alpha when it is given a `Format32bppArgb` bitmap. Consequences worth knowing:

- `Render`, keeping, and `Draw(Bitmap …)` take that exact path explicitly.
- `Draw(Graphics …)` finds a bitmap-backed Graphics through the private
  `backingImage` field of .NET Framework `System.Drawing`. This bridge is a
  fallback, not the contract: pass the bitmap when you need exact bytes. If a
  future runtime drops that field, anonymous bitmap-backed Graphics degrade to
  the blit path — alpha stays exact, ink RGB may drift by about 5 at low alpha
  on transparency. Owned paths are unaffected by construction.
- A window Graphics has no backing image and takes a 1:1 nearest-neighbour
  blit, where the destination is opaque and GDI+ blending is exact. Under a
  non-identity transform the window halo is resampled from the world grid
  while cores stay vector-exact.
- A `Format32bppPArgb` bitmap is locked and read as straight alpha, so halo ink
  can differ by one unit there (a 255 fringe reads 254). Pass
  `Format32bppArgb`. Indexed bitmaps are refused by `Graphics.FromImage`
  before any halo write.
- Caller clip (including excluded regions) and world transform, page units
  included, are honored on both paths; an exact identity fast path keeps
  ordinary callers bit-identical.

Measured `Render` cost for the whole four-halo field: 1.4 ms at 256 px,
6.3 ms at 500 px, 16.3 ms at 1000 px. Static pictures repaint only on
invalidation, so no timer runs. A future animated field mixing halos would
recompute them per frame and would want a per-scale cache.

## Verification

Two independent suites. Both compile the actual substrate sources with the
Windows .NET Framework compiler; neither carries a substitute renderer.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/test-pictures.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/test-glow-contract.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/cut-media/test-host.ps1
```

`test-pictures.ps1` runs **101 checks**, briefly shows and closes its own test
windows, writes evidence under `artifacts/pictures/checks/`, and regenerates
`source-hashes.json` on every run. Checks cover complete recognition and
rejection, alpha and directional wash pixels, spoken radius, order
independence, layer/reference failures, straight open/closed stroke geometry,
constant-distance travel on unequal segments, endpoints, repeatable times,
shared preview/export pixels, actual PNG keeping, failed-write honesty,
visible window rendering, timer disposal, and for glow: canvas place
validation, halo recognition and rejection, the quadratic law and named ink at
pixel centers, arc distance at a declared rounded corner, zero-strength bounds
versus pixels, caller clip and translation, `Draw(Bitmap …)` byte-matching
`Render`, first-reason stability, field-local keeping identity, kept PNG equal
to the painter at 256, byte-identical ICO payload, and no glow timer.

`test-glow-contract.ps1` runs **71 independent G0 acceptance checks** written
against the contract in [UI-SUBSTRATE-ROADMAP](UI-SUBSTRATE-ROADMAP.md) rather
than against the implementation, and writes to
`artifacts/pictures/glow-contract/` (canonical probes, silhouette isolations,
layer fixture, translucent core, `probes.txt`, its own hashes and log). It
reports `glow.trio` as 6 of 6 held, `Keep` true, not animated; the canonical
disc probes land on A = 127, 71, 31, 7, 0 with straight RGB exactly
79,209,197; the quadratic is distinguished from a linear wash and from a
bounding-box blur; normalized probes repeat at 256 and 1000 pixels; and a clip
sentinel confirms that pixels outside `Graphics.Clip` stay untouched.

`tests/pictures/icon.png` and `cat.png` were captured from the original
private painter before extraction; both remain pixel-identical with the shared
painter. `tools/cut-media/test-host.ps1` additionally checks the existing host,
Matter, and original Species regressions.

Native window captures are `glass-window.png`, `drawing-window.png` and
`glow-window.png`; the glow capture shows the title "Trio — glow" and the strip
"6 of 6 intentions held · face kept: store\glow.png + .ico".
`artifacts/pictures/checks/index.html` plays 60 sampled frames from the actual
renderer, allows time scrubbing, and shows the glow render and native capture
when those files exist; the same test run copies it from the template
[pictures-preview.html](pictures-preview.html), which has no images beside it
and draws no effect of its own.
These are test captures of shown WinForms controls, not a claim of a manual
desktop interaction pass.

## Status

The halo is implemented in the shared `ShapeSpec`/holder/painter path and both
suites above pass on the current sources (`substrate/Picture.cs`
`67CDBC48…`, `substrate/Substrate.cs` `6E001DDC…`). Bonham passed the final
review as the authorized substitute for Gissur. Bob's authoritative
[release record](../artifacts/pictures/release/20260926-200722/result.json)
reports `Mode=RELEASE`, `Built=true`, and root `Trio.exe` SHA-256
`471757BE66141B0D556FAA27320E6E13F2A3736A79B8AE112CC9397954F8F3E7`.
The [complete log](../artifacts/pictures/release/20260926-200722/console.log)
records picture 101/0, independent glow 71/0, and host 15, Matter 10 and
Species 50 passing checks. The actual root executable opened a visible,
responsive glow window, kept matching PNG/ICO output, and closed with exit 0.
The [window capture](../artifacts/pictures/release/20260926-200722/window.png),
[kept PNG](../artifacts/pictures/release/20260926-200722/store-after/glow.png)
and [ICO](../artifacts/pictures/release/20260926-200722/store-after/glow.ico)
are preserved with that record. Original store state was restored.

This was automated visible startup/capture/close, not a manual interaction
pass or a non-96-DPI Windows session. The documented compositing and rejection
limits remain. Field result prose remains
documentation; the suites check supported clauses and pixels, not sentences.
The next proposed step is a keyboard-level field — layout, text, focus and
keyboard, none of which the substrate has — and it is not implemented; see the
backlog in [UI-SUBSTRATE-ROADMAP](UI-SUBSTRATE-ROADMAP.md).
