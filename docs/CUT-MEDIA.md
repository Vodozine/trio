# cut media engine

`substrate/CutMedia.cs` is a C# 5 / .NET Framework worker-thread media service.
The fixed blueprint APIs are implemented. It depends on the real CutModel types;
no mock types ship. It does not change the host or write Trio.exe.

## Backend and output contract

Selected after a working prototype: FFmpeg **8.1.2-full_build-www.gyan.dev**, with
ffprobe from the same installation, discovered on this Windows machine through
WinGet's PATH links. This build includes libx264, AAC, overlay, fps, trim, scale,
fade, amix, aeval and PNG/BMP decoding. No managed package is required.

Output: MP4, 1920x1080, H.264 yuv420p CRF18 veryfast, explicitly tagged limited
range Rec.709, rational project fps, AAC 192kb/s 48000Hz stereo. Unsupported size,
audio rate, nonpositive fps and rates above 120fps fail explicitly. Positive
static scale is bounded to 8. HDR PQ/HLG input is explicitly rejected. This is
an SDR editor without gamut conversion or tone mapping; untagged SDR assumes the
usual SDR interpretation. Wide-gamut/color-managed workflows are not certified.

Tested inputs: local H.264 MP4, PCM WAV, generated PNG titles. FFmpeg can decode
other local formats, but that is not a promise of verified format coverage.
Variable-frame-rate, rotation, anamorphic and long-GOP sources need more tests;
scale accounts for source sample aspect ratio. Only first video/audio streams
are selected. No network URL imports, speed changes or automatic source audio.

## A single composition interpretation

`Translate` builds the same graph for frame previews, WAV, proxy and export.
Video-only preview omits audio; audio-only render omits picture. Every operation
clones the supplied project, validates structural model checks, and rejects
missing media. Promise failures do not prevent rendering; they are not certified
by successful encoding.

* The background is black; duration includes all declared clips, even muted
  ones. Clips occupy `[Start, Start+Length)`; inactive/muted tracks contribute
  nothing. Layer order is track Order ascending, stable original track order
  for ties, then original clip-list order.
* Source timestamps are rebased to zero, converted to project fps with FFmpeg's
  nearest timestamp rounding, then source In/Length are selected by integer
  project-frame indices. RenderFrame selects the exact composed output index;
  it never estimates a seek from accumulated floating point steps.
* Video aspect-fits the canvas, applies Scale, centers, then offsets by X/Y
  pixels. RGB straight-alpha compositing uses Opacity times linear fades.
  At local frame k, fade-in factor is min(1,k/FadeIn); fade-out is
  min(1,(Length-k)/FadeOut). The last occupied frame is above zero; the next
  frame is outside the half-open clip. Complementary fades use ordinary
  source-over layers, so fading both layers can expose some black beneath.
* A video asset produces audio only through a separate audio-track clip.
  LinkId has no rendering meaning. Audio is rebased/resampled to 48k stereo,
  source-trimmed, gained, faded, and delayed to its absolute timeline position.
  Frame-to-sample conversion rounds `frame * FpsDen * 48000 / FpsNum` to nearest,
  ties away from zero, using decimal arithmetic. No iterative timing drift.
* Independent sounds sum without normalization. A final samplewise hard clamp
  to [-1,1] prevents PCM overflow with zero lookahead/delay. Excess gain can
  sound distorted; automatic loudness normalization is deliberately absent.
  Missing source tails within one frame are silence for audio; picture ends
  without repeating its last frame. Longer source overruns are rejected.
* Titles are transparent 1920x1080 PNGs drawn with Windows Segoe UI Bold 64px,
  centered in an inset canvas; field Text is drawn literally, never inserted
  into FFmpeg syntax. Titles share the image transform/fade/compositing path.

## Responsiveness and synchronized playback

Every API blocks: use a background worker. Caller owns and must dispose each
returned Bitmap. One CutMedia instance caches at most eight 1080p frames
(roughly 64MB); cache keys include composition properties plus source size/mtime.
A cache hit returns a separate Bitmap. Keep the instance alive to benefit.
Cold random seek decodes the preceding timeline and is **not realtime**.

Additive API:

```csharp
void RenderPreview(CutProject project, string outputPath,
                   Action<double> progress, CancellationToken cancel);
```

This prepares a 640x360 H264/AAC MP4 using the identical full-resolution graph,
then downscales the result. It uses ultrafast CRF25, preserving project timing
and audio mix. Play this file with one native media player/clock for synchronized
A/V; invalidate and regenerate after composition edits. Scrub/frame-step with
RenderFrame. Preparing a proxy takes time and is cancellable. The proxy helper
is verified; actual UI/native-player synchronization and hardware playback
remain the UI/integration gate. Driving one cold RenderFrame call per timer tick
cannot provide smooth synchronized playback. WAV-only playback needs a clock
and a prepared frame queue, not independent timers.

