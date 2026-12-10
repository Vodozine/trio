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
that: a window titled "Video files", earlier discussion "No video reader yet"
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

Decode step (9 December 2026): the user chose a native decoder ship over an HTTP
decoder beside Mother. `fields/video-editor-decode.trio` names a Motion JPEG clip
on the store/disk, `[harbour.mjpeg]` decodes one frame of it inside
`[mother.video-room]`, and the preview shows it. The same ship package
(`harbour-native/mjpeg/mjpeg.rs`, 11056 bytes) runs on both hosts; metal's frame
is byte-identical to the Windows one (frame 0 CRC32 `0x07CBEB58`, 800 ms
`0x3AFAE59F`) and every unobscured preview pixel matches it. Still frames only;
chroma is upsampled nearest-neighbour, so colour edges differ slightly from
smoothing decoders.

Play and Stop (9 December 2026): `fields/video-editor-play.trio` adds Play and Stop
buttons and a playhead over the clip to the timeline window, and the ship reads the clip
`at [playhead]`. Both hosts play by the wall clock, stop on the last frame, resume where
they stopped, and take the space key when the playhead names it. Every frame metal showed
while playing matched the Windows frame for that time byte for byte. File selection and
H.264 (a version-2 ship format) remain next; the sample clip is one second long.

Every frame on metal (9 December 2026): while playing, the ship's cargo and the clip stay
in Mother's receive room, so no frame reads the disk. Measured on the 15.3 s recording:
re-reading the 900 KB clip had cost 138 ms a frame; now a frame costs about 30 ms of
decode and 14 ms of redraw, and all 153 frames are shown.

File selection (9 December 2026): `fields/video-editor-files.trio` puts a list of two
clips in the files window. A click on a row chooses that clip: the playhead stops, stands
at its start and the preview shows its first frame; Play and space then play it. A clip
the store lacks stays a row that cannot be chosen. Same grammar, behaviour and witness
lines on both hosts. Remaining: scrolling a long list, listing what the store holds
without naming it, and H.264 (a version-2 ship format).

## Verification

- `tools/test-windows.ps1`: parser refusal and geometry checks, plus a real
  Windows form capture in `artifacts/video-editor/windows.png`.
- Metal host suite includes window grammar, negative cases, pixel capability
  refusal and layout changes driven by source text.
- `metal/prove-windows.py`: loads the shared field into an already running Mother,
  changes the preview's position and title through text alone, checks changed
  framebuffer pixels, and refuses out-of-range bounds. Uses handwritten local
  fixture delivery, no models, no existing disks, and one Mother ISO.

- `tools/test-decode.ps1`: builds the mjpeg ship, checks it against ffmpeg's
  raw planes (33 checks) and the decode field in a scratch store (21 checks).
- `tools/test-decode.ps1` also runs PlayTests (40 checks).
- `metal/prove-play.py`: pointer clicks on Play/Stop and the space key in QEMU (27 checks).
- `tools/test-decode.ps1` also runs FilesTests (36 checks); `metal/prove-files.py` clicks
  the list rows in QEMU (22 checks); `metal/prove-clip.py <clip> <crcs>` plays any clip
  to its end and requires every frame shown, none read from the disk.
- `metal/prove-decode.py`: one ISO, one boot, ship/Keep/clip on a scratch disk;
  21 checks including pixel match, 800 ms, past-the-clip, missing clip and the
  8-byte room refused before entry.

Screenshots and the live proof report are under `artifacts/video-editor/metal`
and `artifacts/metal/decode-proof`.

Final run: 14 Windows checks, 42 metal host tests and 7 live Mother checks pass.
Both release builds succeed. Existing unrelated compiler warnings remain.
