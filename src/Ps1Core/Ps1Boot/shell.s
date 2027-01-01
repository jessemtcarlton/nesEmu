; BeamRacer's PlayStation BIOS: the shell at 80030000h (copied there by rom.s), where the kernel goes after its start.
; With a PlayStation disc in the drive it boots it (no logo, no licence check); without one it shows a plain BeamRacer
; screen that says so, and boots a disc as soon as one is put in. The kernel's labels are given to this assembly.
        .include "defs.s"
        .org SHELL_RAM

shell:
        li sp, DEF_STACK
@check:
        hle H_DISC                      ; v0: 0 no disc, 1 a PlayStation disc, 2 another disc
        addiu t0, zero, 1
        bne v0, t0, @nodisc
        nop
        j boot_exe
        nop
@nodisc:
        move a0, v0
        hle H_SHELL                     ; the screen that says why (a0 = v0)
        li t1, 2000000                  ; about a second, then look again
@wait:
        addiu t1, t1, -1
        bgtz t1, @wait
        nop
        hle H_DISC
        addiu t0, zero, 1
        bne v0, t0, @wait2
        nop
        li t0, ROM                      ; a disc: start again from the reset, as when the lid closes on a real console
        jr t0
        nop
@wait2:
        b @nodisc
        nop
SHELL_END:
