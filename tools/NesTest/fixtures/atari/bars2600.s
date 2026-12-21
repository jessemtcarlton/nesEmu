; bars2600: a small Atari 2600 test program written for BeamRacer's tests (MIT, like the rest of the repository).
; 4 KB at $F000. A standard 262-line NTSC frame: 3 lines of VSYNC, 37 of VBLANK timed by the RIOT, 192 visible lines and 30 of
; overscan. The visible part shows colour bars that scroll with the frame count, playfield side bars, player 0 (a box) moved by
; the left joystick with HMOVE, missile 0 and the ball; Fire plays a tone on channel 0, Reset (the console switch) puts the box
; back in the middle and Select changes the box's colour. RAM $80 frame, $81 box X, $82 box Y, $83 unused, $84 collision
; seen (CXP0FB bit 7 latched), $85 tone pitch.

VSYNC = $00
VBLANK = $01
WSYNC = $02
NUSIZ0 = $04
COLUP0 = $06
COLUPF = $08
COLUBK = $09
CTRLPF = $0A
PF0 = $0D
PF1 = $0E
PF2 = $0F
RESP0 = $10
RESM0 = $12
RESBL = $14
AUDC0 = $15
AUDF0 = $17
AUDV0 = $19
GRP0 = $1B
ENAM0 = $1D
ENABL = $1F
HMP0 = $20
HMOVE = $2A
HMCLR = $2B
CXCLR = $2C
CXP0FB = $02
INPT4 = $0C
SWCHA = $0280
SWCHB = $0282
TIM64T = $0296
INTIM = $0284

frame = $80
boxx = $81
boxy = $82
dir = $83
hit = $84
pitch = $85
line = $86
COLUP0save = $87

        .org $F000
start:
        sei
        cld
        ldx #$FF
        txs
        lda #0
@clear: sta $00,x               ; clears the TIA's registers and the RAM ($00-$FF, X from $FF down to 1, then 0)
        dex
        bne @clear
        sta $00
        lda #76
        sta boxx
        lda #90
        sta boxy
        lda #1
        sta dir
        lda #$45
        sta COLUP0
        sta COLUP0save
        lda #$0E
        sta COLUPF
        lda #$31                ; reflected playfield, ball 4 clocks wide
        sta CTRLPF
        lda #$10
        sta PF0

mainloop:
        ; ---- vertical sync: 3 lines
        lda #2
        sta VBLANK
        sta VSYNC
        sta WSYNC
        sta WSYNC
        sta WSYNC
        lda #0
        sta VSYNC
        lda #43                 ; 37 lines of 76 cycles = 2812 cycles; 43 * 64 = 2752 plus the set-up
        sta TIM64T

        ; ---- game logic in the vertical blank
        inc frame
        lda SWCHB
        lsr                     ; Reset in C (0 = pressed)
        bcs @noreset
        lda #76
        sta boxx
        lda #90
        sta boxy
@noreset:
        lda SWCHB
        and #2                  ; Select
        bne @nosel
        lda frame
        and #15
        bne @nosel
        lda COLUP0save
        eor #$80                ; another colour for the box
        sta COLUP0save
        sta COLUP0
@nosel:
        lda SWCHA               ; left joystick in bits 4-7: right, left, down, up (0 = pressed)
        asl
        bcs @noright
        inc boxx
@noright:
        asl
        bcs @noleft
        dec boxx
@noleft:
        asl
        bcs @nodown
        inc boxy
@nodown:
        asl
        bcs @noup
        dec boxy
@noup:
        lda boxx                ; keep the box on the screen
        cmp #150
        bcc @xok
        lda #150
        sta boxx
@xok:
        lda boxy
        cmp #180
        bcc @yok
        lda #180
        sta boxy
@yok:
        ; the tone: Fire (INPT4 bit 7 = 0) sounds channel 0
        lda #0
        bit INPT4
        bmi @quiet
        lda frame
        lsr
        lsr
        and #31
        sta AUDF0
        lda #4
        sta AUDC0
        lda #8
@quiet: sta AUDV0
        ; collisions of the last frame
        lda CXP0FB
        ora hit
        sta hit
        sta CXCLR
        ; place player 0 at boxx: coarse by a timed loop, fine by HMP0
        sta WSYNC
        lda boxx
        sec
@div:   sbc #15
        bcs @div
        eor #7
        asl
        asl
        asl
        asl
        sta RESP0
        sta HMP0
        sta WSYNC
        sta HMOVE
        ; the ball and missile at fixed places
        ldx #8
@m0:    dex
        bne @m0
        sta RESM0
        nop
        nop
        nop
        sta RESBL
        sta WSYNC
        sta HMCLR

@vbwait:
        lda INTIM
        bne @vbwait
        sta WSYNC
        lda #0
        sta VBLANK

        ; ---- 192 visible lines
        ldy #0
kernel:
        tya                     ; the bar's colour: line + frame (cycle budget: about 58 of the line's 76)
        adc frame
        and #$F0
        ora #$04
        tax
        sta WSYNC
        stx COLUBK
        ; the box: 16 lines high from boxy
        tya
        sec
        sbc boxy
        cmp #16
        lda #0
        bcs @nobox
        lda #$FF
@nobox: sta GRP0
        ; missile 0 and the ball on lines 100-139
        ldx #0
        cpy #100
        bcc @nomb
        cpy #140
        bcs @nomb
        ldx #2
@nomb:  stx ENAM0
        stx ENABL
        iny
        cpy #192
        bne kernel

        ; ---- overscan: 30 lines
        lda #2
        sta WSYNC
        sta VBLANK
        lda #0
        sta GRP0
        sta PF1
        sta PF2
        sta ENAM0
        sta ENABL
        lda #35
        sta TIM64T
@os:    lda INTIM
        bne @os
        jmp mainloop

        .org $FFFC
        .word start
        .word start
