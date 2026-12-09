# First native environment agreement

Status update, 9 December 2026: implemented on both hosts for the trusted,
cooperative CRC-32 proof. Windows: `substrate/Native.cs`, `substrate/Harbour.cs`,
`tools/test-harbour.ps1`. Metal: `metal/src/ship.rs`, `metal/src/native.rs`,
`metal/src/harbour.rs`, `metal/prove-harbour.py`. The environment is a Mother-held
definition (`[mother.name]`) and ships are named by the Keep (`[harbour.name]`); see
GRAMMAR.md, "environments in Mother, ships in the harbour". The earlier build-time
proof hook is retired. Still not done: no hardware isolation, no video decoder.
The original proposal follows unchanged.

Status: proposed implementation contract, 9 December 2026. Native modules are
the user-selected direction. The loader, entry hand and environment grammar
described here are not implemented. Existing external HTTP frame delivery still
works. This document defines the next small proof, not a claim that FFmpeg runs
locally today.

## Responsibilities

The Trio field describes which module is paired with which environment, the
working-memory allowance, the input material and the result destination.
Mother's substrate implements loading, memory ownership, entry, result checking
and release. The separately compiled Harbour module performs computation.

The environment must eventually be a reusable definition held by Mother.
Her current shared numeric/text definitions cannot yet instantiate environments
or native modules. No new Trio syntax is certified by this design document.

This extends the earlier external-only Harbour decision. External ships keep
their HTTP gangway; a local ship receives an explicit native interface. Both
remain separate cargo with a brace reporting what they ask for, what their
cargo is and what they can do. Only the user's own Keep docks permanent cargo.

## First execution target

Use a deliberately narrow x86-64, little-endian, position-independent module.
Windows and metal execute the same module bytes with the Microsoft x64 calling
convention, explicitly selected on metal. This is a function-call convention,
not a dependency on Windows system calls. Rust exposes it as `extern "win64"`.
The Windows host must be a 64-bit process.

One entry takes a pointer to a fixed-layout call record and returns a 32-bit
status. The caller supplies the required stack alignment and shadow space;
the module preserves the convention's nonvolatile registers. There is no Rust
native ABI, managed-object ABI, exception unwinding or compiler-owned object
crossing the boundary.

No OS imports, dynamic linker, relocations, TLS variables, writable global
state, constructors, system calls or direct device access belong to version 1.
Position-independent constants may live in the immutable code payload; mutable
state lives in the supplied scratch buffer. The first proof uses integer code;
its disassembly must establish that it does not assume unsupported processor
features or an unprepared floating-point/SIMD environment.

This deliberately limits which compiled libraries fit the first loader.
A substantial codec may need a larger interface, allocator or additional
compiler-runtime support. It must name those requirements before admission.

## Package and loader

A small 64-byte header precedes a flat payload. All integers in the header are
unsigned little-endian. These are a proposed version-1 wire layout:

| Offset | Bytes | Meaning |
|---|---|---|
| 0 | 8 | Magic: `TRIOSHP1` |
| 8 | 4 | Interface version: 1 |
| 12 | 2 | Architecture: x86-64 (`0x8664`) |
| 14 | 2 | Flags: zero in version 1 |
| 16 | 8 | Payload byte length |
| 24 | 8 | Entry offset within payload |
| 32 | 8 | Required scratch bytes |
| 40 | 8 | Required stack allowance |
| 48 | 16 | Reserved: zero |

The brace/kept cargo record names the SHA-256 of the whole package. Hash matching
establishes byte identity with that selected cargo; it does not establish that
arbitrary native code behaves correctly.

Before entry, the loader checks exact file length, magic, version, architecture,
flags, reserved fields, arithmetic overflow, entry offset and available memory.
The scratch/stack requirements must fit the environment's actual grant. Failed
validation performs no entry. The loader copies the payload into its owned code
region and zeroes scratch before Start. Alignment comes from the host allocation,
not a guessed physical address in the package.

