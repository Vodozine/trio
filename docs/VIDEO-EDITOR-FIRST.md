# Video editor: first shared step

The requested first editor has a narrow video-file list at upper left, a preview
with Play and Stop, and a timeline across the bottom. Windows and metal must
advance together from this step onward, including grammar additions.

## Implemented: window layout

`fields/video-editor.trio` defines three bordered, titled panes using a reusable
window noun. Titles, messages and geometry live in Trio text. The substrate has
no editor-specific title, layout, media list or timeline behavior.

Each window uses this grammar:

```trio
there: the canvas, from 2,2 to 24,70
that: a window titled "Video files", saying "No video reader yet"
result: [files-window]
```

Corners are whole percentages of the containing viewport, from 0 through 100.
The second corner must be strictly right of and below the first. Titles are
nonempty quoted printable ASCII; messages use the same character set and may be
empty. Unread suffixes and invalid coordinates are refused. Titles/messages are
single lines clipped to their pane. Panes can overlap; later panes paint last.
This step provides layout, not movable/resizable operating-system windows.

Windows reads this through `substrate/Window.cs`; metal reads and paints it through
`metal/src/window.rs`. It works both at standalone boot and through Mother's live
field loader, including the existing keep/reopen workflow. A field's source is
the reusable layout; this does **not** extend Mother's numeric/text shared
definition scope to parameterized window definitions.

## Still required for the requested version

No video-file enumeration, video decode, selection, populated timeline, or
Play/Stop transport is implemented by this original layout step. The old
Windows Cut implementation uses host FFmpeg and is not a metal implementation.
It is kept intact as reference, not claimed as shared progress.

Next: follow the existing Harbour decision: heavy codecs run beside Mother;
frames cross the existing plain-HTTP network door. Do not try to port host
FFmpeg into Mother. Establish the same frame delivery on both substrates,
display one actual frame, then connect file selection and one shared transport
position to the preview and timeline. Docking a dependency remains the user's
Keep under Harbour rule 4. Keep this first version to Play and Stop; editing,
effects and export are outside this request.

The subsequent frame step is now implemented on both substrates:
`fields/video-editor-frame.trio` receives a real video frame over HTTP into
the preview. Contract and evidence: [Harbour frame hands](HARBOUR-FRAME-HANDS.md).
File selection, timeline transport and Play/Stop remain next.

## Verification

- `tools/test-windows.ps1`: parser refusal and geometry checks, plus a real
  Windows form capture in `artifacts/video-editor/windows.png`.
- Metal host suite includes window grammar, negative cases, pixel capability
  refusal and layout changes driven by source text.
- `metal/prove-windows.py`: loads the shared field into an already running Mother,
  changes the preview's position and title through text alone, checks changed
  framebuffer pixels, and refuses out-of-range bounds. Uses handwritten local
  fixture delivery, no models, no existing disks, and one Mother ISO.

Screenshots and the live proof report are under `artifacts/video-editor/metal`.

Final run: 14 Windows checks, 42 metal host tests and 7 live Mother checks pass.
Both release builds succeed. Existing unrelated compiler warnings remain.
