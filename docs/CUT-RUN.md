# Build and run cut

cut is hosted by the existing Trio species entry point. This is a local Windows
build, not a signed installer. The runtime remains a .NET Framework WinForms
application; the original twenty species and original substrate apps remain.

The newly authorized global/local `where` feature is being integrated. Evidence
below predates that feature unless explicitly marked scoped; the previous 74/0
result does not certify new scope resolution or its host bridge. See CUT-STATUS.md.

## Prerequisites and commands

* Windows x64 with the .NET Framework 4.x compiler at
  `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`.
* Matching FFmpeg and ffprobe executables. Tested: 8.1.2-full_build-www.gyan.dev,
  including libx264 and AAC. Media operations discover `tools/cut-media/*.exe`
  beside Trio.exe first, then PATH. No backend binaries are downloaded by Trio.
* Python 3 standard library for synthetic fixture generation and independent
  decoded-output tests. Python is not needed to use the packaged editor.

From the repository root:

```powershell
cmd /c build.cmd
python tests/cut/generate_fixtures.py
.\Trio.exe fields\cut-layers.trio
```

The first example is `fields/cut-first.trio`. `fields/cut-layers.trio` demonstrates
multiple layers, dialogue/music and title parameters. `fields/cut-broken.trio`
deliberately fails the named `two-seconds` promise. No argument still opens the
original calendar. `Trio.exe fields\desk.trio` opens the existing field catalog.
An absolute field path works from any current directory: media paths resolve
against that file, not the shell's working directory.

`build.cmd --no-icon` skips the optional personal-store icon. The package builder
uses this option. Build failures return nonzero; a stale previous executable is
not evidence of a successful build. Close running Trio instances before rebuilding.

## Host behavior

`CutSpecies` is created per field, outside the static catalog of older species.
It loads `CutField.Load(originalPath)` and builds independent project snapshots
for each CutPanel. FieldParser tracks source path/name per parsed list using weak
references; a later field load cannot change an earlier window's identity.
Malformed cut fields show a `Trio - field error` dialog with path and parser
diagnostic. The adapter requires a source path rather than guessing a base folder.

The host footer says: `cut composition loaded — see Checks for model and named
promises; loading is not output verification.` This replaces the older generic
`intentions held` text for cut only. Actual model/promise states belong to the
editor's Checks list, and output checks remain independent evidence.

The initial host load constructs CutPanel from the project. Its first Save may
offer Save As: only the UI owner controls its current-file/save/recovery lifecycle.
The original field is still read with correct source-relative media paths.

## Local package

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/package-cut.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File dist/cut/check-backend.ps1
.\dist\cut\launch-cut.cmd
```

`dist/cut` contains the freshly built Trio.exe, field catalog, cut documentation,
four generated synthetic fixture files at their expected relative paths, fixture
generation/export verification scripts, launcher, backend check and SHA-256
manifest. Source hashes and discovered backend versions are in package-info.json.
The script refuses a source change during compilation/packaging, checks every
cut example's source paths and requested media ranges, and stages output before
replacing an earlier marked generated package. It does not copy `store/`, embed
its optional icon, copy autosaves, copy `.vodo/`, or redistribute FFmpeg/ffprobe.

The recipient supplies the matching backend on PATH or under tools/cut-media.
Read CUT-MEDIA.md before redistributing a backend: the tested candidate is GPLv3
enabled, not an LGPL-only build. This package is reproducible by script from the
checkout and fixtures, not a claim of byte-identical Framework PE timestamps.
It is a local test package; clean-machine installation, signing and distribution
license review have not been certified.

## Reproducible checks

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/cut-media/test-host.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tests/cut/run.ps1 -Export -SkipFixtures -IncludeUi
powershell -NoProfile -ExecutionPolicy Bypass -File tools/cut-media/test.ps1
```

Host/Matter/Species binaries and logs go to artifacts/cut-host; media-smoke outputs
go to artifacts/cut-media. They are generated files, not required scratch inputs.
The independent runner controls its own durable evidence under tests/cut/evidence.
The UI owner provides tests/cut-ui/run.ps1 and its interaction/telemetry evidence.

## Recorded integration evidence (2026-09-26)

* `cmd /c build.cmd`: **Built Trio.exe**, exit 0; existing Games.cs warning
  CS0649 (`PongPanel.pause`). An earlier attempt caught an in-progress UI edit
  (`DeclineRecovery` missing); the next build passed after the UI owner completed it.
* Actual `Trio.exe fields\cut-layers.trio` launched, PID 1404, window title
  `Trio — cut — layers`, HWND 1508444, Responding=True. Vo-Coder desktop
  accessibility inspection found 54 controls: media bin, composition preview,
  inspector, timeline/edit tools, frame `0 / 120`, and the honest host footer.
  A desktop screenshot showed the actual red decoded preview, all four assets,
  video/audio timeline lanes and satisfied duration check. This is actual process
  and desktop evidence, not merely construction of a library control.
