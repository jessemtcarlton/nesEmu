; The GPU functions (psx-spx "BIOS GPU Functions"), with the port writes and results that chapter lists.

; A(48h) SendGP1Command(cmd): r2 is left as it was
gpu_gp1:
        lui t0, hi(IO)
        jr ra
        sw a0, GPU_GP1(t0)

; A(4Dh) GetGPUStatus()
gpu_status:
        lui t0, hi(IO)
        lw v0, GPU_GP1(t0)
        jr ra
        nop

; A(4Eh) gpu_sync(): with the DMA direction off, waits for GPUSTAT bit 28; with it on, for the DMA (D2_CHCR bit 24), then
; for bit 28, then GP1(04h) turns the direction off. 0, or -1 when the wait runs out.
gpu_sync:
        lui t0, hi(IO)
        lw t1, GPU_GP1(t0)
        lui t2, 0x6000
        and t1, t1, t2
        bne t1, zero, @dma
        lui t2, 0x1000
        li t3, 0x00100000
@idle:
        lw t1, GPU_GP1(t0)
        addiu t3, t3, -1
        and t1, t1, t2
        bne t1, zero, @ok
        nop
        bgtz t3, @idle
        nop
        jr ra
        addiu v0, zero, -1
@dma:
        li t3, 0x00100000
        lui t4, 0x0100
@chcr:
        lw t1, 0x10A8(t0)
        addiu t3, t3, -1
        and t1, t1, t4
        beq t1, zero, @ready
        nop
        bgtz t3, @chcr
        nop
        jr ra
        addiu v0, zero, -1
@ready:
        lw t1, GPU_GP1(t0)
        nop
        and t1, t1, t2
        beq t1, zero, @ready
        nop
        lui t1, 0x0400
        sw t1, GPU_GP1(t0)
@ok:
        jr ra
        move v0, zero

; A(49h) GPU_cw(cmd): gpu_sync, then GP0 = cmd; returns gpu_sync's result
gpu_cw:
        addiu sp, sp, -24
        sw ra, 20(sp)
        jal gpu_sync
        sw a0, 16(sp)
        lw a0, 16(sp)
        lui t0, hi(IO)
        sw a0, GPU_GP0(t0)
        lw ra, 20(sp)
        nop
        jr ra
        addiu sp, sp, 24

; A(4Ah) GPU_cwp(src, num): gpu_sync, then num words to GP0; returns 0
gpu_cwp:
        addiu sp, sp, -24
        sw ra, 20(sp)
        sw a0, 16(sp)
        jal gpu_sync
        sw a1, 12(sp)
        lw a0, 16(sp)
        lw a1, 12(sp)
        lui t0, hi(IO)
@copy:
        blez a1, @out
        nop
        lw t1, 0(a0)
        addiu a0, a0, 4
        sw t1, GPU_GP0(t0)
        b @copy
        addiu a1, a1, -1
@out:
        lw ra, 20(sp)
        move v0, zero
        jr ra
        addiu sp, sp, 24

; A(4Bh) send_gpu_linked_list(src): the ordering table by DMA (not waited for); no TTY messages
gpu_send_list:
        addiu sp, sp, -24
        sw ra, 20(sp)
        jal gpu_sync
        sw a0, 16(sp)
        lw a0, 16(sp)
        lui t0, hi(IO)
        li t1, 0x04000002
        sw t1, GPU_GP1(t0)
        sw zero, DMA_DICR(t0)
        lw t1, DMA_DPCR(t0)
        nop
        ori t1, t1, 0x800
        sw t1, DMA_DPCR(t0)
        sw a0, 0x10A0(t0)
        sw zero, 0x10A4(t0)
        li t1, 0x01000401
        sw t1, 0x10A8(t0)
        lw ra, 20(sp)
        nop
        jr ra
        addiu sp, sp, 24

; A(4Ch) gpu_abort_dma(): returns 1F801814h
gpu_abort_dma:
        lui t0, hi(IO)
        addiu t1, zero, 0x401
        sw t1, 0x10A8(t0)
        lui t1, 0x0400
        sw t1, GPU_GP1(t0)
        lui t1, 0x0200
        sw t1, GPU_GP1(t0)
        lui t1, 0x0100
        sw t1, GPU_GP1(t0)
        li v0, 0x1F801814
        jr ra
        nop

; A(46h) GPU_dw(x, y, w, h, src): waits for GPUSTAT bit 26, then A0000000h, the place, the size and w*h/2 words by the CPU;
; [sp+04h] = y, [sp+08h] = w, [sp+0Ch] = h, [sp+10h] = src + N*4, returns src + N*4
gpu_dw:
        lw t5, 16(sp)                   ; src
        lui t0, hi(IO)
        lui t2, 0x0400
@wait:
        lw t1, GPU_GP1(t0)
        nop
        and t1, t1, t2
        beq t1, zero, @wait
        nop
        lui t1, 0xA000
        sw t1, GPU_GP0(t0)
        andi t1, a0, 0xFFFF
        sll t2, a1, 16
        or t1, t1, t2
        sw t1, GPU_GP0(t0)
        andi t1, a2, 0xFFFF
        sll t2, a3, 16
        or t1, t1, t2
        sw t1, GPU_GP0(t0)
        mult a2, a3
        mflo t3
        srl t3, t3, 1
@copy:
        blez t3, @out
        nop
        lw t1, 0(t5)
        addiu t5, t5, 4
        sw t1, GPU_GP0(t0)
        b @copy
        addiu t3, t3, -1
@out:
        sw a1, 4(sp)
        sw a2, 8(sp)
        sw a3, 12(sp)
        sw t5, 16(sp)
        jr ra
        move v0, t5

; A(47h) gpu_send_dma(x, y, w, h, src): the same by DMA, in blocks of 16 words; returns 1F801810h
gpu_send_dma:
        addiu sp, sp, -32
        sw ra, 28(sp)
        sw a0, 32(sp)
        sw a1, 36(sp)
        sw a2, 40(sp)
        jal gpu_sync
        sw a3, 44(sp)
        lw a0, 32(sp)
        lw a1, 36(sp)
        lw a2, 40(sp)
        lw a3, 44(sp)
        lw t5, 48(sp)
        lui t0, hi(IO)
        lui t1, 0xA000
        sw t1, GPU_GP0(t0)
        andi t1, a0, 0xFFFF             ; the place and the size (psx-spx lists only the command word: unverified)
        sll t2, a1, 16
        or t1, t1, t2
        sw t1, GPU_GP0(t0)
        andi t1, a2, 0xFFFF
        sll t2, a3, 16
        or t1, t1, t2
        sw t1, GPU_GP0(t0)
        sw a1, 36(sp)
        sw a2, 40(sp)
        sw a3, 44(sp)
        li t1, 0x04000002
        sw t1, GPU_GP1(t0)
        lw t1, DMA_DPCR(t0)
        nop
        ori t1, t1, 0x800
        sw t1, DMA_DPCR(t0)
        sw t5, 0x10A0(t0)
        mult a2, a3
        mflo t3
        srl t3, t3, 5
        sll t3, t3, 16
        ori t3, t3, 0x10
        sw t3, 0x10A4(t0)
        li t1, 0x01000201
        sw t1, 0x10A8(t0)
        lw ra, 28(sp)
        li v0, 0x1F801810
        jr ra
        addiu sp, sp, 32
