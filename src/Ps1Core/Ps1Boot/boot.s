; Loading and starting executables (psx-spx "BIOS File Execute and Flush Cache", "CDROM File Playstation EXE and
; SYSTEM.CNF"). The header buffer is the header's bytes 10h..4Bh: 00h pc, 04h gp, 08h destination, 0Ch size, 10h/14h the
; data section, 18h/1Ch the section zeroed, 20h/24h the stack base and offset, 28h..3Bh where Exec keeps the caller's ra,
; sp, fp, gp and s0.

; A(41h) LoadTest(name, header): the header only; A(42h) Load(name, header): the header and the body, then FlushCache.
; 1 when loaded, 0 when not (unverified: psx-spx gives no result)
load_test:
        b load_common
        move a2, zero
load:
        addiu a2, zero, 1
load_common:
        hle H_LOAD_START
        lui t0, hi(BUSY)
@wait:
        bne v0, t0, @done
        nop
        hle H_LOAD_STEP
        b @wait
        nop
@done:
        bltz v0, @fail
        nop
        jr ra
        addiu v0, zero, 1
@fail:
        jr ra
        move v0, zero

; A(43h) Exec(header, param1, param2): zeroes the section, sets sp and fp (when the base is not 0) and gp, calls the entry
; with param1 and param2 in a0 and a1; when it returns, the caller's registers come back and the result is 1
exec:
        sw ra, 0x28(a0)
        sw sp, 0x2C(a0)
        sw fp, 0x30(a0)
        sw gp, 0x34(a0)
        sw s0, 0x38(a0)
        move s0, a0
        lw t0, 0x18(s0)
        lw t1, 0x1C(s0)
        nop
@zero:
        blez t1, @zeroed
        nop
        sw zero, 0(t0)
        addiu t1, t1, -4
        b @zero
        addiu t0, t0, 4
@zeroed:
        lw t0, 0x20(s0)
        lw t1, 0x24(s0)
        beq t0, zero, @stack
        nop
        addu sp, t0, t1
        move fp, sp
@stack:
        lw gp, 0x04(s0)
        lw t0, 0x00(s0)
        move a0, a1
        jalr t0
        move a1, a2
        lw ra, 0x28(s0)
        lw sp, 0x2C(s0)
        lw fp, 0x30(s0)
        lw gp, 0x34(s0)
        lw s0, 0x38(s0)
        jr ra
        addiu v0, zero, 1

; A(51h) LoadExec(name, stackbase, stackoffset): loads and runs the file with that stack; when it returns (or does not
; load), the boot executable is loaded and run again with the stack of SYSTEM.CNF; when that returns, a hang
load_exec:
        addiu sp, sp, -32
        sw s0, 24(sp)
        sw s1, 20(sp)
        sw s2, 16(sp)
        sw a0, 32(sp)                   ; the name, kept in the caller's argument area
        move s1, a1
        move s2, a2
        addiu a0, zero, 2               ; ExitCriticalSection
        syscall
        lw a0, 32(sp)
        la a1, exec_header
        jal load
        nop
        beq v0, zero, @boot
        nop
        la a0, exec_header
        sw s1, 0x20(a0)
        sw s2, 0x24(a0)
        addiu a1, zero, 1
        jal exec
        move a2, zero
@boot:
        addiu a0, zero, 2
        syscall
        jal boot_again
        nop
@hang:
        b @hang
        nop

; A(A0h) _boot(): a warm boot (the disc's SYSTEM.CNF is read again: psx-spx says the original does not)
boot_disc:
        li t0, ROM
        jr t0
        nop

; the boot of the disc (from the shell): SYSTEM.CNF (or its defaults), SetConf, the boot executable, then Exec with the
; stack of SYSTEM.CNF; a boot executable that returns ends in SystemError("B", 38Ch)
boot_exe:
        hle H_CNF                       ; a0 = EVENT, a1 = TCB, a2 = STACK; the boot name and the argument to RAM
        jal set_conf
        nop
boot_again:
        la a0, boot_name
        la a1, exec_header
        jal load
        nop
        beq v0, zero, @fail
        nop
        la a0, exec_header
        la t0, conf_values
        lw t1, 8(t0)
        sw zero, 0x24(a0)
        sw t1, 0x20(a0)
        hle H_ENTER                     ; the moment the boot executable starts (the boot check and fast boot watch it)
        addiu a0, zero, 2               ; ExitCriticalSection: interrupts on
        syscall
        la a0, exec_header
        addiu a1, zero, 1
        jal exec
        move a2, zero
@fail:
        addiu a0, zero, 'B'
        b system_error
        addiu a1, zero, 0x38C
