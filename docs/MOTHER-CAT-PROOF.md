# Mother pixel cat and real AI harness proof

Verified locally on 9 December 2026, using the unchanged Mother ISO from the
clock-language pilot. No Rust code, boot image, or language rules were changed
to create either cat. The added deliverable is `metal/prove-cat.py`, a local
QEMU proof with a scratch disk and a recording HTTP relay.

## Handwritten field

Mother loaded the existing `fields/cat.trio` as text after boot and held all
16 intentions. The real framebuffer shows a gray cat with pointed ears, pink
ear interiors and nose, gold eyes, and white whiskers. F2 Keep wrote both
`cat.trio` and `cat.png` to the scratch TRIOSTOR disk, with CRC verification
reported by Mother. This test used a new scratch disk, not a user's saved work.

## Real model field

Mother's endpoint was changed at runtime to a local recording relay. Mother
then received this request through its keyboard input:

> draw a cat face with pointed ears and eyes using at most 8 shapes

The relay forwarded Mother's own OpenAI-compatible request to the existing
LAN model without changing its body. It recorded the model response and
returned the response unchanged to Mother. There was no generated picture,
fixture fallback, source repair, extra instruction, or host-rendered preview
substituted for the model's answer.

The final run used `qwen4-35b-a3b-ud-q4_k_xl`. Its response completed normally
with 258 output tokens, 1,434 input tokens, and a relay-observed elapsed time
of 4.678 seconds. Mother accepted 8/8 intentions. The inspected framebuffer
shows a black round head, two pointed ears and green eyes with dark pupils,
on a gold ground. It is a simple, recognisable cat face, without a nose or
whiskers. All geometry and ink choices came from the returned Trio text.

## Evidence and correction

The final run passes 11 automated checks. The ISO SHA-256 stays unchanged
throughout the handwritten and real-model tests in one QEMU boot. Screenshots,
raw request, raw response, extracted field, serial witness and JSON report are
saved locally under `artifacts/metal/cat-proof/` and excluded from Git.

The first attempt captured too early: Mother's serial settlement message is
emitted before painting finishes, so that screenshot still showed the previous
cat. That attempt is retained under `artifacts/metal/cat-proof-early-capture/`.
The verifier now waits for paint time and checks that the actual picture area
changes. The whole test was rerun with the same prompt and unchanged binary;
the second capture was inspected. There were two real model calls across the
two attempts; each attempt records its own response. The first response took
8.281 seconds and had 258 output tokens. Neither was truncated or repaired.

## What this establishes

Mother can accept a drawing composed as Trio text after boot, including text
authored by the real LAN model, and draw it directly onto bare-metal pixels
using existing shape hands. No cat-specific implementation is required.

This is another proof of composition within the existing drawing vocabulary.
It does not implement Mother's proposed shared definition dictionary,
parameterized definitions, unbounded definition storage, or a new rule that
resolves arbitrary prose. The current drawing renderer still layers these
shapes in field order; this test does not establish order-independent drawing
semantics. Unsupported clauses must still be refused by the substrate.

The model runs on another LAN machine. Bare-metal Mother runs the request,
language-reading and rendering harness; the model weights are not resident
on the bare-metal guest.
