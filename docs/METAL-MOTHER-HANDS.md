# The mother hands: a bare-metal field shelf and realtime AI harness

Paper first, the clock, pixels, and store way. No bare-metal mother code is written until this
map is agreed on.

## What it is (and what it is not)

The bare machine now holds **five proved hardware hands**: VBE 800 × 600 × 32 pixels + BIOS
8 × 16 font, PS/2 keyboard, CMOS clock, Intel e1000 TCP/IP/DNS/HTTP, and `ide0` ATA PIO
(`TRIOSTOR`, 32 GB on VM 108).

Right now, every ISO still bakes **one** `.trio` field into the binary (`include_str!`). To
switch from the cat to the clock, you have to rebuild the ISO.

The **mother** replaces that baked-in single field with a live bare-metal **field machine**:

- It boots into VBE 800 × 600 × 32 with all five hardware hands available.
- It reads the fields already kept on the 32 GB `ide0` disk (`TRIOSTOR`).
- It offers a one-line prompt bar at the top where you type plain English, ask a LAN AI
  endpoint for a `.trio` field, and watch bare metal settle it **live in RAM** in front of you.
- Ephemeral by default: press **Keep (F2)** to write the field to `ide0`, or **Discard (Esc)**
  to throw it out without touching the disk.
- Press **Shelf (F3)** to browse every field saved on `ide0`, open any one, or delete one with
  **Del**.

It is **not** a traditional operating system: zero processes, zero MMU isolation, zero POSIX
filesystem, zero overlapping window manager, zero threads, zero heap. A field is pure
declarative `.trio` text settled by one memory-safe Rust substrate — an AI can never emit
machine code, cannot crash the machine, and anything it hallucinates outside what the bare
substrate holds is **refused by name on the honesty strip**.

## Why zero new `unsafe` is needed

Every hardware hand this needs is **already in `metal/src/hands.rs` and proved on VM 108**:

| Hand | Already proved in | Used by the mother for |
|---|---|---|
| VBE 800 × 600 × 32 + BIOS 8 × 16 font | Pixels P1–P3 | Top prompt bar, live stage, shelf list, bottom honesty strip |
| PS/2 keyboard (`hands::key`) | Browser Stage 1 / 2B | Typing prompts, F2 Keep, F3 Shelf, Del throw out, Esc |
| CMOS clock (`hands::clock`) | Clock + Browser | Live clock fields settled from the shelf or AI |
| Intel e1000 + smoltcp TCP/DNS/HTTP | Browser Stage 2A / 2B | `POST /field` over plain LAN HTTP to the AI bridge / Ollama |
| Primary IDE master `ide0` + `TRIOSTOR` | Store S1–S2 | Keeping, listing, loading, and deleting `.trio` fields + `.png` outputs |

**Net new `unsafe` lines: 0.**

## The live loop on screen (800 × 600)

```
+----------------------------------------------------------------------+  y = 0
| ask> paint a gold sun over a teal sea_          [F2 Keep] [F3 Shelf] |  32 px mother bar
+----------------------------------------------------------------------+  y = 32
|                                                                      |
|                     LIVE STAGE  (800 x ~516 px)                      |
|   - Picture field: smooth 8x8 shapes centered in the stage           |
|   - Clock/timer field: crisp digits painted on pixels                |
|   - Shelf view (F3): saved .trio fields on ide0 + hardware inventory |
|   - Composed field (M3): left half + right half side by side         |
|                                                                      |
+----------------------------------------------------------------------+  y = ~548
| 12 of 12 intentions held · ephemeral (F2 to keep) · ide0: 3 fields   |  bottom strip
+----------------------------------------------------------------------+  y = 600
```

## The wire protocol (plain LAN HTTP — zero TLS, zero host bridge required)

Because bare metal does not hold TLS 1.3 yet, the AI harness speaks **plain HTTP/1.1** across
the local LAN (`192.168.1.x`). It supports two endpoint styles automatically based on the
configured address:

1. **Direct OpenAI-compatible LAN server (e.g. `192.168.1.212:8080/v1` — `llama.cpp`, Ollama `/v1`):**
   - When the endpoint path starts with `/v1`, bare metal speaks **directly** to
     `POST /v1/chat/completions` over Intel `e1000` Ethernet — zero Python bridge on the host PC,
     zero heap, zero new `unsafe`.
   - Sends a compact Trio grammar system prompt + the user's plain-English prompt as JSON
     (`temperature: 0.2`, `max_tokens: 512`, `Connection: close`).
   - Extracts `choices[0].message.content` with a tiny pure safe `no_std` JSON string scanner
     (unescaping `\n`, `\"`, `\\`, `\uXXXX`, stripping optional `<think>...</think>` or code
     fences) directly into the 8 KB static field buffer.
