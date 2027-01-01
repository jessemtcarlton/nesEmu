; The exception handler (C(06h), at C80h) and the interrupt chains (psx-spx "BIOS Interrupt/Exception Handling").
;
; Games patch this handler through C(06h) (psx-spx "BIOS Patches"), so its first words are laid out for them:
;   +00h..+34h  are the fourteen words that the patch for the missing cop0r13 read writes (Ridge Racer, elo2): with them
;               already in place that patch changes nothing. The patch that first compares the words at +28h with the old
;               kernel's (Metal Gear Solid, alone1) finds other words and leaves the handler alone.
;   +70h..+7Ch  the call of the early card handler (lui / ori / jalr / nop), written by InitCARD2; games read its address
;               from these words and patch the handler at its +28h, or clear the call (patch_uninstall_early_card_irq).
;   +80h..+8Ch  four free words for a light gun game's call (patch_install_lightgun_irq_handler).
; Every register is saved in the current TCB (the PCB at [108h] names it), the four chains run from priority 0 on, each
; element's first function and, when it returns non-zero, its second; then the exit set by HookEntryInt (ReturnFromException
; unless a game set another) is taken with r2 = 1. An element may end the exception itself with ReturnFromException.

exc_handler:
        nop                             ; +00
        nop                             ; +04
        addiu k0, zero, TABLES          ; +08
        lw k0, 8(k0)                    ; +0C  the PCB
        nop                             ; +10
        lw k0, 0(k0)                    ; +14  the current TCB
        nop                             ; +18
        addi k0, k0, TCB_REGS           ; +1C
        sw at, 4(k0)                    ; +20
        sw v0, 8(k0)                    ; +24
        sw v1, 0x0C(k0)                 ; +28
        sw ra, 0x7C(k0)                 ; +2C
        mfc0 v0, 13                     ; +30  CAUSE
        nop                             ; +34
        ; an interrupt taken before a GTE command: the command was carried out, so the return skips it (psx-spx
        ; "patch_missing_cop0r13_in_exception_handler")
        mfc0 v1, 14                     ; +38  EPC
        andi v0, v0, 0x7C               ; +3C
        bne v0, zero, @saved            ; +40
        sw v1, TCB_EPC - TCB_REGS(k0)   ; +44
        lw v0, 0(v1)                    ; +48
        nop                             ; +4C
        srl v0, v0, 25                  ; +50
        addiu v0, v0, -0x25             ; +54  COP2 with bit 25 set: a GTE command
        bne v0, zero, @saved            ; +58
        addiu v1, v1, 4                 ; +5C
        sw v1, TCB_EPC - TCB_REGS(k0)   ; +60
@saved:
        nop                             ; +64
        nop                             ; +68
        nop                             ; +6C
exc_early_card:
        nop                             ; +70  InitCARD2 writes the early card handler's call here
        nop                             ; +74
        nop                             ; +78
        nop                             ; +7C
exc_lightgun:
        nop                             ; +80  free for a light gun game
        nop                             ; +84
        nop                             ; +88
        nop                             ; +8C
        .assert exc_early_card - exc_handler == 0x70, "the early card call is at +70h"
        .assert exc_lightgun - exc_handler == 0x80, "the light gun words are at +80h"
        sw a0, 0x10(k0)
        sw a1, 0x14(k0)
        sw a2, 0x18(k0)
        sw a3, 0x1C(k0)
        sw t0, 0x20(k0)
        sw t1, 0x24(k0)
        sw t2, 0x28(k0)
        sw t3, 0x2C(k0)
        sw t4, 0x30(k0)
        sw t5, 0x34(k0)
        sw t6, 0x38(k0)
        sw t7, 0x3C(k0)
        sw s0, 0x40(k0)
        sw s1, 0x44(k0)
        sw s2, 0x48(k0)
        sw s3, 0x4C(k0)
        sw s4, 0x50(k0)
        sw s5, 0x54(k0)
        sw s6, 0x58(k0)
        sw s7, 0x5C(k0)
        sw t8, 0x60(k0)
        sw t9, 0x64(k0)
        sw k1, 0x6C(k0)
        sw gp, 0x70(k0)
        sw sp, 0x74(k0)
        sw fp, 0x78(k0)
        mfhi t0
        sw t0, TCB_HI - TCB_REGS(k0)
        mflo t0
        sw t0, TCB_LO - TCB_REGS(k0)
        mfc0 t0, 12
        nop
        sw t0, TCB_SR - TCB_REGS(k0)
        mfc0 t0, 13
        nop
        sw t0, TCB_CAUSE - TCB_REGS(k0)
        la sp, exc_stack_top
        ; the chains, priority 0 first
        lw s0, T_EXCB(zero)
        addiu s1, zero, 4
