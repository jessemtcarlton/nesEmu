; BeamRacer's PlayStation BIOS: the kernel, the RAM image of 00000000h..DF7Fh (copied there by rom.s at reset), assembled at
; its KSEG0 addresses (80000000h and up). The fixed places are those of psx-spx "BIOS RAM Map": the exception vector at 80h,
; the A0h / B0h / C0h vectors, the table of tables at 100h, the boot argument at 180h, the A(nnh) table at 200h, the
; exception handler at C80h (the vector's code names that address, as the RAM map's garbage area shows), kernel memory at
; E000h. The rest is BeamRacer's own layout.
        .include "defs.s"
        .org K0

        ; the garbage area: a copy of the exception vector whose first word is smashed to 3 (psx-spx "Garbage Area at
        ; Address 00000000h": R-Types needs the halfword at 0 non-zero, Fade to Black reads the byte at 5)
        .word 0x00000003, 0x275A0000 + EXC_HANDLER, 0x03400008, 0
        .org K0 + RAM_MB
        .word 2, 0, 0xFF

        .org K0 + EXC_VECTOR
exc_vector:
        lui k0, 0
        addiu k0, k0, EXC_HANDLER
        jr k0
        nop

        .org K0 + 0xA0
        j dispatch_a
        nop
        .org K0 + 0xB0
        j dispatch_b
        nop
        .org K0 + 0xC0
        j dispatch_c
        nop

        ; the table of tables: ExCB, PCB, TCB and EvCB are set by SetConf; FCB and DCB are fixed
        .org K0 + TABLES
        .fill 16, 0
        .org K0 + T_FCB
        .word fcb_table, FCB_SIZE * FCB_COUNT
        .org K0 + T_DCB
        .word dcb_table, DCB_SIZE * DCB_COUNT

        .org K0 + A_TABLE
        .include "atable.s"

        .org K0 + KERNEL_ENTRY
        j kernel_init
        nop

; the dispatchers: the function's address from its table (t1 is kept). The B and C tables lie below 8000h, so their
; low halves address them from register zero's KUSEG mirror.
dispatch_a:
        sll t1, t1, 2
        lw t0, A_TABLE(t1)
        srl t1, t1, 2
        jr t0
        nop
dispatch_b:
        sll t1, t1, 2
        lw t0, lo(b_table)(t1)
        srl t1, t1, 2
        jr t0
        nop
dispatch_c:
        sll t1, t1, 2
        lw t0, lo(c_table)(t1)
        srl t1, t1, 2
        jr t0
        nop

        .include "init.s"
        .assert * <= K0 + EXC_HANDLER, "the code before the exception handler is too long"

        .org K0 + EXC_HANDLER
        .include "exception.s"

        ; the C(nnh) table, followed by the B(nnh) table (psx-spx: C(80h) and up mirror B(00h) and up)
        .align 4
        .include "bctables.s"
        .assert * <= K0 + 0x8000, "the B and C tables must lie below 8000h"
        .include "events.s"
        .include "threads.s"
        .include "timers.s"
        .include "heap.s"
        .include "libc.s"
        .include "gpu.s"
        .include "files.s"
        .include "boot.s"
        .include "pad.s"
        .include "data.s"
        .assert * <= K0 + PATCH_AREA, "the kernel runs into the area left to games"
KERNEL_END:
