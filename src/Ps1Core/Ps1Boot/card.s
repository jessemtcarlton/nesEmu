; The memory card functions (psx-spx "BIOS Memory Card Functions"). The card's sectors are read and written by the C# side
; (Ps1Kernel.Card.cs), a sector at the card's own pace, with the status and the events those functions give; the files
; on bu00: / bu10: go through the file functions (files.s). The early card handler and the PadCard element are here.

; B(4Ah) InitCARD2(pad_enable): pads are read with the cards when pad_enable is set; the call of the early card handler is
; written into the exception handler at +70h (lui, ori, jalr, nop: games read the address from the first two)
init_card2:
        addiu sp, sp, -24
        sw ra, 20(sp)
        la t0, pad_enable
        sw a0, 0(t0)
        la t0, exc_early_card
        la t1, early_card
        srl t2, t1, 16
        lui t3, 0x3C02                  ; lui v0, upper
        or t3, t3, t2
        sw t3, 0(t0)
        andi t2, t1, 0xFFFF
        lui t3, 0x3442                  ; ori v0, v0, lower
        or t3, t3, t2
        sw t3, 4(t0)
        li t3, 0x0040F809               ; jalr v0
        sw t3, 8(t0)
        sw zero, 12(t0)
        hle H_CARD_INIT2
        jal flush_cache
        nop
        lw ra, 20(sp)
        nop
        jr ra
        addiu sp, sp, 24

; B(4Bh) StartCARD2(), B(13h) StartPAD2(): the PadCard element queued at priority 2 (once)
start_card2:
start_pad2:
        la t0, clear_rcnt               ; the vertical blank is left to the PadCard handler (ChangeClearRCnt(3, 0)) and
        sw zero, 12(t0)                 ; enabled in I_MASK, as SCPH-1001 does (run as a black box)
        lui t0, hi(IO)
        lw t1, I_MASK(t0)
        nop
        ori t1, t1, 1
        sw t1, I_MASK(t0)
        la t0, padcard_queued
        lw t1, 0(t0)
        nop
        bne t1, zero, @done
        addiu t1, zero, 1
        sw t1, 0(t0)
        la a1, el_padcard
        la t0, pad_vblank
        sw t0, 8(a1)
        sw zero, 4(a1)
        b sys_enq_int_rp
        addiu a0, zero, 2
@done:
        jr ra
        addiu v0, zero, 1

; B(4Ch) StopCARD2(), B(14h) StopPAD2(): the PadCard element out of its chain
stop_card2:
stop_pad2:
        la t0, padcard_queued
        sw zero, 0(t0)
        la a1, el_padcard
        b sys_deq_int_rp
        addiu a0, zero, 2

; A(55h) _bu_init(), A(70h)
bu_init:
        hle H_CARD_INIT
        jr ra
        nop

; A(ACh) _card_load(port), A(ADh) _card_auto(flag),
; A(AFh) card_write_test(port), B(4Eh) _card_write(port, sector, src), B(4Fh) _card_read(port, sector, dst),
; B(50h) _new_card(), B(58h) _card_chan(), B(5Ch) _card_status(slot)
; B(4Dh) _card_info_subfunc(port): as _card_info, but SCPH-1001 (black box) delivers only the HwCARD event
card_info_sub:
        hle H_CARD_INFO_SUB
        jr ra
        nop
card_load:
        hle H_CARD_LOAD
        jr ra
        nop
card_auto:
        hle H_CARD_AUTO
        jr ra
        nop
card_write_test:
        hle H_CARD_CLEAR
        jr ra
        nop
card_write:
        hle H_CARD_WRITE
        jr ra
        nop
card_read:
        hle H_CARD_READ
        jr ra
        nop
new_card:
        hle H_CARD_NEW
        jr ra
        nop
card_chan:
        hle H_CARD_CHAN
        jr ra
        nop
card_status:
        hle H_CARD_STATUS
        jr ra
        nop

; B(5Dh) _card_wait(slot): until the status is not busy (2, 4, 8)
card_wait:
        hle H_CARD_STATUS
        andi t0, v0, 0x0E
        bne t0, zero, card_wait
        nop
        jr ra
        nop

; C(1Ah) set_card_find_mode(mode), C(1Dh) get_card_find_mode()
set_card_find_mode:
        la t0, card_find_mode
        jr ra
        sw a0, 0(t0)
get_card_find_mode:
        la t0, card_find_mode
        lw v0, 0(t0)
        jr ra
        nop

; the early card handler, called from the exception handler at +70h before most registers are saved: only at, v0, v1 and
; ra may be used. Games patch its +28h..+3Bh (five words, with v1 = 1F800000h) to wait for the card's /ACK before the
; acknowledge (psx-spx "early_card_irq_patch") and go on at +3Ch. BeamRacer's card traffic is done by the C# side, so it
; has nothing more to do.
early_card:
        lui v1, 0x1F80                  ; +00
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        nop
        lw v0, 0x1074(v1)               ; +28  I_STAT
        nop
        andi v0, v0, 0x80
        beq v0, zero, @out
        nop
        .assert * - early_card == 0x3C, "the early card handler goes on at +3Ch"
@out:
        jr ra
        nop
