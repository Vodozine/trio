ENTRY(trio_entry)
SECTIONS
{
  . = 0;
  .text : { KEEP(*(.text.entry)) *(.text .text.*) *(.rodata .rodata.*) }
  .data : { *(.data .data.*) *(.bss .bss.*) *(.got .got.*) *(.tdata*) *(.tbss*) }
  /DISCARD/ : { *(.comment) *(.note*) *(.eh_frame*) }
}
