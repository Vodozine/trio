# Days in bare-metal Mother

Approved paper map for Slice 1. The Windows Days vocabulary in `substrate/Days.cs` and its field in `fields/calendar.trio` are the reference. The Mother runtime to port to is on `browser-substrate`, beside the other `METAL-*-HANDS.md` docs. HTTPS and RSA are already proved and are not part of this work.

## First crossing: a real navigable month

A `.trio` field asks for a month; Days computes the Gregorian grid from the machine's civil date and renders it on Mother's pixel stage. It opens at the current month, highlights today only when requested and visible, and lets the user step backward/forward and return to today when the corresponding hand-holds are requested. Navigation state belongs to the live field, not the `.trio` source. Keep saves the declaration via the existing shelf; it does not save the currently browsed month.

Reuse the existing CMOS date reading behind `hands::unix_time` rather than adding a driver. The calendar date follows the RTC's existing UTC convention in this slice; no time-zone conversion. Validate the actual day against the month and leap year; do not silently normalize an impossible date. A missing or invalid date must say so instead of inventing today. Days is a small module with explicit hooks for field settlement, stage rendering, and focused input. Use existing pixels, keys and pointer; no new unsafe code or external services. Within Mother, controls must not steal input from the prompt, shelf or chat dock.

Defer notes, note persistence, week view, mini-month, calendar palettes and Google sync. Do not advertise them to the model or silently substitute static decoration. This first slice does not promise to hold the full Windows calendar field.

## Vocabulary to cross (Slice 1)

