; The controller functions and the PadCard interrupt element (psx-spx "BIOS Joypad Functions"), read in MIPS through the
; SIO port on every vertical blank, as games expect (some read the buffers in the middle of a frame).
;
; Games find parts of this code at fixed distances from ChangeClearPAD, B(5Bh), and patch them (psx-spx "BIOS Patches"),
; so it is laid out for them (P = change_clear_pad):
;   P+3D8h, P+4E0h  four words each that turn the byte sent to pad 1 / pad 2 into 0 or 1; patch_optional_pad_output puts
;                   "and v0, v0, s5" there (s5 = FFh) so that any byte goes out
;   P+594h          eleven words of the delay after a pad error; patch_pad_error_handling clears them
;   P+62Ch          nine words that acknowledge the vertical blank and end the exception (when ChangeClearPAD says so);
;                   patch_no_pad_card_auto_ack clears them
;   P+7A0h          SetPadOutput(src1, -, src2, -), P+884h SetPadEnableFlag(), P+894h ClearPadEnableFlag()
;   P+9C8h          five words that acknowledge a byte on the SIO (v1 = 1F801040h, v0 = 0), which patch_card_specific_delay
;                   replaces by a call of its own (ra is saved around them)
;   P+1988h         one word of _card_info's that patch_card_info_step4 turns into a nop
; Everything not named is BeamRacer's own; the gaps are zero (nops), and other kernel code fills the large one.

        .align 16
; B(5Bh) ChangeClearPAD(flag): 1 the PadCard element acknowledges the vertical blank and ends the exception, 0 it does not
change_clear_pad:
        la t0, clear_pad
        jr ra
        sw a0, 0(t0)

; B(12h) InitPAD2(buf1, size1, buf2, size2): the buffers remembered and cleared, the pads on (unverified result: 1)
init_pad2:
        addiu sp, sp, -32
        sw ra, 28(sp)
        sw a2, 24(sp)
        sw a3, 20(sp)
        la t0, pad_buf1
        sw a0, 0(t0)
        sw a2, 4(t0)
        jal bzero
        nop
        lw a0, 24(sp)
        lw a1, 20(sp)
        jal bzero
        nop
        la t0, pad_enable
        addiu t1, zero, 1
        sw t1, 0(t0)
        lw ra, 28(sp)
        addiu v0, zero, 1
        jr ra
        addiu sp, sp, 32

; B(15h) PAD_init2(type, button_dest, -, -): type 20000000h or 20000001h only; the kernel's own buffers (filled with FFh,
; then cleared by InitPAD2), StartPAD2, button_dest remembered; the last two arguments written back to the caller's
; [sp+08h] and [sp+0Ch]; returns 2, or 0 for another type
pad_init2:
        sw a2, 8(sp)
        sw a3, 12(sp)
        lui t0, 0x2000
        beq a0, t0, @ok
        ori t0, t0, 1
        beq a0, t0, @ok
        nop
        jr ra
        move v0, zero
@ok:
        addiu sp, sp, -24
        sw ra, 20(sp)
        la t0, button_dest
        sw a1, 0(t0)
        la a0, pad_kbuf1
        addiu a1, zero, 0xFF
        jal memset
        addiu a2, zero, 0x44
        la a0, pad_kbuf1
        addiu a1, zero, 0x22
        la a2, pad_kbuf2
        jal init_pad2
        addiu a3, zero, 0x22
        jal start_pad2
        nop
        lw ra, 20(sp)
        addiu v0, zero, 2
        jr ra
        addiu sp, sp, 24

; B(16h) PAD_dr(): pad 1's buttons in bits 0-15, pad 2's in 16-31, each halfword with its first byte high; FFFFh for a pad
; that is not a digital pad (ID 41h); also written to [button_dest] (psx-spx: even when that is 0). ID 23h is treated as
; another pad (unverified)
pad_dr:
        la t0, pad_kbuf1
        move t3, zero
        addiu t4, zero, 2
@pad:
        lbu t1, 0(t0)
        lbu t2, 1(t0)
        bne t1, zero, @none
        addiu t2, t2, -0x41
        bne t2, zero, @none
        nop
        lbu t1, 2(t0)
        lbu t2, 3(t0)
        sll t1, t1, 8
        b @add
        or t1, t1, t2
@none:
        ori t1, zero, 0xFFFF
@add:
        srl t3, t3, 16
        sll t1, t1, 16
        or t3, t3, t1
        addiu t4, t4, -1
        bne t4, zero, @pad
        addiu t0, t0, pad_kbuf2 - pad_kbuf1
        la t0, button_dest
        lw t0, 0(t0)
        move v0, t3
        jr ra
        sw t3, 0(t0)

