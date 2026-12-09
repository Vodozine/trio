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
| **entropy** | Supplies cryptographic randomness for TLS 1.3 (Stage 3) | CPU `CPUID` + `RDRAND` instruction | Check CPUID leaf 1 ECX bit 30 before calling `RDRAND` (up to 10 retries per 64-bit word). If the CPU does not offer `RDRAND`, refuse HTTPS honestly as `[tls-no-entropy]` — never fall back to `RDTSC` or a software PRNG. |
| **calendar** | Supplies UTC wall-clock seconds for X.509 certificate validity | **RTC** (`0x70`/`0x71`, already mapped) | Double-read CMOS date + time registers (`0x00`, `0x02`, `0x04`, `0x07`, `0x08`, `0x09`, `0x32`, `0x0B`) and convert to Unix seconds. Refuse HTTPS as `[no-clock]` if no sane clock answers. |
| **cross** | DHCP, DNS, TCP, HTTP/1.1, and TLS 1.3 (Stage 3) | Nothing; pure `no_std` Rust | `smoltcp` over a fixed static packet/socket pool (Ethernet, ARP, DHCPv4, IPv4, UDP, DNS, TCP), HTTP/1.1 client, and blocking `embedded-tls` 0.19 (`TLS_AES_128_GCM_SHA256`, zero heap) with our own streaming DER X.509 verifier (`metal/src/tls.rs`) checking P-256/P-384 chains upward to embedded ECC root CAs (`metal/src/roots.rs`), unlimited SAN wildcard hostnames, `BasicConstraints`, and RTC validity dates. |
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
| HTTPS requested on CPU without `RDRAND` | `border closed [no-entropy]: this CPU does not offer hardware RDRAND entropy` (offers `http://` twin; never downgrades silently) |
| HTTPS certificate untrusted / wrong host / expired / RSA-only | `border closed [tls-cert-untrusted]` / `[tls-cert-name]` / `[tls-cert-expired]` / `[tls-cert-rsa]` |
| HTTPS server rejects TLS 1.3 handshake | `border closed [tls-handshake]` |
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
   **Status 2026-12-08 — proved on live VM 108 and in QEMU.** `prove-3-vm108.py` 8/8 on VM 108
   (`cpu=host` so RDRAND reaches the guest): boot `https://example.com` 200 in 221 ms,
   `https://en.wikipedia.org/` 200, `https://mbl.is/` 200 through two redirects to `/frettir/`,
   and plain `http://info.cern.ch` still 200. `prove-3.py` 12/12 in QEMU (`-cpu max`):
   boot `https://example.com` 200 in TLS 1.3, Tab+Enter on an https link 200,
   `https://en.wikipedia.org/` 200 through one redirect (261 KB, cut short at the reply cap),
   a self-signed ECDSA server closed `[tls-cert-name]` with no request ever decrypted by it,
   and on `-cpu qemu64` (no RDRAND) boot https closed `[tls-no-entropy]` while http:// still
   crossed. Mother's pixel browser (`prove-b1.py`) 9/9 with `web: 200 https://example.com`.
   Stage 2A regression 6/6. Closures by name: `tls-no-entropy`, `tls-no-clock`,
   `tls-cert-expired`, `tls-cert-name`, `tls-rsa-unheld`, `tls-untrusted`,
   `tls-bad-signature`, `tls-handshake`, `tls-io`.
   Held so far: ECDSA P-256/P-384 chains only (45 ECC roots, 8.8 KB). RSA-signed chains close
   `[tls-rsa-unheld]`. Not yet separately proven: the `tls-untrusted` path with a correctly
   named but unrooted cert. Size: the image needed `opt-level = "z"` to stay under the
   0x70000 real-mode load ceiling (52.7 KB headroom left); the next growth needs a loader
   that copies the image above 1 MB.
