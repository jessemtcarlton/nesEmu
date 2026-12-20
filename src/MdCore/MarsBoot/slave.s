; BeamRacer's 32X slave SH-2 boot program (1 KB at 00000000h of the slave's space).
; Purges and enables its cache, waits for the master's "M_OK" (the initial data is then in SDRAM), writes "S_OK" to
; communication words 2-3 (figure 5.3: then straight on to the application), sets VBR from the header, the stack from the
; game's vector table (entry 1, when it lies in SDRAM) and jumps to the slave start address with interrupts masked.
        .include "common.s"
        .org 0
        .long start, 0x0603F800         ; power-on reset: PC, SP
        .long start, 0x0603F800         ; manual reset: PC, SP
        .fill 124, idle                 ; every other vector: stop

start:
        mov.l ccr_addr,r1
        mov #CCR_ON,r0
        mov.b r0,@r1

        mov.l sys_addr,r9
        mov.l m_ok,r1
@wait_master:
        mov.l @(COMM0,r9),r0
        cmp/eq r1,r0
        bf @wait_master

        mov.l s_ok,r0
        mov.l r0,@(COMM4,r9)

        mov.l hdr_addr,r8
        mov.l @(HDR_SVBR,r8),r1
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
        mov.l @(HDR_SPC,r8),r1
        jmp @r1
        ldc r9,gbr                      ; GBR left at the system registers (games read them through GBR without setting it)

idle:
        bra idle
        nop

        .align 4
ccr_addr:   .long CCR
hdr_addr:   .long HDR
sys_addr:   .long SYS
m_ok:       .long M_OK
s_ok:       .long S_OK
stack:      .long 0x0603F800

        .assert * <= 0x400, "the slave program is larger than 1 KB"
        .org 0x3FF
        .byte 0
