; The kernel's start (from rom.s): the hardware a game expects to find set up, the kernel's memory and tables, the CD-ROM
; device, then the shell at 80030000h (which boots the disc, or shows that there is none).
kernel_init:
        la sp, boot_stack_top
        lui t0, hi(IO)
        sw zero, I_MASK(t0)
        sw zero, I_STAT(t0)
        li t1, 0x07654321                ; psx-spx "DMA Channels": DPCR's value at reset
        sw t1, DMA_DPCR(t0)
        sw zero, DMA_DICR(t0)
        sh zero, TIMER0 + 0x04(t0)       ; the timers stopped and their modes cleared
        sh zero, TIMER0 + 0x14(t0)
        sh zero, TIMER0 + 0x24(t0)
        sw zero, GPU_GP1(t0)             ; GP1(00h): the GPU reset, the display off
        sh zero, SPU_MAIN_VOL_L(t0)
        sh zero, SPU_MAIN_VOL_R(t0)
        li t1, 0x40000000                ; SR: COP2 (the GTE) usable, kernel mode, interrupts off
        mtc0 t1, 12

        li a2, DEF_STACK
        addiu a0, zero, DEF_EVENT
        jal set_conf
        addiu a1, zero, DEF_TCB
        jal cd_init
        nop
        li t0, SHELL_RAM
        jr t0
        nop

; A(9Ch) SetConf(num_EvCB, num_TCB, stacktop): the kernel memory is freed, the ExCB, PCB, TCB and EvCB are allocated anew
; (psx-spx "A(9Ch)"), the boot program's thread is TCB 0, and the default handlers are queued again (syscalls at priority 0,
; the timers and the vertical blank at 1, the default interrupt handler at 3, as psx-spx "Priority Chains" lists them).
set_conf:
        addiu sp, sp, -32
        sw ra, 28(sp)
        sw s0, 24(sp)
        sw s1, 20(sp)
        sw s2, 16(sp)
        move s0, a0
        move s1, a1
        la t0, conf_values
        sw a1, 0(t0)                     ; num_TCB, num_EvCB, stacktop (A(9Dh) GetConf reads them)
        sw a0, 4(t0)
        sw a2, 8(t0)
        li a0, KMEM
        jal sys_init_memory
        addiu a1, zero, KMEM_SIZE
        ; ExCB: four chains of 8 bytes
        jal alloc_kernel_memory
        addiu a0, zero, 0x20
        sw v0, T_EXCB(zero)
        li t0, 0x20
        sw t0, T_EXCB + 4(zero)
        move a0, v0
        jal bzero
        addiu a1, zero, 0x20
        ; PCB
        jal alloc_kernel_memory
        addiu a0, zero, 4
        sw v0, T_PCB(zero)
        li t0, 4
        sw t0, T_PCB + 4(zero)
        move s2, v0
        ; TCBs: all free, TCB 0 the boot program's (and the current thread)
        li t0, TCB_SIZE
        mult s1, t0
        mflo a0
        jal alloc_kernel_memory
        nop
        sw v0, T_TCB(zero)
        li t0, TCB_SIZE
        mult s1, t0
        mflo a1
        sw a1, T_TCB + 4(zero)
        sw v0, 0(s2)
        move s2, v0
        jal bzero
        move a0, v0
        move t0, s2
        move t1, s1
        li t2, TCB_FREE
@tcbs:
        sw t2, TCB_STATUS(t0)
        addiu t1, t1, -1
        bgtz t1, @tcbs
        addiu t0, t0, TCB_SIZE
        li t2, TCB_USED
        sw t2, TCB_STATUS(s2)
        ; EvCBs: all free
        li t0, EVCB_SIZE
        mult s0, t0
        mflo a0
        jal alloc_kernel_memory
        nop
        sw v0, T_EVCB(zero)
        li t0, EVCB_SIZE
        mult s0, t0
        mflo a1
        sw a1, T_EVCB + 4(zero)
        jal bzero
        move a0, v0
        ; the default handlers
        la t0, chain_elements
        la t1, chain_elements_end
@clear:
        sw zero, 0(t0)
        addiu t0, t0, 4
        bne t0, t1, @clear
        nop
        jal enqueue_syscall
        move a0, zero
        jal enqueue_timer_irqs
        addiu a0, zero, 1
        jal init_def_int
        addiu a0, zero, 3
        jal reset_entry_int
        nop
        lw ra, 28(sp)
        lw s0, 24(sp)
        lw s1, 20(sp)
        lw s2, 16(sp)
        jr ra
        addiu sp, sp, 32

; A(9Dh) GetConf(num_EvCB_dst, num_TCB_dst, stacktop_dst). Its first two instructions are lui and a load 8 bytes past the
; values (num_TCB, num_EvCB, stacktop): games take the address of the values from their immediates (psx-spx
; "set_conf_without_realloc")
get_conf:
        lui t0, hi(conf_values)
        lw t1, lo(conf_values) + 8(t0)
        nop
        sw t1, 0(a2)
        lw t1, lo(conf_values) + 4(t0)
        nop
        sw t1, 0(a0)
        lw t1, lo(conf_values)(t0)
        jr ra
        sw t1, 0(a1)
conf_values:
        .word DEF_TCB, DEF_EVENT, DEF_STACK

; A(9Fh) SetMem(megabytes): 2 or 8 (psx-spx "A(9Fh)": bits 8-10 of 1F801060h, the size at 60h)
set_mem:
        li t0, 2
        beq a0, t0, @two
        addiu t0, zero, 8
        bne a0, t0, @done
        lui t1, hi(IO)
        lw t2, RAM_SIZE(t1)
        li t3, ~0x700
        and t2, t2, t3
        ori t2, t2, 0x300
        b @set
        nop
@two:
        lui t1, hi(IO)
        lw t2, RAM_SIZE(t1)
        li t3, ~0x700
        and t2, t2, t3
@set:
        sw t2, RAM_SIZE(t1)
        sw a0, RAM_MB(zero)
@done:
        jr ra
        nop

; the functions that only return 0 (psx-spx lists them as "return 0")
ret0:
        jr ra
        move v0, zero

; the SystemError functions (psx-spx: they jump to themselves); BeamRacer tells the C# side first, for the boot check
syserr:
system_error:
        hle H_SYSERROR
@hang:
        b @hang
        nop

; A(40h) SystemErrorUnresolvedException, A(3Ah) _exit and A(06h) exit: stop
unresolved_exception:
sys_exit:
f_exit:
        b syserr
        nop

; functions not written yet: the C side logs them and returns 0
unk_a:
        hle H_UNKNOWN_A
        jr ra
        nop
unk_b:
        hle H_UNKNOWN_B
        jr ra
        nop
unk_c:
        hle H_UNKNOWN_C
        jr ra
        nop

; A(52h) GetSysSp: the kernel's stack top (unverified: psx-spx names it only)
get_sys_sp:
        la v0, boot_stack_top
        jr ra
        nop

; B(56h) GetC0Table, B(57h) GetB0Table
get_c0_table:
        la v0, c_table
        jr ra
        nop
get_b0_table:
        la v0, b_table
        jr ra
        nop