4b. **L1 — Loader above 1 MB (paper map, 2026-12-08)**
   *Why:* both starts load the whole image into the low window 0x7C00..0x70000 (~416 KB).
   El Torito copies `len/512` sectors to 0x7C00; a disk start reads them with `int 13h`.
   Stage 3 left 52.7 KB under that ceiling at `opt-level = "z"`.
   *Hands (all BIOS, still 16-bit, before long mode):*
   | hand | what | from where |
   |---|---|---|
   | read | `int 13h AH=42h` extended read, LBA in the drive's own sector size | BIOS |
   | measure | `int 13h AH=48h` drive parameters: bytes per sector (512 disk, 2048 CD) | BIOS |
   | lift | `int 15h AH=87h` move a 32 KB bounce buffer to memory above 1 MB | BIOS |
   *Layout:* the low part (`.boot` + `.stage2`: boot sector, real-mode helpers, GDT,
   `long_entry`) stays linked at 0x7C00. The high part (all Rust `.text/.rodata/.data`) is
   linked at VMA 0x100000 with its LMA right after the low part, so the flat file stays
   contiguous. `.bss` follows the high part; stack still from 16 MB down.
   *File stamps (make-image.py, in `.stage2` after the pixel stamp):* `high_offset` (byte
   offset of the high part in the image, 2048-aligned so both sector sizes divide it),
   `high_size`, and `cd_lba` (the boot image's 2048-byte sector on the CD; 0 means disk).
   El Torito's sector count covers only the low part.
   *Order:* boot sector reads the low part (disk) or finds it (CD) → measure sector size
   → loop: read 32 KB into bounce 0x20000, lift to 0x100000 + done, until `high_size` →
   pixels → A20 → paging → long mode → zero `.bss` → kmain.
   *Confessed failure:* a read or lift that fails prints a letter through the BIOS and halts
   (`D` disk read, `H` high lift, `S` bad sector size), never jumps into half a kernel.
   *Proof:* `prove-l1.py` boots the ISO and the raw disk image in QEMU; a build-time pad
   (`TRIO_LOADER_PAD` bytes of a known pattern, read back at boot with volatile reads)
   pushes the image well past 0x70000 and the witness says `loader: pad N bytes intact`.
   Then the release profile returns to `opt-level = "s"` (above the old ceiling), and
   prove-3 / prove-2a / prove-2b / prove-b1 plus VM 108 must still pass.
   **Status 2026-12-08 — built and proved.** `prove-l1.py` 9/9: a 2,492,416-byte image
   (2 MiB pad, 76 × 32 KB) booted from the ISO and from the raw disk image, the pad read back
   intact up to 0x353214 both ways, and boot https still crossed. Release is back at
   `opt-level = "s"` (460,800-byte image, above the old ceiling as a normal build):
   prove-3 12/12, prove-2a 6/6, prove-2b 13/13, Mother prove-b1 9/9, and live VM 108
   `prove-3-vm108.py` 8/8 on a 496 KB ISO. New ceiling: `.bss` must end below 0xC00000
   (about 7.8 MB of image beside today's 3.2 MB `.bss`). Not yet shown: the `D`/`H`/`S` stop
   letters (they print through the BIOS to the screen, not the serial witness).
4c. **Stage 3b — RSA certificate chains (paper map, 2026-12-08)**
   *Why:* with ECDSA-only offers, island.is, landsbankinn.is, bbc.co.uk, amazon.com and
   rust-lang.org cannot finish a TLS 1.3 handshake. Their chains are all RSA: 2048-bit leaf
   and intermediate, 2048/4096-bit roots (Amazon Root CA 1, ISRG Root X1 via cross-signed
   "Root YR", GlobalSign), signed sha256- or sha384WithRSAEncryption. (visir.is fails for a
   different reason: it has no TLS 1.3 at all. RSA does not fix that; it stays
   `tls-handshake`.)
   *No new hands:* pure arithmetic. RSA verify is s^e mod n; `crypto-bigint` 0.5 (already in
   the tree under p256/p384) gives heap-free fixed-size Montgomery exponentiation (U4096).
   *Pieces:*
   | piece | where | what |
   |---|---|---|
   | `rsa.rs` (new, pure) | lib + kernel | `public(n, e, sig)` → s^e mod n; `pkcs1_verify(hash, digest)` EMSA-PKCS1-v1_5 with SHA-256/384/512 DigestInfo; `pss_verify(hash, msg_hash)` EMSA-PSS, MGF1 same hash, salt = hash length (RFC 8446 §4.2.3) |
   | `tls.rs` | kernel | `KeyKind::Rsa{n,e}` parsed from SPKI (RSAPublicKey); `SigAlg` splits into RsaPkcs1Sha256/384/512; chain walk calls one `verify_sig`; leaf RSA key kept for CertificateVerify; `rsa_pss_rsae_*` accepted, PKCS#1 in CertificateVerify refused (TLS 1.3 forbids it); ClientHello adds RSA schemes via `enable_rsa_signatures()` |
   | `gen-roots.py` → `roots.rs` | build | RSA roots join the ECC ones (`kind`, modulus, exponent), same source as today |
   *Limits, confessed:* moduli over 4096 bits and RSASSA-PSS-signed certificates close as
   `tls-rsa-unheld`. RSA here is verify-only: no private keys, nothing secret, so
   constant-time arithmetic is not needed.
   *Proof:* host `cargo test` with vectors made by Python `cryptography` (PKCS#1 v1.5
   SHA-256/384, PSS SHA-256/384, 2048 and 4096 bits, plus one flipped bit that must fail);
   `prove-3b.py` in QEMU: island.is, landsbankinn.is, www.bbc.co.uk, www.amazon.com,
   www.rust-lang.org return HTTP 200, example.com/wikipedia stay 200, and a local TLS
   server with an RSA cert whose name matches (`10.0.2.2`) but whose CA is ours alone
   closes `tls-untrusted` (the path Stage 3 left unproven). Then the regressions and VM 108.
   **Status 2026-12-08 — built and proved.** Host `cargo test` 20/20 (5 RSA: 7 generated
   vectors PKCS#1/PSS at 2048/3072/4096 bits with SHA-256/384/512, plus the real island.is
   leaf ← Amazon RSA 2048 M04 link; flipped bits, changed messages and the wrong padding all
   fail). Root table: 170 roots (4 P-256, 41 P-384, 125 RSA), 72 KB. `prove-3b.py` 11/11:
   island.is, landsbankinn.is, bbc.co.uk, amazon.com, rust-lang.org all HTTP 200 in TLS 1.3;
   example.com and Wikipedia still 200; the named-but-unrooted RSA cert closed
   `[tls-untrusted]` with no request ever decrypted. Regressions: prove-3 12/12, prove-2a
   6/6, prove-2b 13/13, prove-l1 9/9, Mother prove-b1 9/9. Live VM 108 10/10 including
   island.is and landsbankinn.is. Image 559 KB (fits only because of L1). Root source note:
   the table merges the Windows root store with the Mozilla bundles on this PC, so it may
   trust a few roots Mozilla alone would not.
4d. **Stage 3c — TLS 1.2 fallback (paper map, 2026-12-08)**
   *Why:* sites such as `visir.is` offer TLS 1.2 only (answering a TLS 1.3-only ClientHello
   with a fatal `protocol_version` alert `0x02 0x46` before any certificate is sent).
   *No new hands, zero new crates:* reuses `RDRAND`, CMOS RTC, `roots.rs` (170 roots),
   `rsa.rs`, and crates already in `Cargo.lock` (`p256` `ecdh`, `aes-gcm`, `hmac`, `sha2`).
   *Pieces:*
   | piece | where | what |
   |---|---|---|
   | `tls12.rs` (new, pure) | lib + kernel | Zero-heap TLS 1.2 client (`ECDHE-ECDSA/RSA` + `AES-128-GCM-SHA256` / `AES-256-GCM-SHA384`, `secp256r1`, RFC 7627 Extended Master Secret, RFC 5746 renegotiation_info, RFC 8446 §4.1.3 downgrade sentinel check, AEAD record layer over `rx_buf`/`tx_buf`) |
   | `tls.rs` | kernel | Shares `verify_der_chain` + `RootsVerifier` between TLS 1.3 and TLS 1.2 (`Tls12Verifier`), verifies `ServerKeyExchange` (ECDSA P-256/P-384, RSA-PSS, RSA PKCS#1 v1.5) matched to the cipher's auth kind, adds `TlsFault::Downgrade` (`[tls-downgrade]`) |
   | `net.rs` + `browser.rs` | kernel | Always tries TLS 1.3 first; retries TLS 1.2 on a fresh TCP connection only on `TlsFault::Handshake` (never on cert/signature/entropy/clock/IO faults); confesses `TLS 1.2` in the strip and witness when fallback succeeded |
   *Limits, confessed:* P-256 ECDHE + AES-GCM only (no CBC, no static RSA key transport, no
   DHE, no SHA-1, no client certs, no renegotiation). Anything outside those closes
   `[tls-handshake]`. A TLS 1.3 server downgraded onto TLS 1.2 closes `[tls-downgrade]`.
   *Proof:* host `cargo test` (RFC 5246 PRF SHA-256/384 vectors, AES-128/256-GCM record seal
   and tamper rejection, RFC 8446 downgrade sentinel, loopback handshake); QEMU `prove-3c.py`
   (`visir.is` -> `www.visir.is` HTTP 200 confessing `TLS 1.2`, untrusted TLS 1.2 server
   closes `[tls-untrusted]`, wrong-name TLS 1.2 server closes `[tls-cert-name]`, MITM
   downgrade server closes `[tls-downgrade]`, `example.com` and `island.is` stay TLS 1.3);
   existing regressions (`prove-3`, `prove-3b`, `prove-2a`, `prove-2b`, `prove-l1`, `prove-b1`).
   **Status 2026-12-08 — built and proved in QEMU.** Host `cargo test` 31/31 (4 new TLS 1.2
   tests: PRF-SHA256/384 against Python reference vectors, AES-128/256-GCM seal/open +
   seq/type/bit-flip tamper rejection, RFC 8446 downgrade sentinel detection, and
   `exchange()` refusing a downgraded `ServerHello`). `prove-3c.py` 11/11: `https://visir.is/`
   fell back to TLS 1.2, redirected to `https://www.visir.is/`, returned HTTP 200 (425 KB,
   853 lines, 400 links, confessed `| TLS 1.2`); `example.com` and `island.is` stayed TLS 1.3;
   untrusted TLS 1.2 RSA server closed `[tls-untrusted]`, wrong-host closed `[tls-cert-name]`,
   and MITM downgrade server closed `[tls-downgrade]`, all with 0 decrypted requests.
   Regressions: `prove-3` 12/12, `prove-3b` 11/11, `prove-2a` 6/6, `prove-2b` 13/13.
   Image 591 KB (ISO 639 KB, +32 KB over Stage 3b, zero new crates, zero `unsafe`). Not yet
   run on Proxmox VM 108.
5. **Stage 4 — Pixels + pictures (paper map, 2026-12-08)**

   **What already exists.** Mother already browses on pixels: VBE 800 × 600 × 32 from wake
   (`stamp_pixels`), the back buffer `hands::back()` (1024 × 768 max), `pixels::Surface` with
   the BIOS 8 × 16 font, and `web.rs` painting the bar, the 78-column `html::Doc` cells, links
   and scrollbar. So the screen hand is built; Stage 4 adds two things: the standalone
   browser field on that canvas, and pictures inside the page.

   **What real pages serve** (survey 2026-12-08, first 12 `<img>` per site, Accept
   png/jpeg/gif): PNG 18, JPEG 18 (12 baseline, 6 progressive), WebP 14 (ruv.is, vedur.is
   send WebP even when Accept leaves it out), SVG 28 (logos, icons), GIF 2. So PNG + JPEG
   (both kinds) + GIF reach about half of real pictures; WebP and SVG are confessed.

   **4a — The browser field on the canvas.** `make-image.py` stamps pixels for a browser
   field too. `browser::run` paints through `web.rs` on the canvas when wake got a pixel mode,
   and stays in 80 × 25 text when it did not (pictures then confessed `[no-pixels]`). Same
   keys as now; no mouse in the standalone field (Mother keeps its pointer). Zero new `unsafe`.

   **4b — Pictures as blocks in the page.** `html.rs` records each visible `<img>` (resolved
   src, alt, width/height hints) as a `Picture { line, url, alt, w, h }` and reserves blank
   rows for it in the cell grid (hint height ÷ 16, or 6 rows when there is no hint; capped at
   the viewport). Block pictures only: an inline icon gets its own rows too. `[img: alt]`
   stays as the text-mode fallback. At most 16 pictures per page.

   **4c — Fetching.** After the page paints, each picture crosses the border in order of
   position (`net.cross`, http or https, Accept `image/png,image/jpeg,image/gif`), at most
   1 MB per picture into its own buffer, the page repainting as each one lands. A key press
   stops the fetching. Witness line per picture: `pic[i/n]: <url> -> held WxH | <fault>`.

   **4d — Decoding.** PNG (all colour types, 8/16-bit, Adam7), JPEG (baseline and
   progressive, 4:4:4/4:2:2/4:2:0, greyscale), GIF (first frame). Decoded pixels are
   scaled down (never up) with a box filter to fit 624 px wide (78 columns) and the
   reserved rows, and kept as 32-bit pixels for painting. Limits: source at most
   4096 × 4096 and 64 megapixels of decode memory per page.

   **Memory — the one new hand.** Pictures need ~70 MB, past the 12 MB `.bss` ceiling.
   `hands::memory_mb()` reads RAM above 16 MB from CMOS `0x34/0x35` (QEMU and SeaBIOS fill
   it; a machine that leaves it 0 gets pictures confessed `[no-memory]`). A picture arena
   from 32 MB up, sized from that answer (VM 108 8 GB, QEMU proofs 512 MB), is given out
   once by `hands.rs`, the same pattern as `hands::back()`. Open choice: zero heap with our
   own decoders, or a bump allocator over that arena (reset per picture) so the fuzzed
   `zune-jpeg` / `zune-png` crates can be used. See the decision card.

   **What is confessed.** `[pic-unheld-type]` WebP, SVG, AVIF, anything else; `[pic-too-large]`
   over 1 MB or 4096 px; `[pic-bad]` a decode that fails (never a guess); `[pic-crossing]`
   the border closed (its own tag in the witness). The confession strip counts
   `N of M pictures held`. Nothing unheld is drawn except a framed `[img: alt]` box.

   **Proof.** `cargo test`: PNG/JPEG/GIF vectors decode to known pixel checksums (made by
   Python/Pillow), corrupt files fail, scaling never upscales. `prove-4.py` in QEMU: a local
   page with one PNG, one baseline JPEG, one progressive JPEG, one GIF, one WebP, one SVG,
   one 404, one corrupt PNG → 4 held, 4 confessed by tag, screendump pixels at each held
   picture's position match the source's average colour; regressions (2A, 2B, 3, 3b, L1, B1).
   Then VM 108 live: wikipedia.org/wiki/Iceland and bbc.co.uk/news show held pictures.
