; BeamRacer's System Card: a replacement for the PC Engine CD-ROM² System Card's BIOS, written from the public descriptions of its
; entry points, its RAM and the disc's IPL header (docs/cleanroom/PCECD.md), without the original's code. MIT licence.
; Bank 0 at E000h (MPR7 = 00h): the entry table, the routines, the interrupt handlers and the vectors. Bank 2 (psgdrv.s) is the
; PSG driver, mapped at C000h while it runs, as the BIOS manual's memory map has it.
; Assemble with `NesTest pcecdtest build` (src/PceCore/Resources/syscard.bin).

        .include "defs.s"
        .include "psgdefs.s"
        .include "entries.s"

; ============================================================================ boot

cd_boot:
reset:
        sei
        csh
        cld
        ldx #$FF
        txs
        lda #$FF                ; MPR0: the I/O page
        tam #$01
        lda #$F8                ; MPR1: work RAM (zero page and stack)
        tam #$02
        lda #$80                ; MPR2-6: the CD RAM's first five banks
        tam #$04
        inc a
        tam #$08
        inc a
        tam #$10
        inc a
        tam #$20
        inc a
        tam #$40
        lda #$07
        sta irq_disable         ; every interrupt off at the controller
        sta irq_status
        stz timer_ctrl
        stz $2000               ; work RAM cleared
        tii $2000, $2001, $1FFF
        jsr init_video
        jsr init_psg
        jsr default_vectors
        jsr drive_reset
        jsr ad_reset
        jsr bm_format           ; a backup RAM without the header is formatted
        lda #$05                ; the VDC's interrupt only
        sta irq_disable
        cli
        jmp ipl_boot

init_video:
        stz vce_ctrl
        stz vce_addr_lo
        stz vce_addr_hi
        clx
        ldy #2
@pal:   stz vce_data_lo
        stz vce_data_hi
        dex
        bne @pal
        dey
        bne @pal
        clx
@reg:   lda vdc_init,x
        cmp #$FF
        beq @clear
        sta vdc_ctrl
        lda vdc_init+1,x
        sta vdc_lo
        lda vdc_init+2,x
        sta vdc_hi
        inx
        inx
        inx
        bra @reg
@clear: st0 #$00                ; the whole VRAM from cleared work RAM
        st1 #$00
        st2 #$00
        st0 #$02
        ldx #16
@vram:  tia $3000, vdc_lo, $1000
        dex
        bne @vram
        lda #$02
        sta vdc_reg
        lda #$08                ; vertical blanking interrupt on, picture off
        sta vdc_crl
        stz vdc_crh
        stz vdc_mwr
        stz vdc_dcr
        ldx #$05
        cly
        jsr vdc_write
        lda #$00
        sta satb_addr
        lda #$7F
        sta satb_addr+1
        rts

vdc_init:
        .byte $09, $00, $00     ; MWR: a 32 x 32 map
        .byte $0A, $02, $02     ; HSR
        .byte $0B, $1F, $04     ; HDR: 256 dots
        .byte $0C, $02, $17     ; VPR
        .byte $0D, $DF, $00     ; VDW: 224 lines
        .byte $0E, $0C, $00     ; VCR
        .byte $05, $00, $00     ; CR
        .byte $06, $00, $00     ; RCR
        .byte $07, $00, $00     ; BXR
        .byte $08, $00, $00     ; BYR
        .byte $0F, $00, $00     ; DCR
        .byte $13, $00, $7F     ; SATB at 7F00h
        .byte $FF

init_psg:
        clx
@ch:    stx psg_ch
        stz psg_ctrl
        stz psg_ctrl+1
        inx
        cpx #6
        bne @ch
        lda #$FF
        sta psg_main
        rts

default_vectors:
        clx
@v:     lda #<irq_rti
        sta irq2_jmp,x
        lda #>irq_rti
        sta irq2_jmp+1,x
        inx
        inx
        cpx #8
        bne @v
        lda #<irq_rts
        sta vsync_hook
        sta hsync_hook
        lda #>irq_rts
        sta vsync_hook+1
        sta hsync_hook+1
        stz irq_m
        lda #$1F
        sta joyena
        lda #$A5
        sta rndseed
        lda #$3C
        sta rndseed+1
        rts

; the IPL: find the data track, read its header (sector 1), map the program's banks, load the opening picture and the program,
; and jump to it
ipl_boot:
        jsr cd_contnts          ; the disc's tracks to tnomin ... outfrm
        jsr find_data_track
        bcc @have
        jmp no_disc
@have:  tii recbase, recbase1, 3 ; both bases at the data track (BIOS manual, CD_BASE)
        stz _cl
        stz _ch
        lda #1
        sta _dl
        stz _dh
        lda #<ipl
        sta _bx
        lda #>ipl
        sta _bx+1
        stz _al
        lda #$08
        sta _ah
        jsr cd_read
        beq @read
        jmp no_disc
@read:  clx
@sig:   lda ipl+$20,x
        cmp sig_text,x
        beq @sig1
        jmp no_disc
@sig1:  inx
        cpx #23
        bne @sig
        lda ipl+8
        jsr bank_of
        tam #$04
        lda ipl+9
        jsr bank_of
        tam #$08
        lda ipl+10
        jsr bank_of
        tam #$10
        lda ipl+11
        jsr bank_of
        tam #$20
        lda ipl+12
        jsr bank_of
        tam #$40
        lda ipl+6               ; the header may be loaded over: what is needed later is kept
        sta ipl_jmp
        lda ipl+7
        sta ipl_jmp+1
        lda ipl+$0D
        sta ipl_mode
        jsr ipl_picture
        jsr ipl_adpcm
@prog0: lda ipl+0               ; the program: IPLBLN sectors from IPLBLK to IPLSTA
        sta _cl
        lda ipl+1
        sta _ch
        lda ipl+2
        sta _dl
        lda ipl+4
        sta _bx
        lda ipl+5
        sta _bx+1
        lda ipl+3
        sta ipl_left
@prog:  lda ipl_left
        beq @go
        cmp #16
        bcc @n
        lda #16
@n:     sta ipl_n
        asl a
        asl a
        asl a
        sta _ah
        stz _al
        stz _dh
        jsr cd_read
        beq @next
        jmp no_disc
@next:  clc
        lda _dl
        adc ipl_n
        sta _dl
        lda _ch
        adc #0
        sta _ch
        lda _cl
        adc #0
        sta _cl
        lda ipl_n
        asl a
        asl a
        asl a
        clc
        adc _bx+1
        sta _bx+1
        sec
        lda ipl_left
        sbc ipl_n
        sta ipl_left
        bra @prog
@go:    jmp (ipl_jmp)

; OPENMODE bit 0: the opening picture, GRPBLN records from GRPBLK: a record of colours (the 256 background colours, 512
; bytes), a record of BAT (to VRAM 0000h), then GRPBLN - 2 records of characters to VRAM at GRPADR; bit 5 clear: shown
; (BIOS manual, IPL information). The colour record's use of 512 of its bytes is (unverified).
ipl_picture:
        lda ipl_mode
        and #$01
        beq @x
        lda ipl+$11
        cmp #2
        bcc @x
        lda ipl+$0E             ; the colours to 3000h
        sta _cl
        lda ipl+$0F
        sta _ch
        lda ipl+$10
        sta _dl
        stz _bx
        lda #$30
        sta _bx+1
        lda #1
        sta _dh
        sta _al
        jsr cd_read
        bne @x
        stz vce_addr_lo
        stz vce_addr_hi
        tia $3000, vce_data_lo, 512
        jsr ipl_next            ; the BAT to VRAM 0000h
        stz _bx
        stz _bx+1
        lda #$FF
        sta _dh
        lda #1
        sta _al
        jsr cd_read
        bne @x
        jsr ipl_next            ; the characters to GRPADR
        lda ipl+$12
        sta _bx
        lda ipl+$13
        sta _bx+1
        lda ipl+$11
        dec a
        dec a
        beq @show
        sta _al
        lda #$FF
        sta _dh
        jsr cd_read
@show:  lda ipl_mode
        and #$20
        bne @x
        lda #$88                ; the background on (and the vertical blank interrupt)
        tsb vdc_crl
        jsr cr_out
@x:     rts

; _cl/_ch/_dl + 1
ipl_next:
        inc _dl
        bne @x
        inc _ch
        bne @x
        inc _cl
@x:     rts

; OPENMODE bit 1: ADPBLN records from ADPBLK to the ADPCM RAM at 0; bit 6 clear: played at ADPRATE, once (bit 7 clear) or
; repeating (BIOS manual, IPL information)
ipl_adpcm:
        lda ipl_mode
        and #$02
        beq @x
        lda ipl+$17
        beq @x
        sta _al
        lda ipl+$14
        sta _cl
        lda ipl+$15
        sta _ch
        lda ipl+$16
        sta _dl
        stz _bx
        stz _bx+1
        stz _dh
        jsr ad_trans
        bne @x
        lda ipl_mode
        and #$40
        bne @x
        stz _bx
        stz _bx+1
        stz _al
        lda ipl+$17
        asl a
        asl a
        asl a
        sta _ah
        lda ipl+$18
        sta _dh
        lda ipl_mode
        and #$80
        sta _dl
        jsr ad_play
@x:     rts

sig_text:
        .byte "PC Engine CD-ROM SYSTEM"

; an IPL bank number: 00h-7Fh count from the CD RAM's first bank (80h)
bank_of:
        cmp #$80
        bcs @k
        clc
        adc #$80
@k:     rts

; no disc, no data track or no header: a dark blue screen
no_disc:
        stz vce_addr_lo
        stz vce_addr_hi
        lda #$03
        sta vce_data_lo
        stz vce_data_hi
        lda #$88
        sta vdc_crl
        ldx #$05
        cly
        jsr vdc_write
@halt:  bra @halt

