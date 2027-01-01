; BeamRacer's PlayStation BIOS: the code at the reset vector (BFC00000h, run from the ROM).
; It sets the memory control registers and the cache control to the values psx-spx "Memory Control" gives as the usual
; ones, copies the kernel's RAM image (ROM_KERNEL, KERNEL_SIZE bytes) to 00000000h and the shell to 80030000h, and starts
; the kernel at KERNEL_ENTRY in KSEG0. KERNEL_SIZE and SHELL_SIZE come from the kernel's and the shell's assembly.
        .include "defs.s"
        .org ROM

reset:
        j setup                         ; past the header and the boot exception vector
        nop

        ; the ROM header (psx-spx "BIOS ROM Header/Footer"): the kernel's BCD date, the console type, the maker's string
        .org ROM + 0x100
        .word 0x20261231
        .word 3
        .asciz "BeamRacer PlayStation kernel"

        ; an exception while BEV is set (none is expected: SR clears it at once): stop here
        .org ROM + 0x180
boot_exception:
        b boot_exception
        nop

        .org ROM + 0x200
setup:
        lui t0, hi(IO)
        li t1, 0x1F000000
        sw t1, MEM_EXP1_BASE(t0)
        li t1, 0x1F802000
        sw t1, MEM_EXP2_BASE(t0)
        li t1, 0x0013243F
        sw t1, MEM_EXP1_DELAY(t0)
        li t1, 0x00003022
        sw t1, MEM_EXP3_DELAY(t0)
        li t1, 0x0013243F
        sw t1, MEM_BIOS_DELAY(t0)
        li t1, 0x200931E1
        sw t1, MEM_SPU_DELAY(t0)
        li t1, 0x00020843
        sw t1, MEM_CD_DELAY(t0)
        li t1, 0x00070777
        sw t1, MEM_EXP2_DELAY(t0)
        li t1, 0x00031125
        sw t1, MEM_COM_DELAY(t0)
        li t1, 0x00000B88
        sw t1, RAM_SIZE(t0)
        li t0, CACHE_CONTROL
        li t1, 0x0001E988
        sw t1, 0(t0)
        mtc0 zero, 12                   ; SR: kernel mode, interrupts off, the boot vectors (BEV) off
        mtc0 zero, 13

        ; the kernel's RAM image
        li t0, ROM_KERNEL
        li t1, 0xA0000000
        li t2, KERNEL_SIZE
@kernel:
        lw t3, 0(t0)
        addiu t0, t0, 4
        sw t3, 0(t1)
        addiu t2, t2, -4
        bgtz t2, @kernel
        addiu t1, t1, 4

        ; the shell
        li t0, ROM_SHELL
        li t1, 0xA0030000
        li t2, SHELL_SIZE
@shell:
        lw t3, 0(t0)
        addiu t0, t0, 4
        sw t3, 0(t1)
        addiu t2, t2, -4
        bgtz t2, @shell
        addiu t1, t1, 4

        li t0, 0x80000000 + KERNEL_ENTRY
        jr t0
        nop
