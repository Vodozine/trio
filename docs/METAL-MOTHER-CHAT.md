# AI Conversation Side-by-Side Dock inside Mother (F4 Toggle)

Paper first, the clock, pixels, store, mother, pointer, and browser way. No bare-metal chat dock
code is written until this map is down.

## Why this exists

During live VM 108 play, asking Mother for something bare metal does not yet hold (such as a video
editor) forced the AI to either hallucinate a cartoon picture out of colored rectangles or have its
plain-English answer rejected as unreadable Trio field text.

Mother needs an **honest conversation channel** alongside the live stage so the AI can:
1. Answer questions in plain English when asked.
2. Honestly explain what bare metal cannot hold yet (video editing, audio synthesis, HTTPS/TLS, 3D)
   instead of faking it as rectangles.
3. Still settle real Trio fields (pictures, live clocks, workspaces, live HTTP browsers) onto the
   stage—and keep talking side by side while the live field runs.

**Net new `unsafe` lines: 0. Zero heap. Zero OS.**

## Screen layout on 800 × 600 × 32 VBE

```
Dock CLOSED (default until prose arrives or F4 pressed):
+----------------------------------------------------------------------+  y = 0
| ask> _                               [F2 Keep] [F3 Shelf] [F4 Chat]  |  Mother bar (34 px)
+----------------------------------------------------------------------+  y = 34
| banner / LAN status                                                  |  Banner (22 px)
+----------------------------------------------------------------------+  y = 56
|                                                                      |
|                     FULL 800 px LIVE STAGE                           |
|          (welcome / picture / clock / workspace / browser)           |
|                                                                      |
+----------------------------------------------------------------------+  y = ~540
| honesty strip                                                        |  Strip
+----------------------------------------------------------------------+  y = 600

Dock OPEN (auto-opens on prose reply, or toggled anytime with F4 / click [F4 Chat]):
+-------------------------------------------------+--------------------+  y = 0
| ask> _               [F2 Keep] [F3 Shelf] [F4*] |                    |  Mother bar (34 px)
+-------------------------------------------------+--------------------+  y = 34
| banner / LAN status                                                  |  Banner (22 px)
+-------------------------------------------------+--------------------+  y = 56
|                                                 | AI CHAT   [F4 hide]|  Dock header (24 px)
|                                                 +--------------------+
|            LEFT LIVE STAGE (520 px)             | YOU:               |
|    (picture, clock, workspace, or browser)      | build a video      |  Right dock (278 px,
|                                                 | editor             |  32 cols BIOS font,
|                                                 |                    |  scrollable history)
|                                                 | AI:                |
|                                                 | Bare metal does    |
|                                                 | not hold video or  |
|                                                 | timelines yet...   |
+-------------------------------------------------+--------------------+  y = ~540
| honesty strip                                                        |  Strip
+----------------------------------------------------------------------+  y = 600
```

## Pure safe module: `metal/src/chat.rs` (zero `unsafe`, zero heap)