; one pad read: a0 the port (0, 1), a1 the buffer (status, ID, up to 32 bytes), a2 the bytes to send (or 0)
pad_port:
        addiu sp, sp, -48
        sw ra, 44(sp)
        sw s0, 40(sp)
        sw s1, 36(sp)
        sw s2, 32(sp)
        sw s3, 28(sp)
        sw s5, 24(sp)
        sw s6, 20(sp)
        move s6, a0
        move s0, a1
        move s1, a2
        addiu s5, zero, 0xFF
        lui t0, hi(IO)
        sll t1, s6, 13
        ori t1, t1, 0x1013              ; TX on, /CS, acknowledge, /ACK interrupt on; bit 13 the port
        sh t1, SIO_CTRL(t0)
        addiu a0, zero, 0x01
        jal sio_xchg
        addiu a1, zero, 1
        bltz v0, @fail
        addiu a0, zero, 0x42
        jal sio_xchg
        addiu a1, zero, 1
        bltz v0, @fail
        nop
        sb v0, 1(s0)
        andi s2, v0, 0x0F
        sll s2, s2, 1
        bne s2, zero, @size
        nop
        addiu s2, zero, 32
@size:
        move a0, zero
        jal sio_xchg
        addiu a1, zero, 1
        addiu t0, v0, -0x5A
        bne t0, zero, @fail
        move s3, zero
@data:
        slt t0, s3, s2
        beq t0, zero, @good
        move v0, zero
        beq s1, zero, @clip
        addu t0, s1, s3
        lbu v0, 0(t0)
        nop
@clip:
        bne s6, zero, @port2
        nop
        jal pad_clip1
        nop
        b @send
        nop
@port2:
        jal pad_clip2
        nop
@send:
        move a0, v0
        addiu t0, s2, -1
        jal sio_xchg
        slt a1, s3, t0
        bltz v0, @fail
        addu t0, s0, s3
        sb v0, 2(t0)
        b @data
        addiu s3, s3, 1
@good:
        b @end
        sb zero, 0(s0)
@fail:
        addiu t0, zero, 0xFF
        jal pad_error
        sb t0, 0(s0)
@end:
        lui t0, hi(IO)
        sh zero, SIO_CTRL(t0)
        lw ra, 44(sp)
        lw s0, 40(sp)
        lw s1, 36(sp)
        lw s2, 32(sp)
        lw s3, 28(sp)
        lw s5, 24(sp)
        lw s6, 20(sp)
        jr ra
        addiu sp, sp, 48

        .assert * <= change_clear_pad + 0x3D8, "the pad code runs into pad_clip1"
        .org change_clear_pad + 0x3D8
pad_clip1:
        sltu v0, zero, v0               ; P+3D8h: the byte for pad 1 as 0 or 1
        nop
        nop
        nop
        jr ra
        nop

        .align 16
; one byte through the SIO: a0 the byte, a1 1 when the device's /ACK must follow; the byte received, or -1 when the port
; does not answer in time
sio_xchg:
        addiu sp, sp, -24
        sw ra, 20(sp)
        sw s0, 16(sp)
        lui t0, hi(IO)
        addiu t3, zero, 0x800
@tx:
        lhu t1, SIO_STAT(t0)
        addiu t3, t3, -1
        andi t1, t1, 1
        bne t1, zero, @send
        nop
        bgtz t3, @tx
        nop
        b @fail
        nop
@send:
        sb a0, SIO_DATA(t0)
        addiu t3, zero, 0x800
@rx:
        lhu t1, SIO_STAT(t0)
        addiu t3, t3, -1
        andi t1, t1, 2
        bne t1, zero, @got
        nop
        bgtz t3, @rx
        nop
        b @fail
        nop
@got:
        lbu s0, SIO_DATA(t0)
        beq a1, zero, @ok
        addiu t3, zero, 0x800
@ack:
        lhu t1, SIO_STAT(t0)
        addiu t3, t3, -1
        andi t1, t1, 0x200
        bne t1, zero, @acked
        nop
        bgtz t3, @ack
        nop
        b @fail
        nop
@acked:
        jal sio_ack
        nop
        lui t0, hi(IO)
        addiu t1, zero, -0x81           ; I_STAT: the SIO interrupt acknowledged
        sw t1, I_STAT(t0)
@ok:
        b @out
        move v0, s0
@fail:
        addiu v0, zero, -1
@out:
        lw ra, 20(sp)
        lw s0, 16(sp)
        jr ra
        addiu sp, sp, 24

        .assert * <= change_clear_pad + 0x4E0, "sio_xchg runs into pad_clip2"
        .org change_clear_pad + 0x4E0
pad_clip2:
        sltu v0, zero, v0               ; P+4E0h: the byte for pad 2 as 0 or 1
        nop
        nop
        nop
        jr ra
        nop

        .org change_clear_pad + 0x590
