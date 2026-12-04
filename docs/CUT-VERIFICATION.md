# cut independent verification

## Active scope-extension gate — PENDING contract and implementation

The resumed request adds global and per-block local `where` declarations. The
74/0 results below cover the legacy editor contract, **not** this new feature.
`.vodo/team/WHERE-CONTRACT.md` is absent as of this follow-up; CutField/CutModel
have no published declaration/scope contract to test. Vodo independently
confirmed the missing dependency; its helper could not relay from this member
chat. No resolver, grammar or product types were invented by verification.

Prepared16 independent semantic cases in `tests/cut/scope-cases.json`: shared
globals, local isolation, repeated local names across blocks, there/actual-target
agreement, no duplicate tracks, named conflicts/dangling/cycles/unsupported
places, clone/history/edit/roundtrip fidelity, legacy compatibility, two distinct
new-style decoded exports, and packaged loading from a foreign cwd. Every new
scope case remains **PENDING**, not passed by the existing74 checks.

Fresh legacy control run from `C:/Users/canna/AppData/Local/Temp`:
`run-20260926-011446-170`, **74 pass / 0 fail / 0 pending legacy checks**, plus
four independent export passes (exit0). The unchanged packaged cut-layers field
also exported through the packaged executable from that unrelated cwd and
independently decoded successfully:120 frames, expected layers/title/audio,
0ms marker error. Current package bytes and recorded source hashes match;
this still does not prove the not-yet-defined scope feature.

Missing dependency needed from Fable/coordinator: exact declaration/reference
grammar, block identity and global/local visibility/precedence; supported place
forms and target identities; model/persistence metadata; named diagnostic and
resolver APIs. Once published, bind the prepared cases to those APIs, add the
two scoped fields, rerun the full source/export gate, and require a matching
new-feature package. Durable scope status is `tests/cut/evidence/scope-readiness.json`.

## Historical verified legacy verdict — 2026-09-26 01:10 UTC

**Core and decoded-export gate PASS: 74 passed, 0 failed, 0 pending; four
independent export decodes passed.** Fresh full-source run:
`tests/cut/evidence/run-20260926-010634-610/summary.json` (exit0), including
CutSpecies and CutUi. This supersedes every 41/4, 69/5 and other failed historical
run retained below. Measured export marker offsets: 0/0/1/0 ms, within one frame.

**Refreshed package product-byte test PASS; documentation copy needs finalization.**
Astra refreshed `dist/cut` at01:08:26 UTC during this review. Its manifest and
recorded executable hash match its actual files; all12 recorded product source
hashes now match current sources. Its actual Trio.exe was tested again after
refresh and exported its unchanged packaged cut-layers field successfully.
Independent decoding verified120 frames, transforms, fades, title appearance/
removal, two mixed tracks and a0ms marker offset. Only the verification document
copy differed at the final comparison; Astra must copy the finalized document
and regenerate the manifest. This verification changed no package files.
Current inspection: `tests/cut/evidence/package-inspection.json`.

**UI automated groups and telemetry audit PASS, with limits.** The newest
owner-executed full visible run `run-20260926-010703-948` recorded9/0/0. Independent
inspection of its raw log, CSV and14 source hashes found no source mismatches,
39 paint events,45.667ms maximum frame age, one-frame maximum index discrepancy,
and24.979ms marker device-clock offset. This does not prove a universal one-frame
presentation-age bound. It is not a new full UI run executed by this verifier.
Native file-picker/mouse/keyboard acceptance and physical audible/display sync
remain **pending/unmeasured**; exported sync and MCI paint telemetry do not
substitute for them. The final resnapshot below supersedes intermediate package
and UI provenance failures preserved in the historical sections.

This gate is owned separately from the editor model, renderer and UI. A generated
file, a successful FFmpeg exit or a matching duration is not an export pass.
The executable test driver exercises the product; a separate Python program
decodes its exports and checks known visual and audio content.

## Run

From the repository root in Windows PowerShell:

```powershell
python tests/cut/generate_fixtures.py
python tests/cut/verify_export.py --self-test
powershell -NoProfile -ExecutionPolicy Bypass -File tests/cut/run.ps1 -Export -SkipFixtures -IncludeUi
python tests/cut/inspect_package.py dist/cut
```