@prio:
        lw s2, 0(s0)
        nop
@elem:
        beq s2, zero, @next
        nop
        lw t0, 8(s2)                    ; the first function
        nop
        beq t0, zero, @skip
        nop
        jalr t0
        nop
        beq v0, zero, @skip
        nop
        lw t0, 4(s2)                    ; the second, with the first one's result
        nop
        beq t0, zero, @skip
        nop
        jalr t0
        move a0, v0
@skip:
        lw s2, 0(s2)
        b @elem
        nop
@next:
        addiu s1, s1, -1
        bne s1, zero, @prio
        addiu s0, s0, 8
        ; an exception that is not an interrupt and that no element took: unresolved (psx-spx "BREAK-Functions": the
        ; event, then SystemErrorUnresolvedException)
        lw t0, T_PCB(zero)
        nop
        lw t0, 0(t0)
        nop
        lw t0, TCB_CAUSE(t0)
        nop
        andi t0, t0, 0x7C
        beq t0, zero, exc_exit
        nop
        li a0, 0xF0000010
        jal deliver_event
        addiu a1, zero, 0x1000
        b unresolved_exception
        nop
exc_exit:
        la t0, exit_ptr
        lw a0, 0(t0)
        b longjmp
        addiu a1, zero, 1

; B(17h) ReturnFromException: the registers of the current TCB (all but k0), then RFE in the jump's delay slot
return_from_exception:
        lw k0, T_PCB(zero)
        nop
        lw k0, 0(k0)
        nop
        addiu k0, k0, TCB_REGS
        lw t0, TCB_HI - TCB_REGS(k0)
        nop
        mthi t0
        lw t0, TCB_LO - TCB_REGS(k0)
        nop
        mtlo t0
        lw t0, TCB_SR - TCB_REGS(k0)
        nop
        srl t0, t0, 2                   ; the current interrupt enable stays off until the RFE (bits 0-1 are popped anyway)
        sll t0, t0, 2
        mtc0 t0, 12
        lw at, 4(k0)
        lw v0, 8(k0)
        lw v1, 0x0C(k0)
        lw a0, 0x10(k0)
        lw a1, 0x14(k0)
        lw a2, 0x18(k0)
        lw a3, 0x1C(k0)
        lw t0, 0x20(k0)
        lw t1, 0x24(k0)
        lw t2, 0x28(k0)
        lw t3, 0x2C(k0)
        lw t4, 0x30(k0)
        lw t5, 0x34(k0)
        lw t6, 0x38(k0)
        lw t7, 0x3C(k0)
        lw s0, 0x40(k0)
        lw s1, 0x44(k0)
        lw s2, 0x48(k0)
        lw s3, 0x4C(k0)
        lw s4, 0x50(k0)
        lw s5, 0x54(k0)
        lw s6, 0x58(k0)
        lw s7, 0x5C(k0)
        lw t8, 0x60(k0)
        lw t9, 0x64(k0)
        lw k1, 0x6C(k0)
        lw gp, 0x70(k0)
        lw sp, 0x74(k0)
        lw fp, 0x78(k0)
        lw ra, 0x7C(k0)
        lw k0, TCB_EPC - TCB_REGS(k0)
        nop
        jr k0
        rfe

; B(18h) ResetEntryInt: the default exit (ReturnFromException on the exception stack); returns its address
reset_entry_int:
        la v0, default_exit
        la t0, exit_ptr
        jr ra
        sw v0, 0(t0)

; B(19h) HookEntryInt(addr): the exit taken after the chains (a setjmp buffer)
hook_entry_int:
        la t0, exit_ptr
        jr ra
        sw a0, 0(t0)

; C(02h) SysEnqIntRP(priority, element): the element goes first in its chain
sys_enq_int_rp:
        lw t0, T_EXCB(zero)
        sll a0, a0, 3
        addu t0, t0, a0
        lw t1, 0(t0)
        nop
        sw t1, 0(a1)
        sw a1, 0(t0)
        jr ra
        addiu v0, zero, 1

; C(03h) SysDeqIntRP(priority, element): the element is taken out of its chain (psx-spx: the original removes only the
; first element properly; this one searches the whole chain). An element's link to the next is its first word, so the
; element's address serves as the link to follow.
sys_deq_int_rp:
        lw t0, T_EXCB(zero)
        sll a0, a0, 3
        addu t0, t0, a0
