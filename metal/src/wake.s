# wake — the first hand. The BIOS loads these 512 bytes to 0x7C00 and jumps here, in the
# 16-bit mode every PC starts in. This sector:
#   1. brings in the rest of the image, right after itself, unless it is already there
#      (a CD start loads it all; a disk start loads only this sector);
#   2. maps the first four gigabytes of memory to themselves (page tables at 0x1000-0x6FFF),
#      the fourth uncached, so a PCI card's registers near 0xFE00_0000 are reachable;
#   3. if the image is stamped for the canvas, asks the BIOS for pixels and its letters;
#   4. goes straight to 64-bit mode and calls kmain, the field's substrate.
# Nothing runs before or beside it. Interrupts stay off once it leaves the BIOS.

.section .boot, "awx"
.code16
.global _start
_start:
    cli
    xorw    %ax, %ax
    movw    %ax, %ds
    movw    %ax, %es
    movw    %ax, %ss
    movw    $0x7C00, %sp
    ljmp    $0, $1f                     # one known segment, whatever the BIOS used
1:
    movb    %dl, boot_drive
    sti

    # Is the rest already here? A CD start loads the whole image: its mark is at 0x7E00.
    cmpl    $0x4C41544D, 0x7E00         # "MTAL"
    je      loaded

    # A disk start: read the rest with the BIOS, 64 sectors at a time.
    movw    $_rest_sectors, %cx
    movw    $0x07E0, %bx                # segment of 0x7E00
read:
    testw   %cx, %cx
    jz      loaded
    movw    %cx, %di
    cmpw    $64, %di
    jbe     2f
    movw    $64, %di
2:
    movw    %di, dap_count
    movw    %bx, dap_segment
    pushw   %cx
    pushw   %bx
    pushw   %di
    movw    $dap, %si
    movb    $0x42, %ah
    movb    boot_drive, %dl
    int     $0x13
    popw    %di
    popw    %bx
    popw    %cx
    jc      disk_error
    movzwl  %di, %eax
    addl    %eax, dap_lba
    movw    %di, %ax
    shlw    $5, %ax                     # 512 bytes = 32 paragraphs
    addw    %ax, %bx
    subw    %di, %cx
    jmp     read

loaded:
    cmpl    $0x4C41544D, 0x7E00         # the mark must be here now
    jne     disk_error
    call    pixels_wake                 # while the BIOS is still here: pixels, if the field asks
    cli

    inb     $0x92, %al                  # the A20 line on: memory above 1 MB is itself
    orb     $2, %al
    andb    $0xFE, %al
    outb    %al, $0x92

    # Page tables: PML4 at 0x1000 -> PDPT at 0x2000 -> four PDs at 0x3000-0x6FFF,
    # 2048 pages of 2 MB: the first four gigabytes, each address itself.
    movw    $0x1000, %di
    xorl    %eax, %eax
    movw    $0x1800, %cx
    rep stosl
    movl    $0x2003, 0x1000
    movl    $0x3003, 0x2000
    movl    $0x4003, 0x2008
    movl    $0x5003, 0x2010
    movl    $0x6003, 0x2018
    movw    $0x3000, %di
    movl    $0x83, %eax                 # present, writable, 2 MB
    movw    $2048, %cx
3:
    cmpw    $0x6000, %di                # the fourth gigabyte is the PCI hole: uncached
    jb      6f
    orb     $0x18, %al
6:
    movl    %eax, (%di)
    addl    $0x200000, %eax
    addw    $8, %di
    loop    3b

    movl    $0xA0, %eax                 # PAE, global pages
    movl    %eax, %cr4
    movl    $0x1000, %edx
    movl    %edx, %cr3
    movl    $0xC0000080, %ecx           # EFER: long mode on
    rdmsr
    orl     $0x100, %eax
    wrmsr
    lgdtl   gdt_ptr
    movl    %cr0, %eax
    orl     $0x80000001, %eax           # paging and protection, together
    movl    %eax, %cr0
    ljmp    $0x08, $long_entry

disk_error:
    movw    $0x0E44, %ax                # "D" on the screen, through the BIOS: the rest could not be read
    xorw    %bx, %bx
    int     $0x10
4:
    hlt
    jmp     4b

.code64
long_entry:
    movw    $0x10, %ax
    movw    %ax, %ds
    movw    %ax, %es
    movw    %ax, %ss
    xorw    %ax, %ax
    movw    %ax, %fs
    movw    %ax, %gs
    movq    $0x1000000, %rsp            # the stack: down from 16 MB, above what is kept
    movq    $__bss_start, %rdi          # what is kept in memory only starts as nothing
    movq    $__bss_end, %rcx
    subq    %rdi, %rcx
    xorl    %eax, %eax
    rep stosb
    call    kmain
