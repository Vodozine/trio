# Pixel browser inside Mother: live HTTP browsing on 800 × 600 with PS/2 mouse

Paper first, the clock, pixels, store, mother, and pointer way. No bare-metal browser-in-mother
code is written until this map is down.

## What it is (and why zero new `unsafe` is needed)

Every single hard piece of a real bare-metal HTTP browser is **already compiled and proved** inside
this exact kernel binary:

| Piece | Already proved in | Reused by Mother's pixel browser for |
|---|---|---|
| Browser grammar (`trail`, `address`, `crossing`, `page`, `follow`, `confession`) | `field.rs` (Stage 1–2B) | Settling any `.trio` browser field from AI or `ide0` |
| DHCP + DNS + TCP over Intel `e1000` | `net.rs` (Stage 2A–2B) | Fetching live `http://` pages over Ethernet |
| HTTP/1.1 GET, de-chunking, redirects, URL resolution | `http.rs` (Stage 2A–2B) | Crossing the wire and following relative/absolute links |
| HTML parser (`Doc`: 78-col cells, headings, links, honest `Unheld` counts) | `html.rs` (Stage 2A–2B) | Flowing readable text + link hit-testing + honest confessions |
| VBE 800 × 600 × 32 + BIOS 8 × 16 font + `Surface` | `pixels.rs` (P1–P3) | Crisp pixel rendering of browser bar, page text, links, scrollbar |
| PS/2 keyboard + PS/2 mouse arrow cursor | `hands.rs` + `pointer.rs` (R0–R2) | Typing URLs, scrolling, and **clicking real links + Back/Forward** |

**Net new `unsafe` lines: 0.** `html::Doc` and the 256 KB HTTP `reply` buffer live directly on
`kmain`'s 16 MB stack (the exact zero-heap, zero-`unsafe` pattern already used by `browser::run`).

## Screen layout inside Mother (800 × 600)

When the active field in Mother holds browser nouns (`f.holds_browser()`):

```
+----------------------------------------------------------------------+  y = 0
| ask> _                                          [F2 Keep] [F3 Shelf] |  Mother bar (34 px)
+----------------------------------------------------------------------+  y = 34
| settled browser · 200 OK · 1256 B in 18 ms · 1 link                  |  Mother banner (22 px)
+----------------------------------------------------------------------+  y = 56
| [< Back] [Fwd >] [Reload] | http://example.com_               [ Go ] |  Browser bar (28 px)
+----------------------------------------------------------------------+  y = 84
|                                                                      |
|  Example Domain                                                      |  Page viewport
|                                                                      |  (78 cols x 16 px rows,
|  This domain is for use in illustrative examples in documents.       |   ~28 visible rows,
|                                                                      |   cyan underlined links,
|  More information...    <-- PS/2 mouse click follows link!           |   scroll via Up/Dn/PgUp/PgDn)
|                                                                      |
+----------------------------------------------------------------------+  y = ~540
| 6 of 6 held · HTTP 200 · text/html · 1 script, 2 styles not held     |  Honesty + confession strip
+----------------------------------------------------------------------+  y = 600
```

## Explicit focus & controls (keyboard + PS/2 mouse)

Because Mother has its own `ask>` prompt bar at the top AND the live browser has its own URL bar
and scrollable page, input routing stays explicit and unmistakable:

- **Default when a browser field settles:**
  - Bare metal immediately performs the initial HTTP crossing for `f.initial_address()` (normalizing
    `https://example.com`? **NO — honest confession!** If the field starts at `https://...`, bare
    metal confesses honestly that TLS 1.3 is not held, just like Stage 2B; Mother's AI prompt
    instructs the AI to start browser fields at plain `http://...` URLs like `http://example.com`
    or any URL the user named!).