There are no baked-in load addresses, imports or relocation tables. The build
tool must reject output needing them. Package-size and arena limits are explicit
implementation resource budgets, never silent truncation or language ceilings.

Source acquisition is separate from execution. For the first proof the module
is supplied as separate cargo on a fresh test disk before boot, then read and
loaded after boot. No module bytes are included in the Mother executable/ISO.
The disk and network loaders must not be confused: this proof needs no network.

## Call record and memory ownership

The proposed call record is 120 bytes, aligned to eight bytes. Every pointer is
an explicit 64-bit address in the receiving process/machine. The implementation
must assert these offsets on both hosts; it must not rely on default C# packing.

| Offset | Type | Meaning |
|---|---|---|
| 0 | u32 | Interface version, 1 |
| 4 | u32 | Record size, 120 |
| 8 | u32 | Operation: Start=1, Step=2, Stop=3 |
| 12 | u32 | Flags: Step bit 0 means final input; all other bits zero |
| 16 | u64 | Input address |
| 24 | u64 | Input byte length |
| 32 | u64 | Output address |
| 40 | u64 | Output capacity |
| 48 | u64 | Scratch address |
| 56 | u64 | Scratch capacity |
| 64 | u64 | Input bytes consumed, returned by module |
| 72 | u64 | Output bytes written, returned by module |
| 80 | u64 | Scratch state bytes used, returned by module |
| 88 | u64 | Work allowance for this call, supplied by Mother |
| 96 | u64 | Work performed, returned by module |
| 104 | u64 | Reserved, zero |
| 112 | u64 | Reserved, zero |

Mother owns all buffers and keeps them disjoint. Input is read-only by agreement;
output and scratch are writable within their grants. A zero-length buffer may
have a zero address. No address remains valid after its grant ends. The module
does not allocate or free Mother-owned memory. Version 1 has no host callbacks;
it uses the three explicit buffers. Scratch persists across calls until Stop
returns. Input and output grants may change between Step calls. Persistent
scratch state uses offsets rather than retaining expired input/output pointers.

Only the three returned counts and work-performed field may change in the call
record. Mother zeroes returned counts before each entry and checks all returned
counts, status and unchanged fields before accepting output. A module reporting
invalid counts is refused; those checks cannot repair a native memory overwrite
that has already happened.

## Start, Step, Stop

1. **Start:** initialize state in zeroed scratch. No input consumption or output
   publication. Failure ends the instance and releases its owned storage.
2. **Step:** consume some of the granted input and produce some output, within
   the supplied work allowance. State continues in scratch. Mother validates
   the result before publishing any output or calling again. Input-final bit 0
   means this buffer ends the source; it may accompany an empty final buffer.
   Start/Stop flags must be zero. Unsupported flag bits are refused.
3. **Stop:** drop logical state and return. It is valid after any returning
   Step, including an error. It requires no input/output grant and must be
   idempotent for initialized state. Once it returns, Mother clears/releases
   scratch and module allocations. It retains no callable entry into freed code.

Status 0 means success/completion. Step may also return 1 (yield), 2 (more input
needed) or 3 (more output room needed), with checked counts. Start and Stop
accept only status 0 as success. The high bit marks a module-reported error;
other statuses are unsupported. Zero-progress yields and repeated requests with
no possible progress are refused by the scheduler between calls.

Each module must define its work unit; the first module uses one input byte.
Work allowance is cooperative, not a hardware time limit. It cannot forcibly
interrupt a native call that does not return. Timeouts in the external proof
runner do not count as a timeout facility implemented in Mother.

## Actual enforcement boundary

The current metal substrate runs with broad privileged identity-mapped memory.
It has no user-mode module isolation, protected module address spaces or native
fault/preemption boundary. Version 1 is therefore a **trusted, cooperative
native-module proof**. Field grants describe and govern cooperating modules;
they do not sandbox arbitrary downloaded executables.

The loader must validate before calling, and the substrate must confine unsafe
native entry/allocation operations to a reviewed hand. No language reader or
environment definition casts arbitrary bytes to executable pointers.

