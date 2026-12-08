# The store hands: what a machine with no OS must do to keep a cat on disk

Paper first, the clock and pixels way. No bare-metal disk code is written until this map is
agreed on.

## Why now

`fields/cat.trio` already holds **15 of 16** on both local QEMU (P2, 12/12) and live Proxmox
VM 108 (P3, 7/7, 0/480,000 pixels diff). The one unheld intention is:

```
there:   the canvas
that:    a square, one hundred to a side, kept as a picture when it settles
result:  the portrait — a cat, held in the store
```

VM 108 now has a 32 GB hard disk attached on **`ide0`** (`storage3tb_no4:108/vm-108-disk-0.qcow2`,
primary IDE master), alongside the CD-ROM on `ide2` (`boot: order=ide2`). With a disk hand
and a bare store, `fields/cat.trio` can hold **16 of 16** — actually writing a real `cat.png`
to disk and verifying it survives reboot.

## The disk route

| Route | How | Runs on | Verdict |
|---|---|---|---|
| **ATA PIO on primary master (`ide0`)** | Legacy I/O ports `0x1F0..0x1F7` and `0x3F6`: `IDENTIFY` (`0xEC`), `READ SECTORS EXT` (`0x24`), `WRITE SECTORS EXT` (`0x34`), `FLUSH CACHE EXT` (`0xEA`) | QEMU `-drive if=ide,index=0`, Proxmox VM 108 `ide0`, and legacy-BIOS PCs | **proposed** |
| ATA DMA / Bus Master IDE | PCI scan + PRDT descriptor tables + IRQ 14 | Same, with more moving parts | rejected: 192 KB takes ~2 ms in PIO; DMA adds complexity for no gain |
| VirtIO-blk / AHCI / NVMe | PCI/MMIO queue drivers | Modern virtual/physical disks | deferred: VM 108's disk is on `ide0` |

## The hands

| Hand | What it does | The part it touches | How |
|---|---|---|---|
| **disk probe** | Finds out if an ATA hard disk is really on `ide0` | Ports `0x1F0..0x1F7`, `0x3F6` | Checks floating bus (`0x1F7 == 0xFF` → no disk). Selects primary master (`0xA0`), runs `IDENTIFY` (`0xEC`) with bounded polling. Rejects `LBA_MID`/`LBA_HI` non-zero (ATAPI CD-ROM / SATA) so it never touches a non-ATA device. Reads model string and LBA48/LBA28 sector count. Only probed when the field asks for the store, so clock and browser boots stay untouched. |
| **disk I/O** | Reads, writes, and flushes 512-byte sectors | Ports `0x1F0..0x1F7`, `0x3F6` | `read_sector(lba, &mut [u8; 512])`, `write_sector(lba, &[u8; 512])`, and `flush()` using 16-bit PIO (`inw`/`outw` on `0x1F0`) and LBA48 (falling back to LBA28 if needed). Bounded timeouts on every wait loop — never hangs if a drive stalls. |
| **foreign-disk guard** | Refuses to wipe a disk that is not ours | Reads LBA 0 (and LBA 1) before any write | Only accepts a disk whose LBA 0 is either **all zeros** (blank new disk) or already begins with `TRIOSTOR` with a valid superblock CRC32. If LBA 0 has an MBR (`0x55AA`), GPT (`EFI PART`), or any other foreign bytes, **no write ever happens** and the strip confesses honestly. |
| **store** | Keeps named files on raw sectors | Pure `no_std` Rust (`metal/src/store.rs`) | Fixed 512-byte superblock at LBA 0 (`TRIOSTOR`, version 1, entry count, next free LBA, generation, CRC32) + 8-sector directory at LBAs 1..9 (64 fixed 64-byte entries: 32-byte UTF-8 name, start LBA, exact byte length, payload CRC32, flags) + sector-aligned payloads starting at LBA 16. Two-step commit: write all payload sectors and flush cache first, then write directory + superblock and flush cache, then read back and verify the payload CRC32 before claiming kept. |
| **png** | Turns a 256 × 256 RGB picture into a real PNG | Pure `no_std` Rust (`metal/src/png.rs`) | Standard RFC 2083 PNG (8-byte signature, `IHDR` 256×256 8-bit RGB, `IDAT` containing a valid zlib stream of uncompressed DEFLATE stored blocks + Adler-32, `IEND`, standard CRC32 on every chunk). Exact size: **196,947 bytes (385 sectors, 192.5 KB)**. Streams through a 512-byte sector staging buffer directly into the store — **zero extra `.bss` needed** (reuses the back buffer to render 256×256 before painting the 800×600 screen). |
| **say & witness** | Confesses what was kept or why keeping was refused | Bottom strip + COM1 `0x3F8` | On success: `16 of 16 intentions held · of all the machine offers, this field uses pixels and a disk — nothing more` plus serial witness naming disk model, size, entry name, byte length, LBA, and verified CRC32. |

