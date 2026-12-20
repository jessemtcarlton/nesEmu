; BeamRacer FDS BIOS - controllers, delays and small helpers
; Part of BeamRacer, MIT License (see LICENSE). Written from public documentation only: docs/cleanroom/FDSBIOS.md.

; ---------------------------------------------------------------- controllers

; $F5/$F6 = buttons that went down since the last call, $F7/$F8 = buttons held; Y = the buttons held on pad 1
; (observed).
DoPadsDown:
        ldx #$01
@pad:   lda $F5,x
        tay
        eor $F7,x
        and $F5,x
        sta $F5,x
        sty $F7,x
        dex
        bpl @pad
        rts

; Reads the pads until two reads agree (a DPCM fetch can corrupt one), then the newly pressed buttons.
DoReadDownVerifyPads:
        jsr ReadPadsTwice
        bne DoReadDownVerifyPads
        jmp DoPadsDown

DoReadOrDownVerifyPads:
        jsr ReadPadsTwice
        bne DoReadOrDownVerifyPads
        jsr OrPads
        jmp DoPadsDown

; Two reads; Z set when both pads read the same twice. The second read stays in $F5/$F6 and $00/$01.
ReadPadsTwice:
        jsr ReadPads
        lda ZP_PAD1
        pha
        lda ZP_PAD2
        pha
        jsr ReadPads
        pla
        cmp ZP_PAD2
        bne @diff
        pla
        cmp ZP_PAD1
        rts
@diff:  pla
        lda #$01                ; Z clear
        rts

; $F5-$F8 = pad 1, pad 2, expansion 1, expansion 2; $F1-$F4 = what went down since the last call, in the same order.
DoReadDownExpPads:
        ldx #$03
@old:   lda $F5,x
        sta $F1,x
        dex
        bpl @old
        jsr ReadPads
        lda $00
        sta $F7
        lda $01
        sta $F8
        ldx #$03
@down:  lda $F1,x
        eor #$FF
        and $F5,x
        sta $F1,x
        dex
        bpl @down
        ldy $F5                 ; Y = pad 1 as read (observed)
        rts

; Family BASIC keyboard: $00 = row 8 ... $08 = row 0, each byte column 0 in the low nibble and column 1 in the high
; nibble, a set bit = key down. A = $FF, or $00 when no keyboard answers.
DoReadKeyboard:
        lda #$05                ; keyboard on, back to row 0
        sta ZP_JOY
        sta JOY1
        jsr KeyPause
        ldx #$08
@row:   lda #$04                ; column 0 (and the next row)
        sta JOY1
        jsr KeyPause
        lda JOY2
        lsr a
        and #$0F
        sta $00,x
        lda #$06                ; column 1
        sta JOY1
        jsr KeyPause
        lda JOY2
        asl a
        asl a
        asl a
        and #$F0
        ora $00,x
        eor #$FF                ; the keyboard reports a pressed key as 0
        sta $00,x
        dex
        bpl @row
        lda #$04
        sta ZP_JOY
        sta JOY1
        ldx #$08                ; no keyboard: every key reads as pressed
@any:   lda $00,x
        cmp #$FF
        bne @yes
        dex
        bpl @any
        ldx #$08
        lda #$00
@clr:   sta $00,x
        dex
        bpl @clr
        rts
@yes:   lda #$FF
        rts

KeyPause:
        ldy #$04
@p:     dey
        bne @p
        rts

; ---------------------------------------------------------------- delays

; 131 cycles after the JSR (137 with it, as observed).
DoDelay131:                     ; keeps A, X, Y, C and V; N and Z follow A (observed)
        pha
        php
        lda #$0F
        nop
@l:     sec
        sbc #$01
        bne @l
        plp
        pla
        rts

; ---------------------------------------------------------------- numbers

; X = zero-page address of the first byte, Y = bytes: shifts the register right one bit; the new top bit is bit 1 of
; the first byte XOR bit 1 of the second.
DoRandom:
        lda $00,x
        and #$02
        sta $00
        lda $01,x
        and #$02
        eor $00
        clc
        beq @shift
        sec
@shift: ror $00,x
        inx
        dey
        bne @shift
        rts

; X = the first zero-page counter, a decimal one (9 .. 0, then 9 again); counters X+1 .. A count down to 0 every call,
; counters A+1 .. Y as well when the first one goes from 0 to 9 (FDS BIOS wiki). The counters are walked from the end
; down to the first, wrapping through zero page (so an end below X takes in $00, which holds X), as observed.
DoCounterLogic:
        stx $00
        pha                     ; the end, for an ordinary call
        lda $00,x
        bne @dec
        lda #$0A               ; 0 -> 9 through the decrement below
        sta $00,x
        pla
        tya                     ; the end reaches the A+1 .. Y counters too
        pha
@dec:   dec $00,x
        pla
        tax
@loop:  cpx $00
        beq @done
        lda $00,x
        beq @next
        dec $00,x
@next:  dex
        jmp @loop
@done:  rts