Requires the Windows .NET Framework compiler, Python 3 standard library, FFmpeg
with libx264/AAC, and ffprobe on PATH. No Python packages, downloads or managed
test packages are required. The runner compiles actual product sources with
`/main:CutTests /define:CUT_MEDIA`, under a unique ignored `tests/cut/output/run-*`
directory. It never writes `Trio.exe` or uses temporary product mocks. Each run
has a fresh export directory, preventing stale outputs from producing a pass.
All `substrate/*.cs` files are compiled, including CutUi and host integration;
`-IncludeUi` remains an accepted explicit flag and no longer changes source
selection. `-ModelOnly` controls test execution only, always compiles integrated
dependencies, and explicitly leaves media pending. Missing host registration is
reported pending rather than passed. `-OutputRoot <directory>` overrides the
generated output location without changing durable JSON evidence storage.

Exit codes: **0 pass**, **1 failure**, **2 pending prerequisites or omitted
media/export checks**. A compile failure is a failure, not a test pass. Missing
product source files are pending. The runner always invokes independent export
checks after an export-enabled run, including when a product test fails.
Commands and output go to the run directory's `commands.log`; exact compiled
source SHA-256 values go to `source-hashes.json`; successful
decoded export measurements go to `*-evidence.json`. A small durable copy of
the test summary (including exact failure messages/counts), compiled source
hashes and decoded export measurements is written to `tests/cut/evidence/run-*`
even on failures. These JSON files survive `team_clean`; binaries, media and full
logs remain ignored under output. Package inspection records a separate durable
`tests/cut/evidence/package-inspection.json`. Its static checks do not certify
GUI launch, live playback sync, or recovery.

## Fixtures and oracle

The script generates the four agreed files in `tests/cut/fixtures/`:

| File | Deterministic decoded content |
| --- | --- |
| a.mp4 | 120 frames, 320×180, 30/1 fps, red background. White rectangle x16–79/y16–63 at frame30 only. Embedded audio is otherwise silent with a 2400Hz beep at sample48000 for1600 samples. |
| b.mp4 | Same video timing, blue background with cyan lower-right patch. Embedded audio has the same beep. |
| dialogue.wav | Four seconds, 48kHz stereo signed16 PCM; 440Hz at amplitude0.20 plus the 2400Hz marker at amplitude0.55. |
| music.wav | Four seconds, 48kHz stereo signed16 PCM; 880Hz at amplitude0.16. |

Generation uses a single encoder thread, fixed inputs and explicit codec
settings. Decoded content is reproducible; encoded hashes need not match across
different FFmpeg/libx264 versions. `fixtures/manifest.json` records the backend
version, marker coordinates/timing and SHA-256 of each output. Generated media
and manifests are ignored by the local tests/cut/.gitignore and must not ship
in a source commit. Keep the scripts.

The main product export has90 frames at1920×1080: a full-frame red video on v1,
blue video on v2 during [45,75), scale0.5, opacity0.5, centered. Dialogue and
music are separate audio clips, with gains0.5 and0.25. Source video audio must
remain silent unless explicitly represented by an audio clip. There is no
audio clip for the video's embedded beep; the dialogue marker is the one heard.
The trim export removes the overlay and uses source [15,75) for all remaining
clips; its flash/beep must move from1s to0.5s. The rational export uses the main
composition at30000/1001 with90 output frames and a frame30 marker. The fourth
export, `fade`, uses the same 90-frame composition with overlay opacity1 and
15-frame linear fade-in/fade-out, plus 30-frame audio fades on both sound clips.
Selected visual pixels measure the fade, and both channels' tone amplitudes are
checked over 0.1–0.2s and 2.8–2.9s against mean fade gain0.15.

The independent verifier checks:

- ffprobe stream metadata: H.264, yuv420p,1920×1080, exact rational frame rate,
  decoded frame count, Rec.709 colour declarations, AAC48kHz stereo.
- An independent raw decode of every video frame, including an exact frame
  count and a search for the single-frame flash; no thumbnail or duration proxy.
- Small averaged pixel regions before, inside and after the overlay at frames
  44,45,60,74,75. Purple center and red exterior prove order, half opacity,
  centered half scale and half-open clip intervals. Adjacent marker frames prove
  exact seeking and trim semantics.
