# The bare hands — what a machine with no OS must do for the browser

The field decided the list. On Windows, `fields/browser.trio` holds 6 of 6 local intentions
and witnesses 1 outside (`the remote`), using:

- `[trail]` — back, forward, and reload above the page
- `[address]` — an address bar open to the hand, starting at `https://example.com`
- `[crossing]` — an HTTP crossing at the border carrying back status, final address, content type, and document
- `the remote` — outside, witnessed from our side of the border, never held
- `[page]` — the document laid out as headings, paragraphs, lists, and links, scrollable
- `[follow]` — each link inside `[page]` open to the hand, changing `[address]`
- `[confession]` — an honest report of `[crossing]` and every page feature this substrate cannot yet hold

So a bare machine needs hands for **screen**, **keys**, **a network**, and **a clock** (for
timeouts), plus waking up, reading the words, and saying what it did. Nothing else. This
page maps each hand to the exact part of a PC it touches, before any bare-metal code is
written — following the same discipline as `docs/METAL-HANDS.md`.

## The target machine

The existing Proxmox VM 108 (`trio-metal`, SeaBIOS, 2 vCPUs, 8128 MiB RAM (~8 GB), diskless
El Torito ISO, serial witness on COM1). Note: `wake.s` runs on the bootstrap processor (BSP)
alone, and 8 GB of RAM gives generous headroom for static `smoltcp` packet rings, TLS 1.3
record buffers, HTML/flow arenas, and any future Stage 4 framebuffer without dynamic paging.

- **Display (Stages 0–3)**: SeaBIOS **80 × 25 colour text mode** at `0xB8000` — the exact
  same screen the clock already uses. Letters already exist on day one; no font engine or
  graphics driver is needed to prove bare-metal web browsing. (A pixel framebuffer for
  images is explicitly deferred to optional Stage 4.)
- **Network hardware (Stages 2–3)**: One PCI Intel **e1000** (`82540EM`, vendor `0x8086`,
  device `0x100E`) attached to VM 108 on the LAN bridge (`link_down=0`). `e1000` is the
  simplest, cleanest polled PCI NIC QEMU and Proxmox offer — fixed TX/RX descriptor rings,
  zero virtqueue indirection, zero interrupts required.

## The hands

| Hand | What it does | The part it touches | How |
|---|---|---|---|
| **wake** | Starts the PC, maps RAM + MMIO, enters 64-bit mode | Firmware (SeaBIOS) and `metal/src/wake.s` | Already built. Grow the identity page tables from **1 GB to 4 GB** (4 page directories instead of 1, ~15 lines) so PCI MMIO BARs near `0xFE00_0000` are directly addressable without dynamic paging. |
| **paint** | Draws the browser chrome, scrollable text page, focused link, and bottom strips | **VGA text memory** at `0xB8000` (80 × 25 cells) | Already built. Row 0: trail + `[address]`; rows 1–22: scrollable 80-column wrapped `[page]` with highlighted `[follow]` link; row 23: `[confession]`; row 24: Trio honesty strip. |
| **keys** | Reads typed addresses, link navigation, trail keys, and scroll | **PS/2 keyboard controller** (`0x64` status, `0x60` data) | Polled (no IRQ/IDT needed): when bit 0 of `0x64` is set, read `0x60`, decode Set 1 scancodes into ASCII plus `Enter`, `Backspace`, `Tab`/`Shift+Tab` (cycle links), `Up`/`Down`/`PgUp`/`PgDn` (scroll), `Alt+Left`/`Alt+Right` (back/forward), `F5` (reload), `Ctrl+L` (focus address bar). |
| **bus** | Finds the network card and enables DMA | **PCI config space** (`0xCF8` address, `0xCFC` data) | Scan bus 0 devices/functions for `0x8086:0x100E` (`e1000`). Enable Memory Space + Bus Master bits in PCI Command (`0x04`). Read BAR0 physical MMIO address. |
| **wire** | Sends and receives raw Ethernet frames | **Intel e1000 MMIO** at BAR0 + static DMA rings in RAM | Polled (no IRQ needed): reset controller, read MAC from EEPROM/RAL0, allocate fixed static RX/TX descriptor rings (e.g. 32 × 2 KB buffers in `.bss`), check link-up (`STATUS` bit 1), poll `RDT`/`RDH` and `TDT`/`TDH`. |
| **tick** | Provides wall-clock seconds and millisecond timeouts | **RTC** (`0x70`/`0x71`) + CPU `RDTSC` | RTC is already built; pair with `RDTSC` calibrated once against a single RTC second tick so TCP retransmission and crossing timeouts have monotonic millisecond ticks with no PIT/APIC interrupts. |
| **entropy** | Supplies cryptographic randomness for TLS 1.3 (Stage 3 only) | CPU `CPUID` + `RDRAND` instruction | Check CPUID leaf 1 ECX bit 30 before calling `RDRAND`. If the CPU does not offer `RDRAND`, refuse HTTPS honestly instead of faking weak randomness. |
| **cross** | DHCP, DNS, TCP, HTTP/1.1, and (Stage 3) TLS 1.3 | Nothing; pure `no_std` Rust | `smoltcp` over a fixed static packet/socket pool (Ethernet, ARP, DHCPv4, IPv4, UDP, DNS, TCP), plus a small HTTP/1.1 client (redirects, chunked decoding, byte cap, charset normalization) and `embedded-tls` for TLS 1.3 in Stage 3. |
| **read & flow** | Parses `fields/browser.trio`, decodes HTML into 80-column text blocks, tracks links and unheld features | Nothing; pure `no_std` Rust | Same `.trio` browser grammar and confession wording as Windows `substrate/Browser.cs`. Strips `script`/`style`/`svg`/`iframe`, honours `<noscript>`, skips hidden elements, wraps headings/paragraphs/lists/nav bars to 80 columns, indexes links for keyboard `[follow]`. |
| **say & witness** | Writes the honesty strip to row 24 and mirrors test output to serial | `0xB8000` + **COM1 serial** (`0x3F8`) | Already built. Sends the honesty strip and crossing summary over COM1 so headless QEMU and Proxmox serial tests can verify every stage automatically. |

## The confession, in advance

Every `unsafe` line in `trio-metal` stays confined to `metal/src/hands.rs` (plus `wake.s`):

- Port I/O (`in`/`out`): `0x70`/`0x71` (RTC clock), `0x3F8..0x3FF` (COM1 witness),
  `0x60`/`0x64` (PS/2 keys), `0xCF8`/`0xCFC` (PCI config).
- Memory-mapped I/O: `0xB8000` (80 × 25 VGA text cells), `0x449`/`0x44A` (BIOS video mode
  note), and the `e1000` PCI BAR0 MMIO window.
- Static DMA descriptor/packet ring addresses passed to `e1000` registers.
- CPU instructions: `RDTSC` (timeout ticks) and `CPUID`/`RDRAND` (Stage 3 TLS entropy).

Everything else — `.trio` field parsing, TCP/IP, DNS, HTTP/1.1, TLS 1.3, HTML flow layout,
link tracking, trail history, and confession text — is ordinary, checkable, hardware-free
`no_std` Rust.

## What it does **not** need

Interrupts (no IDT, PIC, or APIC). Threads or a scheduler. A filesystem or disk driver. A
mouse/pointer driver (keyboard-only navigation is named plainly in the honesty strip). Sound
or microphone. A GPU driver or font engine (until optional Stage 4). An operating system.

## What can go wrong, and how it's said

| If… | Then the strip / confession says… |
|---|---|
| `trio-metal` is still clock-only (Stage 0) | `0 of 6 intentions held · outside, not ours to hold: "the remote" · not holdable by this substrate: ...` |
| No PS/2 keyboard controller answers | `the machine does not offer keys` (`[address]`, `[follow]`, `[trail]` unheld) |
| No `e1000` PCI card is present or link is down | `border closed [no-network]: no ethernet link offered by this machine` |
| DHCP receives no lease within timeout | `border closed [no-lease]: DHCP did not answer on the local link` |
| DNS lookup fails or times out | `border closed [dns-failed]: host could not be resolved` |
| TCP connect refused or timed out | `border closed [unreachable]` / `[timeout]` |
| HTTPS requested in Stage 2 (before TLS) or CPU lacks `RDRAND` | `border closed [no-tls]: HTTPS is not yet held by this bare substrate` |
| Remote host returns HTTP 4xx/5xx or > max bytes | Open HTTP error notice + body, or `border closed [too-large]` |
| Page contains scripts, styles, images, forms, iframes, SVGs | Named plainly in `[confession]` (`unheld on this page: ...`), with text-mode images confessed honestly as unheld |

## Staged build plan (one provable step at a time)

Every stage is proved in local QEMU (and/or headless serial test) BEFORE uploading an ISO to
Proxmox `pve` and booting VM 108 (`trio-metal`), and VM 108 stays stopped when not being
tested so it never burns a host core idle.

1. **Stage 0 — Bare-metal refusal proof (zero new kernel code)**
   Build the existing clock-only `trio-metal.iso` with `fields/browser.trio`, boot in QEMU
   and on VM 108, and verify serial COM1 + console honestly refuse all 6 local browser
   intentions while witnessing `the remote`.
2. **Stage 1 — Bare keyboard + 80×25 browser shell (offline)**
   Add PS/2 polling (`0x64`/`0x60`), the `fields/browser.trio` reader in `metal/src/field.rs`,
   and the 80×25 text-mode browser face. Prove typing a URL, pressing Enter, and seeing
   `[crossing]` honestly confess `no network`.
3. **Stage 2 — Wire + plain HTTP crossing (local LAN proof)**
   Grow `wake.s` to a 4 GB identity map, attach an `e1000` NIC to VM 108 (`link_down=0`),
   add PCI scan + polled `e1000` + `smoltcp` (DHCP/DNS/TCP) + HTTP/1.1 + 80-column HTML
   reader. Prove VM 108 fetches a real multi-page HTML site from a local LAN HTTP server,
   renders headings/paragraphs/lists/links in text mode, follows links with `Tab` + `Enter`,
   navigates back/forward, and confesses unheld scripts/styles/images.
4. **Stage 3 — Live Internet HTTPS (TLS 1.3)**
   Add `CPUID`/`RDRAND` entropy + `embedded-tls` + compact root CA bundle. Prove VM 108
   crosses live `https://example.com`, `https://en.wikipedia.org/wiki/Main_Page`, and
   `https://mbl.is` with zero operating system — pure bare-metal Trio browsing the real web.
5. **Stage 4 (optional, later) — Pixel framebuffer & images**
   Only after Stage 3 is solid: move from 80×25 text mode to a VBE/UEFI linear framebuffer
   with a bitmap font and `no_std` PNG/JPEG decoder so bare metal can paint held pictures.