- Fixed-capacity transcript: `MAX_TURNS = 16`, each message `MAX_MSG = 384` bytes (`~6.2 KB` total,
  stored inside `State` on `kmain`'s stack). When full, drops the oldest turn cleanly (FIFO ring).
- Three roles:
  - `Role::User` (`YOU:`, gold label, white text)
  - `Role::Assistant` (`AI:`, teal label, soft white text)
  - `Role::System` (`METAL:`, dim amber label, dim text — records settled fields & refusals)
- Deterministic reply classifier `classify_reply(raw: &str) -> ReplySplit<'_>`:
  - **Pure field**: trimmed reply starts with `field:` -> settles on the left stage, logs a one-line
    `METAL: settled "<name>"` note in the transcript.
  - **Prose + field**: reply contains `\nfield:` -> logs leading prose as `AI:`, auto-opens the F4
    dock, AND settles the `field:` block on the left stage.
  - **Pure prose**: no `field:` block -> logs full reply as `AI:`, **auto-opens the F4 dock**, and
    leaves the left live stage completely untouched!
- Multi-turn OpenAI wire history (`http::openai_chat_request_with_history`):
  - Sends the system prompt + up to the last 4 `User`/`Assistant` turns from `ChatLog` + the new
    user prompt into a `6144`-byte request buffer (`Connection: close`, `reasoning_format: "none"`).
  - Keeps `/field` legacy endpoint 100% unchanged for existing M0/M1/M3/B1 tests.
- Focus & controls (keyboard + PS/2 mouse):
  - **F4** or click `[F4 Chat]` on top bar: toggle right-hand AI conversation dock open/closed.
  - Click inside right dock (`x >= 522`): focuses dock so **Up / Down / PgUp / PgDn** scroll history;
    typing any character immediately returns focus to `ask>`.
  - `/clear`: clears the conversation log.

## Teaching Mother's AI prompt honesty

Update `TRIO_SYSTEM_PROMPT` in `mother.rs`:
- When the user asks for something held by bare metal (picture of shapes, live clock, two-field
  side-by-side workspace, or plain HTTP web browser) -> output ONLY raw Trio field text (`field: ...`).
- When the user asks a question, wants to talk, or asks for an unheld capability (video editor,
  audio DAW, 3D game, HTTPS/TLS, file manager) -> **DO NOT draw fake rectangles**; reply briefly
  in 2–4 plain-English sentences (no markdown) stating honestly what is not held yet and what can be
  built on this bare machine instead.

## Proof, one step at a time

1. **C0 — Pure host tests (`cargo test`).**
   - `classify_reply` handles pure field, pure prose, and prose+field splits cleanly.
   - `ChatLog` FIFO ring wrapping + 32-column word-wrapping counts and line output.
   - `openai_chat_request_with_history` emits valid escaped JSON with prior turns and never overflows.
2. **C1 — Local QEMU proof (`prove-c1.py`, VM 108 untouched).**
   - Runs a local OpenAI `/v1/chat/completions` mock server + local HTTP test web server:
     1. Asks `"build me a video editor"` -> honest prose reply -> dock auto-opens on right, stage
        stays clean (no fake rectangles!) -> screendump (`chat-c1-refusal.png`).
     2. Asks `"open a browser"` -> real 6/6 browser renders on left 520 px stage WHILE the AI chat
        dock stays visible side by side on the right -> screendump (`chat-c1-sidebyside.png`).
     3. Toggles `F4` (keyboard + PS/2 mouse click on `[F4 Chat]`) -> browser expands to full 800 px,
        then dock reopens -> screendump (`chat-c1-toggled.png`).
     4. Asks a follow-up question -> mock server verifies the incoming JSON carried the prior turns
        (real multi-turn memory on bare metal!).
3. **B2 + C2 — Live Proxmox VM 108 proof** (after user approval):
   - Uploads updated Mother LAN ISO to VM 108, tests real `qwen4-35b-a3b` honest refusal in the F4
     dock, live internet HTTP browsing side-by-side, and PS/2 mouse link clicking over VNC.

## Verified results

### C0 — Pure host tests (`cargo test --lib --target x86_64-pc-windows-msvc`) — PASSED (14/14, 0 warnings)
- `c0_chat_reply_classifier_ring_wrap_and_multiturn_openai_request`: verified pure Trio field vs
  plain-English prose vs mixed prose+field classification, `ChatLog` FIFO ring wrap (`MAX_TURNS=16`),
  wire-history extraction (omitting `Role::System` notes, preserving chronological order), and exact
  `Content-Length` JSON serialization in `http::openai_chat_request_with_history`.
- Zero `unsafe` in `chat.rs`, `web.rs`, `mother.rs`, `http.rs`; `x86_64-unknown-none` release ISO
  compiled cleanly (325,632 bytes, 0 warnings).

### C1 — Local QEMU live AI conversation dock proof (`prove-c1.py`, VM 108 untouched) — PASSED (7/7)
- Switched `/ai http://10.0.2.2:8787/v1` and asked `"build me a video editor"` -> AI answered in
  honest plain English -> right-hand `AI CHAT` dock auto-opened with crisp word-wrapping and ZERO
  fake rectangles settled on the stage (`chat-c1-refusal.png`).
- Asked `"open a browser"` -> real 6-of-6 browser settled on the left 520 px stage (`HTTP 200`,
  282 B in 2 ms) right beside the open 278 px AI chat dock (`chat-c1-sidebyside.png`).
- Keyboard `F4` hid the dock and expanded the browser to full 800 px width; PS/2 mouse left-click
  on `[F4 Chat]` `(755, 16)` reopened the dock cleanly.
- Follow-up `"what did i ask first"` sent `5` messages over Ethernet (system + prior user/assistant
  turns + new prompt) and rendered the recalled answer beside the live browser (`chat-c1-multiturn.png`).
- Note: `html::Doc` currently wraps at 78 columns at fetch time, so long browser lines clip slightly
  at the 520 px divider when the dock is open and appear in full when `F4` collapses the dock.

### C2 — Live Proxmox VM 108 proof (`prove-b2c2-vm108.py`, real LAN `qwen4-35b-a3b`) — PASSED (7/7, 41 s)
- Asked real LAN `qwen4-35b-a3b` (`http://192.168.1.212:8080/v1`) `"build me a video editor"`:
  model replied in honest plain English (423 B in 4.6 s) naming missing timeline/video decoding/playback
  and suggesting real held fields instead; Mother auto-opened the right-hand F4 AI CHAT dock with zero
  fake rectangles settled on the stage (`vm108-b2c2-refusal.png`).
- Opened live `http://info.cern.ch` right beside the chat dock (`vm108-b2c2-sidebyside.png`), hid dock
  with `F4`, followed a live link, then reopened the dock via real VNC click on `[F4 Chat]` `(755, 16)`.
- Asked `"what was the very first thing i asked you for"` -> bare metal sent multi-turn JSON history
  over Intel `e1000` LAN and `qwen4-35b-a3b` recalled `"You asked me to build a video editor..."` in
  1.4 s right beside the live CERN page (`vm108-b2c2-multiturn.png`).
- Polish verified (15/15 host tests + 7/7 C1 QEMU): `html::read_width` / `read_text_width` now
  reflows the cached HTTP body instantaneously (zero network refetch) between 59 columns (dock open)
  and 78 columns (dock closed on F4), and `MAX_MSG` is bumped to 768 bytes so longer replies never clip.
- VM 108 cleanly stopped afterward (`status: stopped`).