; the first data track (CD_DINFO's track type 4): its start goes to recbase; carry set when there is none
find_data_track:
        lda #<dinfo_buf
        sta _bx
        lda #>dinfo_buf
        sta _bx+1
        stz _al
        jsr cd_dinfo
        bne @none
        lda dinfo_buf
        sta trk
        lda dinfo_buf+1
        sta trk_last
@t:     lda #2
        sta _al
        lda trk
        sta _ah
        jsr cd_dinfo
        bne @none
        lda dinfo_buf+3
        and #$04
        bne @found
        lda trk
        cmp trk_last
        beq @none
        sed
        clc
        adc #1
        cld
        sta trk
        bra @t
@none:  sec
        rts
@found: jsr msf_to_lba
        lda lba
        sta recbase
        lda lba+1
        sta recbase+1
        lda lba+2
        sta recbase+2
        clc
        rts

; dinfo_buf's BCD minute / second / frame to lba: (m * 60 + s) * 75 + f - 150
msf_to_lba:
        lda dinfo_buf
        jsr ex_bcdbin
        sta _al
        stz _ah
        lda #60
        sta _bl
        stz _bh
        jsr ma_mul16u           ; minutes * 60
        lda dinfo_buf+1
        jsr ex_bcdbin
        clc
        adc _cl
        sta _al
        lda _ch
        adc #0
        sta _ah
        lda #75
        sta _bl
        stz _bh
        jsr ma_mul16u           ; seconds * 75 in dx:cx
        lda dinfo_buf+2
        jsr ex_bcdbin
        clc
        adc _cl
        sta lba+2
        lda _ch
        adc #0
        sta lba+1
        lda _dl
        adc #0
        sta lba
        sec                     ; the 2-second lead-in
        lda lba+2
        sbc #150
        sta lba+2
        lda lba+1
        sbc #0
        sta lba+1
        lda lba
        sbc #0
        sta lba
        rts

; ============================================================================ interrupts

irq2:   bbs0 irq_m, @user
        pha                     ; the CD unit (the card polls it) or BRK: the unit's interrupt enables are dropped so it
        lda io_cdctrl           ; stops asking (unverified)
        and #$83
        sta io_cdctrl
        pla
        rti
@user:  jmp (irq2_jmp)

irq1:   bbs1 irq_m, @user
        pha
        phx
        phy
        lda vdc_ctrl            ; the status (reading it acknowledges)
        sta vdc_sr
        and #$20
        beq @raster
        inc irq_cnt             ; every vertical blank (ex_vsync waits on it)
        bbs5 irq_m, @psg        ; bit 5: the game does the card's vertical blank work itself
        jsr vsync_work
@psg:   lda cp_state            ; AD_CPLAY's refills
        beq @psg2
        jsr cp_poll
@psg2:  lda psg_on              ; the PSG driver, when PSG_ON chose the vertical blank
        beq @vhook
        lda psg_mode
        beq @vhook
        jsr psg_run
@vhook: bbr4 irq_m, @raster     ; bit 4: the game's vertical blank hook
        jsr call_vsync
@raster:
        lda vdc_sr
        and #$04
        beq @done
        bbs7 irq_m, @hhook      ; bit 7: no raster work of the card's
        jsr hsync_work
@hhook: bbr6 irq_m, @done       ; bit 6: the game's raster hook
        jsr call_hsync
@done:  lda vdc_reg
        sta vdc_ctrl
        ply
        plx
        pla
        rti
@user:  jmp (irq1_jmp)

; the card's vertical blank work: the control register from vdc_crl / vdc_crh, the scroll from bg_x1 / bg_y1, the pads
; (unverified: which of these the original does, and in what order)
vsync_work:
        st0 #$05
        lda vdc_crl
        sta vdc_lo
        lda vdc_crh
        sta vdc_hi
        st0 #$07
        lda bg_x1
        sta vdc_lo
        lda bg_x1+1
        sta vdc_hi
        st0 #$08
        lda bg_y1
        sta vdc_lo
        lda bg_y1+1
        sta vdc_hi
        jsr read_pads
        lda #1
        sta pads_fresh
        inc rndseed             ; EX_RND's seed moves every vertical blank (BIOS manual, EX_RND)
        lda color_cmd           ; EX_COLORCMD's work, when the game asked for it
        beq @x
        jsr do_colors
@x:     rts

; the card's raster work: none (unverified)
hsync_work:
        rts

call_vsync:
        jmp (vsync_hook)
call_hsync:
        jmp (hsync_hook)

timer:  bbs2 irq_m, @user
        sta irq_status          ; acknowledge
        pha
        lda psg_on              ; the PSG driver, when PSG_ON chose the timer
        beq @x
        lda psg_mode
        bne @x
        phx
        phy
        jsr psg_run
        ply
        plx
@x:     pla
        rti
@user:  jmp (timer_jmp)

nmi:    bbs3 irq_m, @user
        rti
@user:  jmp (nmi_jmp)

irq_rti:
        rti
irq_rts:
        rts

; the five pads (through a multitap; one pad answers all five reads without one) into joy, joyold and joytrg: bits 0-7 are
; I, II, Select, Run, Up, Right, Down, Left, 1 when pressed
read_pads:
        lda #$01
        sta joyport
        lda #$03
        sta joyport             ; CLR: the tap starts again at pad 1
        lda #$01
        sta joyport
        clx
@pad:   lda joyport             ; SEL = 1: the directions
        asl a
        asl a
        asl a
        asl a
        sta pads_tmp,x
        stz joyport             ; SEL = 0: the buttons
        lda joyport
        and #$0F
        ora pads_tmp,x
        eor #$FF
        sta pads_tmp,x
        lda #$01
        sta joyport             ; SEL = 1: the next pad
        inx
        cpx #5
        bne @pad
        clx
@st:    lda joy,x
        sta joyold,x
        lda pads_tmp,x
        sta joy,x
        eor joyold,x
        and joy,x
        sta joytrg,x
        inx
        cpx #5
        bne @st
        rts

; ============================================================================ the drive

drive_reset:
        lda #$02
        sta io_cdreset
        ldx #$40
@w:     dex
        bne @w
        stz io_cdreset
        stz io_cdctrl
        rts

; select the drive and wait for its command phase (a drive left in another phase is reset first)
drive_select:
        lda io_cdstat
        and #$80
        beq @sel
        jsr drive_reset
@sel:   sta io_cdstat
@cmd:   lda io_cdstat
        and #$F8
        cmp #PH_COMMAND
        bne @cmd
        rts

; send cmd_buf (cmd_len bytes)
drive_send:
        jsr drive_select
        cly
@byte:  lda io_cdstat
        and #$F8
        cmp #PH_COMMAND
        bne @done
        lda cmd_buf,y
        sta io_cddata
        jsr ack
        iny
        cpy cmd_len
        bne @byte
@done:  rts

ack:    lda io_cdctrl
        ora #$80
        sta io_cdctrl
        and #$7F
        sta io_cdctrl
        rts

; wait for the status phase, take the status and the message; A = the status (0 = good), flags by it
drive_status:
@w:     lda io_cdstat
        and #$F8
        cmp #PH_STATUS
        beq @st
        cmp #PH_DATAIN
        bne @w
        lda io_autoack          ; data nobody asked for
        bra @w
@st:    lda io_cddata
        pha
        jsr ack
@m:     lda io_cdstat
        and #$F8
        cmp #PH_MESSAGE
        bne @m
        jsr ack
        pla
        rts

; a command's reply into (_bx), then its status
drive_reply:
        cly
@w:     lda io_cdstat
        and #$F8
        cmp #PH_DATAIN
        beq @b
        cmp #PH_STATUS
        bne @w
        jmp drive_status
@b:     lda io_autoack
        sta (_bx),y
        iny
        bra @w

; wait for a sector (carry clear) or the status phase (carry set)
wait_data:
@w:     lda io_cdstat
        and #$F8
        cmp #PH_DATAIN
        beq @ok
        cmp #PH_STATUS
        bne @w
        sec
        rts
@ok:    clc
        rts

clear_cmd:
        clx
@c:     stz cmd_buf,x
        inx
        cpx #10
        bne @c
        lda #10
        sta cmd_len
        rts

; lba = recbase + the record number in _cl (high), _ch, _dl (low)
rec_to_lba:
        clc
        lda recbase+2
        adc _dl
        sta lba+2
        lda recbase+1
        adc _ch
        sta lba+1
        lda recbase
        adc _cl
        sta lba
        rts

; cmd_buf = READ (6) of A sectors at lba
make_read:
        pha
        jsr clear_cmd
        pla
        sta cmd_buf+4
        lda #$08
        sta cmd_buf
        lda lba
        and #$1F
        sta cmd_buf+1
        lda lba+1
        sta cmd_buf+2
        lda lba+2
        sta cmd_buf+3
        lda #6
        sta cmd_len
        rts

; ============================================================================ CD

; CD_READ: record _cl/_ch/_dl (from the data track's start) to _dh's destination: 1 memory at _bx (_al records); 2-6 the
; MPR of that number, filled with bank _bl and the banks after it (_al records), then put back; FEh VRAM at _bx (_ax bytes);
; FFh VRAM at _bx (_al records) (BIOS manual); 0 memory at _bx (_ax bytes) (later cards, as HuC uses it; unverified).
; A = 0 when it worked.
cd_read:
        jsr rec_to_lba
        lda _bp
        sta save_bp
        lda _bp+1
        sta save_bp+1
        stz vram_odd
        lda _dh
        sta xfer_mode
        beq @bytes
        cmp #$FE
        beq @bytes
        cmp #1
        bne @recs
        stz xfer_mode           ; 1: memory at _bx, _al records (BIOS manual)
        stz xfer_left
        lda _al
        asl a
        asl a
        asl a
        sta xfer_left+1
        lda _al
        bne @count
        jmp @nothing
@recs:  lda _al
        bne @count
        jmp @nothing
@bytes: lda _al
        sta xfer_left
        lda _ah
        sta xfer_left+1
        ora xfer_left
        bne @round
        jmp @nothing
@round: lda xfer_left           ; sectors = (bytes + 2047) / 2048
        clc
        adc #$FF
        lda xfer_left+1
        adc #$07
        ror a
        lsr a
        lsr a
@count: sta xfer_secs
        jsr make_read
        lda xfer_mode           ; the destination
        beq @mem
        cmp #$FE
        bcs @vram
        jsr mpr_save            ; an MPR: the bank goes there for the transfer
        lda _bl
        sta xfer_bank
        jsr mpr_set
        lda xfer_mode
        asl a
        asl a
        asl a
        asl a
        asl a
        sta _bp+1
        sta xfer_win
        clc
        adc #$20
        sta xfer_win+1
        stz _bp
        bra @send
@vram:  php
        sei
        st0 #$00
        lda _bx
        sta vdc_lo
        lda _bx+1
        sta vdc_hi
        st0 #$02
        lda #$02
        sta vdc_reg
        plp
        bra @send
@mem:   lda _bx
        sta _bp
        lda _bx+1
        sta _bp+1
@send:  jsr drive_send
@loop:  lda xfer_secs
        beq @end
        jsr wait_data
        bcs @end
        dec xfer_secs
        jsr one_sector
        bra @loop
@end:   lda xfer_mode
        beq @done
        cmp #$FE
        bcs @done
        lda xfer_save
        jsr mpr_set
@done:  lda save_bp
        sta _bp
        lda save_bp+1
        sta _bp+1
        jmp drive_status
@nothing:
        cla
        rts

; one sector to the destination
one_sector:
        lda xfer_mode
        beq @mem
        cmp #$FF
        beq sector_vram
        cmp #$FE
        beq @mem
        jmp sector_mpr
@mem:   lda xfer_left+1         ; a whole sector, or the last part of the bytes
        cmp #$08
        bcc @part
        sec
        sbc #$08
        sta xfer_left+1
        lda xfer_mode
        bne sector_vram
        jmp sector_mem
@part:  jmp sector_part

sector_mem:
        ldx #8
@p:     cly
@b:     lda io_autoack
        sta (_bp),y
        iny
        bne @b
        inc _bp+1
        dex
        bne @p
        rts

sector_vram:
        ldx #4
@p:     cly
@b:     lda io_autoack
        sta vdc_lo
        lda io_autoack
        sta vdc_hi
        iny
        bne @b
        dex
        bne @p
        rts

sector_mpr:
        ldx #8
@p:     cly
@b:     lda io_autoack
        sta (_bp),y
        iny
        bne @b
        inc _bp+1
        lda _bp+1
        cmp xfer_win+1
        bne @n
        lda xfer_win            ; past the window: the next bank
        sta _bp+1
        inc xfer_bank
        lda xfer_bank
        jsr mpr_set
@n:     dex
        bne @p
        rts

; the last xfer_left (under 2048) bytes to memory or VRAM, then the rest of the sector is read and dropped
sector_part:
        sec
        lda #<2048
        sbc xfer_left
        sta cnt2
        lda #>2048
        sbc xfer_left+1
        sta cnt2+1
@b:     lda xfer_left
        ora xfer_left+1
        beq @drop
        lda io_autoack
        ldx xfer_mode
        bne @v
        sta (_bp)
        inc _bp
        bne @dec
        inc _bp+1
        bra @dec
@v:     ldx vram_odd
        bne @hi
        sta vdc_lo
        inc vram_odd
        bra @dec
@hi:    sta vdc_hi
        stz vram_odd
@dec:   lda xfer_left
        bne @d1
        dec xfer_left+1
@d1:    dec xfer_left
        bra @b
@drop:  lda cnt2
        ora cnt2+1
        beq @x
        lda io_autoack
        lda cnt2
        bne @d2
        dec cnt2+1
@d2:    dec cnt2
        bra @drop
@x:     rts

; the MPR xfer_mode names (2-6; 1 is the work RAM and is not changed): its value to xfer_save, or A into it
mpr_save:
        lda xfer_mode
        cmp #2
        bne @m3
        tma #$04
        bra @k
@m3:     cmp #3
        bne @m4
        tma #$08
        bra @k
@m4:     cmp #4
        bne @m5
        tma #$10
        bra @k
@m5:     cmp #5
        bne @m6
        tma #$20
        bra @k
@m6:     tma #$40
@k:     sta xfer_save
        rts

mpr_set:
        pha
        lda xfer_mode
        cmp #2
        bne @m3
        pla
        tam #$04
        rts
@m3:     cmp #3
        bne @m4
        pla
        tam #$08
        rts
@m4:     cmp #4
        bne @m5
        pla
        tam #$10
        rts
@m5:     cmp #5
        bne @m6
        pla
        tam #$20
        rts
@m6:     pla
        tam #$40
        rts

cd_reset:
        jsr drive_reset
        cla
        rts

; CD_BASE: the base the record numbers count from: _bh's type (00h sector _al/_ah/_bl, 40h minute / second / frame in BCD,
; 80h track _al in BCD), _cl bits 0-1 which base (0 both, 1 the first, 2 the second, 3 none); out _al/_ah/_bl the first
; (BIOS manual). The second base is kept but not used for reads (unverified: when the original turns to it).
cd_base:
        lda _cl
        and #$03
        cmp #$03
        beq @out
        pha
        lda _bh
        and #$C0
        beq @lba
        cmp #$40
        beq @msf
        lda #<dinfo_buf         ; a track's start
        sta _bx
        lda #>dinfo_buf
        sta _bx+1
        lda _al
        sta _ah
        lda #2
        sta _al
        jsr cd_dinfo
        beq @conv
        pla
        lda #$01
        rts
@msf:   lda _al
        sta dinfo_buf
        lda _ah
        sta dinfo_buf+1
        lda _bl
        sta dinfo_buf+2
@conv:  jsr msf_to_lba
        bra @set
@lba:   lda _al
        sta lba
        lda _ah
        sta lba+1
        lda _bl
        sta lba+2
@set:   pla
        cmp #$02
        beq @second
        lda lba
        sta recbase
        lda lba+1
        sta recbase+1
        lda lba+2
        sta recbase+2
        lda _cl
        and #$03
        bne @out
@second:
        lda lba
        sta recbase1
        lda lba+1
        sta recbase1+1
        lda lba+2
        sta recbase1+2
@out:   lda recbase
        sta _al
        lda recbase+1
        sta _ah
        lda recbase+2
        sta _bl
        cla
        rts

; CD_SEEK: the head to record _cl / _ch / _dl
cd_seek:
        jsr rec_to_lba
        jsr clear_cmd
        lda #$D8
        sta cmd_buf
        lda lba
        sta cmd_buf+2
        lda lba+1
        sta cmd_buf+3
        lda lba+2
        sta cmd_buf+4
        jsr drive_send
        jmp drive_status

; CD_EXEC: CD_READ of _al records (_dh 1: to _bx; 2-6: into that MPR from bank _bl), then the program runs at _bx, or at
; the start of the MPR's window (unverified); a failed read resets the machine (BIOS manual)
cd_exec:
        lda _dh
        cmp #1
        beq @rd
        cmp #2                  ; 0 and 7 up: memory too (unverified)
        bcc @mem
        cmp #7
        bcc @rd
@mem:   lda #1
        sta _dh
@rd:    jsr cd_read
        beq @ok
        jmp reset
@ok:    lda _dh
        cmp #1
        beq @local
        asl a
        asl a
        asl a
        asl a
        asl a
        sta _bh
        stz _bl
@local: jmp (_bx)

; CD_PLAY: from _al/_ah/_bl (_bh's top bits: 00h sector, 40h minute / second / frame, 80h track, C0h where it is now) to
; _cl/_ch/_dl (_dh's top bits likewise, C0h the disc's end), _dh's low bits the mode (1 repeat, 2 normal, 0 mute)
cd_play:
        lda _bh
        and #$C0
        cmp #$C0
        beq @end
        pha
        jsr clear_cmd
        pla
        sta cmd_buf+9
        lda #$D8
        sta cmd_buf
        lda _al
        sta cmd_buf+2
        lda _ah
        sta cmd_buf+3
        lda _bl
        sta cmd_buf+4
        jsr drive_send
        jsr drive_status
        bne @x
@end:   jsr clear_cmd
        lda #$D9
        sta cmd_buf
        lda _dh                 ; mode 4 keeps the last one (BIOS manual)
        and #$07
        cmp #4
        bcc @m
        lda play_mode
@m:     and #$03
        sta play_mode
        sta cmd_buf+1
        lda _dh
        and #$C0
        sta cmd_buf+9
        lda _cl
        sta cmd_buf+2
        lda _ch
        sta cmd_buf+3
        lda _dl
        sta cmd_buf+4
        jsr drive_send
        jsr drive_status
@x:     rts

; CD_SEARCH: to _al/_ah/_bl (_bh's top bits the type) and wait there paused, or play (_bh bit 1)
cd_search:
        jsr clear_cmd
        lda _bh
        and #$C0
        sta cmd_buf+9
        lda _bh                 ; bit 1: play from there; bit 0 (return at once) is not done: it waits (BIOS manual)
        and #$02
        beq @pause
        lda #$01
        sta cmd_buf+1
@pause: lda #$D8
        sta cmd_buf
        lda _al
        sta cmd_buf+2
        lda _ah
        sta cmd_buf+3
        lda _bl
        sta cmd_buf+4
        jsr drive_send
        jmp drive_status

cd_pause:
        jsr clear_cmd
        lda #$DA
        sta cmd_buf
        jsr drive_send
        jmp drive_status

; CD_STAT: A = 0 asks whether the drive is busy (0 = not), otherwise whether it is ready (0 = ready)
cd_stat:
        cmp #0
        bne @ready
        lda io_cdstat
        and #$80
        rts
@ready: jsr clear_cmd
        lda #6
        sta cmd_len
        jsr drive_send
        jmp drive_status

; CD_SUBQ: the subchannel Q (10 bytes) to (_bx)
cd_subq:
        jsr clear_cmd
        lda #$DD
        sta cmd_buf
        lda #10
        sta cmd_buf+4
        jsr drive_send
        jmp drive_reply

; CD_DINFO: _al = 0 the first and last track, 1 the disc's length, 2 track _ah's start and type; to (_bx)
cd_dinfo:
        jsr clear_cmd
        lda #$DE
        sta cmd_buf
        lda _al
        sta cmd_buf+1
        lda _ah
        sta cmd_buf+2
        jsr drive_send
        jmp drive_reply

; CD_CONTNTS: the disc's first and last track to tnomin / tnomax and the lead-out's start to outmin / outsec / outfrm (BCD)
; (BIOS manual, p. 18); A = 0
cd_contnts:
        lda #<dinfo_buf
        sta _bx
        lda #>dinfo_buf
        sta _bx+1
        stz _al
        jsr cd_dinfo
        bne @x
        lda dinfo_buf
        sta tnomin
        lda dinfo_buf+1
        sta tnomax
        lda #1
        sta _al
        jsr cd_dinfo
        bne @x
        lda dinfo_buf
        sta outmin
        lda dinfo_buf+1
        sta outsec
        lda dinfo_buf+2
        sta outfrm
        cla
@x:     rts

; CD_FADE: A to the fader (0 cancels; 08h / 0Ch the CD-DA over 6 / 2.5 s; 0Ah / 0Eh the ADPCM)
cd_fade:
        sta fader
        cla
        rts

; not done here (BeamRacer's core logs their use)
ex_joyrep:
grp_bios:
ad_stream_start:
ad_stream_poll:
        cla
        rts

; CD_SUBRD: the playing subcode's P-W bits; no subcode port is modelled here, so A = 0 with carry set ("SUBCODE not played",
; BIOS manual p. 18)
cd_subrd:
        cla
        sec
        rts

; CD_PCMRD: A = 0 the right channel, 1 the left: the playing CD-DA sample in X (low) and Y (high) (BIOS manual p. 18). 1803h
; bit 1 says which channel 1805h / 1806h give, and each read of 1803h turns it to the other (pcetech.txt)
cd_pcmrd:
        tax
        lda io_cdirq
        and #$02                ; the channel given before this read (1 right): the next read gives the other
        bne @was_r
        cpx #0
        beq @ok                 ; was left, now right: wanted right
        bra @turn
@was_r: cpx #0
        bne @ok                 ; was right, now left: wanted left
@turn:  lda io_cdirq
@ok:    ldx $1805
        ldy $1806
        cla
        rts

; ============================================================================ the PSG driver (bank 2)

; PSG_BIOS: _dh the function (the PSG driver manual); A broken (its result for PSG_MSTAT / SSTAT), X and Y kept
psg_bios:
        php
        sei
        phx
        phy
        jsr psg_map
        jsr $C000
        jsr psg_unmap
        ply
        plx
        lda psg_ret
        plp
        rts

; PSG_DRIVER: one tick of the driver, for a game that runs it from its own timer routine (the BIOS manual, EX_SETVEC)
psg_driver:
        lda psg_on
        beq @x
        php
        sei
        phx
        phy
        jsr psg_run
        ply
        plx
        plp
@x:     rts

; one tick, the sound data's banks and the driver mapped and put back
psg_run:
        jsr psg_map
        jsr $C003
        jsr psg_unmap
        rts

psg_unmap:
        pla                     ; (the return address over the three MPRs)
        sta psg_tmp+2
        pla
        sta psg_tmp+3
        pla
        tam #$10
        pla
        tam #$20
        pla
        tam #$40
        lda psg_tmp+3
        pha
        lda psg_tmp+2
        pha
        rts

; MPR4-6 kept on the stack under the return address; MPR6 = bank 2 (the driver), MPR4 / MPR5 = PSG_BANK's banks
psg_map:
        pla
        sta psg_tmp+2
        pla
        sta psg_tmp+3
        tma #$40
        pha
        tma #$20
        pha
        tma #$10
        pha
        lda psg_tmp+3
        pha
        lda psg_tmp+2
        pha
        lda #$02
        tam #$40
        lda psg_bank0
        tam #$10
        lda psg_bank1
        tam #$20
        rts

; ============================================================================ ADPCM

ad_reset:
        stz cp_state
        lda #$80
        sta ad_ctrl
        stz ad_ctrl
        stz ad_dma
        stz ad_rate
        cla
        rts

; the ADPCM address latch from _bx (or A / X: low / high), then 180Dh bit A pulsed
ad_latch_bx:
        lda _bx
        sta ad_addr_lo
        lda _bx+1
        sta ad_addr_hi
        rts

ad_pulse:
        tsb ad_ctrl
        trb ad_ctrl
        rts

; AD_TRANS: _al sectors from record _cl/_ch/_dl to ADPCM RAM at _bx (the drive's DMA)
ad_trans:
        jsr rec_to_lba
        lda _dh                 ; _dh = 0: from _bx; else where writing got to (BIOS manual)
        bne @cur
        jsr ad_latch_bx
        lda #$02
        jsr ad_pulse
@cur:
        lda #$02
        sta ad_dma
        lda _al
        jsr make_read
        jsr drive_send
        jsr drive_status
        pha
        stz ad_dma
        pla
        rts

; AD_READ: _ax bytes of ADPCM RAM from _cx to memory at _bx (_dh = 0) or VRAM at _bx (_dh = FFh)
ad_read:
        lda _cl
        sta ad_addr_lo
        lda _ch
        sta ad_addr_hi
        lda #$08
        jsr ad_pulse
        lda ad_data             ; the first read gives the old buffer
        jsr ad_begin
@b:     jsr count_down
        bcs ad_end
        lda ad_data
        jsr ad_store
        bra @b

; AD_WRITE: _ax bytes from memory at _bx (_dh = 0) or VRAM at _bx (_dh = FFh) to ADPCM RAM at _cx
ad_write:
        lda _cl
        sta ad_addr_lo
        lda _ch
        sta ad_addr_hi
        lda #$02
        jsr ad_pulse
        jsr ad_begin
@b:     jsr count_down
        bcs ad_end
        jsr ad_fetch
        sta ad_data
        bra @b

ad_begin:
        lda _bp
        sta save_bp
        lda _bp+1
        sta save_bp+1
        lda _bx
        sta _bp
        lda _bx+1
        sta _bp+1
        lda _al
        sta cnt
        lda _ah
        sta cnt+1
        stz vram_odd
        lda _dh
        cmp #$FF
        bne @x
        php
        sei
        st0 #$00
        lda _bx
        sta vdc_lo
        lda _bx+1
        sta vdc_hi
        st0 #$01
        lda _bx
        sta vdc_lo
        lda _bx+1
        sta vdc_hi
        st0 #$02
        lda #$02
        sta vdc_reg
        plp
@x:     rts

ad_end:
        lda save_bp
        sta _bp
        lda save_bp+1
        sta _bp+1
        cla
        rts

; carry set when cnt is zero, else cnt - 1
count_down:
        lda cnt
        ora cnt+1
        bne @n
        sec
        rts
@n:     lda cnt
        bne @l
        dec cnt+1
@l:     dec cnt
        clc
        rts

ad_store:
        ldx _dh
        bne @v
        sta (_bp)
        inc _bp
        bne @x
        inc _bp+1
@x:     rts
@v:     ldx vram_odd
        bne @hi
        sta vdc_lo
        inc vram_odd
        rts
@hi:    sta vdc_hi
        stz vram_odd
        rts

ad_fetch:
        ldx _dh
        bne @v
        lda (_bp)
        inc _bp
        bne @x
        inc _bp+1
@x:     rts
@v:     ldx vram_odd
        bne @hi
        lda vdc_lo
        inc vram_odd
        rts
@hi:    lda vdc_hi
        stz vram_odd
        rts

; AD_PLAY: _ax bytes from ADPCM address _bx at rate _dh (32 kHz / (16 - n)); _dl bit 0: keep the address and length set
; before; bit 7: play on past the end (no stop) (unverified)
ad_play:
        lda #$60
        trb ad_ctrl             ; stop what plays
        lda _dl
        and #$01
        bne @rate
        jsr ad_latch_bx
        lda #$08
        jsr ad_pulse
        lda _al
        sta ad_addr_lo
        lda _ah
        sta ad_addr_hi
        lda #$10
        jsr ad_pulse
@rate:  lda _dh
        sta ad_rate
        lda _dl
        and #$80
        bne @loop
        lda #$60                ; play, stop at the end
        tsb ad_ctrl
        cla
        rts
@loop:  lda #$40
        tsb ad_ctrl
        cla
        rts

ad_stop:
        stz cp_state
        lda #$60
        trb ad_ctrl
        cla
        rts

; AD_CPLAY: plays _al / _ah / _bl records (low, middle, high) of ADPCM from record _cl / _ch / _dl at rate _dh, reading them
; into the ADPCM RAM while it plays (BIOS manual p. 22, at least 32 records). BeamRacer's way: the first 32 records fill the
; 64 KB; then each time half of it has played (the half flag, the length kept at FFFFh) the vertical blank reads the next 16
; records into that half by the drive's DMA, the drive left to work between vertical blanks. A game's own drive command while
; a refill is read ends the streaming (as the manual warns). A = 0, or the drive's status for the first read.
ad_cplay:
        stz cp_state
        jsr rec_to_lba
        tii lba, cp_lba, 3
        lda _bl
        sta cp_left
        lda _ah
        sta cp_left+1
        lda _al
        sta cp_left+2
        lda #$80                ; the ADPCM reset, then its write address 0
        sta ad_ctrl
        stz ad_ctrl
        lda _dh
        sta ad_rate
        stz ad_addr_lo
        stz ad_addr_hi
        lda #$02
        jsr ad_pulse
        lda #32                 ; the first fill: 32 records, or all of them
        jsr cp_take
        lda cp_n
        jsr make_read
        lda #$02
        sta ad_dma
        jsr drive_send
        jsr drive_status
        pha
        stz ad_dma
        pla
        bne @x
        stz ad_addr_lo          ; the read address 0
        stz ad_addr_hi
        lda #$08
        jsr ad_pulse
        jsr cp_more
        bne @stream
        lda cp_n                ; all read: the length is n records, stopping at the end
        asl a
        asl a
        asl a
        sta ad_addr_hi
        stz ad_addr_lo
        lda #$10
        jsr ad_pulse
        lda #$60
        tsb ad_ctrl
        cla
        rts
@stream:
        jsr cp_length
        stz cp_half
        stz cp_tail
        lda #1
        sta cp_state
        lda #$40                ; play on (the length is set again at each half)
        tsb ad_ctrl
        cla
@x:     rts

; cp_n = the smaller of A and the records left; the READ command for them at cp_lba in cp_cmd; then cp_lba and cp_left moved
; on by cp_n (the interrupt's own variables: a game's CD call may be using lba and cmd_buf)
cp_take:
        sta cp_n
        lda cp_left
        ora cp_left+1
        bne @n
        lda cp_left+2
        cmp cp_n
        bcs @n
        sta cp_n
@n:     lda #$08
        sta cp_cmd
        lda cp_lba
        and #$1F
        sta cp_cmd+1
        lda cp_lba+1
        sta cp_cmd+2
        lda cp_lba+2
        sta cp_cmd+3
        lda cp_n
        sta cp_cmd+4
        stz cp_cmd+5
        clc
        lda cp_lba+2
        adc cp_n
        sta cp_lba+2
        bcc @l
        inc cp_lba+1
        bne @l
        inc cp_lba
@l:     sec
        lda cp_left+2
        sbc cp_n
        sta cp_left+2
        bcs @x
        lda cp_left+1
        bne @m
        dec cp_left
@m:     dec cp_left+1
@x:     rts

; Z clear when records are left to read
cp_more:
        lda cp_left
        ora cp_left+1
        ora cp_left+2
        rts

; the length FFFFh (the half flag after 32 KB; latching it clears the flag)
cp_length:
        lda #$FF
        sta ad_addr_lo
        sta ad_addr_hi
        lda #$10
        jmp ad_pulse

; the vertical blank's part of AD_CPLAY
cp_poll:
        lda cp_state
        cmp #2
        bne @play
        jmp @reading
@play:  cmp #3
        beq @start
        lda io_cdirq            ; playing: has half of the RAM played?
        and #$04
        beq @x
        lda cp_tail
        beq @refill
        dec cp_tail
        beq @stop               ; the half with the last records has played
        lda cp_last             ; the last records play now: their length, then the stop at the end
        asl a
        asl a
        asl a
        sta ad_addr_hi
        stz ad_addr_lo
        lda #$10
        jsr ad_pulse
        lda #$20
        tsb ad_ctrl
@stop:  stz cp_state
        rts
@refill:
        jsr cp_length
        lda #3
        sta cp_state
@start: lda io_cdstat           ; the drive must be free
        bmi @x
        lda cp_half             ; the half to fill
        stz ad_addr_lo
        sta ad_addr_hi
        lda #$02
        jsr ad_pulse
        lda cp_half
        eor #$80
        sta cp_half
        lda #16
        jsr cp_take
        sta io_cdstat           ; select the drive
        ldx #0
@cmd:   lda io_cdstat
        and #$F8
        cmp #PH_COMMAND
        bne @cmd
@byte:  lda cp_cmd,x
        sta io_cddata
        jsr ack
        inx
        cpx #6
        beq @sent
        lda io_cdstat
        and #$F8
        cmp #PH_COMMAND
        beq @byte
@sent:  lda #$02
        sta ad_dma
        lda #2
        sta cp_state
@x:     rts
@reading:
        lda io_cdstat           ; the refill read: done at the status phase
        bpl @lost               ; the drive was reset (a game's own command)
        and #$F8
        cmp #PH_STATUS
        bne @x
        lda io_cddata
        jsr ack
@m:     lda io_cdstat
        and #$F8
        cmp #PH_MESSAGE
        bne @m
        jsr ack
        stz ad_dma
        lda #1
        sta cp_state
        jsr cp_more
        bne @x
        lda cp_n                ; that was the last: two more half flags (this half then the one just filled)
        sta cp_last
        lda #2
        sta cp_tail
        rts
@lost:  stz ad_dma
        stz cp_state
        rts

; AD_STAT: A = 0 when the ADPCM is not playing; X = 1 stopped, 0 playing (BIOS manual; its X = 4, less than half left, is not
; given: the half flag is at 1803h, whose reading locks the backup RAM)
ad_stat:
        ldx #1
        lda ad_status
        and #$08
        beq @x
        clx
@x:     rts

; ============================================================================ backup RAM (2 KB at page F7h, mapped at 8000h)
; "HUBM", the end of the RAM (8800h), the first free byte, eight zeros; then the files: size (2, the 16-byte header included),
; checksum (2: the name and data bytes add up to its negation), name (12: two id bytes and ten characters), data; two zero
; bytes end the list (the layout public BRAM tools and HuC's library use).

bm_begin:
        tma #$10
        sta bm_mpr
        lda #$F7
        tam #$10
        lda #$80
        sta bram_unlock
        lda _bp
        sta save_bp
        lda _bp+1
        sta save_bp+1
        lda _si
        sta save_si
        lda _si+1
        sta save_si+1
        rts

; restores the MPR and the pointers and locks the RAM; A (the result) and the flags by it are kept
bm_end:
        pha
        lda io_cdirq
        lda bm_mpr
        tam #$10
        lda save_bp
        sta _bp
        lda save_bp+1
        sta _bp+1
        lda save_si
        sta _si
        lda save_si+1
        sta _si+1
        pla
        rts

bm_valid:
        lda $8000
        cmp #'H'
        bne @x
        lda $8001
        cmp #'U'
        bne @x
        lda $8002
        cmp #'B'
        bne @x
        lda $8003
        cmp #'M'
@x:     rts

; BM_FORMAT: writes the header when the RAM has none
bm_format:
        jsr bm_begin
        jsr bm_valid
        beq @ok
        lda #'H'
        sta $8000
        lda #'U'
        sta $8001
        lda #'B'
        sta $8002
        lda #'M'
        sta $8003
        stz $8004
        lda #$88
        sta $8005
        lda #$10
        sta $8006
        lda #$80
        sta $8007
        clx
@z:     stz $8008,x
        inx
        cpx #10
        bne @z
@ok:    cla
        jmp bm_end

; BM_FREE: the bytes a new file's data can use: _cx (and X low, Y high), A = 0, FFh not formatted (BIOS manual; X / Y unverified)
bm_free:
        jsr bm_begin
        jsr bm_valid
        bne @bad
        sec
        lda $8004
        sbc $8006
        sta _cl
        lda $8005
        sbc $8007
        sta _ch
        sec
        lda _cl
        sbc #$12
        sta _cl
        lda _ch
        sbc #0
        sta _ch
        bcs @ok
        stz _cl
        stz _ch
@ok:    ldx _cl
        ldy _ch
        cla
        jmp bm_end
@bad:   lda #$FF
        jmp bm_end

; the file named at (_ax) (copied to bm_namebuf): _bp = its entry, carry clear; carry set when there is none (_bp = the
; terminator)
bm_find:
        lda _al
        sta _si
        lda _ah
        sta _si+1
        cly
@nm:    lda (_si),y
        sta bm_namebuf,y
        iny
        cpy #12
        bne @nm
        lda #$10
        sta _bp
        lda #$80
        sta _bp+1
@e:     lda (_bp)
        ldy #1
        ora (_bp),y
        bne @cmp
        sec
        rts
@cmp:   ldy #4
@c:     lda (_bp),y
        cmp bm_namebuf-4,y
        bne @next
        iny
        cpy #16
        bne @c
        clc
        rts
@next:  jsr bm_skip
        bra @e

; _bp to the next entry
bm_skip:
        clc
        lda (_bp)
        adc _bp
        tax
        ldy #1
        lda (_bp),y
        adc _bp+1
        sta _bp+1
        stx _bp
        rts

; the checksum of the entry at _bp: the negated sum of its bytes from 4 to its size
bm_sum:
        lda (_bp)
        sec
        sbc #4
        sta cnt
        ldy #1
        lda (_bp),y
        sbc #0
        sta cnt+1
        stz bm_tmp
        stz bm_tmp+1
        lda _bp
        clc
        adc #4
        sta _si
        lda _bp+1
        adc #0
        sta _si+1
@b:     jsr count_down
        bcs @done
        clc
        lda (_si)
        adc bm_tmp
        sta bm_tmp
        lda bm_tmp+1
        adc #0
        sta bm_tmp+1
        inc _si
        bne @b
        inc _si+1
        bra @b
@done:  sec
        cla
        sbc bm_tmp
        ldy #2
        sta (_bp),y
        cla
        sbc bm_tmp+1
        iny
        sta (_bp),y
        rts

; _si = the entry's data + _dx; carry set when _dx + _cx passes the file's end
bm_place:
        lda (_bp)
        sec
        sbc #16
        sta bm_tmp
        ldy #1
        lda (_bp),y
        sbc #0
        sta bm_tmp+1            ; the data's size
        clc
        lda _dl
        adc _cl
        sta bm_tmp+2
        lda _dh
        adc _ch
        sta bm_tmp+3            ; offset + count
        bcs @x
        lda bm_tmp+1
        cmp bm_tmp+3
        bcc @x
        bne @ok
        lda bm_tmp
        cmp bm_tmp+2
        bcc @x
@ok:    clc
        lda _bp
        adc #16
        sta _si
        lda _bp+1
        adc #0
        sta _si+1
        clc
        lda _si
        adc _dl
        sta _si
        lda _si+1
        adc _dh
        sta _si+1
        clc
        rts
@x:     sec
        rts

; BM_READ: _cx bytes from offset _dx of the file named at (_ax) to (_bx); A = 0, 1 no such file, FFh not formatted (BIOS
; manual); 2 past its end (the manual's 2 is a checksum error, which is not checked here; unverified)
bm_read:
        jsr bm_begin
        jsr bm_valid
        beq @v
        lda #$FF
        jmp bm_end
@v:
        jsr bm_find
        bcs @nf
        jsr bm_place
        bcs @past
        lda _cl
        sta cnt
        lda _ch
        sta cnt+1
        lda _bx
        sta bm_tmp
        lda _bx+1
        sta bm_tmp+1
@b:     jsr count_down
        bcs @ok
        lda (_si)
        sta (_bx)
        inc _si
        bne @s
        inc _si+1
@s:     inc _bx
        bne @b
        inc _bx+1
        bra @b
@ok:    lda bm_tmp
        sta _bx
        lda bm_tmp+1
        sta _bx+1
        cla
        jmp bm_end
@nf:    lda #1
        jmp bm_end
@past:  lda #2
        jmp bm_end

; BM_WRITE: _cx bytes from (_bx) to offset _dx of the file named at (_ax), made (as large as offset + count) when there is
; none; A = 0, 1 no room, FFh not formatted (BIOS manual); 2 past its end (unverified)
bm_write:
        jsr bm_begin
        jsr bm_valid
        beq @v
        lda #$FF
        jmp bm_end
@full:  lda #1
        jmp bm_end
@v:     jsr bm_find
        bcs @new
        jmp @have
@new:   ; a new file at the terminator (_bp): its size is 16 + offset + count; it must leave room for a new terminator
        clc
        lda _dl
        adc _cl
        sta bm_tmp
        lda _dh
        adc _ch
        sta bm_tmp+1
        bcs @full
        clc
        lda bm_tmp
        adc #16
        sta bm_tmp
        lda bm_tmp+1
        adc #0
        sta bm_tmp+1
        bcs @full
        clc
        lda _bp
        adc bm_tmp
        sta bm_tmp+2
        lda _bp+1
        adc bm_tmp+1
        sta bm_tmp+3            ; the new terminator's place
        bcs @full
        clc
        lda bm_tmp+2
        adc #2
        tax
        lda bm_tmp+3
        adc #0
        cmp $8005
        bcc @fits
        bne @full
        cpx $8004
        beq @fits
        bcs @full
@fits:  lda bm_tmp
        sta (_bp)
        ldy #1
        lda bm_tmp+1
        sta (_bp),y
        ldy #4
@n:     lda bm_namebuf-4,y      ; the name
        sta (_bp),y
        iny
        cpy #16
        bne @n
        lda bm_tmp+2
        sta $8006
        sta _si
        lda bm_tmp+3
        sta $8007
        sta _si+1
        cla
        sta (_si)
        ldy #1
        sta (_si),y
        lda _bp
        clc
        adc #16
        sta _si
        lda _bp+1
        adc #0
        sta _si+1
@zero:  lda _si
        cmp bm_tmp+2
        bne @z1
        lda _si+1
        cmp bm_tmp+3
        beq @have
@z1:    cla
        sta (_si)
        inc _si
        bne @zero
        inc _si+1
        bra @zero
@have:  jsr bm_place
        bcs @past
        lda _cl
        sta cnt
        lda _ch
        sta cnt+1
        lda _bx
        sta bm_tmp
        lda _bx+1
        sta bm_tmp+1
@b:     jsr count_down
        bcs @sum
        lda (_bx)
        sta (_si)
        inc _si
        bne @s
        inc _si+1
@s:     inc _bx
        bne @b
        inc _bx+1
        bra @b
@sum:   lda bm_tmp
        sta _bx
        lda bm_tmp+1
        sta _bx+1
        jsr bm_sum
        cla
        jmp bm_end
@past:  lda #2
        jmp bm_end

; BM_DELETE: removes the file named at (_ax); A = 0, 1 no such file, FFh not formatted (BIOS manual)
bm_delete:
        jsr bm_begin
        jsr bm_valid
        beq @v
        lda #$FF
        jmp bm_end
@v:
        jsr bm_find
        bcs @nf
        ; _si = the next entry; move everything from there to the terminator (and its two bytes) down to _bp
        lda (_bp)
        clc
        adc _bp
        sta _si
        ldy #1
        lda (_bp),y
        adc _bp+1
        sta _si+1
        lda $8006
        clc
        adc #2
        sta bm_tmp
        lda $8007
        adc #0
        sta bm_tmp+1
@m:     lda _si
        cmp bm_tmp
        bne @c
        lda _si+1
        cmp bm_tmp+1
        beq @done
@c:     lda (_si)
        sta (_bp)
        inc _si
        bne @s
        inc _si+1
@s:     inc _bp
        bne @m
        inc _bp+1
        bra @m
@done:  sec                     ; the first free byte is where the terminator now is
        lda _bp
        sbc #2
        sta $8006
        lda _bp+1
        sbc #0
        sta $8007
        cla
        jmp bm_end
@nf:    lda #1
        jmp bm_end

; BM_FILES: the name (12 bytes) of file number _al (1 = the first) to (_bx); A = 0, 1 no such file (then _al = the number of
; files), FFh not formatted (BIOS manual)
bm_files:
        jsr bm_begin
        jsr bm_valid
        beq @v
        lda #$FF
        jmp bm_end
@v:
        lda #$10
        sta _bp
        lda #$80
        sta _bp+1
        ldx _al
        beq @nf
@e:     lda (_bp)
        ldy #1
        ora (_bp),y
        beq @nf
        dex
        beq @copy
        jsr bm_skip
        bra @e
@copy:  ldy #4
@c:     lda (_bp),y
        sta bm_namebuf-4,y
        iny
        cpy #16
        bne @c
        cly
@o:     lda bm_namebuf,y
        sta (_bx),y
        iny
        cpy #12
        bne @o
        cla
        jmp bm_end
@nf:    txa                     ; _al = the number of files (the last one's number) (BIOS manual)
        eor #$FF
        sec
        adc _al
        sta _al
        lda #1
        jmp bm_end

; ============================================================================ EX: video, pads, interrupts

ex_getver:
        ldx #ver_major
        ldy #ver_minor
        cla
        rts

; EX_SETVEC: vector A (0 IRQ2, 1 IRQ1, 2 timer, 3 NMI, 4 vertical blank hook, 5 raster hook, 6 soft reset) = X (low),
; Y (high)
ex_setvec:
        phx
        phy
        php
        sei
        cmp #6
        bcc @v
        bne @x
        stx softreset_jmp       ; 6: the soft reset (RUN + SELECT)
        sty softreset_jmp+1
        bra @x
@v:     stx tmp
        asl a
        tax
        lda tmp
        sta irq2_jmp,x
        tya
        sta irq2_jmp+1,x
@x:     plp
        ply
        plx
        rts

; EX_GETFNT: the character of Shift JIS code _ax (_ah the first byte) to (_bx): _dh 0 as 16 x 16 (32 bytes, two a row),
; 1 as 12 x 12 (24 bytes, two a row, unverified: the manual shows only the 16 x 16 layout); A = 0, or 1 for a code outside
; JIS level 1 (BIOS manual p. 27). The font is in the card's banks (SystemCard.Kanji16Bank / Kanji12Bank, from the
; public-domain Shinonome fonts), seen through A000h-DFFFh, or 6000h-9FFFh when the destination is up there (the manual).
ex_getfnt:
        phx
        phy
        bra @start
@bad:   ply
        plx
        lda #1
        rts
@start: lda _ah                 ; the row pair from the first byte: 81h-9Fh, E0h-EFh
        cmp #$81
        bcc @bad
        cmp #$A0
        bcc @lo
        cmp #$E0
        bcc @bad
        cmp #$F0
        bcs @bad
        sec
        sbc #$40
@lo:    sec
        sbc #$81
        asl a
        sta tmp                 ; the JIS row - 1
        lda _al                 ; the cell from the second byte: 40h-7Eh, 80h-9Eh (the odd row), 9Fh-FCh (the even one)
        cmp #$40
        bcc @bad
        cmp #$7F
        beq @bad
        cmp #$FD
        bcs @bad
        cmp #$9F
        bcs @even
        cmp #$80
        bcc @odd
        dec a
@odd:   sec
        sbc #$40
        bra @cell
@even:  sbc #$9F                ; (carry set)
        inc tmp
@cell:  sta tmp+1               ; the cell - 1 (0-93)
        lda tmp                 ; rows 1-8, then 16-47
        cmp #8
        bcc @row
        cmp #15
        bcc @bad
        cmp #47
        bcs @bad
        sec
        sbc #7
@row:   tax
        lda tmp+1               ; the character: row x 94 + cell
        sta cnt
        stz cnt+1
@mul:   dex
        bmi @have
        clc
        lda cnt
        adc #94
        sta cnt
        bcc @mul
        inc cnt+1
        bra @mul
@have:  lda _dh
        bne @f12
        lda cnt+1               ; 16 x 16: bank 04h + i / 256, at (i mod 256) x 32
        clc
        adc #$04
        sta tmp+2
        lda cnt
        stz tmp+1
        asl a
        rol tmp+1
        asl a
        rol tmp+1
        asl a
        rol tmp+1
        asl a
        rol tmp+1
        asl a
        rol tmp+1
        sta tmp
        lda #32
        bra @map
@f12:   lda cnt                 ; 12 x 12: i x 24 = i x 8 + i x 16 from bank 13h
        sta cnt2
        lda cnt+1
        sta cnt2+1
        stz tmp+3
        ldx #3
@x8:    asl cnt2                ; cnt2:tmp+3 = i x 8
        rol cnt2+1
        rol tmp+3
        dex
        bne @x8
        lda cnt2                ; tmp:cnt = i x 16 (i itself no longer needed)
        asl a
        sta tmp
        lda cnt2+1
        rol a
        sta tmp+1
        lda tmp+3
        rol a
        sta cnt
        clc
        lda tmp
        adc cnt2
        sta tmp
        lda tmp+1
        adc cnt2+1
        sta tmp+1
        lda cnt
        adc tmp+3
        sta tmp+3
        lda tmp+1               ; bank 13h + offset / 2000h, the address the offset mod 2000h
        lsr tmp+3
        ror a
        lsr tmp+3
        ror a
        lsr tmp+3
        ror a
        lsr tmp+3
        ror a
        lsr tmp+3
        ror a
        clc
        adc #$13
        sta tmp+2
        lda tmp+1
        and #$1F
        sta tmp+1
        lda #24
@map:   sta cnt2                ; the bytes to copy
        lda _si
        sta save_si
        lda _si+1
        sta save_si+1
        lda _bh                 ; the window: A000h-DFFFh, or 6000h-9FFFh for a destination up there
        cmp #$A0
        bcc @hi
        cmp #$E0
        bcs @hi
        tma #$08
        sta tmp+3
        tma #$10
        pha
        lda tmp+2
        tam #$08
        inc a
        tam #$10
        lda #$60
        bra @copy
@hi:    tma #$20
        sta tmp+3
        tma #$40
        pha
        lda tmp+2
        tam #$20
        inc a
        tam #$40
        lda #$A0
@copy:  clc
        adc tmp+1
        sta _si+1
        lda tmp
        sta _si
        cly
@b:     lda (_si),y
        sta (_bx),y
        iny
        cpy cnt2
        bne @b
        lda _bh                 ; the banks back
        cmp #$A0
        bcc @hi2
        cmp #$E0
        bcs @hi2
        pla
        tam #$10
        lda tmp+3
        tam #$08
        bra @done
@hi2:   pla
        tam #$40
        lda tmp+3
        tam #$20
@done:  lda save_si
        sta _si
        lda save_si+1
        sta _si+1
        ply
        plx
        cla
        rts

; EX_JOYSNS: the pads (already read this frame by the vertical blank, which is kept)
ex_joysns:
        lda pads_fresh
        beq @read
        stz pads_fresh
        rts
@read:  phx
        jsr read_pads
        plx
        rts

ex_scrsiz:
        phx
        phy
        and #$07
        asl a
        asl a
        asl a
        asl a
        sta tmp
        lda vdc_mwr
        and #$8F
        ora tmp
        bra mwr_out

ex_dotmod:
        phx
        phy
        and #$0F
        sta tmp
        lda vdc_mwr
        and #$F0
        ora tmp
mwr_out:
        sta vdc_mwr
        ldx #$09
        cly
        jmp vdc_write_ret

; EX_SCRMOD: the dot clock (A: 0 5 MHz, 1 7 MHz; 2 10 MHz unverified) and the size shown (X columns of 8 dots, Y rows of
; 8 lines); carry clear (BIOS manual). The timing values are those of a centred picture (unverified).
ex_scrmod:
        phx
        phy
        php
        sei
        and #$03
        sta tmp
        lda vce_ctrl_copy
        and #$FC
        ora tmp
        sta vce_ctrl_copy
        sta vce_ctrl
        txa
        dec a
        sta tmp+1               ; HDW: columns - 1
        ldx tmp
        lda scr_hsw,x
        sta tmp+2
        ; HSR: the sync width and the display start for the clock, centred for the width
        lda scr_hds,x
        sta tmp+3
        st0 #$0A
        lda tmp+2
        sta vdc_lo
        lda tmp+3
        sta vdc_hi
        st0 #$0B
        lda tmp+1
        sta vdc_lo
        lda scr_hde,x
        sta vdc_hi
        tya                     ; VDW: rows * 8 - 1 (at most 32 rows)
        asl a
        asl a
        asl a
        dec a
        sta tmp
        st0 #$0D
        lda tmp
        sta vdc_lo
        st2 #$00
        lda vdc_reg
        sta vdc_ctrl
        plp
        ply
        plx
        cla
        clc                     ; carry clear: done
        rts

scr_hsw: .byte $02, $03, $05    ; HSW per dot clock
scr_hds: .byte $02, $03, $0B    ; HDS
scr_hde: .byte $04, $06, $0C    ; HDE

; EX_VSYNC: waits for the next vertical blank, turning its interrupt on; returns at once when the game has the IRQ1
; vector (irq_m bit 1) (BIOS manual)
ex_vsync:
        bbs1 irq_m, @x
        lda #$08
        tsb vdc_crl
        jsr cr_out
        cli
        lda irq_cnt
@w:     cmp irq_cnt
        beq @w
@x:     rts

ex_rcron:
        lda #$04
        tsb vdc_crl
        bra cr_out
ex_rcroff:
        lda #$04
        trb vdc_crl
        bra cr_out
ex_bgon:
        lda #$80
        tsb vdc_crl
        bra cr_out
ex_bgoff:
        lda #$80
        trb vdc_crl
        bra cr_out
ex_spron:
        lda #$40
        tsb vdc_crl
        bra cr_out
ex_sproff:
        lda #$40
        trb vdc_crl
        bra cr_out
ex_dspon:
        lda #$C0
        tsb vdc_crl
        bra cr_out
ex_dspoff:
        lda #$C0
        trb vdc_crl
cr_out: phx                     ; (the EX routines keep X and Y: games count loops in them)
        phy
        lda vdc_crl
        ldy vdc_crh
        ldx #$05
        jmp vdc_write_ret

; EX_IRQON / EX_IRQOFF: the VDC's vertical blank interrupt (CR bit 3) on or off (BIOS manual)
ex_irqon:
        lda #$08
        tsb vdc_crl
        bra cr_out
ex_irqoff:
        lda #$08
        trb vdc_crl
        bra cr_out

; EX_IMODE: the VRAM address step after each access: A 0 +1, 1 +32, 2 +64, 3 +128 (CR bits 11-12)
ex_imode:
        and #$03
        asl a
        asl a
        asl a
        sta tmp
        lda vdc_crh
        and #$E7
        ora tmp
        sta vdc_crh
        bra cr_out

; EX_VMODE: the step of one row of the virtual screen (32, 64 or 128 by EX_SCRSIZ's width)
ex_vmode:
        lda vdc_mwr
        lsr a
        lsr a
        lsr a
        lsr a
        and #$03
        cmp #3
        bne @w
        dec a                   ; 128 wide either way
@w:     inc a
        bra ex_imode
; the step of 1 in vdc_crh only (written by the next vertical blank or control register write)
step_one:
        lda vdc_crh
        and #$E7
        sta vdc_crh
        rts

; EX_HMODE: the step of 1
ex_hmode:
        cla
        bra ex_imode

ex_dmamod:
        phx
        phy
        sta vdc_dcr
        ldx #$0F
        cly
        jmp vdc_write_ret

ex_sprdma:
        phx
        phy
        lda satb_addr
        ldy satb_addr+1
        ldx #$13
        jmp vdc_write_ret

; EX_SATCLR: the sprite table in VRAM (at satb_addr) cleared; sprptr = 0 and the VRAM step 1 (BIOS manual). The step goes
; to vdc_crh for the vertical blank to write ("use IRQ routine in BIOS", EX_HMODE): the control register is not written here,
; as a game that drives the VDC itself (irq_m bit 5) keeps its own (R-Type Complete CD turns the picture on that way and calls
; EX_SATCLR every frame), so each word is addressed on its own
ex_satclr:
        phx
        phy
        stz sprptr
        jsr step_one
        php
        sei
        lda satb_addr
        sta tmp
        lda satb_addr+1
        sta tmp+1
        clx
@z:     st0 #$00
        lda tmp
        sta vdc_lo
        lda tmp+1
        sta vdc_hi
        st0 #$02
        st1 #$00
        st2 #$00
        inc tmp
        bne @n
        inc tmp+1
@n:     inx
        bne @z
        lda vdc_reg
        sta vdc_ctrl
        plp
        ply
        plx
        rts

; EX_SPRPUT: sprite sprptr's four words (spry, sprx, sprn, spra) into the table in VRAM at satb_addr; sprptr + 1 and the
; VRAM step 1 (BIOS manual)
ex_sprput:
        phx
        phy
        jsr step_one            ; (as EX_SATCLR: the control register is left alone, each word addressed)
        php
        sei
        lda sprptr
        asl a
        asl a
        clc
        adc satb_addr
        sta tmp
        lda satb_addr+1
        adc #0
        sta tmp+1
        lda sprptr
        lsr a
        lsr a
        lsr a
        lsr a
        lsr a
        lsr a
        clc
        adc tmp+1
        sta tmp+1
        clx
@w:     st0 #$00
        lda tmp
        sta vdc_lo
        lda tmp+1
        sta vdc_hi
        st0 #$02
        lda spry,x
        sta vdc_lo
        lda spry+1,x
        sta vdc_hi
        inc tmp
        bne @n
        inc tmp+1
@n:     inx
        inx
        cpx #8
        bne @w
        lda vdc_reg
        sta vdc_ctrl
        inc sprptr
        plp
        ply
        plx
        rts

; EX_COLORCMD: color_cmd 1 reads, 2 sets bgc_len background palettes at bgc_ptr and sprc_len sprite palettes at sprc_ptr
; (16 colours of 2 bytes each; unverified: that the lengths count palettes of 16); color_cmd = 0 after
ex_colorcmd:
        phx
        phy
        php
        sei
        jsr do_colors
        plp
        ply
        plx
        rts

; (in the vertical blank too: only A, X, Y and _bp, which is put back)
do_colors:
        lda color_cmd
        cmp #1
        beq @go
        cmp #2
        bne @done
@go:    lda _bp
        pha
        lda _bp+1
        pha
        stz vce_addr_lo
        stz vce_addr_hi
        lda bgc_ptr
        sta _bp
        lda bgc_ptr+1
        sta _bp+1
        ldx bgc_len
        jsr colors
        stz vce_addr_lo
        lda #1
        sta vce_addr_hi
        lda sprc_ptr
        sta _bp
        lda sprc_ptr+1
        sta _bp+1
        ldx sprc_len
        jsr colors
        pla
        sta _bp+1
        pla
        sta _bp
@done:  stz color_cmd
        rts

; X palettes of 16 colours between (_bp) and the VCE (reading when color_cmd is 1)
colors: cpx #0
        beq @x
@p:     cly
@c:     lda color_cmd
        cmp #1
        beq @rd
        lda (_bp),y
        sta vce_data_lo
        iny
        lda (_bp),y
        sta vce_data_hi
        bra @n
@rd:    lda vce_data_lo
        sta (_bp),y
        iny
        lda vce_data_hi
        sta (_bp),y
@n:     iny
        cpy #32
        bne @c
        lda _bp
        clc
        adc #32
        sta _bp
        bcc @k
        inc _bp+1
@k:     dex
        bne @p
@x:     rts

; EX_SETRCR: the raster compare = A (low), X (high) (BIOS manual)
ex_setrcr:
        phx
        phy
        phx
        ply
        ldx #$06
        jmp vdc_write_ret

; EX_SETRED / EX_SETWRT: VRAM reading / writing from A (low), X (high), register 2 selected (BIOS manual)
ex_setred:
        phx
        phy
        phx
        ply
        ldx #$01
        bra set_rw
ex_setwrt:
        phx
        phy
        phx
        ply
        ldx #$00
set_rw: jsr vdc_write
        lda #$02
        sta vdc_reg
        sta vdc_ctrl
        ply
        plx
        rts

; EX_SETDMA: a VRAM to VRAM copy from _bx to _dx of _cx words (BIOS manual)
ex_setdma:
        phx
        phy
        lda _bl
        ldy _bh
        ldx #$10
        jsr vdc_write
        lda _dl
        ldy _dh
        ldx #$11
        jsr vdc_write
        lda _cl
        ldy _ch
        ldx #$12
        jmp vdc_write_ret

; vdc_write, then the X and Y the caller pushed
vdc_write_ret:
        jsr vdc_write
        ply
        plx
        rts

; VDC register X = A (low), Y (high); the register the game had selected (vdc_reg) is selected again
vdc_write:
        php
        sei
        stx vdc_ctrl
        sta vdc_lo
        sty vdc_hi
        lda vdc_reg
        sta vdc_ctrl
        plp
        rts

; EX_MEMOPEN: the Super System Card's RAM: A = its first bank (68h), X = its banks (18h), carry clear (unverified)
ex_memopen:
        lda #$68
        ldx #$18
        clc
        rts

; ============================================================================ EX: numbers

ex_binbcd:
        phx
        ldx #$FF
        sec
@t:     inx
        sbc #10
        bcs @t
        adc #10
        sta tmp
        txa
        asl a
        asl a
        asl a
        asl a
        ora tmp
        plx
        rts

ex_bcdbin:
        pha
        lsr a
        lsr a
        lsr a
        lsr a
        sta tmp
        asl a
        asl a
        clc
        adc tmp                 ; tens * 5
        asl a                   ; * 10
        sta tmp
        pla
        and #$0F
        clc
        adc tmp
        rts

; EX_RND: the next number of a 16-bit shift register in rndseed; A = its low byte
ex_rnd:
        lda rndseed
        asl a
        rol rndseed+1
        bcc @n
        eor #$2D
@n:     sta rndseed
        rts

; ============================================================================ MA: arithmetic

; MA_MUL8U: _cx = _al * _bl
ma_mul8u:
        lda _al
        sta tmp
        cla
        ldx #8
        lsr tmp
@l:     bcc @s
        clc
        adc _bl
@s:     ror a
        ror tmp
        dex
        bne @l
        sta _ch
        lda tmp
        sta _cl
        rts

; MA_MUL8S: _cx = _al * _bl, signed
ma_mul8s:
        lda _al
        eor _bl
        sta tmp+3               ; the sign of the result
        lda _al
        pha
        lda _bl
        pha
        lda _al
        bpl @a
        eor #$FF
        inc a
        sta _al
@a:     lda _bl
        bpl @b
        eor #$FF
        inc a
        sta _bl
@b:     jsr ma_mul8u
        pla
        sta _bl
        pla
        sta _al
        lda tmp+3
        bpl @x
        sec
        cla
        sbc _cl
        sta _cl
        cla
        sbc _ch
        sta _ch
@x:     rts

; MA_MUL16U: _dx (high) : _cx (low) = _ax * _bx
ma_mul16u:
        stz _cl
        stz _ch
        stz _dl
        stz _dh
        lda _al
        sta tmp                 ; the multiplier, shifted right
        lda _ah
        sta tmp+1
        lda _bl
        sta cnt                 ; the multiplicand, shifted left (32 bits in cnt, cnt2)
        lda _bh
        sta cnt+1
        stz cnt2
        stz cnt2+1
        ldx #16
@l:     lsr tmp+1
        ror tmp
        bcc @s
        clc
        lda _cl
        adc cnt
        sta _cl
        lda _ch
        adc cnt+1
        sta _ch
        lda _dl
        adc cnt2
        sta _dl
        lda _dh
        adc cnt2+1
        sta _dh
@s:     asl cnt
        rol cnt+1
        rol cnt2
        rol cnt2+1
        dex
        bne @l
        rts

; MA_MUL16S: the same, signed
ma_mul16s:
        lda _ah
        eor _bh
        sta tmp+3
        lda _ah
        bpl @a
        jsr neg_ax
@a:     lda _bh
        bpl @b
        jsr neg_bx
@b:     lda tmp+3
        pha
        jsr ma_mul16u
        pla
        bpl @x
        sec
        cla
        sbc _cl
        sta _cl
        cla
        sbc _ch
        sta _ch
        cla
        sbc _dl
        sta _dl
        cla
        sbc _dh
        sta _dh
@x:     rts

neg_ax: sec
        cla
        sbc _al
        sta _al
        cla
        sbc _ah
        sta _ah
        rts
neg_bx: sec
        cla
        sbc _bl
        sta _bl
        cla
        sbc _bh
        sta _bh
        rts

; MA_DIV16U: _cx = _ax / _bx, _dx = the remainder (BIOS manual)
ma_div16u:
        lda _al
        sta _cl
        lda _ah
        sta _ch
        stz _dl
        stz _dh
        ldx #16
@l:     asl _cl
        rol _ch
        rol _dl
        rol _dh
        sec
        lda _dl
        sbc _bl
        tay
        lda _dh
        sbc _bh
        bcc @n
        sta _dh
        sty _dl
        inc _cl
@n:     dex
        bne @l
        rts

; MA_DIV16S: the same, signed (the remainder takes the dividend's sign)
ma_div16s:
        lda _ah
        sta tmp+2
        eor _bh
        sta tmp+3
        lda _ah
        bpl @a
        jsr neg_ax
@a:     lda _bh
        bpl @b
        jsr neg_bx
@b:     lda tmp+2
        pha
        lda tmp+3
        pha
        jsr ma_div16u
        pla
        bpl @r
        sec
        cla
        sbc _cl
        sta _cl
        cla
        sbc _ch
        sta _ch
@r:     pla
        bpl @x
        sec
        cla
        sbc _dl
        sta _dl
        cla
        sbc _dh
        sta _dh
@x:     rts

; MA_DIV8U: _cl = _al / _bl, _dl = the remainder
ma_div8u:
        lda _al
        sta _cl
        cla
        ldx #8
@l:     asl _cl
        rol a
        cmp _bl
        bcc @n
        sbc _bl
        inc _cl
@n:     dex
        bne @l
        sta _dl
        rts

; MA_SQRT: _cl = the square root of _ax, rounded down (BIOS manual)
ma_sqrt:
        lda _al
        sta tmp
        lda _ah
        sta tmp+1
        stz tmp+2               ; the root
        lda #$80
        sta tmp+3               ; the bit tried
@l:     lda tmp+2
        ora tmp+3
        sta _bl
        sta _al
        stz _ah
        stz _bh
        lda tmp
        pha
        lda tmp+1
        pha
        jsr ma_mul8u            ; candidate squared
        pla
        sta tmp+1
        pla
        sta tmp
        lda tmp+1
        cmp _ch
        bcc @n
        bne @y
        lda tmp
        cmp _cl
        bcc @n
@y:     lda _bl
        sta tmp+2
@n:     lsr tmp+3
        bne @l
        lda tmp+2               ; the root to _cl (BIOS manual); _ax as it came
        sta _cl
        stz _ch
        lda tmp
        sta _al
        lda tmp+1
        sta _ah
        rts

; MA_SIN / MA_COS: A = 256 times the sine / cosine of A degrees (0-90; more is taken as 90), carry set when it is 256
; (BIOS manual)
ma_cos:
        cmp #91
        bcc @c
        lda #90
@c:     eor #$FF                ; 90 - A
        sec
        adc #90
        bra sin_deg
ma_sin:
        cmp #91
        bcc sin_deg
        lda #90
sin_deg:
        phx
        tax
        lda sin_table,x
        cpx #90
        plx
        rts                     ; carry set only at 90 (where the table holds 0)

; MA_ATNI: A = 64 * Y / X (0-64) to the angle in degrees whose tangent it is (0-45), more than 64 giving 45 (BIOS manual)
ma_atni:
        cmp #65
        bcc @t
        lda #64
@t:     phx
        tax
        lda atn_table,x
        plx
        rts

; round(sin(d degrees) * 256), at most 255, for d = 0..89; 90 (256) is 0 with the carry set
sin_table:
        .byte $00, $04, $09, $0D, $12, $16, $1B, $1F, $24, $28, $2C, $31, $35, $3A, $3E, $42
        .byte $47, $4B, $4F, $53, $58, $5C, $60, $64, $68, $6C, $70, $74, $78, $7C, $80, $84
        .byte $88, $8B, $8F, $93, $96, $9A, $9E, $A1, $A5, $A8, $AB, $AF, $B2, $B5, $B8, $BB
        .byte $BE, $C1, $C4, $C7, $CA, $CC, $CF, $D2, $D4, $D7, $D9, $DB, $DE, $E0, $E2, $E4
        .byte $E6, $E8, $EA, $EC, $ED, $EF, $F1, $F2, $F3, $F5, $F6, $F7, $F8, $F9, $FA, $FB
        .byte $FC, $FD, $FE, $FE, $FF, $FF, $FF, $FF, $FF, $FF, $00

; round(atan(i / 64)) in degrees for i = 0..64
atn_table:
        .byte $00, $01, $02, $03, $04, $04, $05, $06, $07, $08, $09, $0A, $0B, $0B, $0C, $0D
        .byte $0E, $0F, $10, $11, $11, $12, $13, $14, $15, $15, $16, $17, $18, $18, $19, $1A
        .byte $1B, $1B, $1C, $1D, $1D, $1E, $1F, $1F, $20, $21, $21, $22, $23, $23, $24, $24
        .byte $25, $25, $26, $27, $27, $28, $28, $29, $29, $2A, $2A, $2B, $2B, $2C, $2C, $2D
        .byte $2D

card_end:

        .org $FFF5
max_mapping:
        .byte $80               ; the first bank of the CD RAM: IPLMPR values and games' own mapping count from it (BIOS
                                ; manual, BIOSW.H: max_mapping equ $FFF5)
        .word irq2              ; IRQ2 (the CD unit) and BRK
        .word irq1              ; IRQ1 (the VDC)
        .word timer
        .word nmi
        .word reset
