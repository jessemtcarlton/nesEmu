; The event functions (psx-spx "BIOS Event Functions"). The EvCBs are the table at [120h] (size at [124h]), 1Ch bytes each:
; class, status (0 free, 1000h disabled, 2000h enabled and busy, 4000h enabled and ready), spec, mode (1000h call the
; function and stay busy, 2000h mark ready), function. A handle is F1000000h + the EvCB's number.

; C(04h) get_free_EvCB_slot: the first free EvCB's number, or -1
get_free_evcb:
        lw t0, T_EVCB(zero)
        lw t1, T_EVCB + 4(zero)
        move v0, zero
        addu t1, t0, t1
@look:
        sltu t2, t0, t1
        beq t2, zero, @none
        nop
        lw t2, EV_STATUS(t0)
        addiu t0, t0, EVCB_SIZE
        beq t2, zero, @found
        nop
        b @look
        addiu v0, v0, 1
@none:
        addiu v0, zero, -1
@found:
        jr ra
        nop

; the EvCB of a handle (a0) in t0
evcb_of:
        andi t0, a0, 0xFFFF
        sll t1, t0, 5
        sll t2, t0, 2
        subu t1, t1, t2                 ; * 1Ch
        lw t0, T_EVCB(zero)
        nop
        jr ra
        addu t0, t0, t1

; B(08h) OpenEvent(class, spec, mode, func): a disabled event, or -1 when every EvCB is in use
open_event:
        addiu sp, sp, -24
        sw ra, 20(sp)
        sw a0, 16(sp)
        jal get_free_evcb
        sw a1, 12(sp)
        lw a0, 16(sp)
        lw a1, 12(sp)
        lw ra, 20(sp)
        bltz v0, @full
        addiu sp, sp, 24
        sll t1, v0, 5
        sll t2, v0, 2
        subu t1, t1, t2
        lw t0, T_EVCB(zero)
        nop
        addu t0, t0, t1
        sw a0, EV_CLASS(t0)
        sw a1, EV_SPEC(t0)
        sw a2, EV_MODE(t0)
        sw a3, EV_FUNC(t0)
        addiu t1, zero, EV_DISABLED
        sw t1, EV_STATUS(t0)
        lui t1, 0xF100
        jr ra
        or v0, v0, t1
@full:
        jr ra
        addiu v0, zero, -1

; B(09h) CloseEvent(event): always 1
close_event:
        addiu sp, sp, -8
        sw ra, 4(sp)
        jal evcb_of
        nop
        lw ra, 4(sp)
        sw zero, EV_STATUS(t0)
        addiu sp, sp, 8
        jr ra
        addiu v0, zero, 1

; B(0Ch) EnableEvent(event): busy (enabled, not ready); always 1
enable_event:
        addiu sp, sp, -8
        sw ra, 4(sp)
        jal evcb_of
        nop
        lw ra, 4(sp)
        lw t1, EV_STATUS(t0)
        addiu sp, sp, 8
        beq t1, zero, @free
        addiu t1, zero, EV_BUSY
        sw t1, EV_STATUS(t0)
@free:
        jr ra
        addiu v0, zero, 1

; B(0Dh) DisableEvent(event): always 1
disable_event:
        addiu sp, sp, -8
        sw ra, 4(sp)
        jal evcb_of
        nop
        lw ra, 4(sp)
        lw t1, EV_STATUS(t0)
        addiu sp, sp, 8
        beq t1, zero, @free
        addiu t1, zero, EV_DISABLED
        sw t1, EV_STATUS(t0)
@free:
        jr ra
        addiu v0, zero, 1

; B(0Bh) TestEvent(event): 1 when ready (and busy again), else 0
test_event:
        addiu sp, sp, -8
        sw ra, 4(sp)
        jal evcb_of
        nop
        lw ra, 4(sp)
        lw t1, EV_STATUS(t0)
        addiu sp, sp, 8
        addiu t2, zero, EV_READY
        bne t1, t2, @no
        move v0, zero
        addiu t1, zero, EV_BUSY
        sw t1, EV_STATUS(t0)
        addiu v0, zero, 1
@no:
        jr ra
        nop

; B(0Ah) WaitEvent(event): 0 when disabled, else waits until ready, makes it busy again and returns 1
wait_event:
        addiu sp, sp, -8
        sw ra, 4(sp)
        jal evcb_of
        nop
        lw ra, 4(sp)
        addiu sp, sp, 8
        lw t1, EV_STATUS(t0)
        addiu t2, zero, EV_DISABLED
        beq t1, t2, @off
        addiu t2, zero, EV_READY
@wait:
        lw t1, EV_STATUS(t0)
        nop
        bne t1, t2, @wait
        nop
        addiu t1, zero, EV_BUSY
        sw t1, EV_STATUS(t0)
        jr ra
        addiu v0, zero, 1
@off:
        jr ra
        move v0, zero

; B(07h) DeliverEvent(class, spec): every enabled, busy event of that class and spec becomes ready (mode 2000h) or has its
; function called (mode 1000h)
deliver_event:
        addiu sp, sp, -32
        sw ra, 28(sp)
        sw s0, 24(sp)
        sw s1, 20(sp)
        sw s2, 16(sp)
        sw s3, 12(sp)
        move s2, a0
        move s3, a1
        lw s0, T_EVCB(zero)
        lw s1, T_EVCB + 4(zero)
        nop
        addu s1, s0, s1
@next:
        sltu t0, s0, s1
        beq t0, zero, @done
        nop
        lw t0, EV_STATUS(s0)
        addiu t1, zero, EV_BUSY
        bne t0, t1, @skip
        nop
        lw t0, EV_CLASS(s0)
        nop
        bne t0, s2, @skip
        nop
        lw t0, EV_SPEC(s0)
        nop
        bne t0, s3, @skip
        nop
        lw t0, EV_MODE(s0)
        addiu t1, zero, EV_MODE_FLAG
        bne t0, t1, @call
        addiu t1, zero, EV_MODE_CALL
        addiu t0, zero, EV_READY
        b @skip
        sw t0, EV_STATUS(s0)
@call:
        bne t0, t1, @skip
        nop
        lw t0, EV_FUNC(s0)
        nop
        beq t0, zero, @skip
        nop
        jalr t0
        nop
@skip:
        b @next
        addiu s0, s0, EVCB_SIZE
@done:
        lw ra, 28(sp)
        lw s0, 24(sp)
        lw s1, 20(sp)
        lw s2, 16(sp)
        lw s3, 12(sp)
        jr ra
        addiu sp, sp, 32

; B(20h) UnDeliverEvent(class, spec): every ready event of that class and spec with mode 2000h is busy again
undeliver_event:
        lw t0, T_EVCB(zero)
        lw t1, T_EVCB + 4(zero)
        nop
        addu t1, t0, t1
@next:
        sltu t2, t0, t1
        beq t2, zero, @done
        nop
        lw t2, EV_STATUS(t0)
        addiu t3, zero, EV_READY
        bne t2, t3, @skip
        nop
        lw t2, EV_CLASS(t0)
        nop
        bne t2, a0, @skip
        nop
        lw t2, EV_SPEC(t0)
        nop
        bne t2, a1, @skip
        nop
        lw t2, EV_MODE(t0)
        addiu t3, zero, EV_MODE_FLAG
        bne t2, t3, @skip
        addiu t2, zero, EV_BUSY
        sw t2, EV_STATUS(t0)
@skip:
        b @next
        addiu t0, t0, EVCB_SIZE
@done:
        jr ra
        nop