2. **Plain `/field` bridge (e.g. `10.0.2.2:8787` used by M1 deterministic QEMU proof):**
   - Sends `POST /field` with `Content-Type: text/plain; charset=utf-8` and `X-Trio-Offers`, and
     reads raw `.trio` UTF-8 text straight back.

- Hard cap: **8 KB** per `.trio` field (fixed static RAM buffer, zero heap).
- Endpoint address (`ip:port` or `ip:port/v1`) defaults to a build-time setting and can be changed
  live from the prompt bar (`/ai 192.168.1.212:8080/v1`), saved in `TRIOSTOR` as `ai.cfg` so
  changing AI servers never requires rebuilding the ISO.

## Disk layout changes (`TRIOSTOR` v1 — backward-compatible)

No breaking changes to the `TRIOSTOR` superblock already on VM 108's 32 GB disk:

- Add `FLAG_FIELD = 4` (a saved `.trio` field) and `FLAG_CONFIG = 8` (e.g. `ai.cfg`), alongside
  existing `FLAG_OCCUPIED = 1` and `FLAG_PNG = 2`.
- Add `store::list_entries(dev, out: &mut [Entry; 64])` and `store::read_bytes(dev, entry, buf)`
  to list and load fields from `ide0` with full CRC32 verification.
- Add `store::remove_entry(dev, name)` so saved fields can be thrown out cleanly (clears
  `FLAG_OCCUPIED`, decrements `entry_count`, bumps `generation`, flushes & verifies).
- Foreign-disk guard stays strict: never touches a non-blank non-`TRIOSTOR` disk.

## Pure Rust substrate changes

1. **Dynamic field lifetime (`field.rs`):** generalize `Field<'a>`, `Intention<'a>`, `Noun<'a>`,
   `Place<'a>`, `Why<'a>` from `&'static str` to `'a` so `field::read` can settle any `.trio`
   buffer in RAM (loaded from the AI over HTTP or from `ide0`) with zero heap and zero `unsafe`.
2. **HTTP POST (`http.rs`):** add `post(host, port, path, body, ...)` alongside existing `get`.
3. **Pixel clock (`pixels.rs`):** draw large crisp digits on the pixel surface (reusing the
   existing 3×5 block digit glyphs) so clock/timer fields can live inside the 800 × 600 stage
   without switching back to VGA text mode.
4. **Honesty first:** if the AI returns malformed text, a hallucinated noun, or an unsupported
   modifier (halo, wash, strength, spreadsheet grid), bare metal **never crashes and never
   guesses** — it settles whatever is holdable and names every refusal on the bottom strip.

## What can go wrong, and how it's said

| If… | Then the mother says… |
|---|---|
| LAN AI server unreachable / times out | `ai border closed: <reason>` on the top bar; previous field stays alive |
| AI returns > 8 KB or non-UTF-8 | refused honestly (`reply too large` / `not UTF-8`); nothing overwritten |
| AI hallucinates an unheld noun/modifier | settled live with honest refusal count (`N of M held · not holdable: ...`) |
| No `ide0` disk or foreign disk | prompt + live RAM fields still work! `F2 Keep` confesses `no usable disk` |
| Saved field fails CRC32 on reload | refused honestly (`stored field corrupted — CRC mismatch`), never run |

## Proof, one step at a time

1. **M0 — Pure host tests (`cargo test`).** — **PASSED (9/9 host unit tests in 0.07 s, zero warnings).**
   - `Field<'a>` settles runtime `.trio` buffers (picture, clock, hallucinated modifiers) with zero
     heap and zero `unsafe`.
   - `store::list_entries`, `store::read_bytes`, and `store::remove_entry` round-trip and
     throw-out cleanly on an in-memory block device (`FLAG_FIELD = 4`, `FLAG_CONFIG = 8`).
   - `http::post_request` and `http::parse_host_port` unit-tested on host (`m0_dynamic_field_mother_noun_store_shelf_and_http_post`).
