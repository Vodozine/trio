# The sound hands — what Mother must do to play a WAV she holds herself

Status: **approved and locally proved 2026-12-08 (Windows proof + bare-metal AC'97 local QEMU bit-for-bit recording proof pass; VM 108 serial smoke also passed).**
Written 2026-12-08 and revised 2026-12-08 following the discipline of `METAL-HANDS.md`:
prove the field on Windows first, map each bare-metal hand to the exact hardware it touches,
define completion and failure upfront, set the proof's pass rule independently of the
candidate run, and confess every unsafe line before writing code.

This is harbour rule 9 made real: small codecs live **in** Mother, so she can sound with
no ship docked. Heavy codecs stay ships (`HARBOUR.md`).

---

## 1. The field decides the list — proved on Windows first

The shared field lives at `tests/metal/tone.trio`:

```
field: tone

there:   the image, inside Mother
that:    one short WAV, 48 kHz, 16-bit, stereo
result:  [tone] — the sound itself, held as bytes; nothing fetched

there:   sound out
that:    [tone], once, from its first sample to its last
result:  [heard] — the tone leaving the machine, and the count of samples that left
```

Of all the machine offers, this field uses **sound out — nothing more** (plus the COM1
witness on bare metal, named below). No pixels, no network, no disk.

### Shared fixture (`tests/metal/tone.wav`)

Generated deterministically by `tests/metal/make-tone.py` (pure Python stdlib, zero
external dependencies) so both the Windows substrate and bare-metal Mother hold the exact
same bytes:

- **Format**: canonical RIFF/WAVE, PCM (format 1), **48,000 Hz**, **16-bit signed LE**, **2 channels (stereo)**, `blockAlign = 4`, `byteRate = 192000`.
- **Length**: 1.000 s = **48,000 stereo frames** = **96,000 16-bit samples** = 192,000 PCM bytes (192,044 bytes total WAV).
- **SHA-256**: `7d5180e4e48b81debafac80ad37336ca4fdeb57eea57cc63798edb972c98bccf`.
- **Asymmetric stereo signal**:
  - Left channel: linear chirp rising **330 Hz → 880 Hz** (peak amplitude 18,000, cosine phase).
  - Right channel: linear chirp falling **990 Hz → 440 Hz** (peak amplitude 14,700, cosine phase).
  - 10 ms (480-frame) linear edge ramps starting and ending at 0.02 so boundary frames are strictly non-zero: `first = (360, 294)`, `last = (358, 294)`.
- **Why this shape**:
  1. Left and right differ at every frame, so L/R swaps, mono fold-downs, and channel duplication fail immediately.
  2. Every millisecond has a unique `(f_L, f_R)` pair, so dropped slices, duplicated buffers, interior gaps, and reordered descriptors fail immediately.
  3. Non-zero boundary frames guarantee exact-zero silence trimming never eats frame 0 or frame 47,999.
  4. 96,000 samples exceeds one AC'97 descriptor (max 65,534 samples), forcing multi-descriptor ring walking (`CIV: 0 → 1`).

### Windows proof (completed 2026-12-08)

Following the clock precedent (`METAL-HANDS.md`), `substrate/Metal.cs` and
`substrate/Substrate.cs` hold and play `tests/metal/tone.trio` on Windows before any
bare-metal Rust is written:

- **Grammar & honesty strip** (`tests/days/run.ps1` — **90 of 90 pass**):
  - `Trio.exe --check tests/metal/tone.trio` exits 0 and prints:
    `tone: 2 of 2 intentions held  ·  of all the machine offers, this field uses sound out — nothing more`
  - Negative fields (`tone-wrong-rate.trio`, `tone-mono.trio`, `tone-misplaced.trio`, `tone-missing.trio`) exit 2 with honest named reasons and cascade refusal to `[heard]`.
- **Strict WAV refusal & real `winmm` `waveOut` playback** (`tests/metal/run-tone-windows.ps1`):
  - Six bad WAV byte fixtures (`44100 Hz`, `mono`, `8-bit`, `IEEE float`, truncated `data`, missing file) are all refused by name (never converted) and cascade `[heard]` to unheld.
  - `Trio.exe --play tests/metal/tone.trio` submits the validated PCM payload to Windows `winmm.dll` `waveOut` (polling `WHDR_DONE` with a bounded deadline and checking `waveOutGetPosition`), exiting 0 with `consumed: 96000 samples of 96000` in ~1.02 s.
- **Independent recording verifier self-test** (`tests/metal/verify-tone.py --self-test`):
  - **12 of 12 pass** at `tol = 0` (2 positive controls + 10 negative controls).

---

## 2. The target machine

The same plain BIOS PC as every Mother stage, with one PCI audio controller added: an
**Intel 82801AA AC'97** (`PCI 8086:2415`). QEMU 11.1 on this PC offers it (`-device AC97`);
so does Proxmox.

| Card | Plays real PCM | Size of the hands | Verdict |
|---|---|---|---|
| PC speaker (port `0x61`) | no — square-wave beeps only | tiny | cannot play a WAV |
| **AC'97 (`8086:2415`)** | yes | two I/O BARs, one 32-entry BDL ring | **chosen** |
| Intel HD Audio | yes | codec discovery, CORB/RIRB rings, widget graphs | far bigger; later, if ever |

---

## 3. The bare-metal hands

| Hand | What it does | Hardware touched | Contract |
|---|---|---|---|
| **find & validate** | Locates `8086:2415` and checks its I/O BARs | PCI config space (`pci_read` / `pci_write` in `hands.rs`) | Read BAR0 (**NAMBAR**, mixer) and BAR1 (**NABMBAR**, bus master). Require both to be **I/O space** (`(bar & 1) == 1`) with non-zero base ports (`port = bar & 0xFFFC != 0`) and valid register span (`port <= 0xFFC0`). Enable PCI Command `I/O Space` (bit 0) and `Bus Master` (bit 2), preserving other bits. |
| **wake & reset** | Takes codec out of cold reset and resets the PCM-Out channel | `NABMBAR + 0x2C` (`GLOB_CNT`), `0x30` (`GLOB_STA`), `0x1B` (`PO_CR`), `0x16` (`PO_SR`) | 1. Write `GLOB_CNT = 0x02` (cold reset, IRQs off), poll `GLOB_STA` bit 8 (`PCR`) with a bounded deadline.<br>2. **Explicit QEMU caveat**: QEMU reports `PCR = 1` immediately even without performing a reset, so `PCR = 1` does not prove a clean channel state.<br>3. Write `PO_CR = 0x02` (`RR`, reset PCM-Out channel registers, `RPBM = 0`, IRQs off) and poll `PO_CR` boundedly until `RR` self-clears (`(PO_CR & 0x02) == 0`).<br>4. Clear stale W1C status bits by writing `PO_SR = 0x1C` (`FIFOE \| BCIS \| LVBCI`). |
| **open the volume** | Resets mixer and unmutes Master and PCM-Out | `NAMBAR + 0x00` (reset), `0x02` (Master), `0x18` (PCM-Out) | Write `0x0000` to `0x00`, then `0x0000` (0 dB, unmuted) to `0x02` and `0x18`. Read both back and require bit 15 (mute) == 0. |
| **read the WAV** | Strictly validates the embedded WAV bytes | None (plain bytes in Mother's image) | RIFF / WAVE, `fmt ` PCM (format 1), 2 channels, 48,000 Hz, 16-bit, `blockAlign == 4`, `byteRate == 192000`, `data` non-empty and divisible by 4. Anything else is **refused by name, never converted**. |
| **lay the ring** | Validates DMA ranges and fills the BDL | Static Mother-owned BDL + PCM buffer; `NABMBAR + 0x10` (`PO_BDBAR`) | Verify BDL base is 8-byte aligned, PCM DMA base is **4-byte aligned** (AC'97 masks buffer address bits `[1:0]`), both BDL and PCM end are `< 0x1_0000_0000` (32-bit identity-mapped physical addresses in `wake.s`), entry count is `1..=32`, and every entry's 16-bit sample count is non-zero, even (whole stereo frames), and `<= 65534`. For the 96,000-sample fixture, lay **2 entries of 48,000 samples each** (`LVI = 1`, `flags = 0`) so descriptor advancement (`CIV: 0 → 1`) is exercised. Write BDL physical address to `PO_BDBAR`. |
| **play** | Starts bus-master DMA | `NABMBAR + 0x15` (`PO_LVI`), `0x1B` (`PO_CR`) | Write `PO_LVI = entry_count - 1`, then write `PO_CR = 0x01` (`RPBM = 1`, no IRQ enables). |
| **poll to completion or abort** | Watches controller progress until done or failed | `NABMBAR + 0x14` (`PO_CIV`), `0x16` (`PO_SR`), `0x18` (`PO_PICB`) | Polling loop with explicit progress and total deadlines (Section 4). On any failure, stop DMA (`PO_CR = 0x00`) and reset the channel (`PO_CR = 0x02`, wait for clear) before returning. |
| **say** | Writes the honesty strip | Mother's strip | `2 of 2 intentions held · of all the machine offers, this field uses sound out — nothing more`, or the exact failure reason below. |

One hand the field does not use, named so it is not hidden:

| Hand | What it does | Hardware touched | Output |
|---|---|---|---|
| **witness** | Sends the strip and controller consumption count as text | COM1 (`0x3F8`), as always | The honesty strip plus `consumed: <n> samples of <m>` — reporting what the **AC'97 controller consumed** from DMA memory, never claiming a listener heard it. |

---

## 4. DMA completion and failure contract

### Exact completion rule

`PO_SR` `DCH` (bit 0, DMA Controller Halted) alone is **not** success: `DCH` is also set
after reset, manual stop, or error. Playback is complete — and `[heard]` is held — **if and
only if all five conditions hold simultaneously**:

1. `PO_SR & 0x01 != 0` (`DCH` — controller halted)
2. `PO_SR & 0x02 != 0` (`CELV` — current index equals last valid)
3. `PO_CIV == LVI` (controller reached the final descriptor)
4. `PO_PICB == 0` (zero 16-bit samples remaining in the final descriptor)
5. `PO_SR & 0x10 == 0` (`FIFOE == 0` — no FIFO underrun/error)

When all five hold, the consumed count equals `m` (the sum of all descriptor lengths,
96,000 for `tests/metal/tone.wav`).

### Progress and total deadlines

Every poll iteration reads `(civ, picb, sr)`:

- **Immediate error abort**: if `sr & 0x10 != 0` (`FIFOE`), abort immediately.
- **Progress tracking**: progress occurs only when `civ > prev_civ` or (`civ == prev_civ && picb < prev_picb`).
- **Stall deadline**: if no progress is observed for **500 ms** (measured by hardware clock/PIT/TSC budget, not an uncalibrated spin), abort as stalled.
- **Total deadline**: if playback has not completed within **expected duration + 3,000 ms** (4,000 ms for the 1.0 s fixture), abort as timed out.
- **DMA teardown on abort**: write `PO_CR = 0x00` (clear `RPBM`), then `PO_CR = 0x02` (`RR`, bounded wait for clear) so the controller cannot keep reading memory after failure.
- **Honest partial count**: on early halt, FIFO error, or timeout, compute `consumed` as the sum of lengths of descriptors `< civ` plus `(desc[civ].len - picb)` clamped to `0..=desc[civ].len`. Never round up `consumed` to `m`.

### Failure taxonomy

| Condition | Honesty strip reason | Serial witness |
|---|---|---|
| No `8086:2415` on PCI bus | `the machine does not offer sound out` (`[heard]` not held) | `consumed: 0 samples of <m>` |
| BAR0 or BAR1 missing, zero, MMIO, or out of I/O range | `sound out BARs invalid` (`[heard]` not held) | `consumed: 0 samples of <m>` |
| `GLOB_STA` `PCR` never becomes ready within deadline | `sound out codec did not wake` (`[heard]` not held) | `consumed: 0 samples of <m>` |
| `PO_CR` `RR` channel reset bit never self-clears | `sound out channel reset stuck` (`[heard]` not held) | `consumed: 0 samples of <m>` |
| Mixer Master or PCM-Out mute bit stays 1 after write | `sound out mixer stayed muted` (`[heard]` not held) | `consumed: 0 samples of <m>` |
| Embedded WAV is not 48 kHz / 16-bit / stereo PCM or is truncated/empty | `[tone] not held: <exact reason> — never converted` (cascades `[heard]`) | `consumed: 0 samples of 0` |
| BDL unaligned, `> 32` entries, odd/zero/oversized sample count, or DMA address `>= 4 GiB` | `sound out DMA layout invalid` (`[heard]` not held) | `consumed: 0 samples of <m>` |
| `PO_SR` `FIFOE` (bit 4) set during playback | `[heard] not held: sound out FIFO error after <n> of <m> samples` | `consumed: <n> samples of <m>` |
| No `(PO_CIV, PO_PICB)` progress for 500 ms or total deadline exceeded | `[heard] not held: sound out stalled after <n> of <m> samples` | `consumed: <n> samples of <m>` |
| `DCH` set with `CELV == 0`, `PO_CIV != LVI`, or `PO_PICB > 0` | `[heard] not held: sound out halted early at <n> of <m> samples` | `consumed: <n> samples of <m>` |

---

## 5. The confession, in advance

The only unsafe lines in the bare-metal driver:

- PCI configuration reads and one command-register write (`hands.rs`, same as e1000);
- `in` / `out` on the validated NAMBAR (mixer) and NABMBAR (bus master) I/O port ranges;
- handing the physical addresses of two static, Mother-owned buffers (the 32-entry BDL and the embedded PCM slice, both verified `< 4 GiB` and aligned) to the AC'97 bus master for DMA.

Everything else (WAV validation, BDL planning, completion predicate, consumed-sample accounting) is pure, checkable code with unit tests.

### What it does **not** need

Interrupts. Variable sample rates (48 kHz is AC'97's native rate). Mixing multiple streams.
Microphone recording. Compressed codecs (MP3/Opus/AAC — those are Harbour ships). Intel HD
Audio. A heap.

---

## 6. The proof — independent recording pass rule

Proxmox's VNC console carries no audio, so nobody can hear VM 108. The proof is a local
QEMU WAV recording judged by a rule fixed **before** any bare-metal driver exists.

### Local QEMU capture (verified on QEMU 11.1.0, 2026-12-08)

`metal/prove-sound.py` captures the guest AC'97 stream with:

```
qemu-system-x86_64 -cpu max -cdrom trio-metal.iso -m 512 -display none \
  -audiodev none,id=a0,out.fixed-settings=on,out.frequency=48000,out.channels=2,out.format=s16,out.mixing-engine=on \
  -device AC97,id=snd0,audiodev=a0 \
  -serial file:sound-serial.txt -qmp tcp:127.0.0.1:<port>,server,nowait -S
```

Before resuming the CPU (`cont`), QMP arms `wavcapture heard.wav a0 48000 16 2`, then after
`consumed:` appears on COM1 sends `stopcapture 0` and `quit`. Why: QEMU 11.1's `-audiodev wav`
on Windows writes all 192,000 exact PCM bytes with `out.mixing-engine=off` but leaves the RIFF
and `data` header size fields zeroed on exit; `wavcapture` + `stopcapture` writes a standard
finalized 192,044-byte RIFF/WAVE header (`riff_sz = 192036`, `data_sz = 192000`) directly from
QEMU so `tests/metal/verify-tone.py` validates the recording untouched with zero workarounds.

### Pass rule (candidate-independent, enforced by `tests/metal/verify-tone.py`)

1. **Strict header**: `heard.wav` must be 48,000 Hz, 16-bit, 2-channel PCM (format 1).
2. **Outer silence trimming only**: leading and trailing frames with `max(|L|, |R|) <= tol` are allowed outside the tone and trimmed to find `[start, end]`.
3. **Exact active span length**: `end - start + 1` must equal **exactly 48,000 frames** (96,000 samples). Any truncation, dropped slice, duplicated descriptor, or interior silence gap fails immediately.
4. **Per-channel sample check**: for every frame `i` in `0..47999`, both `|rec_L[start+i] - src_L[i]| <= tol` and `|rec_R[start+i] - src_R[i]| <= tol` must hold independently.
5. **Default tolerance is `tol = 0` (exact bit-for-bit PCM match).** The candidate driver's first run **never** sets its own passing tolerance.
6. **Calibration protocol (only if QEMU's mixer introduces deterministic rounding)**: if `tol = 0` fails solely due to QEMU's AC'97/mixeng attenuation or rounding, establish the rounding bound on a **separate known-good reference run** (distinct from the candidate driver under test), record that fixed integer bound in this document *before* re-judging the candidate, and re-run `tests/metal/verify-tone.py --self-test --tolerance <tol>` to prove every damaged negative control still fails at that bound.
7. **Witness agreement**: COM1 must report `2 of 2 intentions held`, `of all the machine offers, this field uses sound out — nothing more`, and `consumed: 96000 samples of 96000`.

### Negative controls (already verified at `tol = 0`)

`tests/metal/verify-tone.py --self-test` verifies all 12 controls pass before any Rust exists:
- **Must pass**: exact copy; tone surrounded by 250 ms leading + 300 ms trailing zero silence.
- **Must fail**: L/R channel swap; mono fold-down `(L+R)//2`; left duplicated onto both channels; 64-frame dropped slice; 64-frame duplicated slice; 32-frame interior silence gap; 100-frame truncated tail; single-sample spike (`tol + 1`); wrong 44.1 kHz WAV header; all-silence recording.

### VM 108 — smoke run only

Once the local QEMU recording proof passes, VM 108 gets `-device AC97` for a **smoke run
only**: the strip and serial witness must report held and `consumed: 96000 samples of 96000`.
That confirms the hands work on Proxmox's QEMU too; it is **not** a listening or audio
fidelity proof and will never be called one.

---

## 7. Implementation and local proof results (2026-12-08)

- **Pure no_std module**: `metal/src/sound.rs` (zero `unsafe`; WAV parser, I/O BAR validator, 4-byte-aligned PCM / 8-byte-aligned BDL planner, exact 5-condition completion predicate, monotonic progress check, honest partial consumed counter).
- **Field grammar**: `metal/src/field.rs` (`Machine.sound`, `Noun::Tone`, `Noun::Heard`, material reference cascade, `sound out — nothing more` strip).
- **Hardware driver**: `metal/src/hands.rs` (`SoundOut`, `sound()`, `SoundOut::play()`; all hardware `unsafe` stays confined to `hands.rs`) + `metal/src/main.rs` (8-byte-aligned embedded `TONE_WAV`, COM1 `consumed:` witness) + `metal/build.rs`.
- **Host unit tests**: `cargo test --lib --target x86_64-pc-windows-msvc` — **23 of 23 pass** on the isolated Harbour/tone branch (including 3 new `sound_tests`; unrelated days tests excluded).
- **Local QEMU bare-metal proof** (`python metal/prove-sound.py`) — **6 of 6 pass**:
  - Positive (`-device AC97`): `2 of 2 intentions held · of all the machine offers, this field uses sound out — nothing more`, `consumed: 96000 samples of 96000`, `ac97: sr=0x0007 civ=1 lvi=1 picb=0 elapsed=999ms`.
  - Recording verifier (`tests/metal/verify-tone.py --tolerance 0` on `artifacts/metal/heard.wav`): `PASS: 48000 frames (96000 samples) matched at offset 0 (lead_silence=0, trail_silence=0, max_err_L=0, max_err_R=0, tol=0)` — exact bit-for-bit match, zero calibration needed.
  - Negative (no AC'97 card): `1 of 2 intentions held`, `the machine does not offer sound out`, `consumed: 0 samples of 96000`.
  - Negative (44.1 kHz WAV embedded): `0 of 2 intentions held`, `never converted`, `[tone] is not held`, `consumed: 0 samples of 0`.

VM 108 smoke subsequently passed 4 of 4 checks: 2 of 2 intentions held, 96000 of 96000 samples consumed, sr=0x0007, civ=1, lvi=1, picb=0, elapsed=988ms. This is a serial/controller witness, not a listening or fidelity proof. The stage3 browser CD was restored afterward; AC97 remains attached and VM 108 is stopped.
