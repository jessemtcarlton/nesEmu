; The timer functions (psx-spx "BIOS Timer Functions"); t = 0..2 the hardware timers, 3 the vertical blank.

; B(02h) init_timer(t, reload, flags): mode 0, the target, then mode 48h (49h with flags bit 4), OR 100h without flags
; bit 0, OR 10h with flags bit 12; returns 1, or 0 for t > 2
init_timer:
        sltiu t0, a0, 3
        beq t0, zero, @no
        sll t0, a0, 4
        lui t1, hi(IO)
        addu t1, t1, t0
        sh zero, TIMER0 + 4(t1)
        sh a1, TIMER0 + 8(t1)
        andi t2, a2, 0x10
        sltu t2, zero, t2               ; 1 with bit 4
        ori t2, t2, 0x48
        andi t3, a2, 1
        bne t3, zero, @src
        nop
        ori t2, t2, 0x100
@src:
        andi t3, a2, 0x1000
        beq t3, zero, @set
        nop
        ori t2, t2, 0x10
@set:
        sh t2, TIMER0 + 4(t1)
        jr ra
        addiu v0, zero, 1
@no:
        jr ra
        move v0, zero

; B(03h) get_timer(t)
get_timer:
        sltiu t0, a0, 3
        beq t0, zero, @no
        sll t0, a0, 4
        lui t1, hi(IO)
        addu t1, t1, t0
        lhu v0, TIMER0(t1)
        jr ra
        nop
@no:
        jr ra
        move v0, zero

; B(06h) restart_timer(t)
restart_timer:
        sltiu t0, a0, 3
        beq t0, zero, @no
        sll t0, a0, 4
        lui t1, hi(IO)
        addu t1, t1, t0
        sh zero, TIMER0(t1)
        jr ra
        addiu v0, zero, 1
@no:
        jr ra
        move v0, zero

; the I_MASK bit of t in t0 (bit 4..6 for the timers, bit 0 for the vertical blank)
timer_irq_bit:
        addiu t1, zero, 3
        beq a0, t1, @vblank
        addiu t0, zero, 1
        addiu t1, a0, 4
        jr ra
        sllv t0, t0, t1
@vblank:
        jr ra
        nop

; B(04h) enable_timer_irq(t): 1 for t = 0..2, 0 for t = 3
enable_timer_irq:
        move t9, ra
        jal timer_irq_bit
        nop
        move ra, t9
        lui t1, hi(IO)
        lw t2, I_MASK(t1)
        nop
        or t2, t2, t0
        sw t2, I_MASK(t1)
        jr ra
        sltiu v0, a0, 3

; B(05h) disable_timer_irq(t): always 1
disable_timer_irq:
        move t9, ra
        jal timer_irq_bit
        nop
        move ra, t9
        lui t1, hi(IO)
        lw t2, I_MASK(t1)
        nor t0, t0, zero
        and t2, t2, t0
        sw t2, I_MASK(t1)
        jr ra
        addiu v0, zero, 1