2. **M1 — Single-field Mother + LAN AI harness on local QEMU (`prove-m1.py`).** — **PASSED (14/14 checks in 28 s, zero new `unsafe`, zero warnings, 279 KB ISO).**
   - Starts a local Python mock AI HTTP server on the host (`127.0.0.1:8787`, reached at
     `10.0.2.2:8787` via QEMU SLIRP user-net).
   - Boot 1 on a blank 4 MB `ide0` disk (`artifacts/metal/mother-m1-boot1-serial.txt`):
     1. DHCP lease acquired (`10.0.2.15`), prompt `sunset` -> `POST /field` -> 4 of 4 smooth
        shapes settled live in RAM in 7 ms (`artifacts/metal/mother-m1-sunset.png`).
     2. **F2 Keep** -> initialized `TRIOSTOR` v1 and wrote `sunset.trio` (472 B at LBA 16,
        CRC32 `0x870ED990`, read-back verified).
     3. Prompt `hallucinate` -> mock AI returned an unsupported `with a halo of gold` -> bare
        metal refused `"the glowing sun"` by name on the honesty strip (`1 of 2 intentions held`)
        without crashing (`artifacts/metal/mother-m1-hallucinate.png`).
     4. Prompt `clock` -> live ticking pixel clock settled in RAM (`1 of 1 intentions held`,
        `artifacts/metal/mother-m1-clock.png`).
     5. Prompt `ephemeral` + **Esc** -> tossed from RAM (`mother: tossed "temp"`) without touching
        disk.
   - Boot 2 after cold power-off on the same 4 MB disk (`artifacts/metal/mother-m1-boot2-serial.txt`):
     1. Booted straight into `shelf 1 fields` (only `sunset.trio` persisted; ephemeral fields
        never touched disk).
     2. **F3 Shelf** listed `sunset.trio` (`artifacts/metal/mother-m1-shelf.png`), **Enter** loaded
        with CRC32 verification and settled 4 of 4 intentions live, then **F3 + Del** removed
        `sunset.trio` (host disk inspection confirmed `TRIOSTOR entry_count == 0, gen=2`).
3. **M2 — Live VM 108 realtime AI creation proof (`prove-m2-vm108.py`).** — **PASSED (10/10 host tests + 10/10 live Proxmox VM 108 checks in 44 s, zero host bridge, zero new `unsafe`, zero warnings, 278 KB ISO).**
   - Built `fields/mother-lan.trio` pointed directly at the user's LAN `llama.cpp` server
     (`http://192.168.1.212:8080/v1`, serving `qwen4-35b-a3b-ud-q4_k_xl`) and uploaded
     `local:iso/trio-metal-mother-lan.iso` to Proxmox VM 108 (`ide2`).
   - Boot 1 on VM 108 against the real 32 GB `ide0` disk (`artifacts/metal/mother-m2-vm108-boot1-serial.txt`):
     1. Acquired LAN DHCP lease (`192.168.1.230/24 gw 192.168.1.1`) on Intel `e1000` with all five
        hardware hands offered (`pixels, keys, a clock, a network, a disk`).
     2. Typed `paint a sailboat on a teal sea under a gold sun` via Proxmox `sendkey` -> bare metal
        POSTed `/v1/chat/completions` directly to `192.168.1.212:8080` -> `qwen4-35b-a3b` returned
        a 628 B Trio sailboat -> settled **7 of 7 intentions held** live in RAM (`mother-m2-vm108-live.png`).
     3. Pressed **F2 Keep** -> wrote `sailboat.trio` (628 B at **LBA 401**, CRC32 `0xCA5FC733`,
        `gen 5`, read-back verified), preserving `cat.png` at LBA 16 untouched.
     4. Typed `make a live clock` -> settled **1 of 1 intentions held** in **892 ms** ticking live
        on 800 × 600 pixels (`mother-m2-vm108-clock.png`), then pressed **Esc** to toss it from RAM.
   - Boot 2 after cold power-off on the same 32 GB `ide0` disk (`artifacts/metal/mother-m2-vm108-boot2-serial.txt`):
     1. Pressed **F3 Shelf** -> showed `sailboat.trio` (`622/628 B`, LBA 401); ephemeral clock never
        touched disk (`mother-m2-vm108-shelf.png`).
     2. Pressed **Enter** -> loaded `sailboat.trio` (628 B, CRC32 `0xCA5FC733`, verified) and
        settled **7 of 7 intentions held** live (`mother-m2-vm108-reloaded.png`).
     3. Stopped VM 108 cleanly afterward (`status: stopped`).