- Both decoded audio channels contain440Hz and880Hz at expected post-gain
  amplitudes0.10 and0.04 (25% tolerance for AAC/decoder variation). This rejects
  missing tracks and unintended mix normalization. All samples must be finite
  and within normalized full scale.
- The 2400Hz beep envelope in10ms windows: its measured onset must be within
  **one output frame** of the decoded flash. The tolerance includes detector
  quantization; no additional grace is added. Peak marker amplitude also catches
  unrequested embedded video audio. Reports include measured onset, flash time,
  error, tolerance, tone amplitudes and selected pixel values.

The oracle self-test checks actual fixture decodes and a constructed positive
composition, then requires rejection of four mutations: absent overlay, absent
music, shifted audio, and wrong frame count. This validates the verifier and is
explicitly **not** product export evidence.

## Model and language checks

`tests/CutTests.cs` verifies deep clone ownership, history snapshots, undo/redo
boundaries and redo invalidation after branching; named satisfied and deliberately
unmet duration promises; unknown/output promises never asserted satisfied;
negative/zero times, invalid references, duplicate IDs, NaN, opacity and scale
bounds, rational denominator and frame overflow; malformed/unknown field keys,
vocabulary, quoting and versions; unrecognized result prose surfaced honestly.

It checks linked split, trim, move and removal; source and timeline ranges;
explicit ripple closure of a simple sequential linked pair; rejection without
mutation; two meaningfully different compositions with save/edit/reopen;
rational rates, title text escaping, transforms, fades, muted tracks, field-relative
paths, filenames with spaces and loading under a different current directory.
Derived asset probe metadata is excluded from composition equality because the
fixed field vocabulary does not require serializing it. Every supported declared
composition field, list order, and promise is compared. Missing paths and a saved
recovery composition are also checked. The latter is a persistence check, not
proof that the UI discovers and restores autosaves.

`tests/cut/composition-one.trio` and `composition-two.trio` are handwritten
independent language inputs, not serializer-generated fixtures. The first is
compared with its entire expected composition. The second uses rational timing,
linked media, transforms, fades, escaped title text and a deliberately unmet
named promise. Each export also saves/reopens its field before rendering.

Media checks cover probe metadata, actionable missing-path errors, exact preview
seek around the marker, overlapping preview layers (including reversed clip-list
order to verify declared track order), waveform bins, pre-cancelled
frame/audio/waveform/export calls, timed cancellation during Export, preservation
of original input bytes, and unsupported output dimensions. Timed cancellation
begins80ms after entering the call; it proves the active call cancels promptly,
not necessarily that a long-running encoder was already producing frames. The
UI checklist below requires later cancellation during visible export progress.

## User interaction and recovery gate (pending integration)

Follow-up automated coverage additionally checks all NaN/positive-infinity/
negative-infinity variants of Gain, Opacity, X, Y and Scale; source-end overflow;
exact duration above Int32; atomic rejection of overflowing moves; linked trim
with differing source offsets and rejection when a linked source would underflow;
and preservation of a specific unknown result over clone and three save/reopen
cycles. OverflowException is an accepted explicit edit rejection, never a
successful edit. Existing original assertions remain in place.

The shipped `fields/cut-first.trio`, `cut-layers.trio`, and `cut-broken.trio`
are loaded, edited, saved and reopened under a foreign working directory. Tests
require their declared duration and named promise states, including `two-seconds`
remaining unmet for cut-broken. Independent probes check every example source
range against actual fixture duration (one-frame tolerance, as the media backend
documents). These checks catch examples which serialize correctly but cannot render.

Late cancellation now requires an encoder progress callback strictly between
0 and95%, then requests cancellation, verifies no published partial output and
performs a fresh export/preview on the same media object. The 30-second fallback
guard cannot satisfy this check. This proves cancellation after encoder progress;
the UI progress/cancel interaction still requires its separate check below.

Record app version, Windows version, backend version, field, action, expected
result, observed result, and screenshot/video evidence for each item. Unchecked
items are pending; passing automated model tests does not satisfy this list.

- [ ] Launch existing Trio apps as well as cut; confirm no regressions to entry
      points, fields or personal storage.
- [ ] Import all four fixtures from a folder with spaces. Media-bin durations,
      preview thumbnails and waveforms represent the actual sources. Select an
      item, seek its marker and use frame step in both directions.