Future untrusted cargo needs an additional enforceable execution boundary.
That work must be explicit before claiming containment, cancellation of hung
code, or safe execution of arbitrary downloaded packages. On today's metal,
a module that corrupts memory or never returns may require restarting Mother.

## Environment lifetime and resource refusal

Code, scratch, stack and output space come from separately accounted grants.
Metal must reserve verified available RAM without overlapping Mother, her stack,
devices or framebuffer; mapping an address does not prove that RAM exists there.
Windows supplies appropriate native allocations. Code/data permission differences
must be reported honestly: the current metal page tables do not enforce separate
write/execute permissions for module regions.

The environment says how much it can supply; the module says how much it needs.
Insufficient room, unsupported facilities or incompatible module versions are
named refusals. Native code is never silently run with a smaller grant. A later
codec allocator can suballocate inside an agreed arena or add a versioned host
facility; it is not implicitly available in version 1.

## First proof and acceptance

Use an independently compiled streaming CRC-32 module. It consumes input bytes
in bounded Steps and returns the four checksum bytes. It exercises local
execution, real input/output, persistent scratch and yielding without requiring
a video codec before its environment exists.

The proof must establish:

- A separate, hashed package is loaded after boot from a fresh scratch disk.
  A second independently compiled test variant (different checksum output byte
  order) changes the checked result without rebuilding Mother. Both have their
  own expected hashes; changing bytes under an old hash must instead refuse.
- The same package bytes run on 64-bit Windows and bare metal with the same
  versioned call-record layout and entry convention.
- Several input sizes, including empty input and uneven chunks, agree with an
  independent host CRC implementation. Different work allowances change the
  number of yields while preserving the result.
- Wrong architecture/version, truncation, changed hash, insufficient scratch,
  out-of-range entry and invalid returned counts produce named refusals.
- Start/Step/Stop and a second fresh instance demonstrate state reset and reuse
  of released grants. Allocation accounting and clear/reset checks support the
  release claim; a log message alone does not.
- The metal proof boots without a network device or external decoder process.
  No unchanged FFmpeg, Linux or Windows executable is claimed supported.
- At least one live Trio environment field drives the grant and changes the
  available working memory without a Mother rebuild. Insufficient grants refuse
  before module entry. Its new grammar is implemented and proved on both hosts.

Only after this proof should a decoder be adapted to the interface. Package
downloads, a richer storage catalog, USB and general OS-binary compatibility
remain separate tasks.

## First decoder (9 December 2026)

`harbour-native/mjpeg/mjpeg.rs` is the first decoder on this interface: Motion JPEG
in AVI (baseline/extended Huffman, 8-bit, 1 or 3 components, sampling 1-2, restart
intervals), libjpeg's integer IDCT, nearest-neighbour chroma. Its named input is
`TRIOREQ1` + u64 time in ms + the clip; it asks for output room (status 3) once the
frame is located and writes one canonical BMP. Errors are `0x80000010`-`0x80000017`
(no request, container, no rate, beyond the clip, frame room, malformed JPEG,
unsupported, pixels).

A panic inside a ship would hang its host, so `build_ship.py --no-panic` refuses any
linked panic symbol, and `--direct-calls` passes `-Z plt=yes` (through
`RUSTC_BOOTSTRAP=1`, an unstable flag) so `memcpy`/`memset` are called directly rather
than through a GOT the loader refuses. Proof: `tools/test-decode.ps1`,
`metal/prove-decode.py`.

## Technical references

- [Microsoft x64 calling convention](https://learn.microsoft.com/en-us/cpp/build/x64-calling-convention?view=msvc-170)
  specifies register arguments, shadow space, stack alignment and preservation.
- [Rust external ABI reference](https://doc.rust-lang.org/reference/items/external-blocks.html)
  distinguishes explicit calling conventions from Rust's unstable native ABI.

Those references specify calling conventions, not the proposed Trio package,
environment grammar, buffer protocol or lifetime rules above.