4. **M3 — Composed two-field workspace ("a field that holds two together").**
   - **Zero new `unsafe`, zero heap, zero OS threads/windows.** A composed workspace is just an
     ordinary `.trio` field whose intentions place named child fields from `TRIOSTOR` (`ide0`)
     into non-overlapping halves of the 800 × 600 stage:
     ```trio
     field: desk

     there:   the left half
     that:    the field sailboat
     result:  the view — kept on disk

     there:   the right half
     that:    the field clock
     result:  the time — ticking beside it
     ```
   - **Grammar additions (`field.rs`):**
     - `Place::LeftHalf` (`"the left half"` / `"left half"` / `"the left half of the canvas"`)
       and `Place::RightHalf` (`"the right half"` / `"right half"` / `"the right half of the canvas"`).
     - `Noun::ChildField { name: &'a str }` (`"the field <name>"`, strips optional `.trio`).
     - Requires `m.canvas && m.disk` (refuses honestly if no usable disk is attached).
     - Refuses duplicate halves honestly (at most one child on the left half, one on the right).
   - **Layout & cooperative ticking (`mother.rs`):**
     - Stage splits into left pane (`x = 8..395`) and right pane (`x = 405..792`) with a 2 px
       vertical divider and a 22 px header per pane showing the child's name and held count.
     - Picture children settle into `canvas_box_in` (`300 × 300` exact 3 px/hundredth smooth 8×8
       anti-aliased square inside the pane).
     - Live clock/timer children tick cooperatively every second using `big_digits(..., scale = 10)`
       centered inside their pane without overwriting the sibling pane.
   - **Explicit keyboard focus (`Tab`):**
     - Adds `Key::Tab` (`0x0F`) to `browser.rs`'s PS/2 Set-1 decoder.
     - Pressing **Tab** moves focus between the left half and right half, drawing a gold border
       and header badge around the focused pane and logging `mother: focus -> <side>`.
   - **Creating & keeping composed workspaces:**
     - Via AI prompt (e.g. `"put sunset on the left and clock on the right"` — added to
       `TRIO_SYSTEM_PROMPT`), via direct keyboard command `/pair <left> <right>`, or by opening
       a previously kept workspace `.trio` from **F3 Shelf**.
     - Pressing **F2 Keep** saves the composed workspace `.trio` onto `ide0` like any other field;
       cold reboot + **F3 Shelf** + **Enter** reloads the workspace and resolves both children
       from `ide0` with full CRC32 verification.
   - **Honest refusals:**
     - Missing child on `ide0` or CRC32 mismatch -> pane renders an honest notice (`not found on
       ide0` / `CRC mismatch`) and the bottom strip confesses it; sibling pane still settles live!
     - Nested composition (a child field containing `the field ...`) -> refused honestly
       (`nested composition is not held — one level only`), preventing recursion and stack growth.
   - **M3 proof results — PASSED (11/11 host tests in 0.10 s + 11/11 local QEMU two-boot checks in 18 s via `metal/prove-m3.py`, zero new `unsafe`, zero warnings, 288 KB ISO, VM 108 untouched):**
     - Host unit tests (`cargo test`): `m3_composed_workspace_grammar_and_honest_refusals` verifies
       `Place::LeftHalf` / `Place::RightHalf`, `Noun::ChildField`, duplicate-half refusal, and
       no-disk refusal.
     - Local QEMU Boot 1 (`artifacts/metal/mother-m3-boot1-serial.txt`): created and kept
       `sunset.trio` + `liveclock.trio`, asked AI for `desk`, loaded both children with CRC32
       verification, confirmed cooperative ticking (`500 px` changed in right clock pane, `0 px`
       disturbed in left sunset pane), proved `Tab` focus switching (`mother-m3-desk-right-focus.png`),
       saved `desk.trio` with **F2 Keep**, proved missing-child honesty (`/pair sunset ghost` ->
       `mother-m3-missing-child.png`), and proved nested-composition refusal (`/pair desk sunset` ->
       `nested composition not held`).
     - Local QEMU Boot 2 (`artifacts/metal/mother-m3-boot2-serial.txt`): cold reboot saw all 3
       fields on `ide0`, **F3 Shelf** + **Enter** reloaded `desk.trio` and resolved both children
       with CRC32 verification (`mother-m3-reloaded.png`).
     - **Live Proxmox VM 108 proof (`metal/prove-m3-vm108.py`) — PASSED (10/10 in 52 s, zero host
       bridge, zero new `unsafe`, zero warnings, 288 KB ISO, VM 108 stopped cleanly):**
       - Boot 1 (`artifacts/metal/mother-m3-vm108-boot1-serial.txt`): booted against the real 32 GB
         `ide0` disk (preserving `cat.png` at LBA 16 and `sailboat.trio` at LBA 401), asked
         `qwen4-35b-a3b` over LAN Ethernet (`192.168.1.212:8080/v1`) for a live clock and kept
         `clock.trio` (126 B at LBA 403, CRC32 `0x9D87CCF1`), then asked `qwen4-35b-a3b` to
         `compose sailboat on the left and clock on the right`. Bare metal loaded both children off
         the 32 GB disk with CRC32 verification, ticked the right clock cooperatively (`400 px`
         changed on right, `0 px` disturbed on left), switched focus via **Tab**
         (`mother-m3-vm108-desk-right.png`), and kept `desk.trio` (148 B at LBA 404, CRC32
         `0x48457F3D`, verified).
       - Boot 2 (`artifacts/metal/mother-m3-vm108-boot2-serial.txt`): cold reboot **F3 Shelf**
         listed `sailboat.trio`, `clock.trio`, `desk.trio` (`mother-m3-vm108-shelf.png`), **Enter**
         reloaded `desk.trio` and resolved both children live (`mother-m3-vm108-reloaded.png`), and
         stopped VM 108 cleanly.
