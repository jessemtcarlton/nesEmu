; The heap functions (psx-spx "BIOS Memory Allocation"). A heap is a run of blocks, each a word of size (a multiple of 4)
; with bit 0 set when the block is free, then the block; free() only sets that bit (psx-spx "A(34h)"), and malloc() joins
; free neighbours as it walks. The user heap is set by InitHeap; the kernel's 8 KB at A000E000h by SysInitMemory.

; C(08h) SysInitMemory(addr, size): the kernel memory
sys_init_memory:
        la a2, kheap
        b heap_init
        nop

; A(39h) InitHeap(addr, size)
init_heap:
        la a2, uheap
heap_init:
        addiu t0, zero, -4
        and a1, a1, t0
        addu t1, a0, a1
        sw a0, 0(a2)                    ; start
        sw t1, 4(a2)                    ; end
        addiu t1, a1, -4
        ori t1, t1, 1
        jr ra
        sw t1, 0(a0)

; A(33h) malloc(size), B(00h) alloc_kernel_memory(size)
alloc_kernel_memory:
        la a2, kheap
        b heap_alloc
        nop
malloc:
        la a2, uheap
heap_alloc:
        addiu a0, a0, 3                 ; the size, rounded up to whole words
        addiu t0, zero, -4
        and a0, a0, t0
        lw t1, 0(a2)                    ; the block
        lw t2, 4(a2)                    ; the end
        beq a0, zero, @fail
        nop
@walk:
        sltu t3, t1, t2
        beq t3, zero, @fail
        nop
        lw t3, 0(t1)
        nop
        andi t4, t3, 1
        beq t4, zero, @used
        addiu t0, zero, -4
        and t3, t3, t0                  ; a free block's size
        ; join the free blocks that follow
@join:
        addu t5, t1, t3
        addiu t5, t5, 4                 ; the next header
        sltu t6, t5, t2
        beq t6, zero, @fit
        nop
        lw t6, 0(t5)
        nop
        andi t7, t6, 1
        beq t7, zero, @fit
        and t6, t6, t0
        addu t3, t3, t6
        addiu t3, t3, 4
        ori t7, t3, 1
        b @join
        sw t7, 0(t1)
@fit:
        sltu t6, t3, a0
        bne t6, zero, @next
        nop
        subu t6, t3, a0
        sltiu t7, t6, 8
        bne t7, zero, @whole
        nop
        addu t5, t1, a0
        addiu t5, t5, 4
        addiu t6, t6, -4
        ori t6, t6, 1
        sw t6, 0(t5)                    ; the rest stays free
        sw a0, 0(t1)
        jr ra
        addiu v0, t1, 4
@whole:
        sw t3, 0(t1)
        jr ra
        addiu v0, t1, 4
@used:
        and t3, t3, t0
@next:
        addu t1, t1, t3
        b @walk
        addiu t1, t1, 4
@fail:
        jr ra
        move v0, zero

; A(34h) free(buf), B(01h) free_kernel_memory(buf)
free:
free_kernel_memory:
        lw t0, -4(a0)
        nop
        ori t0, t0, 1
        jr ra
        sw t0, -4(a0)

; A(37h) calloc(sizx, sizy)
calloc:
        mult a0, a1
        addiu sp, sp, -24
        sw ra, 20(sp)
        mflo a0
        jal malloc
        sw a0, 16(sp)
        beq v0, zero, @out
        sw v0, 12(sp)
        lw a1, 16(sp)
        jal bzero
        move a0, v0
        lw v0, 12(sp)
@out:
        lw ra, 20(sp)
        nop
        jr ra
        addiu sp, sp, 24

; A(38h) realloc(old, size): malloc, then copies size bytes (psx-spx: the new size, whatever the old one was), then free
realloc:
        addiu sp, sp, -24
        sw ra, 20(sp)
        bne a0, zero, @old
        sw a0, 16(sp)
        jal malloc
        move a0, a1
        b @out
        nop
@old:
        bne a1, zero, @copy
        sw a1, 12(sp)
        jal free
        nop
        b @out
        nop
@copy:
        jal malloc
        move a0, a1
        beq v0, zero, @out
        sw v0, 8(sp)
        lw a0, 16(sp)
        move a1, v0
        jal bcopy
        lw a2, 12(sp)
        lw a0, 16(sp)
        jal free
        nop
        lw v0, 8(sp)
@out:
        lw ra, 20(sp)
        nop
        jr ra
        addiu sp, sp, 24