## The confession, in advance

New `unsafe` lines, all confined to `metal/src/hands.rs`:

- `inw` / `outw` (16-bit port I/O helpers alongside the existing `inb` / `outb`) and ATA PIO port accesses on `0x1F0..0x1F7` and `0x3F6`.

Zero new `unsafe` anywhere else. `png.rs` (PNG encoder, CRC32, Adler-32), `store.rs` (superblock,
directory, foreign-disk guard, read-back verification), and the `field.rs` store checks are
ordinary `no_std` Rust with no hardware in them, unit-tested on Windows with `cargo test`.

## Memory budget

- Current `.bss` cap in `link.ld`: 11 MB (`0x100000..0xC00000`).
- Current `BACK` buffer: `1024 × 768 × 4 = 3.0 MB`.
- Keeping a 256 × 256 picture reuses `BACK` before the 800 × 600 screen is painted, and
  streams PNG bytes through a 512-byte stack buffer directly to sectors. **Net new `.bss`: 0 bytes.**

## What it does **not** need

A filesystem driver (FAT32/ext4/NTFS). A partition table. A zlib compression library. A heap.
DMA or interrupts. PCI enumeration for the disk.

## What can go wrong, and how it's said

| If… | Then the strip says… |
|---|---|
| no disk on `ide0` (floating bus or `IDENTIFY` absent/ATAPI) | `15 of 16 intentions held · not holdable by this substrate: “the portrait” (the store: the machine does not offer a disk)` |
| `ide0` holds foreign data (MBR, GPT, or non-zero non-`TRIOSTOR` LBA 0) | `15 of 16 intentions held · not holdable by this substrate: “the portrait” (the store: disk holds foreign data — refused to overwrite)` |
| disk write, cache flush, or read-back CRC32 fails | `15 of 16 intentions held · not holdable by this substrate: “the portrait” (the store: disk write could not be verified)` |
| `ide0` is blank or `TRIOSTOR`, write + flush + read-back CRC32 succeed | `16 of 16 intentions held · of all the machine offers, this field uses pixels and a disk — nothing more` (cat painted on screen; serial reports disk model, LBA, byte count, and verified CRC32) |

## Proof, one step at a time

1. **S0 — Pure PNG + Store on Windows (no bare-metal disk code yet).**
   Write `png.rs` and `store.rs`; host-test with `cargo test` against an in-memory block device:
   - Encoded `cat.png` (196,947 bytes) decodes cleanly in Pillow and matches our 256 × 256 bare
     cat raster **0 / 65,536 pixels diff**.
   - Blank disk initializes `TRIOSTOR`, stores `cat.png`, reads back and verifies CRC32, and
     survives a simulated second boot.
   - Foreign MBR/non-zero disk is refused with zero bytes modified.
   **Result, 8 December 2026 (`cargo test --lib --target x86_64-pc-windows-msvc`): 8 of 8 host
   tests pass in 0.07 s.** `store-s0-cat.png` (196,947 bytes) passes `Pillow.verify()` and
   matches `pixels-p2-bare-256.ppm` **0 / 65,536 pixels diff**.
2. **S1 — ATA PIO disk hand on local QEMU (two-boot persistence proof).**
   Add the ATA PIO hand in `hands.rs` and wire `main.rs`, then prove five cases in `prove-s1.py`:
   - Cat with **no disk** → `15 of 16` held, honest no-disk refusal (P2 behavior preserved).
   - Cat with a **foreign MBR disk** → `15 of 16` held, honest foreign-data refusal, MBR bytes
     untouched on disk after shutdown.
   - Cat with a **blank 4 MB raw disk (Boot 1)** → `16 of 16` held, `TRIOSTOR` written and
     verified, 800 × 600 cat painted.
   - **Host extraction**: Python reads `TRIOSTOR` straight out of the raw QEMU disk file,
     extracts `cat.png`, opens it with Pillow, and verifies **0 / 65,536 pixels diff** against
     the bare 256 × 256 cat.
   - Cat with the **same disk (Boot 2)** → recognizes existing `TRIOSTOR` and `cat.png` from
     Boot 1, holds `16 of 16`.
   - Clock and browser still boot in 720 × 400 text mode, unchanged.
   **Result, 8 December 2026 (local QEMU, `metal/prove-s1.py`): 17 of 17 checks pass.**
   - No disk: `15 of 16` held, honest no-disk refusal, 800 × 600 cat painted.
   - Foreign MBR disk: `15 of 16` held, refused (`disk holds foreign data`), disk SHA-256
     identical before and after boot (0 bytes modified).
   - Blank 4 MB `ide0` (Boot 1): identified `QEMU HARDDISK (8192 sectors, 4 MiB, LBA48)`,
     initialized `TRIOSTOR`, wrote & verified `cat.png` (196,947 bytes at LBA 16, CRC32
     `0xDC9E2087`, gen 1), held **`16 of 16 intentions held`**, painted 500 × 500 cat at
     (150, 32) with **0 / 250,000 pixels diff**.
   - Host extraction from raw QEMU disk: valid `TRIOSTOR` superblock + directory, extracted
     `cat.png` verified by Pillow with **0 / 65,536 pixels diff** vs bare 256 × 256 cat.
   - Same disk (Boot 2): found `TRIOSTOR gen 1 (1 entries)`, verified existing `cat.png`
     on boot (`CRC32 0xDC9E2087, verified`), reused LBA 16 for gen 2, held **`16 of 16`**.
   - Clock (2 of 2) and browser still boot in 720 × 400 text mode without touching disk ports.
   Artifacts: `artifacts/metal/store-s1-cat-16of16.png`, `store-s1-extracted-cat.png`,
   `store-s1-boot1-serial.txt`, `store-s1-boot2-serial.txt`.
3. **S2 — Live VM 108, 16 of 16 on the real 32 GB `ide0` disk.**
   Upload the ISO, boot VM 108 twice (Boot 1 formats blank `ide0` and writes `cat.png`; Boot 2
   confirms `TRIOSTOR` + `cat.png` survived reboot with valid CRC32), capture the `16 of 16`
   screen over VNC, and stop VM 108 cleanly after.
   **Result, 8 December 2026 (live Proxmox VM 108, `metal/prove-s2-vm108.py`): 9 of 9 checks
   pass.** Uploaded as `trio-metal-store-cat.iso` (228 KB) to `local` storage on `ide2`.
   - Boot 1: identified `QEMU HARDDISK (67108864 sectors, 32768 MiB, LBA48)` on `ide0`,
     detected blank LBA 0, initialized `TRIOSTOR`, wrote and CRC32-verified `cat.png`
     (196,947 bytes at LBA 16, CRC32 `0xDC9E2087`, gen 1), held **`16 of 16 intentions held`**,
     and stopped VM 108 completely.
   - Boot 2 (cold start from stopped): found existing `TRIOSTOR` and verified existing
     `cat.png` (`196947 bytes at LBA 16, CRC32 0xDC9E2087, verified`) on the 32 GB disk,
     reused LBA 16 cleanly, held **`16 of 16 intentions held`**, and captured live over
     Proxmox `vncproxy` / RFB 3.8: **0 / 250,000 pixels differ** on the 500 × 500 cat and
     **0 / 480,000 pixels differ** across the full 800 × 600 frame vs local QEMU.
   - VM 108 stopped cleanly afterward (`status: stopped`).
   Artifacts: `artifacts/metal/store-s2-vm108-cat-16of16.png`, `store-s2-vm108-boot1-serial.txt`,
   `store-s2-vm108-boot2-serial.txt`.
