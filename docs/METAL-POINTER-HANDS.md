# The pointer hand: PS/2 mouse on bare metal

Paper first, the clock, pixels, store, and mother way. No bare-metal pointer code is written
until this map is agreed on.

## What it adds (and what it does not)

The bare machine currently holds **five proved hardware hands**: VBE 800 × 600 × 32 pixels +
BIOS font, PS/2 keyboard (`0x60`/`0x64` port 1), CMOS clock, Intel e1000 LAN Ethernet, and
primary IDE master `ide0` (`TRIOSTOR`).

This map adds the **sixth bare-metal hardware hand**: the **PS/2 auxiliary mouse** on the exact
same `i8042` controller (`0x60`/`0x64`), polled with zero interrupts, zero heap, and **zero new
kinds of `unsafe`** (ports `0x60`/`0x64` are already one of the eleven confessed kinds in
`metal/src/hands.rs`).

It is **not** a USB HID / xHCI stack and **not** a floating window manager. It gives bare metal
one honest, crisp `(x, y)` pointer and three buttons (left, right, middle) that:

- Paints a 12 × 18 pixel arrow cursor (white fill, black outline) on top of the 800 × 600
  backbuffer last, so the cursor never corrupts settled field pixels.
- Lets you **click** `[F2 Keep]`, `[F3 Shelf]`, `[Tab Focus]`, `[Enter]`, `[Del]`, and `[Esc]`
  directly on the Mother top bar.
- Lets you **click** any saved field row in the **F3 Shelf** to select or open it.
- Lets you **click** the left half or right half of a composed M3 workspace to switch explicit
  focus directly (the exact same focus switch as `Tab`).
- Exposes `Machine.pointer: bool` so the honesty strip confesses `a pointer` when a PS/2 mouse
  ACKs initialization and honestly omits it when no mouse is present.

## Hardware protocol in `metal/src/hands.rs` (zero new `unsafe` kinds)

Keyboard and mouse share the single `i8042` data port (`0x60`) and status port (`0x64`):

- **Unified demux (`drain_i8042`):**
  - Reads status `0x64`. While `(status & 0x01) != 0` (and `status != 0xFF`), reads `0x60`:
    - If `(status & 0x20) != 0` -> pushes byte into a static 32-byte `AUX_Q` ring.
    - Else -> pushes byte into a static 32-byte `KEY_Q` ring.
  - Both `hands::poll_scancode()` and `hands::poll_mouse_byte()` call `drain_i8042()` first and
    pop from their own ring. Neither device can ever starve or steal bytes from the other.
- **Initialization (`hands::mouse() -> bool`):**
  - Bounded waits (`wait_in_clear`: bit 1 of `0x64` clear; `wait_out_full`: bit 0 of `0x64` set;
    hard loop cap so missing hardware never hangs).
  - Send `0xA8` to `0x64` (enable auxiliary PS/2 port).
  - Read controller command byte (`0x20` -> `0x64`, read `0x60`), clear bit 5 (enable AUX clock)
    and keep bits 0–1 clear (polled mode, no IRQs), write back (`0x60` -> `0x64`, byte -> `0x60`).
  - Send `0xD4` -> `0x64` then `0xF6` -> `0x60` (Set Defaults), wait for `0xFA` ACK.
  - Send `0xD4` -> `0x64` then `0xF4` -> `0x60` (Enable Data Reporting), wait for `0xFA` ACK.
  - Return `true` only if `0xFA` ACK arrived; otherwise return `false` honestly and leave the
    keyboard working normally.

## Pure safe packet decoder (`metal/src/pointer.rs`, zero `unsafe`, host-tested)

Standard 3-byte PS/2 mouse packet:

