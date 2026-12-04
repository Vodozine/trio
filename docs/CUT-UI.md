# cut desktop UI and reproducible UI verification

`substrate/CutUi.cs` implements `CutPanel(CutProject)` against the shared model,
field and media APIs. It does not implement another composition interpreter.
The panel supplies the bin, composition preview, resizable timeline/inspector,
linked editing, source ranges, history, multitrack stack/mute, snap and explicit
ripple, titles/transforms/opacity/gain/fades, dissolve, media visuals, save/open,
relink, recovery and cancellable export. Output-dependent promises remain pending;
unsupported result prose remains visible rather than being asserted verified.

## Run the tests

From the repository root in Windows PowerShell, with FFmpeg/ffprobe on PATH:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tests/cut-ui/run.ps1 -Visible
# If the independent fixtures have already been generated:
powershell -NoProfile -ExecutionPolicy Bypass -File tests/cut-ui/run.ps1 -Visible -SkipFixtures
```

The script compiles **actual `substrate/*.cs`**, including the actual model/media,
with the Windows Framework compiler and `/langversion:5 /main:CutUiTests`.
There are no mocks. It never builds or overwrites the shared `Trio.exe`.
Outputs go into a fresh, ignored `tests/cut-ui/artifacts/run-*` directory, or an
explicit `-OutputDirectory`. Each run saves source SHA-256 hashes, compilation
and test logs, generated fields/exports, a layout image and `presentation.csv`.
Fixture generation is owned by the independent tests under `tests/cut`.

To run only the final error/close regressions, add `-Round2Only -SkipFixtures`.
The test assembly references Framework `System.Management` to attribute encoder
processes to its own child; this is not an application dependency. Both test
source files are compiled. Missing-backend tests change only their process PATH,
never global tools or the user/machine environment.

`-Visible` deliberately opens and closes test windows. Coordinate desktop access
before using it. Without that flag, the suite runs the other cases but reports
paint/playback telemetry **pending**, because Windows can suppress painting for
an off-screen window. Exit codes are 0 for automated checks passed, 1 for a
failure, and 2 for a deliberately omitted prerequisite/check. An automated pass
never certifies physical audio/display synchronization or the entire manual gate.

The tests call the same command handlers used by buttons and exercise timeline
mouse handlers and WinForms keyboard routing. Dialog results are passed to their
normal continuations; they do not drive the operating-system file picker. This
is integration evidence, not a claim of a native mouse/keyboard walkthrough.
Recovery storage is redirected to the run directory; the user's recovery files,
original fixtures, personal storage and unrelated processes are untouched.

## Playback implementation and measurement

Preparation now calls `CutMedia.PreparePlayback` once. That helper renders the
shared composition graph to 640x360 JPEG frames (`frame000000000.jpg` onward) and
48 kHz stereo PCM (`audio.wav`). The UI owns/deletes the private cache. This
replaces the quadratic cold `RenderFrame` loop. Memory read-ahead is bounded to
16 upcoming frames plus recently displayed frames. Disk preparation still covers
the complete composition, so large projects consume time and temporary storage.
Preparation and read-ahead are cancellable background work. If a frame is missing,
audio pauses while the frame buffer catches up. Editing invalidates the cache.

MCI `waveaudio` supplies the master playback position; frame selection always
uses the rational project rate, not accumulated floating-point increments.
WinMM timer-resolution requests are scoped to active playback and released on
stop/disposal. A native MP4/MCI probe previously failed with error 266 on this
machine; the UI therefore does not depend on that optional video driver.

The internal `PlaybackPresented` event is opt-in diagnostic instrumentation. It
runs from the PictureBox paint event after image drawing and records the displayed
frame, `Stopwatch` timestamp and queried MCI position. The harness samples the
known white rectangle at the matching proxy coordinates and independently scans
the generated PCM for the beep. The CSV clock frequency is printed in the log.
These are **CPU paint-completion and audio-device-position timestamps**. They
are not GPU/compositor scanout timestamps, loopback audio recordings, speaker
arrival times, or physical synchronization measurements.

The original private smoke harness reported maximum sampled frame age 62 ms.
Its metric was `audio_ms - frame * frame_duration`, sampled from UI state rather
than paint completion. A frame naturally ages through one frame interval before
replacement, but **62 ms exceeds a strict 33.333 ms age bound**. Reporting an
integer frame-index discrepancy of one did not prove a continuous 33 ms bound.
The new measurements explicitly retain both values and the flash/beep offset.
No timing threshold was relaxed to make a failed measurement pass.

## Automated cases

- Import all four real fixtures from a path containing spaces; source in/out,
  linked insertion, save/open composition equality, named unmet promise and
  actual export stream checks. Export pixel/audio content is a separate gate.
- Linked trim exactly once through the model, split, undo/redo and branching;
  title/numeric keyboard focus retains typing and arrow keys.
- Recovery discovery and explicit dismissal without deletion; cancelled relink,
  missing replacement error, successful relink retry; malformed recovery retains
  the last valid project; recovery round-trips all serialized composition fields.
- Two video lanes, independent speech/music lanes, title text, transforms and
  opacity, waveform/thumbnail completion, mute, snap on/off mouse drags, ripple
  on/off, and complementary dissolve ranges.
- Actual visible paint events through the marker, play/pause/seek/end, resizing,
  edit invalidation and disposal/device/cache cleanup.
- Cancellation after positive export progress while resizing, cancellation after
  positive playback-preparation progress, bounded return time, partial-output
  cleanup and a successful subsequent export.
- A separate owned child process uses the default 30-second autosave timer, is
  deliberately terminated after the file exists, and the surviving composition
  is discovered and reopened in a fresh panel. Only that recorded child is killed.

## Recorded follow-up evidence (2026-09-26)

Full-source C# 5 compilation succeeded with only the existing
`Games.cs` / `PongPanel.pause` warning. The machine registry reports display
version 25H2, build 26200.9457; the unmanifested Framework test process reports
NT 6.2 compatibility version. Do not mistake the latter for the actual OS build.

Visible run `run-20260926-004951-943` recorded 40 paint events:

| Measurement | Observed |
| --- | ---: |
| Prepare 40 frames | 3,129 ms (previous private per-frame loop: 21,926 ms) |
| Mixed PCM beep onset | sample 48,001 at 48 kHz |
| White-marker paint: MCI position | 1,018 ms |
| Maximum paint-frame age | 32.000 ms |
| Maximum painted/audio-clock frame-index discrepancy | 0 |
| Export cancellation after 1% progress | 188 ms |
| Active preparation cancellation | 61 ms |

A subsequent visible run `run-20260926-005142-040` recorded preparation 3,031 ms,
white-marker paint at 1,009 ms, 40 paint events, maximum age 40.333 ms and maximum
frame-index discrepancy 1. Export/preparation cancellation took 140/123 ms.
This variation is retained honestly: the fixture marker aligns within one output
frame, but there is **no proven worst-case <=33.333 ms presentation-age bound**.
Physical audible/display synchronization remains unmeasured.

The first visible full run had **5 passed / 1 failed**. The blocking failure was
in the owner-shared model/media boundary: after save/reopen, `CutMedia.Snapshot`
rejection of retained nonstructural `result:asset:*` prose as unsupported, including
prose generated by the serializer. The UI leaves those checks visible; it does
not strip them or weaken validation to obtain an export pass. The media owner
subsequently fixed classification. Logs and exact source
hashes identify the failing version. The expanded run `run-20260926-005142-040`
finished with **6 passed / 1 failed / 0 omitted automated checks**, exit **1**.
Its default autosave timer produced the file after 30,366 ms; terminating the
owned child and reopening its recovery passed composition equality. The remaining
failure in that run was the same save/reopen/export blocker, not a waived UI pass.

**Final rerun after the owner fix: `run-20260926-005450-086`, 7 passed / 0 failed /
0 omitted automated groups, exit 0.** Save/reopen/export passed against the real
model/media sources. Preparation was 3,010 ms; the flash paint was at device time
1,007 ms versus PCM beep sample 48,001 (approximately 7 ms difference). All 40
frames produced paint events; maximum frame age was 33.000 ms and maximum frame
index discrepancy was 0. Cancellation after 1% export progress took 123 ms;
active preparation cancellation took 78 ms. The default autosave timer fired
after 30,289 ms and the process-termination/restart recovery comparison passed.
These passing observations do not erase the earlier 40.333 ms age measurement
or establish a worst-case latency guarantee.

## Historical follow-up round 2 (before scoped places)

**Rebuild the application/package:** `substrate/CutUi.cs` changed after the prior
7/0 package gate. All background workers are tracked. Disposal cancels and waits
for their cleanup before the main UI thread can exit, then retries private cache
deletion after handles close. Workers never synchronously invoke the UI. Async
errors retain operation context; export errors name the destination path.

The old code reproduced a genuine process-exit race in focused run
`run-20260926-010416-372`: normal close abandoned an active FFmpeg process and
left a 48-byte temporary MP4. The test failed and cleaned only the encoder PID
positively attributed to its own child. Cancellation alone was insufficient:
thread-pool workers disappeared when the main UI thread exited, before their
finally blocks reaped the backend. The earlier reported five-second host-close
hang was not reproduced; this is a separately demonstrated and fixed defect,
not a claim to know the cause of that earlier observation.

**Final full visible run `run-20260926-010703-948`: 9 passed / 0 failed / 0 omitted
automated groups, exit 0.** Focused post-fix tests also passed 2/0. Added cases:

- Invalid media and missing-backend import/export through normal UI continuations;
  the project survives and retry succeeds after restoring process-local PATH.
- An exclusively locked destination is unwritable. Its original sentinel bytes
  survive, the error names the action/path, no partial output remains, and retry
  succeeds after releasing the lock. This is not an ACL or disk-full simulation.
- Form.Close and explicit CutPanel.Dispose during positive-progress export and
  preparation of a bounded 1,800-frame/60-second composition. Each case observes
  its owned encoder PID before closing, then checks child exit and output/cache
  cleanup. No unrelated process is stopped.

Normal close took 259 ms during export and 198 ms during preparation; explicit
Dispose followed by close took 161/129 ms. Each case observed one encoder, then
confirmed it exited with no incomplete output/cache. Cleanup is awaited rather
than abandoned at an arbitrary timeout; these measurements are not a universal
shutdown deadline when the OS or storage stalls.

Final playback preparation was 3,973 ms for 40 frames. The marker paint queried
MCI at 1,025 ms versus PCM beep sample 48,001. The run recorded 39 paint events,
maximum age **45.667 ms**, and maximum integer frame-index discrepancy 1; one
frame presentation was skipped. The earlier **40.333 ms** observation remains
valid. The pass concerns the fixture marker and sampled frame index, not a
worst-case <=33.333 ms age bound, complete delivery of every preview frame, or
physical audible/display sync. Positive-progress export/preparation cancellation
took 125/110 ms. The default timer autosaved after 30,356 ms, and restart recovery
passed again. Logs, source hashes and CSV are retained in the final run directory.

No native input was attempted in round 2. All owned test windows and child
processes closed, and the desktop was released.

## Scoped-place UI (2026-09-26)

The inspector now has **Clip** and **Places** tabs. Places exposes global
names plus the local scope of every cut, asset, track, clip and promise
intention. Selecting a clip, media item or track chooses its corresponding
scope; the scope dropdown can inspect every intention independently.

**Edit definitions** accepts the frozen contract's place vocabulary through
`CutWhere.ParseDefinition`. The dialog can replace definitions and the
intention's `there` reference together (including atomic rename or release).
Cancel changes nothing. The separate binding dropdown offers visible names
and an empty legacy-prose option; **Apply binding** commits that selection.
The resolved-place text identifies the saved/proposed name, local/global
origin, target and declared parent using `CutWhere.Resolve` and `Definition`.
The visible-names list is horizontally scrollable. Named model checks remain
in the checks list below the timeline.

The UI has no alternate parser or resolver. It clones the complete project,
checks the candidate with `CutWhere.Check` and the normal model edit gate,
then adds one history entry. New invalid definitions/references fail with a
named diagnostic; unrelated pre-existing errors can be repaired incrementally.
Existing legacy projects receive no automatic declarations. Insertions retain
existing scopes; split/trim/move/remove semantics remain model-owned.

Run the focused integration suite:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tests/cut-ui/run.ps1 -WhereOnly -SkipFixtures
```

The focused run `run-20260926-170233-862` compiled all real substrate sources
with C# 5 (only the existing `PongPanel.pause` warning). It printed
**WHERE passed=5 failed=2**, exit **1**:

- PASS: every intention scope, independent same-named locals, global resolution,
  undefined-reference inspector/check diagnostics, definition undo/redo.
- PASS: shadowing, duplicates, cycles, unsupported/reserved definitions, missing
  targets/parents, containment and there-agreement rejection; complete snapshots
  and history remain unchanged.
- PASS: linked split/trim, left/right scopes, binding-aware move/remove refusal,
  release then move/remove, track/title/media insertion and history.
- PASS: actual WinForms definition dialog controls, invalid apply, cancel,
  atomic definition/reference rename and undo (programmatic interaction).
- PASS: source preview and thumbnail rendering with global clip bindings and
  asset-local track bindings; the original composition scopes remain intact.
- FAIL: new title composition/binding/resolution passed up to Save, which omitted
  the where declarations (`Save omitted declarations`).
- FAIL: legacy round-trip passed; scoped save/reopen lost declarations
  (`Save/reopen lost scoped composition`). Later scoped recovery assertions in
  this group were not reached, and remain unverified.

**Backend dependency remains:** the current `CutField.Save(CutProject, string)`
and `CutField.Load(string)` implementations do not yet preserve where data.
The exact signatures and reproducer are in `.vodo/team/ui-needs.md` for the
backend owner. The UI does not discard or reinterpret definitions to hide this
failure. Re-run these gates after the backend implementation lands. The older
9/0 UI results above do not establish scoped-feature acceptance.

`where-layout.png` and `where-dialog.png` record the layout. Images from the
earlier scoped runs were inspected from WinForms
DrawToBitmap output. This is handler/control and layout evidence, not a native
file-picker or physical mouse walkthrough. Test forms are isolated and disposed;
no product editor instance was launched. No package, installer or commit was made.

The first full off-screen rerun (`run-20260926-165938-627`) printed
**11 passed / 3 failed / 1 pending**. Besides the two scoped persistence
failures, a background media-visual error raced with the export failure and
overwrote its actionable destination diagnostic. The UI now preserves command
errors while optional visuals finish, and ignores obsolete-document failures.
Focused error/close rerun `run-20260926-170131-806` passed **2/0**, exit 0.
Source-only previews now construct a separate temporary composition rather than
carrying the real timeline's bindings/promises into synthetic tracks.

Final full off-screen rerun `run-20260926-170251-208` printed
**RESULT passed=13 failed=2 pending=1**, exit **1**. All eight existing
non-playback regression groups and five scoped UI groups passed. The two
failures are exactly `Save omitted declarations` and `Save/reopen lost scoped
composition`. Visible paint/playback telemetry is the deliberately pending
group; no physical audio/display measurement was attempted. Encoder cleanup
passed in all four close modes, and all test processes/windows exited.
Source hashes and full diagnostics are retained in that run directory.

## Actual host inspection and remaining gate

An isolated build of the **actual Program/SpeciesForm host**, not a test Form,
opened `fields/cut-layers.trio`. The native screenshot is
`artifacts/desktop/host-inspection.png`. The visible bin, timeline, inspector,
waveforms and named unsupported-result checks were present; the preview was
black because of the shared result-prose/media-validation blocker above.
After the owner fix, a fresh actual-host build rendered the expected red opening
frame, displayed its thumbnail and waveform, and retained unsupported prose in
the checks list. That second native screenshot is `artifacts/desktop/host-fixed.png`.
Only owned isolated host PIDs were stopped; the shared executable was untouched.

`pc_click` returned “Control is not switched on for this chat, so this call did
nothing.” Therefore no native clicks were sent and the file-picker/mouse
walkthrough remains **unavailable/pending**, even though read-only desktop
inspection and in-process interaction tests were possible. No alternative input
mechanism was used to bypass that boundary.

Still required for a complete release gate: native file-picker and mouse/keyboard walkthrough with Control enabled;
physical or loopback audio plus desktop/video capture for audible/display sync;
long-project/load and storage pressure tests beyond the bounded cancellation
case; real disk-full and ACL-denied output scenarios (locked/unwritable output
has been tested); clean-user packaging and existing-app regressions
owned by integration. Independent decoded export checks remain owned by
`tests/cut` / `docs/CUT-VERIFICATION.md`. These items are not silently promoted
from pending to passed by the automated UI suite.
