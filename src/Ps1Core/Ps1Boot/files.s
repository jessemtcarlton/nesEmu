; The file functions (psx-spx "BIOS File Functions", "BIOS TTY Console", "BIOS CDROM Functions") and the devices behind them
; (cdrom:, bu00: / bu10:, tty:). The file system work is done by the C# side (Ps1Kernel.Files.cs), which keeps the FCBs
; and DCBs in RAM where the table of tables names them. A read or a write that takes time is started by one trap and then
; stepped by another in a loop here, so interrupts are taken while the data arrives at the drive's or the card's pace.

BUSY            = 0x80000000            ; the step traps' "not finished yet"

; A(00h) open(name, mode), A(01h) lseek(fd, offset, type), A(04h) close(fd), A(05h) ioctl(fd, cmd, arg),
; A(07h) isatty(fd), A(08h) getc(fd), A(09h) putc(c, fd)
f_open:
        hle H_OPEN
        jr ra
        nop
f_lseek:
        hle H_LSEEK
        jr ra
        nop
f_close:
        hle H_CLOSE
        jr ra
        nop
f_ioctl:
        hle H_IOCTL
        jr ra
        nop
f_isatty:
        hle H_ISATTY
        jr ra
        nop
f_getc:
        hle H_GETC
        jr ra
        nop
f_putc:
        hle H_PUTC
        jr ra
        nop

; A(02h) read(fd, dst, len), A(03h) write(fd, src, len): the bytes moved, or -1
f_read:
        hle H_READ_START
        lui t0, hi(BUSY)
@wait:
        bne v0, t0, @done
        nop
        hle H_READ_STEP
        b @wait
        nop
@done:
        jr ra
        nop
f_write:
        hle H_WRITE_START
        lui t0, hi(BUSY)
@wait:
        bne v0, t0, @done
        nop
        hle H_WRITE_STEP
        b @wait
        nop
@done:
        jr ra
        nop

; B(40h) cd, B(41h) format, B(42h) firstfile, B(43h) nextfile, B(44h) rename, B(45h) erase, B(46h) undelete,
; B(54h) _get_errno, B(55h) _get_error, B(59h) testdevice
f_cd:
        hle H_CD
        jr ra
        nop
f_format:
        hle H_FORMAT
        jr ra
        nop
f_firstfile:
        hle H_FIRSTFILE
        jr ra
        nop
f_nextfile:
        hle H_NEXTFILE
        jr ra
        nop
f_rename:
        hle H_RENAME
        jr ra
        nop
f_erase:
        hle H_ERASE
        jr ra
        nop
f_undelete:
        hle H_UNDELETE
        jr ra
        nop
f_errno:
        hle H_ERRNO
        jr ra
        nop
f_get_error:
        hle H_GET_ERROR
        jr ra
        nop
f_testdevice:
        hle H_TESTDEVICE
        jr ra
        nop

; C(12h) InstallDevices(ttyflag): the FCBs cleared, the DCBs of tty, cdrom and bu
install_devices:
        hle H_DEVICES
        jr ra
        nop

; ---------------------------------------------------------------- the TTY (BeamRacer's log of what a program prints)

; A(3Ch) putchar(c), A(3Bh) getchar() (no keyboard: -1), A(3Fh) printf(text, ...), A(3Eh) puts(text), A(3Dh) gets(dst)
f_putchar:
        hle H_PUTCHAR
        jr ra
        nop
f_getchar:
        jr ra
        addiu v0, zero, -1
printf:
        sw a1, 4(sp)                    ; the arguments in a row on the caller's stack, as the calling convention allows
        sw a2, 8(sp)
        sw a3, 12(sp)
        hle H_PRINTF
        jr ra
        nop
f_puts:
        hle H_PUTS
        jr ra
        nop
f_gets:
        sb zero, 0(a0)
        jr ra
        move v0, a0

; C(19h) _ioabort(text1, text2): both on the TTY, then _ioabort_raw(1)
ioabort:
        hle H_PUTS
        move a0, a1
        hle H_PUTS
        addiu a0, zero, 1
; A(B2h) _ioabort_raw(param): longjmp(the I/O abort buffer, param)
ioabort_raw:
        move a1, a0
        la a0, ioabort_buf
        b longjmp
        nop

; C(1Ch) AdjustA0Table(): B(32h..3Bh) to A(00h..09h), B(3Ch..3Fh) to A(3Bh..3Eh)
adjust_a0_table:
        la t0, b_table + 0x32 * 4
        addiu t1, zero, A_TABLE
        addiu t2, zero, 10
@first:
        lw t3, 0(t0)
        addiu t0, t0, 4
        sw t3, 0(t1)
        addiu t2, t2, -1
        bne t2, zero, @first
        addiu t1, t1, 4
        addiu t1, zero, A_TABLE + 0x3B * 4
        addiu t2, zero, 4
@second:
        lw t3, 0(t0)
        addiu t0, t0, 4
        sw t3, 0(t1)
        addiu t2, t2, -1
        bne t2, zero, @second
        addiu t1, t1, 4
        jr ra
        nop

; ---------------------------------------------------------------- the CD-ROM

; A(54h) _96_init(), A(71h): the kernel's five CD-ROM events (F0000003h with 10h, 20h, 40h, 80h, 8000h), opened and enabled
cd_init:
        addiu sp, sp, -32
        sw ra, 28(sp)
        sw s0, 24(sp)
        sw s1, 20(sp)
        la s0, cd_specs
        la s1, cd_events
@next:
        lw a1, 0(s0)
        nop
        beq a1, zero, @done
        nop
        li a0, 0xF0000003
        addiu a2, zero, EV_MODE_FLAG
        jal open_event
        move a3, zero
        sw v0, 0(s1)
        jal enable_event
        move a0, v0
        addiu s0, s0, 4
        b @next
        addiu s1, s1, 4
@done:
        hle H_CD_INIT
        lw ra, 28(sp)
        lw s0, 24(sp)
        lw s1, 20(sp)
        jr ra
        addiu sp, sp, 32

; A(A4h) CdGetLbn(name): the first sector of a file, or -1
cd_get_lbn:
        hle H_CD_GETLBN
        jr ra
        nop

; A(A5h) CdReadSector(count, sector, buffer): the sectors read, or -1
cd_read_sector:
        hle H_CD_READ_START
        lui t0, hi(BUSY)
@wait:
        bne v0, t0, @done
        nop
        hle H_CD_READ_STEP
        b @wait
        nop
@done:
        jr ra
        nop

; A(A6h) CdGetStatus()
cd_get_status:
        hle H_CD_STATUS
        jr ra
        nop

; ---------------------------------------------------------------- the system

; A(44h) FlushCache()
flush_cache:
        hle H_FLUSH
        jr ra
        nop

; A(B4h) GetSystemInfo(index)
get_system_info:
        hle H_SYSINFO
        jr ra
        nop

; B(51h) Krom2RawAdd(sjis), B(53h) Krom2Offset(sjis): the place of a glyph in the ROM's character sets
krom2raw:
        hle H_KROM
        jr ra
        nop
krom2offset:
        hle H_KROM_OFFSET
        jr ra
        nop
