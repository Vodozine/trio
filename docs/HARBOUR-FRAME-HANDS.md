# Harbour: the first real video frame

This slice delivers a real decoded video frame through the agreed plain-HTTP
gangway. Windows and bare-metal Mother read the same frame grammar and BMP
contract. FFmpeg runs in an explicitly started host process beside Mother.
There is no codec, executable loader or native dependency inside Mother.

## What is built

`tools/harbour/frame_ship.py` is a small host adapter around an existing FFmpeg
executable. Its caller supplies the executable's exact SHA-256 and an explicit
mapping of clip aliases to local video files. Startup checks the cargo hash;
each decode checks it again and checks that the configured clip bytes have not
changed. Requests name aliases, not host file paths. There is no media discovery
or automatic dependency installation.

The adapter reports its actual observed FFmpeg version/hash, input requirements
and frame delivery in a plain Trio brace at `/brace`. That report does not start
FFmpeg, install anything, claim a keeper, or claim Harbour membership. This is
an explicitly started development ship, not the completed persistent Harbour
registry or Keep workflow. Only the user's own Keep can dock cargo under the
existing rule. The proof starts and stops its own temporary adapter.

`tools/harbour/review_frame.py` opens the Windows editor with the proof's sample
clip against a temporary loopback adapter. Closing that editor stops its adapter;
the observed review session is recorded under the proof artifacts. This is a
review aid, not a persistent dock or another source of media.

`GET /frame?clip=sample&at_ms=0` requests one still frame at the given video time.
The ship invokes FFmpeg without a shell, using only configured local input and
file/pipe protocols. It strips audio/subtitles and returns one 24-bit BMP, scaled
to fit 320 by 180 pixels while preserving aspect ratio. Decode time is limited
to 15 seconds. A request beyond the video's end returns a named HTTP error,
not a replacement image. Duplicate query keys and unconfigured aliases are
refused. Successful deliveries record the observed cargo, clip and frame hashes,
frame CRC32, requested time, byte count and measured decode duration.

## Shared language

`fields/video-editor-frame.trio` adds this intention to the three-pane layout:

```trio
there: inside [preview-window]
that: a video frame from http://10.0.2.2:8790/frame?clip=sample&at_ms=0
result: [preview-frame]
```

The target must name exactly one held window. Names match case-insensitively;
missing, duplicate, outside and wrong-kind targets are refused. HTTP URLs are
limited to the current reader's 256-byte address budget and exclude credentials,
fragments and whitespace. HTTPS is refused for this plain-HTTP gangway.

The example uses QEMU's host gateway. A Windows field uses the reachable host
address for its own network topology. The proof changes only the URL authority
between Windows loopback and the QEMU host gateway; layout, nouns and delivery
contract are the same. No hidden endpoint override changes field meaning.

`substrate/Frame.cs` validates/fetches Windows deliveries. Opening a window field
performs the crossing before reporting runtime held/unheld counts. Headless
`--check` and grammar harvesting do not fetch media: an unfetched frame remains
unheld and is named as such. A successful parse alone never proves delivery.

`metal/src/frame.rs` contains the hardware-free grammar, strict HTTP response
validation, bitmap reader and projection. `mother.rs` performs the actual fetch
through the existing `net.fetch` hand, validates the full reply, and then settles
the live field. Saved/reopened fields re-fetch their frame; received pixels are
ephemeral, not silently saved to disk. A standalone frame field also enters the
Mother runtime, so it can cross without an AI request. A normal live Mother can
load the same field after boot through her existing text loader.

## Wire and display contract

- HTTP/1.0 or HTTP/1.1 status 200, `Content-Type: image/bmp`, exact finite
  `Content-Length`, identity encoding, connection close.
- No redirects, HTTP compression or chunked transfer in this first adapter.
- BMP signature `BM`, file size equal to received body, 54-byte pixel offset,
  40-byte BITMAPINFOHEADER, positive bottom-up dimensions, one plane, 24-bit BGR,
  BI_RGB (no compression), no palette, padded scanlines. Pixel data must be whole.
- Receiver resource budget: 76,800 pixels and 230,454 body bytes. These are
  prototype receive-storage budgets, not language-level ceilings. The adapter's
  320-by-180 output fits inside them.
- Fit inside the named pane's body, preserve aspect ratio, black letterboxing,
  integer nearest-neighbour projection. Pane title/border remain visible.

The metal prototype uses the existing 256-KiB browser reply buffer for one frame.
It refuses simultaneous frame intentions and frame/browser or child-composition
mixtures instead of losing data. Frame-bearing child fields must currently open
as the live field; separate child receive storage is not implemented. Windows
uses the same one-frame limit for this shared slice.

The live field clears the old frame before every crossing. A bad status, type,
length, BMP or unreachable ship leaves a black preview with a named refusal and
an unheld frame intention. It never displays stale pixels as a new delivery.
Windows uses its HTTP stack's validated response stream; metal validates the
length-delimited response bytes directly. Neither follows a redirect here.

## Proof

`metal/prove-frame.py` builds a real changing H.264 test clip with FFmpeg, starts
an isolated adapter and supplies handwritten fields to one local QEMU Mother.
There are no models, user media, existing disks or permanent harbour entries.
The script also runs `tools/test-frame.ps1` against that same adapter.

The evidence includes independent raw-video decode comparison, Windows preview
pixel checks, actual QEMU screenshots, full metal preview pixel comparisons
(excluding only the real pointer overlay), matching body CRC32 witnesses,
different requested video times, malformed/truncated delivery refusals, cleared
stale pixels, recovery and the unchanged ISO hash throughout the live run.
Proof-only fault endpoints are absent from the production adapter.

Evidence: `artifacts/video-editor/frame-proof/`, including `report.json`, the
observed brace, ship audit, test clip, reference BMPs and both real previews.

Final verification on 9 December 2026: 31 crossing/protocol/live checks, 23
Windows frame checks and all 45 Rust host tests pass. The existing 14 Windows
layout checks, seven live pane checks and 11 live clock-language checks also
pass. Both metal frames match all 173,548 unobscured preview pixels exactly.
The first pixel verifier included the timeline's horizontal border when
measuring the preview; the corrected verifier follows only the preview's
contiguous vertical border. The image receiver did not require a pixel fix.

This delivers still video frames. File-list selection, a transport clock,
Play/Stop, sound, editing and export are not part of this slice.
