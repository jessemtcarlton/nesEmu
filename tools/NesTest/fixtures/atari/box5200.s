; box5200: a small Atari 5200 test program written for BeamRacer's tests (MIT, like the rest of the repository).
; 8 KB at $A000. Started by the firmware (BFFDh is not FFh, so the firmware sets up its vectors first), it builds a display
; list in RAM (a mode 7 title line, a display list interrupt, forty mode F lines), shows player 0 as a box the stick moves left
; and right, changes the background colour in the DLI, plays a tone on POKEY channel 1 while the bottom button is held and
; keeps the last keypad code from its own keyboard interrupt handler. The colours go through the firmware's shadows.
; RAM: $40 box X, $42 frames, $43 DLIs this frame, $44 DLIs last frame, $45 last KBCODE.

POKMSK  = $00
RTCLOK  = $02
SDLSTL  = $05
SDMCTL  = $07
PCOLR0  = $08
COLOR0  = $0C
COLOR4  = $10
PADDL0  = $11
VVBLKD  = $0204
VDSLST  = $0206
VKEYBD  = $0208

HPOSP0  = $C000
TRIG0   = $C010
COLBK   = $C01A
GRACTL  = $C01D
CONSOL  = $C01F
PMBASE  = $D407
WSYNC   = $D40A
AUDF1   = $E800
AUDC1   = $E801
KBCODE  = $E809
IRQEN   = $E80E
EXIT    = $FCB2

boxx    = $40
frame   = $42
dlis    = $43
dlislast = $44
key     = $45

DLIST   = $1000
SCREEN  = $1100
PM      = $2000

        .org $A000
start:  sei
        ldx #0
        txa
@clr:   sta PM+$400,x           ; player 0's 256 bytes
        dex
        bne @clr
        ldx #15
        lda #$FF
@box:   sta PM+$400+120,x       ; a 16-line box
        dex
        bpl @box
        ldx #0
@dl:    lda dltab,x
        sta DLIST,x
        inx
        cpx #dlend-dltab
        bne @dl
        ldx #39
@scr:   lda #$55
        sta SCREEN+20,x         ; the mode F line's bytes
        dex
        bpl @scr
        ldx #19
@txt:   lda title,x
        sta SCREEN,x
        dex
        bpl @txt
        lda #<DLIST
        sta SDLSTL
        lda #>DLIST
        sta SDLSTL+1
        lda #$3E                ; display list, 1-line P/M, players, missiles, normal width
        sta SDMCTL
        lda #>PM
        sta PMBASE
        lda #3
        sta GRACTL
        lda #$46
        sta PCOLR0
        lda #$1A
        sta COLOR0
        lda #$0F
        sta COLOR0+1
        lda #$94
        sta COLOR0+2
        lda #$C6
        sta COLOR0+3
        lda #$00
        sta COLOR4
        lda #4                  ; controller 1, the sticks powered
        sta CONSOL
        lda #100
        sta boxx
        lda #<dli
        sta VDSLST
        lda #>dli
        sta VDSLST+1
        lda #<vbd
        sta VVBLKD
        lda #>vbd
        sta VVBLKD+1
        lda #<keys
        sta VKEYBD
        lda #>keys
        sta VKEYBD+1
        lda #$40
        sta POKMSK
        sta IRQEN
        cli

main:   lda RTCLOK
@wait:  cmp RTCLOK              ; one pass a frame
        beq @wait
        lda PADDL0
        cmp #80
        bcs @notl
        dec boxx
@notl:  cmp #150
        bcc @notr
        inc boxx
@notr:  lda boxx
        sta HPOSP0
        lda TRIG0
        bne @quiet
        lda #$40
        sta AUDF1
        lda #$AF
        sta AUDC1
        jmp main
@quiet: lda #0
        sta AUDC1
        jmp main

dli:    pha
        lda #$84
        sta WSYNC
        sta COLBK
        inc dlis
        pla
        rti

vbd:    lda dlis
        sta dlislast
        lda #0
        sta dlis
        inc frame
        jmp EXIT

keys:   lda KBCODE
        sta key
        jmp EXIT

dltab:  .byte $70, $70, $70
        .byte $47, <SCREEN, >SCREEN
        .byte $F0               ; 8 blank lines with a DLI
        .byte $4F, <(SCREEN+20), >(SCREEN+20)
        .res 39, $0F
        .byte $41, <DLIST, >DLIST
dlend:

title:  .byte $22, $25, $21, $2D, $32, $21, $23, $25, $32, $00, $15, $12, $10, $10, $00, $00, $00, $00, $00, $00

        .org $BFE8
        .byte $22, $2F, $38, $15, $12, $10, $10, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00, $00
        .byte $00               ; BFFC
        .byte $00               ; BFFD: not FFh, so the firmware sets up first
        .word start