@look:
        lw t1, 0(t0)
        nop
        beq t1, zero, @done
        nop
        beq t1, a1, @unlink
        nop
        b @look
        move t0, t1
@unlink:
        lw t2, 0(t1)
        nop
        sw t2, 0(t0)
@done:
        jr ra
        addiu v0, zero, 1

; C(01h) EnqueueSyscallHandler(priority)
enqueue_syscall:
        la a1, el_syscall
        la t0, syscall_handler
        sw t0, 8(a1)
        b sys_enq_int_rp
        sw zero, 4(a1)

; the syscall element: SYS(00h) nothing, SYS(01h) EnterCriticalSection, SYS(02h) ExitCriticalSection, SYS(03h)
; ChangeThreadSubFunction, any other DeliverEvent(F0000010h, 4000h) (psx-spx "SYS-Functions"). The return skips the
; SYSCALL; the critical section is SR bits 2 and 10 in the saved SR (bit 2 becomes the interrupt enable at the RFE).
syscall_handler:
        lw t0, T_PCB(zero)
        nop
        lw t0, 0(t0)                    ; the TCB
        nop
        lw t1, TCB_CAUSE(t0)
        nop
        andi t1, t1, 0x7C
        addiu t2, zero, 8 << 2
        bne t1, t2, @not
        nop
        lw t1, TCB_EPC(t0)
        nop
        addiu t1, t1, 4
        sw t1, TCB_EPC(t0)
        lw t1, TCB_REGS + 4 * 4(t0)     ; a0: the function
        lw t2, TCB_SR(t0)
        beq t1, zero, @return
        addiu t3, zero, 1
        beq t1, t3, @enter
        addiu t3, zero, 2
        beq t1, t3, @exit
        addiu t3, zero, 3
        beq t1, t3, @change
        nop
        li a0, 0xF0000010
        jal deliver_event
        addiu a1, zero, 0x4000
        b @return
        nop
@enter:
        andi t3, t2, 0x404
        xori t3, t3, 0x404
        sltiu t3, t3, 1                 ; 1 when both bits were set
        sw t3, TCB_REGS + 2 * 4(t0)     ; v0
        li t4, ~0x404
        and t2, t2, t4
        b @return
        sw t2, TCB_SR(t0)
@exit:
        ori t2, t2, 0x404
        b @return
        sw t2, TCB_SR(t0)
@change:
        lw t1, TCB_REGS + 5 * 4(t0)     ; a1: the new TCB
        lw t2, T_PCB(zero)
        nop
        sw t1, 0(t2)
@return:
        j return_from_exception
        nop
@not:
        jr ra
        move v0, zero

; C(00h) EnqueueTimerAndVblankIrqs(priority): timer 0, 1, 2 and the vertical blank, each its own element, the vertical
; blank's queued last so that it comes first (psx-spx "Priority Chains" order: VblankIrq, Timer2Irq, Timer1Irq, Timer0Irq)
enqueue_timer_irqs:
        addiu sp, sp, -24
        sw ra, 20(sp)
        sw s0, 16(sp)
        move s0, a0
        la a1, el_timer0
        la t0, timer0_irq
        jal sys_enq_int_rp
        sw t0, 8(a1)
        move a0, s0
        la a1, el_timer1
        la t0, timer1_irq
        jal sys_enq_int_rp
        sw t0, 8(a1)
        move a0, s0
        la a1, el_timer2
        la t0, timer2_irq
        jal sys_enq_int_rp
        sw t0, 8(a1)
        move a0, s0
        la a1, el_vblank
        la t0, vblank_irq
        jal sys_enq_int_rp
        sw t0, 8(a1)
        lw ra, 20(sp)
        lw s0, 16(sp)
        jr ra
        addiu sp, sp, 24

; the timer and vertical blank elements: when their interrupt is pending and enabled, DeliverEvent(F200000nh, 2); then, when
; ChangeClearRCnt says so for it, the interrupt is acknowledged and the exception ends (psx-spx "C(0Ah)")
timer0_irq:
        addiu a0, zero, 0
        b timer_irq
        addiu a1, zero, 0x10
timer1_irq:
        addiu a0, zero, 1
        b timer_irq
        addiu a1, zero, 0x20
timer2_irq:
        addiu a0, zero, 2
        b timer_irq
        addiu a1, zero, 0x40
vblank_irq:
        addiu a0, zero, 3
        addiu a1, zero, 0x01
