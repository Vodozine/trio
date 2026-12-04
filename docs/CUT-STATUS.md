# cut — current delivery status

Run **`dist\cut\launch-cut.cmd`** (or `launch-cut.cmd` inside the package).
The native Windows editor is implemented and runnable. A genuine screenshot is
in [cut-preview.html](cut-preview.html); it is not a web version of the editor.

Requires Windows .NET Framework 4.x plus matching FFmpeg/ffprobe. Tested backend:
8.1.2 with libx264/AAC. Supply tools on PATH or beside Trio.exe under
`tools/cut-media`. No backend binaries or personal store are redistributed.

## Exact rebuild and checks

```powershell
cmd /c build.cmd --no-icon
python tests/cut/generate_fixtures.py
powershell -NoProfile -ExecutionPolicy Bypass -File tests/cut/run.ps1 -Export -SkipFixtures -IncludeUi
powershell -NoProfile -ExecutionPolicy Bypass -File tools/cut-media/test-host.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/cut-media/test-dependencies.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tests/cut-ui/run.ps1 -Visible -SkipFixtures
powershell -NoProfile -ExecutionPolicy Bypass -File tools/package-cut.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/cut-media/test-package.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/cut-media/verify-package.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File dist/cut/check-backend.ps1
python tests/cut/inspect_package.py dist/cut
```

The visible UI suite opens test windows; coordinate it with other desktop work.
Python is a verification/fixture tool, not an editor runtime dependency.

## Verified and evidence

* Integrated core: 74 passed, zero failed; independent composite/trim/rational/
  fade decode checks pass. Pre-scoped-feature run:
  `tests/cut/evidence/run-20260926-010634-610/summary.json`.
* UI: nine automated groups passed in
  `tests/cut-ui/artifacts/run-20260926-010703-948/tests.log`; this exercises
  handlers/painting, not native file-picker input or physical speaker/screen sync.
* Host isolation/path handling: 13 checks; Matter: 10; original species: 50.
* Isolated backend audit: five actual-assembly cases passed in
  `artifacts/cut-dependencies/20260926-010335/commands.log`: missing both,
  PATH-only, local ffprobe without ffmpeg, local-only, and local precedence over
  broken PATH candidates. Successful cases probe and decode the real red frame
  from an unrelated cwd; missing tools report an installation/location remedy.
  No system PATH or backend installation was changed.
* The actual packaged executable was launched from an unrelated cwd, rendered
  the red preview and closed normally. Package sources/executable/content hashes
  are recorded in `dist/cut/package-info.json` and `manifest.json`.

Global/local `where` support is now authorized and under implementation. The
results above are historical baseline evidence, not acceptance of that feature.
Fresh scoped parser, host, export and UI gates are required before final packaging.
See [CUT-RUN](CUT-RUN.md), [CUT-VERIFICATION](CUT-VERIFICATION.md) and
[CUT-UI](CUT-UI.md) for detailed results and historical failures.

## Remaining limits

Native file-picker/mouse/keyboard walkthrough remains pending with Control off.
Physical or loopback audio versus desktop-video synchronization is unmeasured;
CPU paint/device-clock telemetry is not that measurement, and one observed run
exceeded a strict one-frame presentation-age bound. Clean-user installation,
long-project/storage-pressure coverage and any remaining error scenarios are
not silently certified. This is a tested local build, not a signed installer or
a claim that every manual release gate has passed.
