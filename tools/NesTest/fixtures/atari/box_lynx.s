; box_lynx: a small Atari Lynx test program written for BeamRacer's tests (MIT, like the rest of the repository).
; Loaded at $0200 by the cartridge's directory entry (NesTest builds the .lnx around it). It sets a palette, clears the screen
; buffer at $C000 to pen 1, draws an 8 x 8 literal sprite in pen 3 at (boxx, 30) with Suzy, multiplies $1234 by $0056 with
; Suzy's math unit, and each frame moves the box right while the pad is held right. A and B toggle a square wave on audio 0.
; RAM: $10 boxx, $11 frames, $20-$23 the product (EFGH, high byte first), $24 B pressed count.

TMP     = $00
boxx    = $10
frames  = $11
product = $20
bcount  = $24

SCREEN  = $C000
SCB     = $0400
SPRDATA = $0420

; Suzy
VIDBAS   = $FC08
COLLBAS  = $FC0A
SCBNEXT  = $FC10
MATHD    = $FC52
MATHC    = $FC53
MATHB    = $FC54
MATHA    = $FC55
MATHH    = $FC60
MATHG    = $FC61
MATHF    = $FC62
MATHE    = $FC63
SPRSYS   = $FC92
SUZYBUSEN = $FC90
SPRGO    = $FC91
JOYSTICK = $FCB0
; Mikey
TIM2CNT  = $FD0A
AUD0VOL  = $FD20
AUD0FEED = $FD21
AUD0OUT  = $FD22
AUD0SHIFT = $FD23
AUD0BKUP = $FD24
AUD0CTL  = $FD25
AUD0CNT  = $FD26
MSTEREO  = $FD50
DISPCTL  = $FD92
DISPADRL = $FD94
DISPADRH = $FD95
CPUSLEEP = $FD91
GREEN0   = $FDA0
BLUERED0 = $FDB0

        .org $0200
start:
        sei
        cld
        ldx #$FF
        txs
        ; the palette: pen 0 black, pen 1 dark blue, pen 3 bright green, the rest grey
        ldx #15
pal:    lda #$88
        sta GREEN0,x
        sta BLUERED0,x
        dex
        bpl pal
        lda #$00
        sta GREEN0
        sta BLUERED0
        lda #$00
        sta GREEN0+1
        lda #$60
        sta BLUERED0+1
        lda #$0F
        sta GREEN0+3
        lda #$00
        sta BLUERED0+3
        ; the display: buffer at $C000, colour on
        lda #<SCREEN
        sta DISPADRL
        lda #>SCREEN
        sta DISPADRH
        lda #$09
        sta DISPCTL
        lda #40
        sta boxx
        lda #0
        sta frames
        sta bcount
        sta MSTEREO
        ; the multiply: AB = $1234, CD = $0056
        lda #$56
        sta MATHD
        lda #$00
        sta MATHC
        lda #$34
        sta MATHB
        lda #$12
        sta MATHA
        lda MATHE
        sta product
        lda MATHF
        sta product+1
        lda MATHG
        sta product+2
        lda MATHH
        sta product+3
        ; the sprite's data: 8 lines of 8 pen-3 pixels (literal, 4 bits a pixel), then the end
        ldx #0
        ldy #8
line:   lda #5
        sta SPRDATA,x
        inx
        lda #$33
        sta SPRDATA,x
        inx
        sta SPRDATA,x
        inx
        sta SPRDATA,x
        inx
        sta SPRDATA,x
        inx
        dey
        bne line
        lda #0
        sta SPRDATA,x
        ; clear the screen to pen 1 (8160 bytes from $C000)
        lda #<SCREEN
        sta TMP
        lda #>SCREEN
        sta TMP+1
        lda #$11
        ldx #32
        ldy #0
clr:    sta (TMP),y
        iny
        bne clr
        inc TMP+1
        dex
        bne clr

loop:
        ; clear the box's rows (30-37: 640 bytes from $C000 + 30 x 80)
        lda #<(SCREEN+2400)
        sta TMP
        lda #>(SCREEN+2400)
        sta TMP+1
        lda #$11
        ldy #0
cl1:    sta (TMP),y
        iny
        bne cl1
        inc TMP+1
cl2:    sta (TMP),y
        iny
        bne cl2
        inc TMP+1
        ldy #127
cl3:    sta (TMP),y
        dey
        bpl cl3
        ; the sprite control block
        lda #$C4                ; 4 bits a pixel, normal sprite
        sta SCB
        lda #$90                ; literal, reload the size, reload the palette
        sta SCB+1
        lda #$20                ; no collision
        sta SCB+2
        lda #0
        sta SCB+3               ; next: none
        sta SCB+4
        lda #<SPRDATA
        sta SCB+5
        lda #>SPRDATA
        sta SCB+6
        lda boxx
        sta SCB+7
        lda #0
        sta SCB+8
        lda #30
        sta SCB+9
        lda #0
        sta SCB+10
        sta SCB+11              ; horizontal size $0100
        sta SCB+13              ; vertical size $0100
        lda #1
        sta SCB+12
        sta SCB+14
        ldx #0
pidx:   lda pens,x
        sta SCB+15,x
        inx
        cpx #8
        bne pidx
        ; draw it
        lda #<SCREEN
        sta VIDBAS
        lda #>SCREEN
        sta VIDBAS+1
        lda #<SCB
        sta SCBNEXT
        lda #>SCB
        sta SCBNEXT+1
        lda #$20
        sta SPRSYS
        lda #1
        sta SUZYBUSEN
        sta SPRGO
        sta CPUSLEEP
        ; the pad
        lda JOYSTICK
        and #$10
        beq noright
        inc boxx
noright:
        lda JOYSTICK
        and #$03
        beq quiet
        inc bcount
        lda #$40
        sta AUD0VOL
        lda #$01
        sta AUD0FEED
        lda #$20
        sta AUD0BKUP
        lda #$18
        sta AUD0CTL
        jmp waitf
quiet:  lda #0
        sta AUD0VOL
waitf:
        ; wait for the next frame: timer 2 counts the lines down
w1:     lda TIM2CNT
        bne w1
w2:     lda TIM2CNT
        beq w2
        inc frames
        jmp loop

pens:   .byte $01, $23, $45, $67, $89, $AB, $CD, $EF
