# The pixel hands: what a machine with no OS must do to paint a cat

Paper first, the clock way. No code is written until this list is agreed on.

## The field decides the list

`fields/cat.trio` already holds **16 of 16** on Windows (`Trio.exe --check fields/cat.trio`).
It's made only from four shape kinds on a 100 × 100 canvas:

| Kind | In the cat | What a bare painter must do |
|---|---|---|
| rounded tile | the ground | fill a rectangle, corners cut by a radius |
| wedge | ears, hollows, nose | fill a triangle (three edge tests per pixel) |
| disc | head, eyes, pupils | fill a circle (one distance test per pixel) |
| rounded bar | four whiskers | fill a capsule (distance to a segment) |

Colours: midnight, gray, pink, gold, black, white, all named in the same palette as
`substrate/PicturePainter`. **No bitmap, no PNG, no JPEG.** That's why pixels can come before
the image decoders that old Stage 4 assumed.

The one intention bare metal can't hold: *"kept as a picture when it settles … held in the
store"*. The machine has no disk, so there is no store. The honest strip is therefore
**15 of 16 held** and names the portrait: `not holdable here: the store (this machine offers no disk)`.
The cat is still painted. Only the keeping is refused.

## The display route

| Route | How | Runs on | Verdict |
|---|---|---|---|
| **VBE through the BIOS** | `wake.s` is still in 16-bit mode with the BIOS present, so it can call `int 10h` 4F00/4F01/4F02 before it leaves for 64-bit | SeaBIOS (VM 108, QEMU) **and** real PCs that start the BIOS way | **proposed** |
| Bochs DISPI ports `0x1CE/0x1CF` | ~10 port writes from 64-bit Rust | QEMU/Proxmox std VGA only | rejected: ties the cat to one emulated card |
| GPU driver / UEFI GOP | n/a | n/a | not needed; UEFI would also lose the BIOS |

## The hands

| Hand | What it does | The part it touches | How |
|---|---|---|---|
| **wake** (grows) | Chooses a pixel mode and fetches letters, *only when the image is stamped for pixels* | BIOS `int 10h` in 16-bit mode | `make-image.py` stamps one byte after the `MTAL` mark when the field stands on the canvas. If it's stamped, wake asks VBE 4F00 (controller info → `0x71100`), walks the mode list with 4F01 (mode info → `0x71000`) for **800 × 600 × 32**, then 1024 × 768 × 32, then 640 × 480 × 32, and sets it with 4F02 + bit 14 (linear framebuffer). It also asks `int 10h` AX=1130h BH=06h for the BIOS's own **8 × 16 font** and copies its 4096 bytes to `0x70000`. If it's not stamped, nothing changes and text mode stays, so the clock and the browser boot exactly as before. |
| **pixels** | Tells the field whether pixels are offered, and where | Mode info block at `0x71000` | Reads width, height, pitch, bits per pixel, and the framebuffer's physical address. It refuses honestly if there's no VBE 2.0, no 32-bpp mode, or a framebuffer above 4 GB (it would sit outside the identity map). On QEMU std VGA the framebuffer is at `0xFD00_0000`, already mapped in the uncached fourth gigabyte. |
| **paint** | Puts the picture on the screen | The **linear framebuffer** | Draws into a back buffer in `.bss` (800 × 600 × 4 = 1.9 MB, under the 12 MB limit), then copies it to the framebuffer once, row by row using the pitch. Slow uncached writes happen once per frame, not once per shape. |
| **raster** | Turns shapes into pixels | Nothing; pure `no_std` Rust | The four kinds above, canvas hundredths → pixels at **5 px per hundredth** (a 500 × 500 cat, centred). Shapes go back to front in field order, as `PicturePainter` does. Smooth edges from the start via exact integer 8 × 8 subpixel coverage on boundary pixels (no floats, no `unsafe`). |
| **letters** | Writes the strip without text mode | The font copied to `0x70000` | 8 × 16 glyphs blitted into the back buffer. The machine's own font: no font file of ours, nothing to license. |
| **read** | Parses the cat's shape clauses | Nothing; plain bytes | `field.rs` learns the picture words: tile/wedge/disc/bar, the named colours, coordinates, `spanning`, `with radius`. The same wording as `PictureWords`. Anything else (halo, wash, strength, travel) is **refused, never guessed**, and named in the strip. |
| **say & witness** | The honesty strip, on screen and out of the machine | Bottom 32 px rows + COM1 `0x3F8` | `cat: 15 of 16 intentions held · not holdable here: the store …` on screen and on serial. |
| **proof** | Shows the screen from outside | Local QEMU `screendump`, then Proxmox VNC | `prove-2b-vm108.py` already speaks the VNC websocket. The pixel proof grabs a frame and keeps it as an artifact. |

## The confession, in advance

New unsafe lines, all still in `metal/src/hands.rs` (plus `wake.s`):

- `int 10h` calls (4F00, 4F01, 4F02, 1130h), only in `wake.s`, only in 16-bit mode;
- reading the two answer blocks at `0x71000` / `0x71100` and the font at `0x70000`;
- writes into the linear framebuffer.

The raster, the letters, the shape reader and the scaling are ordinary, checkable code with
no hardware in them, and they can be **unit-tested on Windows** with `cargo test` on the host target.

## What it does **not** need

A GPU driver. A PCI scan for the display (VBE names the address). Interrupts. A PNG or JPEG
decoder. A disk. A font file. Double-buffer page flipping. Floating-point hardware (SSE/x87).

