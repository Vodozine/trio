"""Builds a version-1 Trio native ship (docs/HARBOUR-NATIVE-AGREEMENT.md).

  python build_ship.py <source.rs> <out.trioshp> [--cfg NAME] [--scratch N] [--stack N]

Compiles the module alone for x86_64-unknown-none (no OS), links it at address 0,
then REFUSES output that has writable data, relocations, dynamic sections, TLS or
an entry anywhere but payload offset 0. The flat payload is the .text section only.
Prints the package SHA-256. Mother is never rebuilt by this tool."""
import argparse, hashlib, os, struct, subprocess, sys, tempfile
from pathlib import Path

HEADER = struct.Struct('<8sIHHQQQQ16s')
assert HEADER.size == 64


def sections(elf):
    if elf[:4] != b'\x7fELF' or elf[4] != 2 or elf[5] != 1:
        raise SystemExit('refused: not a 64-bit little-endian ELF')
    machine = struct.unpack_from('<H', elf, 18)[0]
    if machine != 62:
        raise SystemExit('refused: not x86-64')
    shoff, = struct.unpack_from('<Q', elf, 40)
    shentsize, shnum, shstrndx = struct.unpack_from('<HHH', elf, 58)
    raw = [struct.unpack_from('<IIQQQQIIQQ', elf, shoff + i * shentsize) for i in range(shnum)]
    strtab = raw[shstrndx]
    names = elf[strtab[4]:strtab[4] + strtab[5]]
    out = {}
    for name, kind, flags, addr, off, size, link, info, align, entsize in raw:
        label = names[name:names.index(b'\0', name)].decode()
        out[label] = dict(kind=kind, flags=flags, addr=addr, off=off, size=size, link=link, entsize=entsize)
    return out


def symbol(elf, secs, wanted):
    sym = secs.get('.symtab')
    if not sym:
        raise SystemExit('refused: no symbol table to locate the entry')
    shoff, = struct.unpack_from('<Q', elf, 40)
    shentsize = struct.unpack_from('<H', elf, 58)[0]
    link = struct.unpack_from('<IIQQQQIIQQ', elf, shoff + sym['link'] * shentsize)
    strtab = elf[link[4]:link[4] + link[5]]
    for i in range(sym['size'] // 24):
        name, info, other, shndx, value, size = struct.unpack_from('<IBBHQQ', elf, sym['off'] + i * 24)
        if strtab[name:strtab.index(b'\0', name)] == wanted:
            return value
    raise SystemExit('refused: entry symbol missing')


def symbols(elf, secs):
    sym = secs.get('.symtab')
    if not sym:
        return []
    shoff, = struct.unpack_from('<Q', elf, 40)
    shentsize = struct.unpack_from('<H', elf, 58)[0]
    link = struct.unpack_from('<IIQQQQIIQQ', elf, shoff + sym['link'] * shentsize)
    strtab = elf[link[4]:link[4] + link[5]]
    names = []
    for i in range(sym['size'] // 24):
        name = struct.unpack_from('<I', elf, sym['off'] + i * 24)[0]
        names.append(strtab[name:strtab.index(b'\0', name)].decode(errors='replace'))
    return names


PANIC_MARKS = ('panic', 'rust_begin_unwind', 'index_len_fail', 'index_order_fail', 'unwrap_failed', 'expect_failed')


def build(source, out, cfg, scratch, stack, no_panic=False, direct_calls=False):
    here = Path(__file__).resolve().parent
    script = Path(source).resolve().parent / 'module.ld'
    with tempfile.TemporaryDirectory() as tmp:
        elf_path = Path(tmp) / 'module.elf'
        cmd = ['rustc', '--edition', '2021', '--crate-type', 'bin', '--target', 'x86_64-unknown-none',
               '-C', 'panic=abort', '-C', 'opt-level=2', '-C', 'relocation-model=pic',
               '-C', 'code-model=small', '-C', 'link-arg=-T' + str(script),
               '-C', 'link-arg=--no-pie', '-C', 'link-arg=--build-id=none',
               '-o', str(elf_path), str(source)]
        for c in cfg:
            cmd += ['--cfg', c]
        env = dict(os.environ)
        if direct_calls:
            # Calls the compiler lowers to library routines (memcpy, memset) otherwise go
            # through a GOT this target never relaxes; -Z plt=yes makes them direct rel32
            # calls resolved inside the payload. Unstable flag, enabled for this build only.
            cmd += ['-Z', 'plt=yes']
            env['RUSTC_BOOTSTRAP'] = '1'
        subprocess.run(cmd, check=True, env=env)
        elf = elf_path.read_bytes()
    secs = sections(elf)
    for name, s in secs.items():
        if name.startswith(('.rela', '.rel.')) or name in ('.dynamic', '.dynsym', '.interp', '.got', '.got.plt', '.plt'):
            if s['size']:
                raise SystemExit(f'refused: {name} present ({s["size"]} bytes) - relocations/imports are not version 1')
        if name in ('.tdata', '.tbss') and s['size']:
            raise SystemExit('refused: thread-local storage')
    if secs.get('.data', {}).get('size', 0):
        raise SystemExit(f'refused: writable data/bss/got ({secs[".data"]["size"]} bytes); state belongs in scratch')
    text = secs['.text']
    if text['addr'] != 0:
        raise SystemExit('refused: payload not linked at 0')
    if no_panic:
        found = sorted({n for n in symbols(elf, secs) if any(m in n for m in PANIC_MARKS)})
        if found:
            raise SystemExit('refused: a panic path is linked into the payload: ' + ', '.join(found[:6]))
    entry = symbol(elf, secs, b'trio_entry')
    if entry != 0:
        raise SystemExit(f'refused: entry at {entry}, expected 0')
    payload = elf[text['off']:text['off'] + text['size']]
    header = HEADER.pack(b'TRIOSHP1', 1, 0x8664, 0, len(payload), entry, scratch, stack, b'\0' * 16)
    package = header + payload
    Path(out).parent.mkdir(parents=True, exist_ok=True)
    Path(out).write_bytes(package)
    digest = hashlib.sha256(package).hexdigest()
    print(f'{out}: {len(package)} bytes, payload {len(payload)}, sha256 {digest}')
    return digest


if __name__ == '__main__':
    p = argparse.ArgumentParser()
    p.add_argument('source'); p.add_argument('out')
    p.add_argument('--cfg', action='append', default=[])
    p.add_argument('--scratch', type=int, default=16)
    p.add_argument('--stack', type=int, default=4096)
    p.add_argument('--no-panic', action='store_true', help='refuse a payload with any panic path linked in')
    p.add_argument('--direct-calls', action='store_true', help='compile library calls as direct calls (see build())')
    a = p.parse_args()
    build(a.source, a.out, a.cfg, a.scratch, a.stack, a.no_panic, a.direct_calls)