- **Clicking with the PS/2 mouse:**
  - Click `ask>` top bar (`y < 34`) -> focus returns to Mother's `ask>` prompt bar.
  - Click `[< Back]` / `[Fwd >]` / `[Reload]` / `[ Go ]` on the browser bar (`y = 56..84`) ->
    steps back/forward through the visited trail, reloads, or fetches the typed URL!
  - Click the URL box on the browser bar -> focuses the browser URL bar so typing edits the URL
    directly and **Enter** fetches it!
  - Click any **cyan link cell** in the page viewport (`y >= 84`) -> maps `(x, y)` directly to
    `(row, col)` in `html::Doc`, looks up `cell.link`, resolves it, pushes to trail, and fetches
    the linked page live!
  - Click non-link page text -> focuses the page viewport so **Up / Down / PgUp / PgDn** scroll
    and **Tab / Enter** step and follow links from the keyboard too!
- **Keyboard shortcuts:**
  - **Ctrl+L**: focus browser URL bar (standard browser muscle memory!).
  - **Esc**: if typing in URL bar, cancels back to page/prompt; if prompt is empty, tosses live
    browser field from RAM.
  - **F2 Keep**: saves the `.trio` browser field (with its current starting URL!) onto `ide0` so
    **F3 Shelf** reopens your browser after a cold reboot!
  - **Also works in M3 two-field workspaces!** A saved `browser.trio` placed on `the left half`
    or `the right half` renders its title, URL, and clipped readable page lines cleanly inside its
    half-pane beside a live clock or picture!

## Teaching Mother's AI prompt the real browser grammar

Add the exact 6-intention browser template (from `fields/browser.trio`, starting at `http://...`)
to `TRIO_SYSTEM_PROMPT` in `mother.rs`, AND tell the AI clearly:
- For a browser / web page request, output the real 6-intention Trio browser field (using plain
  `http://` starting address).
- Never fake a browser as colored rectangles.

## What can go wrong, and how it's said

| If… | Then Mother's pixel browser says… |
|---|---|
| User or link asks for `https://...` | Refused honestly (`TLS 1.3 is not held on bare metal — plain http:// only`), zero fake render |
| Host unreachable, DNS fails, or times out | Border confession in the page viewport + banner (`[unreachable]` / `[dns-failed]` / `[timeout]`) |
| Page has scripts, styles, images, forms, iframes, SVGs | Rendered cleanly as readable text + links; every unheld feature counted and named on the bottom confession strip (`N scripts, M styles, K images not held`) |
| Non-HTML response (e.g. `image/png`, `application/octet-stream`, gzip) | Confessed honestly by content-type/encoding; never dumps binary garbage onto pixels |

## Proof, one step at a time

1. **B0 — Pure host tests (`cargo test`).**
   - Pixel-to-cell link hit-tester resolves clicks on cyan link cells in `html::Doc` to the exact
     target URL and ignores non-link cells.
   - Browser field with `http://example.com` settles `6 of 6 intentions held` with `holds_browser()`.
2. **B1 — Local QEMU live pixel browser proof (`prove-b1.py`, VM 108 untouched).**
   - Starts TWO local HTTP servers on host (`127.0.0.1:8787` mock AI + `127.0.0.1:8788` test web
     site with two linked HTML pages + an intentional `<script>` and `<img>` to prove honest
     confession!).
   - Boots Mother ISO in local QEMU:
     1. Types `"open a browser"` in `ask>` -> AI returns the real 6-intention Trio browser field
        pointing at `http://10.0.2.2:8788/` -> bare metal **actually fetches page 1 over HTTP**,
        renders headings, paragraphs, cyan links, and confesses `1 script, 1 image not held` ->
        screendump (`browser-b1-page1.png`).
     2. Uses real **PS/2 mouse left-click** right on the cyan link text in the pixel viewport ->
        bare metal follows the link to `http://10.0.2.2:8788/next.html` -> screendump
        (`browser-b1-page2.png`).
     3. Uses real **PS/2 mouse left-click** on `[< Back]` on the browser bar -> returns to page 1!
     4. Types an `https://example.com` URL in the browser bar -> proves honest TLS refusal!
     5. Presses **F2 Keep** -> saves `browser.trio` to `ide0`, reboots, and reopens via **F3 Shelf**!
