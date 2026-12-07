# The bare hands — what a machine with no OS must do for the clock and the timer

The field decided the list. On Windows, `tests/metal/clock-and-timer.trio` holds 2 of 2,
and the strip says:

> of all the machine offers, this field uses **pixels and a clock — nothing more**

So a bare machine needs hands for exactly that, plus waking up, reading the words, and
saying what it did. Nothing else. This page maps each hand to the part of a PC it touches,
before any code or language is chosen.

## The target machine

A plain PC that starts the old way (BIOS, which Proxmox gives a VM by default as SeaBIOS).
That choice matters: a BIOS start leaves the screen in **text mode**, which already has
letters. A newer UEFI start does not, and would need a font of our own from the first day.

## The hands

| Hand | What it does | The part it touches | How |
|---|---|---|---|
| **wake** | The machine starts and hands control to us | The firmware (BIOS) and a loader | A small loader puts our image in memory and jumps into it. Nothing runs before or beside us. |
| **tick — the time of day** | Reads hours, minutes, seconds | The **real-time clock chip** (battery-backed) | Two I/O ports: `0x70` chooses a register, `0x71` reads it. Seconds, minutes, hours are registers 0, 2, 4. Read twice and compare, because the chip may be mid-update. |
| **tick — seconds awake** | Counts seconds since wake | The same clock chip | Watch its seconds register change and count each change. No interrupts, no timer chip, no calibration: the clock that tells the time also counts the timer. |
| **paint** | Puts characters on the screen | **Text memory** at address `0xB8000` | 80 × 25 cells, two bytes each: the character and its colour. Writing there *is* the screen. Large digits are built from block characters, 3 × 5 cells each: a font of 11 glyphs (0–9 and `:`), written as data. |
| **read** | Finds the triads in the `.trio` text | Nothing; it's plain bytes | The field is built into the image, so there's no disk. A small reader splits `there:` / `that:` / `result:` and matches the same two noun heads and the `pixels` place as `substrate/Metal.cs`. Anything else is refused, never guessed. |
| **say** | Writes the honesty strip | Text memory, the bottom row | `2 of 2 intentions held · of all the machine offers, this field uses pixels and a clock — nothing more`, or why not. |

One more hand that the *field* does not use, named so it is not hidden:

| **witness** | Sends the same strip out as plain text, for tests | The **serial port**, COM1 at `0x3F8` | So the result can be read from outside the VM (Proxmox shows the serial console). It is for us, not for the field, and the strip will say so. |

## The confession, in advance

The few lines that touch hardware directly are the only unsafe ones:

- `in` / `out` on ports `0x70`, `0x71` (the clock) and `0x3F8` (the witness);
- writes into `0xB8000` (the screen).

That's all of them. Everything else (the reader, the font, the counting) is ordinary,
checkable code with no hardware in it.

## What it does **not** need

Interrupts. A timer chip. Memory management (all buffers are fixed and small). Keyboard,
mouse, disk, network, sound. Threads. An operating system.

## What can go wrong, and how it's said

| If… | Then the strip says… |
|---|---|
| the clock chip doesn't answer sensibly (e.g. hours 99) | `the machine does not offer a clock` and `[face]`, `[timer]` are not held |
| the field asks for anything other than the two nouns on pixels | that intention is not held, with the reason |
| the seconds register stops changing | the timer stops; it never invents seconds |

## Where it runs

1. **QEMU** — not installed on this PC; Proxmox already *is* QEMU, so the first runs can go
   straight to a new VM there, reading the result off its serial console. **That VM does
   not exist yet.** Proposed: `trio-metal`, the next free ID (108 at last look), 1 CPU,
   256 MB, no disk, network unplugged. It is created only when asked. QEMU for Windows can be added later for quicker tries.
2. **A real PC** — the same image on a USB stick, on any machine that can still start the BIOS way.

## Size

Roughly: wake a few dozen lines, tick ~40, paint ~30, font ~60 (it's data), read ~100,
say ~20, witness ~20. A few hundred lines in all. The language for them is chosen next,
now that the list is fixed.
