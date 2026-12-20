; BeamRacer's 32X master SH-2 boot program (2 KB at 00000000h of the master's space).
; At power-on the SH-2s are held in reset until the Mega Drive's initial program releases them; then this program:
;   1. purges and enables the cache;
;   2. sums the cartridge's words from 200h to the end its header gives (the Mega Drive header checksum) and writes the
;      sum to communication word 8, where the cartridge's initial program on the Mega Drive side looks for it;
;   3. copies the cartridge's initial data (user header: source, destination, size) to SDRAM;
;   4. writes "M_OK" to communication word 0 (figure 5.2 goes straight on to the application: synchronising with the
;      Mega Drive side, which clears the word, is the application's business);
;   5. sets VBR from the header, the stack from the game's vector table (entry 1, when it lies in SDRAM) and jumps to the
;      master start address with interrupts masked.
; There is no security check: the cartridge's initial program is run as it is.
        .include "common.s"
        .org 0
        .long start, 0x06040000         ; power-on reset: PC, SP
        .long start, 0x06040000         ; manual reset: PC, SP
        .fill 124, idle                 ; every other vector: stop

start:
        mov.l ccr_addr,r1
        mov #CCR_ON,r0
        mov.b r0,@r1
        mov.l sys_addr,r9

        ; the checksum: words 200h up to the header's end address (at most the 4 MB window), through the cache
        mov.l romend_addr,r1
        mov.l @r1,r4
        add #1,r4
        mov.l rom_max,r0
        cmp/hi r0,r4
        bf @end_ok
        mov r0,r4
@end_ok:
        mov.l cart_cached,r5
        mov #2,r3
        shll8 r3
        mov #0,r6
@sum:
        mov r3,r0
        mov.w @(r0,r5),r1
        add #2,r3
        cmp/hs r4,r3
        bf/s @sum
        add r1,r6
        mov r9,r1
        add #COMM8,r1
        mov.w r6,@r1

        ; the initial data load, a long at a time
        mov.l hdr_addr,r8
        mov.l @(HDR_SRC,r8),r2
        mov.l cart_addr,r0
        add r0,r2
        mov.l @(HDR_DST,r8),r3
        mov.l sdram_addr,r0
        add r0,r3
        mov.l @(HDR_SIZE,r8),r4
        shlr2 r4
        tst r4,r4
        bt @done
@copy:
        mov.l @r2+,r0
        mov.l r0,@r3
        dt r4
        bf/s @copy
        add #4,r3
@done:
        ; tell the Mega Drive side
        mov.l m_ok,r0
        mov.l r0,@(COMM0,r9)

        ; hand over: VBR, the stack, the start address
        mov.l @(HDR_MVBR,r8),r1
        ldc r1,vbr
        mov.l @(4,r1),r15
        mov r15,r0
        shlr16 r0
        shlr8 r0
        mov #0xDF,r2
        and r2,r0
        cmp/eq #6,r0
        bt @stack_ok
        mov.l stack,r15
@stack_ok:
        mov.l @(HDR_MPC,r8),r1
        jmp @r1
        ldc r9,gbr                      ; GBR left at the system registers (games read them through GBR without setting it)

idle:
        bra idle
        nop

        .align 4
ccr_addr:   .long CCR
hdr_addr:   .long HDR
cart_addr:  .long CART
sdram_addr: .long SDRAM
sys_addr:   .long SYS
m_ok:       .long M_OK
romend_addr: .long CART + 0x1A4
rom_max:    .long 0x400000
cart_cached: .long 0x02000000
stack:      .long 0x06040000

        .assert * <= 0x800, "the master program is larger than 2 KB"
        .org 0x7FF
        .byte 0
