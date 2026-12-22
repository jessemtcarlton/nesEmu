; box7800: a small Atari 7800 test program written for BeamRacer's tests (MIT, like the rest of the repository).
; 16 KB at $C000 (NesTest adds the .a78 header). It locks the console in 7800 mode, builds a display list list in RAM every
; frame (15 zones of 16 lines and one of 3: the 243 lines MARIA draws) with a 16 x 16 box (160A, palette 0 colour 3) in the
; zone the joystick moves it to, and a display list interrupt on zone 8 that changes the background colour. The left joystick
; moves the box (left / right by a pixel a frame, up / down by a zone every 8 frames); the button plays a tone on the TIA.
; RAM: $40 box X, $41 box zone, $42 frame, $43 DLIs this frame, $44 DLIs last frame.

INPTCTRL = $01
AUDC0 = $15
AUDF0 = $17
AUDV0 = $19
INPT4 = $0C
BACKGRND = $20
P0C1 = $21
P0C2 = $22
P0C3 = $23
MSTAT = $28
DPPH = $2C
DPPL = $30
CTRL = $3C
SWCHA = $0280

boxx = $40
boxzone = $41
frame = $42
dlis = $43
dlislast = $44

DLL = $1800
DLBOX = $1900
DLEMPTY = $1910

        .org $C000
start:
        sei
        cld
        lda #$07
        sta INPTCTRL
        lda #$7F
        sta CTRL
        ldx #$FF
        txs
        lda #0
        sta DLEMPTY
        sta DLEMPTY+1
        sta dlis
        sta frame
        lda #$00                ; the box's display list: graphics at $E000 (+ the zone's line), palette 0, 4 bytes wide
        sta DLBOX
        lda #$1C
        sta DLBOX+1
        lda #$E0
        sta DLBOX+2
        lda #76
        sta boxx
        sta DLBOX+3
        lda #0
        sta DLBOX+4
        sta DLBOX+5
        lda #5
        sta boxzone
        lda #$46
        sta P0C3
        lda #$00
        sta BACKGRND
        jsr builddll
        lda #>DLL
        sta DPPH
        lda #<DLL
        sta DPPL
@w1:    bit MSTAT
        bpl @w1
        lda #$40                ; DMA on, 160A / 160B
        sta CTRL

main:
@wnv:   bit MSTAT               ; out of the vertical blank
        bmi @wnv
@wv:    bit MSTAT               ; and into the next one
        bpl @wv
        inc frame
        lda dlis
        sta dlislast
        lda #0
        sta dlis
        sta BACKGRND
        lda SWCHA               ; the left joystick: right, left, down, up in bits 7-4 (0 = pressed)
        asl
        bcs @nr
        inc boxx
@nr:    asl
        bcs @nl
        dec boxx
@nl:    asl
        bcs @nd
        lda frame
        and #7
        bne @nd
        lda boxzone
        cmp #14
        bcs @nd
        inc boxzone
@nd:    lda SWCHA
        and #$10
        bne @nu
        lda frame
        and #7
        bne @nu
        lda boxzone
        beq @nu
        dec boxzone
@nu:    lda boxx
        sta DLBOX+3
        jsr builddll
        lda INPT4               ; the button (one-button mode)
        bmi @quiet
        lda #4
        sta AUDC0
        lda #10
        sta AUDF0
        lda #8
        sta AUDV0
        jmp main
@quiet: lda #0
        sta AUDV0
        jmp main

; 16 DLL entries: 15 zones of 16 lines and the last of 3; zone 8 asks for a display list interrupt
builddll:
        ldx #0
        ldy #0
@z:     lda #$0F
        cpx #8
        bne @nodli
        ora #$80
@nodli: cpx #15
        bne @n15
        and #$F0
        ora #$02
@n15:   sta DLL,y
        cpx boxzone
        bne @empty
        lda #>DLBOX
        sta DLL+1,y
        lda #<DLBOX
        sta DLL+2,y
        jmp @next
@empty: lda #>DLEMPTY
        sta DLL+1,y
        lda #<DLEMPTY
        sta DLL+2,y
@next:  iny
        iny
        iny
        inx
        cpx #16
        bne @z
        rts

nmi:    pha
        lda #$84
        sta BACKGRND
        inc dlis
        pla
        rti
irq:    rti

; the box's graphics: one line per page ($E0xx is the zone's line 0 ... $EFxx line 15), 4 bytes of colour 3
        .org $E000
        .byte $FF, $FF, $FF, $FF
        .org $E100
        .byte $FF, $FF, $FF, $FF
        .org $E200
        .byte $FF, $FF, $FF, $FF
        .org $E300
        .byte $FF, $FF, $FF, $FF
        .org $E400
        .byte $FF, $FF, $FF, $FF
        .org $E500
        .byte $FF, $FF, $FF, $FF
        .org $E600
        .byte $FF, $FF, $FF, $FF
        .org $E700
        .byte $FF, $FF, $FF, $FF
        .org $E800
        .byte $FF, $FF, $FF, $FF
        .org $E900
        .byte $FF, $FF, $FF, $FF
        .org $EA00
        .byte $FF, $FF, $FF, $FF
        .org $EB00
        .byte $FF, $FF, $FF, $FF
        .org $EC00
        .byte $FF, $FF, $FF, $FF
        .org $ED00
        .byte $FF, $FF, $FF, $FF
        .org $EE00
        .byte $FF, $FF, $FF, $FF
        .org $EF00
        .byte $FF, $FF, $FF, $FF

        .org $FFFA
        .word nmi
        .word start
        .word irq