5:
    hlt
    jmp     5b

.balign 8
gdt:
    .quad   0
    .quad   0x00209A0000000000          # 64-bit code
    .quad   0x0000920000000000          # data
gdt_ptr:
    .word   gdt_ptr - gdt - 1
    .long   gdt

.balign 4
dap:
    .byte   16, 0
dap_count:
    .word   0
    .word   0                           # offset
dap_segment:
    .word   0
dap_lba:
    .long   1, 0
boot_drive:
    .byte   0

.section .stage2, "awx"
    .long   0x4C41544D                  # "MTAL": the rest of the image is here
.global stamp_pixels
stamp_pixels:
    .byte   0                           # make-image.py sets 1 when the field stands on the canvas

# pixels — still 16-bit, the BIOS still here. Only when the image is stamped:
#   the BIOS's own 8 x 16 letters (int 10h, 1130h) are copied to 0x70000;
#   VBE (int 10h, 4F00/4F01/4F02) is asked for 800 x 600, then 1024 x 768, then 640 x 480,
#   each at 32 bits with a linear framebuffer. The mode's answer stays at 0x71000, the
#   BIOS's own answer at 0x71100, and "PIXL" at 0x71200 says a mode really was set.
#   Without that mark the screen stays text, and kmain says so.
.code16
pixels_wake:
    pushw   %ds
    pushw   %es
    movw    $0x7000, %ax
    movw    %ax, %es
    movl    $0, %es:0x1200              # nothing is claimed until a mode is on
    cmpb    $0, stamp_pixels
    je      9f

    pushw   %bp                         # the letters
    movw    $0x1130, %ax
    movb    $6, %bh
    int     $0x10                       # ES:BP: 256 glyphs, 16 bytes each
    movw    %bp, %si
    popw    %bp
    pushw   %es
    popw    %ds
    movw    $0x7000, %ax
    movw    %ax, %es
    xorw    %di, %di
    movw    $2048, %cx
    cld
    rep movsw
    xorw    %ax, %ax
    movw    %ax, %ds

    movl    $0x32454256, %es:0x1100     # "VBE2": ask for the 2.0 answer
    movw    $0x1100, %di
    movw    $0x4F00, %ax
    int     $0x10
    cmpw    $0x004F, %ax
    jne     9f
    movw    $sizes, %bx
1:
    cmpw    $0, (%bx)
    je      9f                          # no size we ask for is offered: text stays
    movw    $0x7000, %ax
    movw    %ax, %es
    movw    %es:0x110E, %si             # the BIOS's list of modes, a far pointer
    movw    %es:0x1110, %ax
    movw    %ax, mode_seg
2:
    movw    mode_seg, %ax
    movw    %ax, %fs
    movw    %fs:(%si), %cx
    cmpw    $0xFFFF, %cx
    je      5f
    addw    $2, %si
    pushw   %si
    pushw   %bx
    pushw   %cx
    movw    $0x7000, %ax
    movw    %ax, %es
    movw    $0x1000, %di
    movw    $0x4F01, %ax
    int     $0x10
    popw    %cx
    popw    %bx
    popw    %si
    cmpw    $0x004F, %ax
    jne     2b
    movw    $0x7000, %ax
    movw    %ax, %es
    movw    %es:0x1000, %ax
    andw    $0x91, %ax                  # supported, graphics, linear framebuffer
    cmpw    $0x91, %ax
    jne     2b
    cmpb    $32, %es:0x1019
    jne     2b
    movw    %es:0x1012, %ax
    cmpw    (%bx), %ax
    jne     2b
    movw    %es:0x1014, %ax
    cmpw    2(%bx), %ax
    jne     2b
    movw    %cx, %bx                    # this one: on, and linear
    orw     $0x4000, %bx
    movw    $0x4F02, %ax
    int     $0x10
    cmpw    $0x004F, %ax
    jne     9f
    movw    $0x7000, %ax
    movw    %ax, %es
    movl    $0x4C584950, %es:0x1200     # "PIXL"
    jmp     9f
5:
    addw    $4, %bx
    jmp     1b
9:
    popw    %es
    popw    %ds
    ret

sizes:
    .word   800, 600, 1024, 768, 640, 480, 0
mode_seg:
    .word   0
.code64