**Machine-tested fallback:** MCI `mpegvideo` rejected the MP4 proxy with error
277, so that driver is not a verified playback route here. Additive
`PreparePlayback(CutProject,string directory,Action<double>,CancellationToken)`
creates a new directory containing 640x360 JPEGs named `frame000000000.jpg`
(zero-based), `audio.wav` (PCM16 stereo 48k), and `timing.txt`. The UI can play
the WAV with MCI `waveaudio`, query its actual position, and display index
`floor(positionMilliseconds * FpsNum / (1000 * FpsDen))`, clamped to the frame
range. Do not infer audio start from wall-clock time: device startup is delayed.
MCI waveaudio was tested: length=3000ms, mode=playing, position advanced to
1047ms after starting at 1000ms, and seek returned exactly 500ms. The test closed
the device immediately. No audible/manual UI synchronization claim is made.
The prepared sequence and PCM pass the independent flash/beep and overlay/mix
oracle. Preparation is cancellable and publishes the directory only on success;
caller owns cleanup and must regenerate after edits. Disk use grows with every
timeline frame; this is a small-editor fallback, not an optimized proxy cache.

## Processes, cancellation and files

Processes use UseShellExecute=false, CreateNoWindow=true, -nostdin, Windows
argument quoting and no command shell. File paths never enter filter syntax;
graph scripts and title images are per-job temporary files. Both output streams
are asynchronously drained, stderr is bounded, and failures include FFmpeg's
error tail. Progress callbacks run off the UI thread and use 0..1 fractions.
A throwing progress callback fails the operation rather than crashing a reader.

Cancellation and Dispose cancel owned processes, poll at 50ms, kill only the
owned child, wait for exit and clean temporary files. ffprobe participates in
the same cancellation token. Probe's public fixed signature has no caller token,
but Dispose interrupts it. Dispose is idempotent. Do not concurrently mutate a
project while the snapshot is being taken.

Exports render to a unique sibling file, preserving existing targets on error
or cancellation. On success, ffprobe checks streams/dimensions and the file is
atomically replaced/moved. Original asset paths are rejected as destinations.
This is a local path comparison, not a defense against filesystem aliases or
hard links. Temp cleanup failures due to external file locks are possible.
RenderAudio produces PCM16 stereo WAV. Waveform decodes an 8k mono analysis file,
then computes per-bin absolute peaks with bounded RAM; temporary disk use grows
with source length. Generated previews/exports are caller-owned files.

## Packaging, versions and licenses

Resolution order is `<application>/tools/cut-media/ffmpeg.exe` and ffprobe.exe,
then explicit PATH entries resolved to absolute paths, without implicit current-
directory/OS executable searching. No binaries are downloaded or committed by
this component. A missing
binary produces an actionable error. Ship matching binaries; rerun the gate when
changing builds. Tested: Windows x64, Framework v4 compiler, FFmpeg 8.1.2 only;
other versions/platforms are not certified.

The installed candidate advertises `--enable-gpl --enable-version3` and libx264.
Do not describe this binary as LGPL-only. Redistribution needs its applicable
GPLv3-or-later notices, matching source/build information and dependency notices;
codec patent/licensing requirements may also apply. The app currently invokes
separate executables, not a linked FFmpeg DLL. This document is an inventory,
not a legal conclusion about the complete application's licensing. No FFmpeg
binary or license bundle is included yet; packaging is still coordinator-owned.

Official references checked for graph semantics and licensing:
[FFmpeg filter reference](https://ffmpeg.org/ffmpeg-filters.html) and
[FFmpeg legal information](https://ffmpeg.org/legal.html).

## Reproducible evidence

From the repository root:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/cut-media/prototype.ps1
python tools/cut-media/verify-prototype.py
python tests/cut/generate_fixtures.py
powershell -NoProfile -ExecutionPolicy Bypass -File tools/cut-media/test.ps1
```

Outputs are confined to `artifacts/cut-media/` (temporary; regenerate when needed).
The test compiles CutMedia with real CutModel, never writes Trio.exe and invokes
Hopper's independent `tests/cut/verify_export.py` without changing its oracle.
Python uses its standard library, FFmpeg and ffprobe.

Observed September 26, 2026: prototype frame 31 exactly matched independent raw
RGB decode; center overlap was blue; independent 440/880Hz amplitudes were
0.1245/0.1253. Engine preview/export average RGB error was 1.267 (lossy H264).
WAV output was exactly 96000 stereo samples for 60 frames at 30fps.
Independent composite/rational/trim gates all passed: 1920x1080, exact 90/90/60
frames, H264 yuv420p + AAC stereo, proper Rec709 tags; overlay is present only
on [45,75), purple center approximately (124,0,123), outside red (249,0,0).
Both stereo channels contain 440Hz ~0.09911 and 880Hz ~0.04011. Measured marker
error: 0ms at 30fps, 1ms at 30000/1001, below one output frame. The verifier
caught missing color metadata before explicit graph setparams corrected it.

The smoke additionally exercises bitmap cache, proxy, PCM, waveform, special
path characters, literal titles, fades, cancellation cleanup and preventing
source overwrite. Titles/fades are smoke-tested, not yet independent pixel/audio
fade-curve certification. UI import/edit/reopen/playback/recovery and live
interaction are outside this component's claimed evidence.