3. **B2 — Live Proxmox VM 108 proof (`prove-b2-vm108.py`).**
   - Uploads updated Mother LAN ISO to VM 108, asks `qwen4-35b-a3b` over LAN Ethernet for a
     browser starting at `http://example.com` (or `http://neverssl.com`), fetches a REAL live
     internet web page over your LAN router's DNS into 800 × 600 pixels, clicks a real link with
     the PS/2 mouse over VNC, and verifies honest confessions on bare metal.

## Verified results

### B0 — Pure host tests (`cargo test --lib --target x86_64-pc-windows-msvc`) — PASSED (13/13, 0 warnings)
- `b0_pixel_browser_field_html_and_mouse_link_hit_test`: verified 6-of-6 browser field settling,
  `holds_browser()`, HTML link/unheld parsing (`1 script, 1 image`), pixel-to-cell `WebView::hit_link`
  hit/miss behavior, and `[Back] [Fwd] [Reload] URL [ Go ]` bar hit rects.
- Zero `unsafe` in `web.rs`, `mother.rs`, `html.rs`, `http.rs`; `x86_64-unknown-none` release ISO
  compiled cleanly (317,440 bytes, 0 warnings).

### B1 — Local QEMU live pixel browser proof (`prove-b1.py`, VM 108 untouched) — PASSED (9/9)
- Boot 1: typed `"open a browser"` -> AI returned real 6-of-6 browser field -> bare metal fetched
  `http://10.0.2.2:8788/` over Intel `e1000` (HTTP 200, 372 B in 2 ms), rendered headings/body/cyan
  link on 800 × 600 pixels, and honestly confessed `1 script, 1 image` not held.
- Real PS/2 mouse left-click on the rendered link pixels `(103, 179)` followed `/next.html` live
  (HTTP 200, 259 B in 2 ms).
- Real PS/2 mouse left-click on `[Back]` `(36, 70)` returned cleanly to page 1.
- F2 Keep saved `browser.trio` (1,364 B, CRC32 `0xB260A019`, verified) onto `ide0`.
- `/web https://example.com` settled 6 of 6 and honestly confessed `Border closed [tls]` without
  crashing or faking a render.
- Boot 2 (cold reboot): F3 Shelf reopened `browser.trio` from `ide0` and fetched page 1 live again.
- Artifacts: `browser-b1-page1.png`, `browser-b1-page2.png`, `browser-b1-tls.png`, `browser-b1-reopened.png`.

### B2 — Live Proxmox VM 108 proof (`prove-b2c2-vm108.py`, direct LAN AI + live internet) — PASSED (7/7, 41 s)
- Uploaded `trio-metal-mother-lan.iso` (325,632 B, 0 warnings) to Proxmox `pve` VM 108 (`ide2`);
  32 GB `ide0` disk (`shelf 3 fields`) preserved untouched; LAN DHCP lease `192.168.1.230/24`.
- Asked real LAN `qwen4-35b-a3b` (`http://192.168.1.212:8080/v1`) `"open a browser at http://info.cern.ch"`:
  model emitted a real 6-of-6 Trio browser field; bare metal resolved DNS through `192.168.1.1` and
  fetched `http://info.cern.ch` live (`HTTP 200`, 646 B in 153 ms, 4 links) beside the F4 chat dock.
- Pressed `F4` to expand to 800 px and sent a real RFB VNC PS/2 left-click at `(133, 162)` on
  `"Browse the first website"` -> bare metal followed the live internet link to
  `http://info.cern.ch/hypertext/WWW/TheProject.html` (`HTTP 200`, 2,217 B in 157 ms, 28 lines, 25 links).
- VM 108 cleanly stopped afterward (`status: stopped`).
- Artifacts: `vm108-b2c2-sidebyside.png`, `vm108-b2c2-clicked.png`, `vm108-b2c2-serial.txt`.
     Proxmox VNC mouse, captures live VNC screenshots, and stops VM 108 cleanly.