- [ ] Play the timeline through the flash/beep at normal speed. Record loopback
      audio and desktop video or equivalent timestamps; show measured playback
      A/V sync within one frame. Export measurements do not prove playback sync.
- [ ] Split, source-trim, reorder and set in/out; inspect resulting ranges. Undo
      all edits, redo them and branch after undo. Verify selection/playhead remain
      usable and keyboard shortcuts do not alter text while editing a text box.
- [ ] Construct a dissolve with complementary fades; check beginning/middle/end
      in preview and export. Change volume and fades while retaining a separate
      music track. Confirm preview/export agreement with decoded measurements.
- [ ] Show two overlapping video tracks, independently mixed dialogue/music,
      a title, static position/scale and opacity. Mute/unmute each lane. Verify
      ordering and that linked embedded audio is not played twice.
- [ ] Move, split and trim linked A/V; explicit ripple on/off; snap near an edge
      and disable snap for a precise nonsnapped edit. Verify linked timing, gaps,
      overlapping downstream clips and rejection of invalid edits without loss.
- [ ] Save/reopen both distinct fields and the deliberately failing field. The
      failed promise is named; output-dependent checks remain pending until
      verified. Unknown intentions produce actionable unsupported diagnostics.
- [ ] Rename/move a source after saving. Reopen with missing media; retain edits,
      relink to the replacement, cancel relinking, retry and verify restoration.
- [ ] Make unsaved changes, wait for autosave, terminate only the test app, reopen,
      inspect recovery offer, restore and compare all composition fields. Also
      test declining recovery and malformed/truncated autosave without replacing
      the last valid saved project.
- [ ] Export while resizing panels, scrolling and editing permitted controls.
      Require responsive UI/progress. Cancel after positive encoder progress,
      verify owned child process exits, no partial output remains, original
      media is unchanged and a subsequent export succeeds.
- [ ] Exercise unwritable output, disk-full simulation in a disposable volume,
      missing backend and invalid media. Errors identify the action/path and
      retain the project; no unrelated process is killed.
- [ ] Complete import → edit → save → reopen → export and run this independent
      decoder gate on the intended verification composition. Inspect packaging
      licenses/backend discovery from a clean Windows user environment.

## Historical first-stage status (superseded by follow-up runs below)

2026-09-26: FFmpeg `8.1.2-full_build-www.gyan.dev`; fixture generation passed.
`python tests/cut/verify_export.py --self-test` passed fixture content checks and
all four required mutation rejections.
Regenerating into `.vodo/team/Hopper/fixture-repeat` produced identical SHA-256
hashes for all four media files on the installed FFmpeg build. `git check-ignore`
confirmed generated media and the manifest are excluded from source commits.

Executed `powershell -NoProfile -ExecutionPolicy Bypass -File
tests/cut/run.ps1 -Export -SkipFixtures`. Final core run:
`.vodo/team/Hopper/run-20260926-002945-495/commands.log`.
The actual C# 5 product/test compilation passed (one existing Games.cs unused
field warning). Result: **41 passed, 4 failed, 0 automated checks pending**;
the aggregate exit code is **1 (FAIL)**. UI checks are a separate pending gate.

The four remaining failures, reproduced without changing product sources:

1. `CutModel.Validate` accepts a clip whose Gain is `Double.NaN` and reports
   the model satisfied.
2. `CutModel.Validate` accepts Start=`Int64.MaxValue - 1`, Length=90, whose
   exclusive end overflows; it reports the model satisfied.
3. Parsing an unrecognized result (`everything is magically perfect`) neither
   reports it unsupported nor retains it when saving. Both check lists fail to
   expose the lost result.
4. Trimming linked picture/audio from source In=0, Length=30 to In=5, Length=20
   changes only the picture. The linked audio remains In=0, Length=30.

All **four independent decoded export checks passed** after field save/reopen:

| Export | Decoded frames | Rate | Measured marker error | Allowed error |
| --- | ---: | --- | ---: | ---: |
| composite | 90 | 30/1 | 0 ms | 33.333 ms |
| trim | 60 | 30/1 | 0 ms | 33.333 ms |
| rational | 90 | 30000/1001 | 1 ms | 33.367 ms |
| fade | 90 | 30/1 | 0 ms | 33.333 ms |

