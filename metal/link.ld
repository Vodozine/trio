/* The bare image, as the machine sees it, in two parts.
   The low part runs where the BIOS puts it: the first 512 bytes at 0x7C00 (wake.s's boot
   sector), then .stage2 right after at 0x7E00 (the mark, the stamps, the 16-bit helpers).
   The high part is everything else (all of Rust's code and constants), linked to run at
   1 MB. In the file it follows the low part directly, 2048-aligned from the image start
   so both a disk (512-byte sectors) and a CD (2048-byte sectors) can find it by LBA.
   wake.s reads it through a bounce buffer at 0x20000 and lifts it above 1 MB with the
   BIOS's block move, 32 KB at a time, before long mode. */
ENTRY(_start)

SECTIONS
{
    . = 0x7C00;
    .boot : { KEEP(*(.boot)) }
    _boot_end = .;
    . = 0x7DFE;
    .signature : { SHORT(0xAA55) }

    . = 0x7E00;
    .stage2 : { KEEP(*(.stage2)) }       /* begins with a mark: is the low part already here? */
    _low_end = 0x7C00 + ALIGN(. - 0x7C00, 2048);

    /* One output section, so file offset and run address differ by one constant. */
    .high 0x100000 : AT(_low_end) {
        _high_start = .;
        *(.text .text.*)
        *(.rodata .rodata.*) *(.data.rel.ro .data.rel.ro.*) *(.got .got.*)
        *(.data .data.*)
        _high_end = .;
    }

    /* What is kept in memory only lives after the high part, clear of it. */
    .bss ALIGN(4096) (NOLOAD) : { __bss_start = .; *(.bss .bss.*) *(COMMON) . = ALIGN(16); __bss_end = .; }

    /DISCARD/ : { *(.eh_frame*) *(.comment) *(.note*) }
}

/* What wake.s and make-image.py need to know, as plain numbers. */
_rest_sectors   = (_low_end - 0x7E00) / 512;            /* the low part after the boot sector */
_high_offset    = _low_end - 0x7C00;                    /* bytes into the image file */
_high_off512    = _high_offset / 512;                   /* LBA on a disk (image starts at 0) */
_high_off2048   = _high_offset / 2048;                  /* sectors past the boot image on a CD */
_high_chunks    = (_high_end - _high_start + 32767) / 32768;

ASSERT(_boot_end <= 0x7DFE, "wake: the boot sector is over 510 bytes")
ASSERT(_low_end <= 0x20000, "the low part would reach the bounce buffer at 0x20000")
ASSERT(_high_start == 0x100000, "the high part must start at 1 MB")
ASSERT(__bss_end <= 0xC00000, "what is kept would reach the stack, which starts at 16 MB")