* Window-specific screenshot capture returned empty; full-display capture worked.
  Control was off for input, so no mouse/keyboard interaction was claimed.
  After inspection, the owned process was closed through process lifecycle
  cleanup (forced termination after its five-second close timeout). No unrelated
  process or personal store was touched. Desktop interaction/close behavior stays
  with the UI gate.
* `tools/cut-media/test-host.ps1`: **13 host checks passed**, **10 Matter checks
  passed**, **50 Species checks passed**. Real all-source C# 5 compilation;
  no mock types. Tests cover different cwd, distinct compositions, independent
  windows, title identity, case-insensitive recognition, malformed-key rejection
  and honest host status.
* Full-source independent command above, run **20260926-005312-417**:
  **RESULT pass=74 fail=0 pending=0**, **GATE exit=0**. All four decoded exports
  pass: composite/trim/rational/fade, 90/60/90/90 frames. Measured marker errors
  0/0/1/0 ms, all below one output frame. Positive-progress export cancellation
  passed at progress 0.0555557, followed by a successful retry. Durable source
  hashes and measurements: `tests/cut/evidence/run-20260926-005312-417/`.
  The verification owner independently repeated the passing 74/0 gate in
  `run-20260926-005525-971`; its recorded source hashes match the current
  integration sources, including the later nonstructural-result classification.
* Package media preflight passes all three cut fields; package manifest and
  host resolution/isolation checks pass with dist/cut as the field root and an
  unrelated working directory. Backend checker finds matching ffmpeg/ffprobe
  8.1.2. Package excludes personal store, scratch and backend binaries.
  `python tests/cut/inspect_package.py dist/cut` also passes its independent
  executable/dependency/field/media-probe checks without changing package bytes.
* Actual packaged `dist/cut/Trio.exe` launched from `%TEMP%` with the absolute
  packaged field path, PID 20396. It created the same 54-control cut window and
  rendered the red preview while retaining unsupported result-prose diagnostics.
  Its reported process path was the packaged executable, Responding=True.
  `CloseMainWindow` returned True and the process exited normally. The desktop
  screenshot and accessibility tree were inspected through Vo-Coder tools.
* Actual malformed-field launch, PID 23008, displayed `Trio - field error`:
  `Could not open field: ...invalid.trio` and `clause 1: unknown key "invented"
  in cut clause — rejected, not silently dropped`. The process had already
  disappeared when cleanup was attempted; no exit code is claimed for that run.

## Round-2 dependency/package audit

`tools/cut-media/test-dependencies.ps1` passed five actual-assembly cases from
an unrelated working directory with a process-local isolated PATH: absent
backends, PATH-only backends, local ffprobe without ffmpeg, both local tools,
and local tools taking precedence over invalid PATH candidates. Successful
cases probe and decode the real red fixture frame. Missing tools fail with
the executable name and PATH/application-local installation instructions.
System environment and installation were unchanged; borrowed test hard links
were removed. Recorded log: `artifacts/cut-dependencies/20260926-010335/commands.log`.

Run `powershell -NoProfile -ExecutionPolicy Bypass -File
tools/cut-media/test-package.ps1` to rebuild twice from an unrelated cwd, verify
the complete source/root-executable/package hash chain and every manifest entry,
and compare stable payload bytes. Framework PE/timestamp metadata is deliberately
excluded from the reproducibility comparison; fields, docs, fixtures and scripts
must match. No backend binary or personal store may appear in either package.

For the latest concise status see [CUT-STATUS](CUT-STATUS.md). The genuine
[screenshot preview](cut-preview.html) is static; launch the native application
with `dist\cut\launch-cut.cmd`.

## Remaining release gates

The package being runnable does **not** mean the whole editor is complete.
The earlier overflowing-move, unknown-result handling/persistence and cut-first
source-range failures are now fixed and passed in the fresh run above. Integration
also caught retained `result:*` prose diagnostics blocking media rendering;
CutMedia now leaves those diagnostics visible without treating them as structural
errors. Successful rendering still does not assert that unverified prose is true.

UI playback synchronization, recovery/relink interactions, responsive export
cancellation and the complete import/edit/save/reopen/export checklist require
the UI owner's evidence. Prepared JPEG+PCM media is verified; that alone does
not prove physical screen/audio synchronization. See CUT-VERIFICATION.md and
the UI evidence for current status. CUT-UI.md currently records CPU paint/audio
device-clock telemetry with one run reaching 40.333 ms frame age, so a strict
worst-case one-frame presentation bound is not proven. Control is unavailable
for native input here. No final all-gates completion claim is made.

Evidence documents include historical failing runs and may be updated separately
by their owners. The full-source 74/0 gate cited above supersedes earlier result-
prose/source-range failures, but does not supersede unmeasured UI or physical
synchronization requirements.