pad_error:
        nop
        addiu t0, zero, 0x100           ; P+594h: a short delay after a pad error
@delay:
        addiu t0, t0, -1
        bne t0, zero, @delay
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        .assert * == change_clear_pad + 0x5C0, "the pad error delay is eleven words"
        jr ra
        nop

; the PadCard element (priority 2)
pad_vblank:
        addiu sp, sp, -40
        sw ra, 36(sp)
        jal pad_work
        sw s6, 32(sp)
        beq v0, zero, pad_vblank_out
        nop
        la t0, clear_pad
        lw s6, 0(t0)
        .org change_clear_pad + 0x62C
        beq s6, zero, pad_vblank_out    ; P+62Ch: the vertical blank acknowledged, the exception ended
        lui t1, hi(IO)
        addiu t2, zero, -2
        sw t2, I_STAT(t1)
        j return_from_exception
        nop
        nop
        nop
        nop
        .assert * == change_clear_pad + 0x650, "the acknowledge is nine words"
pad_vblank_out:
        lw ra, 36(sp)
        lw s6, 32(sp)
        addiu sp, sp, 40
        jr ra
        move v0, zero

; the PadCard element's work: on a vertical blank, both pads (when the pads are on), PAD_dr when PAD_init2 asked for it,
; and the memory card events the C# side has ready; v0 = 1 when it was a vertical blank
pad_work:
        lui t0, hi(IO)
        lw t1, I_STAT(t0)
        lw t2, I_MASK(t0)
        nop
        and t1, t1, t2
        andi t1, t1, 1
        beq t1, zero, @out
        move v0, zero
        addiu sp, sp, -24
        sw ra, 20(sp)
        la t0, pad_enable
        lw t0, 0(t0)
        nop
        beq t0, zero, @cards
        nop
        la t0, pad_buf1
        lw a1, 0(t0)
        lw a2, 8(t0)
        beq a1, zero, @second
        nop
        jal pad_port
        move a0, zero
@second:
        la t0, pad_buf1
        lw a1, 4(t0)
        lw a2, 12(t0)
        beq a1, zero, @dr
        nop
        jal pad_port
        addiu a0, zero, 1
@dr:
        la t0, button_dest
        lw t0, 0(t0)
        nop
        beq t0, zero, @cards
        nop
        jal pad_dr
        nop
@cards:
        hle H_CARD_TICK                 ; v0 = class, v1 = spec of an event to deliver, or v0 = 0
        beq v0, zero, @done
        move a0, v0
        jal deliver_event
        move a1, v1
        b @cards
        nop
@done:
        lw ra, 20(sp)
        addiu v0, zero, 1
        addiu sp, sp, 24
@out:
        jr ra
        nop

        .assert * <= change_clear_pad + 0x7A0, "pad_work runs into SetPadOutput"
        .org change_clear_pad + 0x7A0
; SetPadOutput(src1, -, src2, -): the bytes sent to the pads
set_pad_output:
        la t0, pad_buf1
        sw a0, 8(t0)
        jr ra
        sw a2, 12(t0)

        .org change_clear_pad + 0x884
; SetPadEnableFlag(), ClearPadEnableFlag()
set_pad_enable:
        lui t0, hi(pad_enable)
        addiu t1, zero, 1
        jr ra
        sw t1, lo(pad_enable)(t0)
        .org change_clear_pad + 0x894
clear_pad_enable:
        lui t0, hi(pad_enable)
        jr ra
        sw zero, lo(pad_enable)(t0)

        .org change_clear_pad + 0x9B4
; the acknowledge of a byte on the SIO (CTRL bit 4, /CS kept)
sio_ack:
        addiu sp, sp, -8
        sw ra, 4(sp)
        lui v1, 0x1F80
        ori v1, v1, 0x1040
        move v0, zero
        lhu t7, 0x0A(v1)                ; P+9C8h
        nop
        or t8, t7, v0
        ori t9, t8, 0x12
        sh t9, 0x0A(v1)
        .assert * == change_clear_pad + 0x9DC, "the acknowledge is five words"
        lw ra, 4(sp)
        nop
        jr ra
        addiu sp, sp, 8

        ; the gap up to P+1980h holds the memory card functions
        .align 16
        .include "card.s"
        .assert * <= change_clear_pad + 0x1980, "the card code runs into _card_info"

        .org change_clear_pad + 0x1980
; A(ABh) _card_info(port) (B(4Dh) is card_info_sub, card.s)
card_info:
        hle H_CARD_INFO
        nop
        addiu zero, zero, 0             ; P+1988h: the word patch_card_info_step4 clears
        jr ra
        nop
