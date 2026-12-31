; The thread functions (psx-spx "BIOS Thread Functions"). The TCBs are the table at [110h] (size at [114h]), C0h bytes each:
; status (1000h free, 4000h used), then the registers as the exception handler saves them. A handle is FF000000h + the
; TCB's number. Threads change only by ChangeTh (the kernel switches no thread by itself).

; C(05h) get_free_TCB_slot: the first free TCB's number, or -1
get_free_tcb:
        lw t0, T_TCB(zero)
        lw t1, T_TCB + 4(zero)
        move v0, zero
        addu t1, t0, t1
        addiu t3, zero, TCB_FREE
@look:
        sltu t2, t0, t1
        beq t2, zero, @none
        nop
        lw t2, TCB_STATUS(t0)
        addiu t0, t0, TCB_SIZE
        beq t2, t3, @found
        nop
        b @look
        addiu v0, v0, 1
@none:
        addiu v0, zero, -1
@found:
        jr ra
        nop

; the TCB of a handle (a0) in t0
tcb_of:
        andi t0, a0, 0xFFFF
        addiu t1, zero, TCB_SIZE
        mult t0, t1
        lw t0, T_TCB(zero)
        mflo t1
        jr ra
        addu t0, t0, t1

; B(0Eh) OpenTh(pc, sp_fp, gp): a used TCB with those registers (the others, SR among them, are left as they were: psx-spx
; "BUG - Unitialized SR Register"); returns the handle, or -1
open_th:
        addiu sp, sp, -16
        sw ra, 12(sp)
        jal get_free_tcb
        nop
        lw ra, 12(sp)
        bltz v0, @full
        addiu sp, sp, 16
        addiu t1, zero, TCB_SIZE
        mult v0, t1
        lw t0, T_TCB(zero)
        mflo t1
        addu t0, t0, t1
        addiu t1, zero, TCB_USED
        sw t1, TCB_STATUS(t0)
        addiu t1, zero, 0x1000
        sw t1, 4(t0)
        sw a0, TCB_EPC(t0)
        sw a1, TCB_REGS + 29 * 4(t0)
        sw a1, TCB_REGS + 30 * 4(t0)
        sw a2, TCB_REGS + 28 * 4(t0)
        lui t1, 0xFF00
        jr ra
        or v0, v0, t1
@full:
        jr ra
        addiu v0, zero, -1

; B(0Fh) CloseTh(handle): free; always 1
close_th:
        addiu sp, sp, -8
        sw ra, 4(sp)
        jal tcb_of
        nop
        lw ra, 4(sp)
        addiu t1, zero, TCB_FREE
        sw t1, TCB_STATUS(t0)
        addiu sp, sp, 8
        jr ra
        addiu v0, zero, 1

; B(10h) ChangeTh(handle): SYS(03h) with the new TCB; the old thread gets 1 when it runs again
change_th:
        addiu sp, sp, -8
        sw ra, 4(sp)
        jal tcb_of
        nop
        lw ra, 4(sp)
        addiu sp, sp, 8
        move a1, t0
        addiu a0, zero, 3
        addiu v0, zero, 1
        syscall
        jr ra
        nop