| Byte | Bits | Meaning |
|---|---|---|
| `b0` | `7:6` | `Y_overflow`, `X_overflow` (if either set, discard packet cleanly) |
| `b0` | `5:4` | `Y_sign`, `X_sign` (9-bit two's-complement sign extension) |
| `b0` | `3` | Always `1` (sync bit — if `0`, drop byte and resync!) |
| `b0` | `2:0` | `Middle`, `Right`, `Left` button state |
| `b1` | `7:0` | `dx` magnitude (`+` right) |
| `b2` | `7:0` | `dy` magnitude (`+` up in PS/2 -> screen `y` subtracts `dy`) |

`Pointer::feed(byte)` returns `Option<PointerEvent>` when a complete valid 3-byte packet lands,
updating clamped `(x, y)` inside `(0..width, 0..height)` and reporting edge-triggered clicks
(`left_pressed`, `right_pressed`) alongside current button state.

## What can go wrong, and how it's said

| If… | Then the machine says… |
|---|---|
| No PS/2 AUX device answers `0xF4` with `0xFA` | `hands::mouse()` returns `false`; `Machine.pointer = false`; honesty strip omits `a pointer`; keyboard + all other hands keep running untouched |
| A stray or partial AUX byte arrives out of phase | Sync check `(b0 & 0x08) == 0` drops the stray byte cleanly until the next valid packet header |
| Overflow bits (`0xC0`) are set on a rapid move | Packet is discarded without corrupting `(x, y)` |
| Proxmox VM 108 has USB tablet enabled (`tablet: 1` default) | Proxmox VNC routes pointer events to the USB tablet instead of PS/2 AUX unless `tablet: 0` is set on VM 108 (tested explicitly in R2 before claiming live VNC clicks) |

## Proof, one step at a time

1. **R0 — Pure host tests (`cargo test`).** — **PASSED (12/12 host unit tests in 0.11 s, zero warnings).**
   - `r0_ps2_pointer_decoder_clamp_resync_overflow_and_strip` verifies positive/negative 9-bit
     `dx`/`dy` sign extension, PS/2 Y-axis flip, `800 × 600` clamping, stray non-sync resync,
     overflow discard, edge-triggered click detection, 12 × 18 cursor pixel painting, and
     `field::strip` confessing `a pointer` when present and omitting it when absent.
2. **R1 — Local QEMU proof (`metal/prove-r1.py`, VM 108 untouched).** — **PASSED (7/7 checks, zero new `unsafe` kinds, zero warnings, 292 KB ISO).**
   - Probed and enabled PS/2 AUX mouse on the shared `i8042` (`mouse: PS/2 AUX enabled`),
     confessing all 6 hands (`machine offers: pixels, keys, a pointer, a clock, a network, a disk`).
   - Drove real PS/2 packets via QEMU monitor `mouse_move` + `mouse_button`:
     1. Left-clicked `[F3 Shelf]` at `(750, 16)` -> opened disk shelf (`pointer-r1-shelf-click.png`).
     2. Left-clicked row 2 (`desk.trio`) at `(180, 163)` -> loaded composed workspace
        (`sunset.trio` left + `liveclock.trio` right, CRC32 verified).
     3. Left-clicked right clock pane at `(600, 300)` -> switched focus to right half without
        `Tab` (`pointer-r1-pane-click.png`), verified arrow cursor pixels at `(600, 300)`.
     4. Typed `/toss` via PS/2 keyboard right after mouse clicks -> `mother: tossed "desk"` with
        zero lost keystrokes and zero `i8042` stalls (`artifacts/metal/pointer-r1-serial.txt`).
3. **R2 — Live Proxmox VM 108 VNC pointer proof (`metal/prove-r2-vm108.py`).** — **PASSED (8/8 checks in 28 s, `tablet_toggled = False`, zero new `unsafe` kinds, zero warnings, 292 KB ISO, VM 108 stopped cleanly).**
   - Uploaded the 6-hand Mother LAN ISO (`local:iso/trio-metal-mother-lan.iso`) to VM 108 (`ide2`)
     and booted without altering VM 108's hardware config (`tablet` did not need toggling).
   - Verified `mouse: PS/2 AUX enabled` and all 6 hands on the honesty strip (`pixels, keys,
     a pointer, a clock, a network, a disk`).
   - Sent real RFB `PointerEvent` (type 5) clicks over Proxmox VNC:
     1. Left-clicked `[F3 Shelf]` at `(750, 16)` -> opened the 32 GB `ide0` shelf
        (`pointer-r2-vm108-shelf.png`).
     2. Left-clicked row 2 (`desk.trio`) at `(180, 163)` -> loaded `sailboat.trio` (left) +
        `clock.trio` (right) with CRC32 verification.
     3. Left-clicked right clock pane at `(600, 300)` -> switched focus to right half without
        `Tab` (`pointer-r2-vm108-pane.png`), verified arrow cursor pixels `(0,0,0)` / `(255,255,255)`.
     4. Typed `/toss` via Proxmox `sendkey` right after VNC mouse clicks -> `mother: tossed "desk"`
        with zero lost keys (`artifacts/metal/pointer-r2-vm108-serial.txt`).
   - Stopped VM 108 cleanly afterward (`status: stopped`).
