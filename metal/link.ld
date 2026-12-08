/* The bare image, as the machine sees it. The BIOS puts the first 512 bytes at 0x7C00
   and runs them; that sector (wake.s) brings in the rest, right after it at 0x7E00. */
ENTRY(_start)

SECTIONS
{
    . = 0x7C00;
    .boot : { KEEP(*(.boot)) }
    _boot_end = .;
    . = 0x7DFE;
    .signature : { SHORT(0xAA55) }

    . = 0x7E00;
    .stage2 : { KEEP(*(.stage2)) }       /* begins with a mark: is the rest already here? */
    .text   : { *(.text .text.*) }
    .rodata : { *(.rodata .rodata.*) *(.data.rel.ro .data.rel.ro.*) *(.got .got.*) }
    .data   : { *(.data .data.*) }
    . = ALIGN(512);
    _image_end = .;

    /* What is kept in memory only lives above 1 MB (A20 is on), clear of the BIOS and the
       image: network rings and the stack need more room than the low 640 KB can spare. */
    .bss 0x100000 (NOLOAD) : { __bss_start = .; *(.bss .bss.*) *(COMMON) . = ALIGN(16); __bss_end = .; }

    /DISCARD/ : { *(.eh_frame*) *(.comment) *(.note*) }
}

_rest_sectors = (_image_end - 0x7E00) / 512;
ASSERT(_boot_end <= 0x7DFE, "wake: the boot sector is over 510 bytes")
ASSERT(_image_end <= 0x70000, "the image would reach past what the BIOS can load below 0x80000")
ASSERT(__bss_end <= 0xC00000, "what is kept would reach the stack, which starts at 16 MB")