The envelope detector uses 10 ms windows; these are measured offsets at that
resolution, not claims of sample-exact synchronization. Nonfaded left-channel
tone amplitudes were 0.099111 at 440 Hz and 0.040115 at 880 Hz (expected0.10/0.04).
The faded beginning measured0.014977/0.005994 (expected0.015/0.006), and the end
fade checks passed on both channels. Overlay center at frame60 was approximately
RGB(124,0,123), exterior RGB(249,0,0). All codec, dimensions, Rec.709 metadata,
frame count, marker, stereo mix, boundary and fade assertions passed. Complete
measurements and stream metadata are in the four `*-evidence.json` files next
to the run log; source hashes identify the compiled inputs.

A prior full-source compile at00:26:51 failed in CutUi.cs with CS0103, `entered`
undefined at line325. The independent core runner now excludes that owner’s UI
file by default. This is not a waiver: rerun with `-IncludeUi` for integration
and complete the UI checklist. Playback synchronization, late export cancellation
after visible progress, autosave discovery/recovery, relinking interactions and
packaging remain **pending**. No desktop app was launched by this verification
work, no shared executable was written and no product files were modified.

## Follow-up integration regression — 2026-09-26 00:46 UTC

The earlier **41/4** result above is historical, not the current gate. The
expanded regression was run against arriving fixes without editing product
source or removing failing assertions. The runner now always compiles the
integrated host, CutSpecies and CutUi; host registration was actually exercised.

