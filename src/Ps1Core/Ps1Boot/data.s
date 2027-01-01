; The kernel's variables, with their values at reset (the whole kernel image is copied from the ROM at reset).

        .align 16
; the heaps: start, end
uheap:          .word 0, 0
kheap:          .word 0, 0

; the exit after the interrupt chains (HookEntryInt), and the default: ReturnFromException on the exception stack (a setjmp
; buffer: ra, sp, fp, s0..s7, gp)
exit_ptr:       .word default_exit
default_exit:   .word return_from_exception, exc_stack_top, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0
ioabort_buf:    .word syserr, boot_stack_top, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0

; ChangeClearRCnt's flags for timer 0, 1, 2 and the vertical blank (all 1: what SCPH-1001 returns, run as a black box), SetIrqAutoAck's for IRQ 0..10
clear_rcnt:     .word 1, 1, 1, 1
auto_ack:       .fill 11, 0
; the default interrupt handler's event classes for IRQ 0..10 (psx-spx "Default IRQ Handler Events")
def_int_class:  .word 0xF0000001, 0xF0000002, 0xF0000003, 0xF0000004, 0xF0000005, 0xF0000006, 0xF0000006, 0xF0000008
                .word 0xF000000B, 0xF0000009, 0xF000000A

; the kernel's chain elements: next, second function, first function, unused
chain_elements:
el_syscall:     .word 0, 0, 0, 0
el_timer0:      .word 0, 0, 0, 0
el_timer1:      .word 0, 0, 0, 0
el_timer2:      .word 0, 0, 0, 0
el_vblank:      .word 0, 0, 0, 0
el_defint:      .word 0, 0, 0, 0
chain_elements_end:
el_padcard:     .word 0, 0, 0, 0

; the C library's state
rand_seed:      .word 0                 ; (unverified start value)
strtok_ptr:     .word 0
strtok_buf:     .res 0x100

; the pads: the buffers of InitPAD2 (pad 1, pad 2), the bytes to send (SetPadOutput), PAD_init2's buffers and button_dest
pad_buf1:       .word 0, 0, 0, 0
pad_enable:     .word 0
clear_pad:      .word 1                 ; (unverified default)
padcard_queued: .word 0
button_dest:    .word 0
pad_kbuf1:      .res 0x22
pad_kbuf2:      .res 0x22
        .align 4
card_find_mode: .word 0

; the CD-ROM events of _96_init
cd_specs:       .word 0x10, 0x20, 0x40, 0x80, 0x8000, 0
cd_events:      .word 0, 0, 0, 0, 0

; the boot: the executable's header (bytes 10h..4Bh) and name (SYSTEM.CNF's BOOT, written by the C# side)
exec_header:    .res 0x40
boot_name:      .res 0x80

; the file and device control blocks (psx-spx "BIOS Control Blocks"), kept by the C# side
fcb_table:      .res FCB_SIZE * FCB_COUNT
dcb_table:      .res DCB_SIZE * DCB_COUNT
device_names:   .asciz "tty"
                .asciz "CONSOLE"
                .asciz "cdrom"
                .asciz "CD-ROM"
                .asciz "bu"
                .asciz "MEMORY CARD"
        .align 4

; the stacks
                .res 0x400
exc_stack_top:
                .res 0x400
boot_stack_top:
