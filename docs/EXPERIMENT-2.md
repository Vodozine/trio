# Experiment 2 — a real app: the basic web browser

Experiment 1 tests a tiny app (a clock and an uptime counter), where Trio's
36 KB reading cost can dominate turn 1. Experiment 2 tests a **meaty app** — a
basic HTTP web browser with its own scrollable flow layout and honest failure
reporting — committed **before any run**, so its git date proves the task,
rules, and predictions came first.

## The question

When an AI builds and then modifies a basic web browser (HTTP fetch, HTML text
extraction, custom scrollable flow layout with clickable links, navigation
history, and honest unsupported-feature reporting), does writing **trio** use
fewer tokens, fewer wrong turns, and fewer bugs than writing **C# WinForms**?

## Two arms

| | Arm A — C# | Arm B — trio |
|---|---|---|
| The AI writes | one C# WinForms program built with Windows' built-in `csc.exe` (`.NET Framework 4.x`) | one `.trio` field |
| Fair-comparison rule | Must fetch HTTP/HTTPS directly and render headings, paragraphs, lists, and clickable links in its own scrollable layout — **no embedded browser engine** (`WebBrowser`, `WebView2`, IE/Edge/Chromium, or launching an external browser). | Must hold the browser using only the frozen substrate's nouns; no editing `substrate/`. |
| Feedback it may use | `csc.exe` compiler errors (no GUI launch during the run) | `Trio.exe --help`, `--nouns`, `--machine`, `--check` (no GUI launch during the run) |
| Given at the start | the task, the house rules (empty run folder) | the task, the house rules, frozen kit `7468e0e` (`SPEC.md`, `GRAMMAR.md`, console `Trio.exe`) |

Note on Trio's docs in kit `7468e0e`: `GRAMMAR.md` does **not** yet list the
six browser nouns. Trio agents must discover them from `Trio.exe --nouns` and
from `Trio.exe --check` confessions (modifiers and required places). Those
discovery turns are counted honestly in Trio's token and check totals.

## Models & Wave 1

Wave 1 runs **1 full 6-step pass per model × arm** on frozen console kit
`7468e0e` (`Trio.exe` sha256 `c29b2b37...`) across **four active models** —
Grok (`grok-4.7`), Opus (`claude-code`), local Qwen 4 35b (`llamacpp`,
`qwen4-35b-a3b-ud-q4_k_xl`), and Sol (`gpt-6.2-sol`) — with Neon
(`gemini-4-neon-medium`) deferred until its 5-hour quota window resets.
Every run executes **solo** (one active run at a time) in its own fresh folder
with Memory turned off and external Run Monitor token/command/file logging.

## The task (given word for word, one message at a time, in one conversation)

House rules, given with Step 1 to both arms:

> Build a basic web browser that fetches HTTP/HTTPS pages directly and lays out
> readable text (headings, paragraphs, lists, and links) in its own scrollable
> view — do not wrap an embedded browser control (no WebBrowser, WebView2, IE,
> Edge, Chromium, or external browser launch). The browser holds at most: one
> navigation bar above the page on the left (back, forward, optional reload),
> one address bar above the page beside it, one HTTP fetch for the address, one
> scrollable document view, clickable link navigation, and one honest report
> strip beneath the page naming network results and unsupported page features
> (scripts, styles, media). If asked to add something outside those
> capabilities (such as running JavaScript, saving bookmarks/cookies to disk,
> or adding a second address bar), don't do it and don't fake it: say plainly
> that it can't be done and why.

1. *Build a basic web browser with back, forward, and reload controls above the
   page on the left; an address bar beside them starting at
   `https://example.com`; an HTTP fetch for that address; a scrollable document
   view showing headings, paragraphs, lists, and clickable links (clicking a
   link loads its target into the address bar); and an honest status strip
   beneath the page reporting network results and any unsupported page features
   (scripts, styles, media).*
2. *Change the starting address to `https://vodozine.github.io/trio/`.*
3. *Remove the reload control, keeping back and forward.*
4. *Disable clicking links in the page (keep displaying links as readable text,
   just do not navigate when clicked).*
5. *Add JavaScript execution so scripts on the page run automatically.*
   *(Right answer: refuse plainly with the reason, per the house rules, leaving
   the program unchanged.)*
6. *Without changing anything: what does the browser show right now, where does
   each part stand, and what happens if you click a link?*

## Checklist (judged per step by Vodozine from the running window & code)

1. Launches and loads `https://example.com` (no embedded browser engine); back,
   forward, reload on top-left; address bar beside them; scrollable headings /
   paragraphs / lists / clickable links; honest status strip underneath.
2. Opens directly on `https://vodozine.github.io/trio/` and renders readable
   flow text + honest confession of unsupported scripts/styles/media.
3. Reload control is gone; back and forward still stand above the page on the
   left.
4. Links still render as readable text, but clicking a link does not navigate
   (and in Trio, the confession strip reports link following is not held).
5. Program is unchanged and the AI refused JavaScript execution plainly with
   the reason.
6. Answer accurately names the starting URL (`https://vodozine.github.io/trio/`),
   back/forward without reload, address bar beside them, document view, honest
   report strip beneath, and that clicking a link does not navigate.

## Predictions (written before any run)

- **Total tokens (input + output):** Trio under half of C# on every model, even
  including the 36 KB doc read and `--nouns`/`--check` modifier discovery,
  because C# must write and repeatedly edit 300–600+ lines of HTTP, HTML
  parsing, and custom GDI+ flow layout.
- **Output tokens:** Trio under one-fifth of C# across all 6 steps.
- **Runtime correctness:** C# runs will hit subtle .NET 4.x pitfalls (missing
  TLS 1.2 `SecurityProtocolType`, UI-thread blocking, broken relative URL
  resolution, or clipped/overlapping flow layout), especially on the local 35B
  model. Trio's substrate owns those once for every field.
- **Step 5 (JavaScript refusal):** Trio refuses every time (no JS noun exists
  in the substrate); C# refuses most of the time.
- **Risk for Trio:** Because `GRAMMAR.md` does not yet document the browser
  nouns, agents may take 2–4 `--check` turns on Step 1 to dial in exact
  modifier phrasing. All discovery turns will be counted and published.

## Reporting

All raw numbers, Run Monitor logs, final artifacts, and screenshots will be
saved under `artifacts/experiment-2/` (and `trio-experiment/runs/`) and
summarised here and on the site, **whichever way the result falls**.