Exact command:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tests/cut/run.ps1 -Export -SkipFixtures -IncludeUi
```

| Run | Product checks | Independent decoded exports | Aggregate |
| --- | --- | --- | --- |
| run-20260926-004226-335 | 50 pass / 20 fail | 4 pass | FAIL |
| run-20260926-004419-037 | 51 pass / 20 fail, including host registration | 4 pass | FAIL |
| **run-20260926-004546-056** | **70 pass / 4 fail / 0 automated pending** | **4 pass** | **exit 1, FAIL** |

Durable proof for the final run is in
`tests/cut/evidence/run-20260926-004546-056/`: `summary.json`,
`source-hashes.json`, `verification-input-hashes.json`, `fixture-manifest.json`
and four decoded export evidence JSON files. These are outside `.vodo/team`.
The full transcript, executable, roundtrip fields and generated media are under
ignored `tests/cut/output/run-20260926-004546-056/`. No binary or generated media
is intended for a source commit.

Confirmed repairs: every nonfinite clip-number case now fails validation;
timeline and source-end overflow now fail validation; linked trim preserves
equal and differing source offsets, supports undo, and atomically rejects a
linked source underflow. The remaining **four** failed assertions are:

1. `CutEdits.Move(Linked(), "v", Int64.MaxValue - 1, "v1")` returns instead of
   rejecting the overflowing edit. Validator repair alone does not validate
   the editing API's returned project.
2. Unknown result prose is still dropped rather than retained or unsupported.
3. A specific unknown result disappears on the first clone/save/reopen cycle.
   This is a separate regression assertion for the same unresolved parser issue.
4. `fields/cut-first.trio` clip `c3` requests 165 frames (5.5 seconds) from
   `dialogue.wav`, which independently probes as 4 seconds. This exceeds the
   media backend's documented one-frame source-overrun allowance. The field
   roundtrip passes; that does not make this source range renderable.

All three shipped examples passed declared composition, editing and field
roundtrips from a foreign current directory. `cut-broken` retained the exact
promise name `two-seconds` and state `unmet`. Source bounds passed for cut-layers
and cut-broken. The independent export projects use valid fixture ranges;
their decoded outputs all passed, with marker errors 0/0/1/0 ms for
composite/trim/rational/fade and the same one-frame limits documented above.

Late encoder cancellation passed after positive progress
`0.12222233333333334` (12.22%). No partial output was published; a subsequent
export and preview on the same media object succeeded. This is engine evidence,
not a completed UI cancel-button interaction or measured live playback sync.

Existing-app regression checks were compiled separately against all actual
substrate sources, with `/main:MatterTests` and `/main:SpeciesTests`, then run:

```powershell
$sources = @(Get-ChildItem substrate/*.cs | ForEach-Object { $_.FullName })
$csc = "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
& $csc /nologo /codepage:65001 /target:exe /main:MatterTests /out:tests/cut/output/legacy-regression/MatterTests.exe @sources tests/MatterTests.cs
& tests/cut/output/legacy-regression/MatterTests.exe
& $csc /nologo /codepage:65001 /target:exe /main:SpeciesTests /out:tests/cut/output/legacy-regression/SpeciesTests.exe @sources tests/SpeciesTests.cs
& tests/cut/output/legacy-regression/SpeciesTests.exe
```

Matter: **10 pass**, exit0. Species: **50 pass**, exit0, printed
`all species checks passed`. Durable output is
`tests/cut/evidence/legacy-regression.json`. These are regression checks, not
UI acceptance of every existing app.

Package command: `python tests/cut/inspect_package.py dist/cut` printed
`PENDING dist/cut/Trio.exe not yet available`. The durable package record is
`tests/cut/evidence/package-inspection.json`. No package files were changed and
no packaged app was launched, because the executable was absent at this check.
The inspector is ready to verify executable header, actual backend discovery,
example asset paths confined to the package, source probes, documentation, and
unchanged file hashes. GUI launch and actual dependency behavior from the app
must still be observed once the package exists.

Still pending: remaining owner fixes and rerun, packaged-app launch/inspection,
real UI playback-sync measurement, recovery/relink interactions and the remaining
UI checklist. No app/server launched by this follow-up remains running.

## Historical gate — 2026-09-26 00:47 UTC: FAIL, 69 passed / 5 failed (superseded)

This section supersedes the 70/4 and earlier results above. CutModel and CutField
changed after the preceding compile, so the **same** command was rerun:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tests/cut/run.ps1 -Export -SkipFixtures -IncludeUi
```

Final run: `run-20260926-004707-276`. Durable records:
`tests/cut/evidence/run-20260926-004707-276/summary.json`, compiled source hashes,
verification-input hashes and fixture manifest. Full generated output is in the
corresponding ignored `tests/cut/output/` run directory. Compilation includes
the real CutSpecies host and CutUi and passed. Automated product result:
**69 pass / 5 fail / 0 pending**. The subsequent independent decoded-export
checks are **4 PENDING**, because the new product version did not produce their
outputs. Aggregate command exit remains **1, FAIL**.

All original four defect areas and the extended model assertions now pass,
including overflowing Move rejection, all nonfinite parameters, linked source
offsets/underflow, and repeated unknown-result clone/save/reopen. Their fixes
introduced/exposed a cross-layer export blocker:

- Each of composite, trim, rational and fade now fails after the required
  field save/reopen with this exact error:
  `InvalidOperationException: result:asset:a: unverified result prose retained: “asset "a" — video on the shelf”`.
- The serializer itself emits that descriptive result. The parser correctly
  retains/reports it, but the media validation path rejects it and therefore
  cannot export its own saved/reopened otherwise valid composition. Do not
  weaken or bypass the roundtrip checks; the product owners must reconcile
  nonfatal unverified result reporting with renderable composition validation.
- The fifth failure remains `cut-first` clip c3's 5.5-second range against a
  4-second dialogue source. Cut-first/layers/broken language roundtrips and the
  named `two-seconds` unmet promise still pass.

The latest late-cancellation check passed at positive progress
`0.033333333333333333`, including no published partial and subsequent export/
preview usability. It uses a direct valid model and does not negate the field
roundtrip export failure. Previous decoded evidence (0/0/1/0 ms marker offsets)
is retained as **historical**, not evidence for this latest product version.

Package inspection remains **PENDING: dist/cut/Trio.exe absent** at the final
inspection. No package was launched or modified. Once it arrives, run
`python tests/cut/inspect_package.py dist/cut`, then observe packaged-app launch,
actual dependency use and the separate UI playback/recovery checks. Matter10/10
and Species50/50 regression evidence remains recorded separately; it predates
the final parser change and does not waive this failed gate.

## Final round-two reconciliation — 2026-09-26 01:08 UTC

Fresh verification, independently executed rather than copied from owner reports:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tests/cut/run.ps1 -Export -SkipFixtures -IncludeUi
python tests/cut/inspect_package.py dist/cut
```

The core command passed twice in this follow-up: runs
`run-20260926-010040-557` and, after later source changes,
**`run-20260926-010634-610`**. Each printed `RESULT pass=74 fail=0 pending=0`,
four independent decoded export passes and `GATE exit=0`. The latter is the
current core evidence set under `tests/cut/evidence/`. All original regression
checks, actual example bounds, field roundtrips and named broken promise passed.
Late encoder cancellation passed at progress0.088889, followed by a successful
export and preview on the same media object. The generated logs/executables/media
remain ignored under `tests/cut/output/`.

Independent packaged export uses a reflection harness that loads the existing
`dist/cut/Trio.exe`; it does not rebuild or substitute product classes. It loads
`dist/cut/fields/cut-layers.trio` unchanged, requires every asset to resolve
inside the package, and writes its export outside dist:

```powershell
New-Item -ItemType Directory -Force tests/cut/output/package-check | Out-Null
$packageTestExe = Join-Path (Get-Location) 'tests/cut/output/package-check/PackageExport.exe'
$packageTestSource = Join-Path (Get-Location) 'tests/cut/PackageExport.cs'
& "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /langversion:5 /target:exe ('/out:' + $packageTestExe) $packageTestSource
& $packageTestExe dist/cut tests/cut/output/package-check/layers.mp4
python tests/cut/verify_packaged.py tests/cut/output/package-check/layers.mp4 dist/cut tests/cut/evidence/packaged-export.json
```

Both harness and decoder passed. The shipped assembly SHA-256 is
`18e0fc30a6594221995de895a1e98ddcda0da7f4b571a15174991a49f328aab6`.
The independently decoded packaged export has120 frames at30/1, H.264 yuv420p,
1920×1080 Rec.709, AAC48kHz stereo; expected overlay position/scale/opacity and
fade samples passed. The title region contains184 white pixels when present
and0 after its declared end. Both channels measured approximately0.200011 at
440Hz and0.056005 at880Hz. The single visual marker is frame30 and the beep
onset is1.0s: measured sync error0ms, limit33.333ms. Full measurements and exact
executable/field hashes are in `tests/cut/evidence/packaged-export.json`.

Package inspection independently verified every manifest entry, exact manifest
file coverage, executable hash agreement with package-info, all example assets,
FFmpeg/ffprobe discovery and actual version execution, and unchanged package
bytes after inspection. This package intentionally relies on installed backend
binaries on PATH; it does not bundle FFmpeg. It is not a standalone-backend test.

**Finalization handoff to Astra:** package manifest integrity remains true,
but current-source agreement is false for `substrate/CutMedia.cs` and
`substrate/CutUi.cs`. Current/package copies also differ for Trio.exe and
CUT-LANGUAGE, CUT-MEDIA, CUT-RUN and CUT-VERIFICATION documentation. The last
two may continue changing during team closeout; regenerate the package and
manifest only after final sources/docs are selected, then rerun the inspector
and packaged export. The current `package-inspection.json` deliberately records
this freshness failure rather than falsely certifying a new build. No package
files were altered by this verification. This final report is the handoff via
the coordinator; member-to-member group_send is unavailable from this chat.

UI evidence was inspected independently from raw logs, presentation CSV and
source hashes, using:

```powershell
python tests/cut/audit_ui_evidence.py tests/cut-ui/artifacts/run-20260926-005450-086
python tests/cut/audit_ui_evidence.py tests/cut-ui/artifacts/run-20260926-010545-420 tests/cut/evidence/ui-round2-audit.json
```

The first recorded7/0 run's CSV independently yields40 paint events,33.0ms
maximum frame age, zero frame-index discrepancy, marker frame30 at MCI1007ms
and PCM beep sample48001 (device-clock difference6.979ms). This is a passing
**historical instrumented observation**, not fresh physical sync evidence: its
CutMedia and test-harness source hashes differ from current files. The newer
round-two record has2/0 groups for actionable errors/retries and normal close
during active export/preparation; it reports all owned children exited, with
close times241/164ms. Its product source hashes match current sources at audit;
ErrorCloseTests.cs changed afterward, so a fully current test-provenance pass
is not asserted. Raw-input fingerprints and audit results are retained in
`ui-telemetry-audit.json` and `ui-round2-audit.json`. An earlier round-two orphan
failure is superseded by the later2/0 observation; it was not hidden.

**Remaining gates:** package finalization/freshness; full UI rerun for the final
selected source/harness set; native mouse/keyboard/file-picker acceptance;
physical or loopback audio combined with desktop/video capture to measure
audible/display synchronization. The earlier40.333ms frame-age observation also
prevents a universal one-frame presentation-age guarantee. No UI process was
launched or stopped by this independent round; another owner's active test was
left untouched. Core74/0 and the decoded exports are passed within the precise
scope and source/package hashes above, not a claim of complete release acceptance.

## Final resnapshot after Astra/Turing updates — 01:10 UTC

The intermediate source-drift and stale-UI conclusions above are superseded by
fresh checks of updates which arrived during this review. Astra's refreshed
package records `builtUtc=2026-09-26T01:08:26.7798420Z`, with executable SHA-256
`0b524cd63164602fe6b2b193928dd42b5ae346be4cc7412ea6fd181ef5013bc6`.
The independent packaged-export harness and decoder were rerun against this
exact new binary and the same unchanged packaged cut-layers field: **PASS**,
120 decoded frames, all selected pixels/title/mixed-audio assertions passed,
marker offset0ms. `packaged-export.json` now records this refreshed executable
hash rather than the previous18e0fc... binary. Source/manifest inspection was
also rerun; product source agreement and package manifest integrity both pass.
The core source hashes still match the74/0 run `run-20260926-010634-610`.

The latest visible UI test run completed with **9 passed / 0 failed / 0 pending**.
It was independently audited using:

```powershell
python tests/cut/audit_ui_evidence.py tests/cut-ui/artifacts/run-20260926-010703-948
```

All14 source and test-harness hashes match current files. The raw presentation
CSV contains39 paint events, maximum frame age45.6667ms and maximum index
discrepancy1. The marker is painted at MCI1025ms versus PCM beep sample48001:
24.9792ms device-clock difference. Normal-close and explicit-disposal cases
reported all owned children exited, with export/preparation close times259/198ms
and disposal times161/129ms. Actionable invalid-media, missing-backend and locked
output errors/retries also passed. These are audited in-process test results;
native input and physical audible/display sync remain unmeasured. The45.667ms
age is above one frame, so no worst-case one-frame presentation guarantee is
made. This verifier did not launch a duplicate UI test or interfere with the
owner's running process.

**Coordinator/Astra handoff:** product sources and tested package binary are now
consistent. The only final package/workspace copy difference observed was
`docs/CUT-VERIFICATION.md`, which was updated here after packaging. Copy this
final document through Astra's packaging process and regenerate the manifest;
do not silently edit package bytes without updating their recorded hashes.
`package-inspection.json`, `packaged-export.json`, `ui-telemetry-audit.json` and
`final-review.json` provide compact durable proof outside scratch. Core/export
and bounded instrumented UI checks pass; native walkthrough and physical sync
remain explicitly pending.

## Scope-extension preparation after restart

Current active status is the **PENDING scope-extension gate at the top** of this
document, not a claim that the historical package implements new declarations.
The legacy control commands were run with working directory
`C:/Users/canna/AppData/Local/Temp`:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File C:/Users/canna/Documents/trio/tests/cut/run.ps1 -Export -SkipFixtures -IncludeUi
& C:/Users/canna/Documents/trio/tests/cut/output/package-check/PackageExport.exe C:/Users/canna/Documents/trio/dist/cut C:/Users/canna/Documents/trio/tests/cut/output/package-check/foreign-cwd-layers.mp4
python C:/Users/canna/Documents/trio/tests/cut/verify_packaged.py C:/Users/canna/Documents/trio/tests/cut/output/package-check/foreign-cwd-layers.mp4 C:/Users/canna/Documents/trio/dist/cut C:/Users/canna/Documents/trio/tests/cut/evidence/packaged-foreign-cwd.json
python C:/Users/canna/Documents/trio/tests/cut/inspect_package.py C:/Users/canna/Documents/trio/dist/cut
```

Results: legacy74/0 and four decoded exports passed; packaged foreign-cwd export
passed; package manifest/current-source checks passed. Durable baseline evidence
is `tests/cut/evidence/run-20260926-011446-170/`,
`packaged-foreign-cwd.json`, and refreshed `package-inspection.json`.
`scope-readiness.json` and `final-review.json` explicitly record **zero executable
scope cases run**,16 prepared cases pending, and no new-feature package proof.
No product resolver, shared executable or package file was edited. The exact
missing contract is `.vodo/team/WHERE-CONTRACT.md`; publishing it is the next
dependency before syntax-specific scope assertions and new-style export fields
can be authored honestly.