timer_irq:
        lui t0, hi(IO)
        lw t1, I_STAT(t0)
        lw t2, I_MASK(t0)
        nop
        and t1, t1, t2
        and t1, t1, a1
        beq t1, zero, @none
        nop
        addiu sp, sp, -24
        sw ra, 20(sp)
        sw s0, 16(sp)
        sw s1, 12(sp)
        move s0, a0
        move s1, a1
        li a0, 0xF2000000
        or a0, a0, s0
        jal deliver_event
        addiu a1, zero, 2
        la t0, clear_rcnt
        sll t1, s0, 2
        addu t0, t0, t1
        lw t0, 0(t0)
        lw ra, 20(sp)
        beq t0, zero, @keep
        nop
        lui t0, hi(IO)
        nor t1, s1, zero
        sw t1, I_STAT(t0)
        j return_from_exception
        nop
@keep:
        lw s0, 16(sp)
        lw s1, 12(sp)
        addiu sp, sp, 24
@none:
        jr ra
        move v0, zero

; C(0Ah) ChangeClearRCnt(t, flag): returns the old flag
change_clear_rcnt:
        la t0, clear_rcnt
        sll a0, a0, 2
        addu t0, t0, a0
        lw v0, 0(t0)
        jr ra
        sw a1, 0(t0)

; C(0Ch) InitDefInt(priority): the default interrupt handler, the last element of every exception
init_def_int:
        la a1, el_defint
        la t0, def_int
        sw t0, 8(a1)
        b sys_enq_int_rp
        sw zero, 4(a1)

; the default interrupt handler: DeliverEvent(class, 1000h) for each interrupt that is pending and enabled, with the class
; psx-spx "Default IRQ Handler Events" gives it; acknowledged only when SetIrqAutoAck asked for it
def_int:
        addiu sp, sp, -32
        sw ra, 28(sp)
        sw s0, 24(sp)
        sw s1, 20(sp)
        sw s2, 16(sp)
        move s0, zero                   ; the interrupt number
@irq:
        lui t0, hi(IO)
        lw t1, I_STAT(t0)
        lw t2, I_MASK(t0)
        addiu t3, zero, 1
        sllv s1, t3, s0
        and t1, t1, t2
        and t1, t1, s1
        beq t1, zero, @no
        sll t4, s0, 2
        la t5, def_int_class
        addu t5, t5, t4
        lw a0, 0(t5)
        jal deliver_event
        addiu a1, zero, 0x1000
        la t5, auto_ack
        sll t4, s0, 2
        addu t5, t5, t4
        lw t5, 0(t5)
        nop
        beq t5, zero, @no
        lui t0, hi(IO)
        nor t1, s1, zero
        sw t1, I_STAT(t0)
@no:
        addiu s0, s0, 1
        slti t0, s0, 11
        bne t0, zero, @irq
        nop
        lw ra, 28(sp)
        lw s0, 24(sp)
        lw s1, 20(sp)
        lw s2, 16(sp)
        addiu sp, sp, 32
        jr ra
        move v0, zero

; C(0Dh) SetIrqAutoAck(irq, flag)
set_irq_auto_ack:
        la t0, auto_ack
        sll a0, a0, 2
        addu t0, t0, a0
        jr ra
        sw a1, 0(t0)

; C(07h) InstallExceptionHandlers: the four-word vector at 80000080h, and its copy at 80000000h
install_exc_handlers:
        la t0, exc_vector
        lw t1, 0(t0)
        lw t2, 4(t0)
        lw t3, 8(t0)
        lw t4, 12(t0)
        li t5, 0x80000080
        sw t1, 0(t5)
        sw t2, 4(t5)
        sw t3, 8(t5)
        sw t4, 12(t5)
        li t5, 0x80000000
        sw t1, 0(t5)
        sw t2, 4(t5)
        sw t3, 8(t5)
        jr ra
        sw t4, 12(t5)

; A(45h) init_a0_b0_c0_vectors: the three dispatch stubs again
init_vectors:
        la t0, vector_stubs
        addiu t1, zero, 0xA0
        addiu t2, zero, 12
@copy:
        lw t3, 0(t0)
        addiu t0, t0, 4
        sw t3, 0(t1)
        addiu t2, t2, -1
        bne t2, zero, @copy
        addiu t1, t1, 4
        jr ra
        nop
vector_stubs:
        j dispatch_a
        nop
        nop
        nop
        j dispatch_b
        nop
        nop
        nop
        j dispatch_c
        nop
        nop
        nop