## What can go wrong, and how it's said

| If… | Then the strip says… |
|---|---|
| no VBE 2.0, or no 32-bpp mode in the list | wake leaves text mode on; strip in text: `the machine does not offer pixels` and every shape is unheld |
| framebuffer above 4 GB | `pixels offered beyond what this machine maps` (unheld, never written) |
| a shape uses halo / wash / strength / travel | that shape is unheld, named; the rest is painted |
| the field asks for the store | `not holdable here: the store (this machine offers no disk)` |

## Proof, one step at a time

1. **P0 — the confession as it stands (no new code).** Build today's image with
   `fields/cat.trio`. Expected: text mode, `0 of 16` held, every shape refused by name. Local QEMU, serial.
   **Result, 8 December 2026 (local QEMU, `metal/prove-p0.py`):** text mode, `cat: 0 of 16
   intentions held`, each shape refused with "no noun begins with …". Artifacts:
   `artifacts/metal/pixels-p0-serial.txt`, `pixels-p0-screen.png`. **Defect found:** the
   strip is held in a fixed 1024-byte `Text` (`main.rs`), so the confession stops after
   "whisker three". "Whisker four" is dropped silently, on both serial and screen. The fix
   goes with P1: the strip must end with "… and N more not named" when it runs out of room,
   never just stop.
2. **P1 — a pixel ground and the strip.** wake sets VBE + copies the font; kmain fills midnight
   and writes the strip in the ROM font. Proof: QEMU `screendump` PNG plus serial.
   **Result, 8 December 2026 (local QEMU, `metal/prove-p1.py`): 9 of 9 checks pass.** The cat
   image is stamped; wake's VBE walk found **800 × 600 × 32** with the framebuffer at
   `0xFD000000`; the strip is painted in the BIOS's 8 × 16 letters; the capture is 800 × 600.
   The confession now names all 16 (the `said` strip is 2 KB, and `field::strip` counts
   anything it can't fit: "... and N more not holdable, not named here"). The screen strip
   ends with "... (more than this screen holds)" when it's cut, in text and on pixels.
   The clock and browser images aren't stamped: both still capture as 720 × 400 text, and
   the clock holds 2 of 2. The ground is black, not midnight: the field's own ground is
   still unheld, so it isn't painted. Artifacts: `artifacts/metal/pixels-p1-*`.
   (A VBE framebuffer address is 32-bit, so the "above 4 GB" case can't arise on this route.)
3. **P2 — the raster, proved against Windows.** The four kinds in pure Rust, host-tested. The
   bare raster of the cat is compared **pixel for pixel** with `Trio.exe`'s `store\cat.png`
   at the same scale; the difference is reported as a number, not a feeling.
   **Result, 8 December 2026 (local QEMU + host tests, `metal/prove-p2.py`): 12 of 12 checks
   pass.** Seven host `cargo test` checks pass in 0.01 s (15/16 held, portrait/store refused
   for missing disk, 0/16 when no pixel canvas, halo/wash/strength/travel/above refused never
   guessed, exact left-right symmetry at 500 × 500, all 6 exact ink RGBs present, smooth AA
   shades). In local QEMU 800 × 600 × 32, `fields/cat.trio` holds **15 of 16** (refusing only
   `"the portrait"` because the machine offers no disk) and paints all 15 shapes into
   500 × 500 at (150, 24) with **0 / 250,000 pixels differing** from the host bare raster
   (177 distinct RGB shades). Compared pixel-for-pixel at 256 × 256 against Windows
   `store\cat.png` composited over black: **61,574 / 65,536 exact RGB match (93.95%)**,
   **56,312 / 56,312 flat interior pixels exact (0 differ)**, mean absolute diff
   **1.881 / 255** per channel, RMSE **11.228 / 255**, max channel diff **190 / 255** — every
   difference sits on the 1-pixel anti-aliased boundary (GDI+ `PixelOffsetMode.Default` shifts
   vector fills by +0.5 px relative to exact `[px, px + 1]` pixel centers). Clock (2 of 2) and
   browser remain 720 × 400 text mode, unchanged. Zero new `unsafe` lines. Artifacts:
   `artifacts/metal/pixels-p2-cat.png`, `pixels-p2-compare.png`, `pixels-p2-cat-serial.txt`.
4. **P3 — the cat on VM 108.** Upload the ISO, boot, capture over VNC, stop the VM after.
   The claim is only what the capture shows.
   **Result, 8 December 2026 (live Proxmox VM 108, `metal/prove-p3-vm108.py`): 7 of 7 checks
   pass.** Uploaded as `trio-metal-pixels-cat.iso` (214 KB) to `local` storage, attached to
   `ide2` (`boot: order=ide2`, with the new 32 GB `ide0` disk present). SeaBIOS switched on
   **800 × 600 × 32** at `0xFD000000`, held **15 of 16** (refusing only `"the portrait"` for
   no disk yet), and painted all 15 shapes into 500 × 500 at (150, 24). Captured live over
   Proxmox `vncproxy` / RFB 3.8: **0 / 250,000 pixels differ** from the bare raster and
   **0 / 480,000 pixels differ** across the full 800 × 600 frame vs local QEMU. VM 108 stopped
   cleanly after capture (`status: stopped`). Artifacts:
   `artifacts/metal/pixels-p3-vm108-cat.png`, `pixels-p3-vm108-serial.txt`.

Old Stage 3 (TLS) is untouched by this; pixels don't depend on it. This page reorders the
plan on purpose: pixels before TLS.