- `the month` — modifiers: `weeks as rows` (descriptive), `sunday first` (switches from default Monday-first to Sunday-first, matching `sundayFirst = false` in Windows `substrate/Substrate.cs`), `days ruled by faint lines` (descriptive), `today wearing its badge` (toggles today's highlight badge).
- `the month's name` (optional `large` modifier, descriptive) — may be named as an anchor (e.g. `[heading]`).
- `the year` (optional `glowing` modifier, descriptive) — required place: `inside [heading], after the name`, where `[heading]` is a held heading anchor. Must disappear when the intention is omitted.
- `today` (optional `written plainly` modifier, descriptive) — required place: `inside [heading], beneath the name`, where `[heading]` is a held heading anchor. Included in Slice 1 to prove multiple child anchors inside `[heading]`.
- `a hand-hold returning to today` (optional `hand-holds stepping the months` modifier, descriptive) — matches Windows `Days.cs` so `returning` enables Today plus previous/next month stepping together, keeping the shared fixture identical across both hosts and giving a clean case for the descriptive-vs-behavioral modifier grammar harvest.

Start with a single full-stage Days fixture whose clauses are held unchanged on both hosts; don't broaden accepted places on either runtime simply to make the fixture pass.

`there` locates; `that` asks; `result` may name an anchor but its explanatory text never steers. Match the noun head and its owned modifiers whole. Unheld or wrong-kind parent anchors, duplicate modifiers, and unsupported clauses must be reported by intention. A malformed request may not acquire extra behavior by containing a familiar word. Offer the same implemented vocabulary to Mother's direct model prompt and bridge, without implying that a calendar requires a network connection once the field exists.

## Proof and grammar harvest

1. **D0 — Host:** Gregorian month lengths, leap-century cases, week offsets and December/January rollover; whole heads and modifiers, invalid RTC, reordered intentions, missing year/today-line (held, not drawn), wrong parent, unread modifier, duplicate modifier, and explanatory result text with no effect. Compare the shared fixture against Windows Days on a fixed date or deterministic model inputs; compare behavior, not pixel identity.
2. **D1 — Local QEMU:** Boot Mother with a fixed RTC, settle the shared fixture, check pixels and serial outcomes for today, previous/next, return and unheld requests. Exercise focused keys and pointer separately; smoke-test that browser and chat still keep their input. Prove a kept calendar declaration reopens on the shelf. Leave VM 108 untouched.
3. **Harvest after proof:** Record which shared clauses survived unchanged, which existing rules caught a real failure, and which disagreements identified a new rule. In particular, test the distinction between a descriptive default, a field-authored choice, and mutable runtime state. Do not promote a candidate rule to `GRAMMAR.md` without a reproducing field and a test.

## Proof results (2026-12-08)

- **D0 — Host (`cargo test --lib --target x86_64-pc-windows-msvc`):** 24/24 passed (including 4 new Days suites covering Gregorian month lengths, leap centuries 1900/2000/2024/2026/2100, strict invalid-date rejection, Monday-first default vs `sunday first`, Dec/Jan rollover, shared fixture `tests/metal/days-stage.trio`, reordered intentions, omitted year, wrong parent, orphan, bad position, cascade, duplicate/unread modifiers, non-steering result text, and full `fields/calendar.trio` holding 5 of 13 while refusing the 8 deferred intentions).
- **Cross-host parity (Windows `Trio.exe --check`):** `tests/metal/days-stage.trio` held 5 of 5 (exit 0) unchanged on Windows Days; hostile refusal wording matches across `glowing`, `orphan`, `position`, `twice`, and `year`.
- **D1 — Local QEMU (`python prove-d1.py`, VM 108 untouched):** 10/10 passed with fixed RTC `2026-12-08T12:00:00`:
  - Shared fixture settled 5/5 at `2026-12` (`today=2026-12-08`), rendering today badge (`477` px) and glowing year (`144` px).
  - Focused keyboard navigation stepped `2026-12 -> 2027-01 -> 2027-02` (today badge dropped to `0` px), back to `2027-01`, and `Home` back to `2026-12`.
  - PS/2 mouse clicks stepped `[>] -> 2027-01`, `[<] x2 -> 2026-11`, and `[Today] -> 2026-12` (badge restored, `477` px).
  - `F2 Keep` while viewing `2027-01` saved `days-stage.trio` on `ide0`; cold reboot + `F3 Shelf` reopened fresh at `2026-12`, proving live navigation state stays in RAM and is never serialized into `.trio`.
  - Typing released Days focus cleanly into the prompt; hostile clauses (`glowing red`, `four calendars`) were refused honestly; chat dock and pixel browser both kept their input and crossed live.

## Grammar harvest (post-proof, pending promotion to `GRAMMAR.md`)

1. **Shared clauses that crossed unchanged:** All five Slice 1 clauses in `tests/metal/days-stage.trio` (lifted verbatim from `fields/calendar.trio`) held 5 of 5 on both Windows and bare metal with zero syntax broadening.
2. **Existing rules that caught real failures:** Whole-head matching (`a note every year`, `the month with six calendars`), anchor kind and cascade (`wrong-parent`, `orphan`, `position`, `cascade`), duplicate-modifier detection (`Sunday first (said twice)`, `large (said twice)`), and non-steering `result:` prose.
3. **Three candidate findings from the crossing:**
   - **Descriptive default vs field-authored choice vs live runtime state:** Descriptive modifiers (`weeks as rows`, `days ruled by faint lines`, `large`, `glowing`) describe how a noun always is and omitting them does not disable it; field-authored choices (`sunday first`, `today wearing its badge`, optional child intentions `[year]` and `[today-line]`) flip behavior from the honest default (Monday-first, badge off, child omitted); live runtime state (`view_year`, `view_month`) lives in RAM and is never written back by `Keep`.
   - **Confessions belong to held intentions, not sibling assumptions (Windows leak found):** Windows `substrate/Substrate.cs` appends `"no store held — notes live only this session"` whenever `holdGrid` is true, even on `days-stage.trio` which never asked for notes (`asking` or `marks`). Bare-metal Days proved a navigable month needs neither store nor network.
   - **Descriptive modifier hiding a second capability (`hand-holds stepping the months`):** On Windows `Days.cs`, `hand-holds stepping the months` has `Flag = null` on `returning`, so asking only for `a hand-hold returning to today` silently grants month-stepping too. Both hosts match today for parity; candidate for tightening into either a real flag or a combined head.
