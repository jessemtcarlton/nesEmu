; hello8: a small Atari 400/800/XL/XE test program written for BeamRacer's tests (MIT, like the rest of the repository).
; Assembled at $2000 and wrapped by the test into a binary load file (.xex) with RUNAD = start. It uses only the documented
; OS interface: CIO (a record to E: on IOCB 0, K: opened on IOCB 1 and read a character at a time), SETVBV for a deferred
; vertical blank routine that ends at XITVBV, the shadows (SDMCTL, PCOLR0, STICK0, STRIG0, CH). Player 0 is a box the
; joystick moves left and right; the fire button plays a tone on POKEY channel 1.
; RAM: $600 box X, $601 frames, $602 last key (ATASCII), $603 keys read, $604 E: status, $605 K: open status.

ICCOM   = $0342
ICBAL   = $0344
ICBLL   = $0348
ICAX1   = $034A
ICAX2   = $034B
CIOV    = $E456
SETVBV  = $E45C
XITVBV  = $E462
SDMCTL  = $022F
STICK0  = $0278
STRIG0  = $0284
PCOLR0  = $02C0
CH      = $02FC
HPOSP0  = $D000
GRACTL  = $D01D
AUDF1   = $D200
AUDC1   = $D201
PMBASE  = $D407

boxx    = $0600
frames  = $0601
lastkey = $0602
keys    = $0603
status  = $0604
PM      = $3000

        .org $2000
start:  ldx #0                  ; PUT RECORD "BEAMRACER 8-BIT TEST" on IOCB 0 (E:)
        lda #9
        sta ICCOM,x
        lda #<msg
        sta ICBAL,x
        lda #>msg
        sta ICBAL+1,x
        lda #40
        sta ICBLL,x
        lda #0
        sta ICBLL+1,x
        jsr CIOV
        sty status
        ldx #$10                ; OPEN #1,4,0,"K:"
        lda #3
        sta ICCOM,x
        lda #<kname
        sta ICBAL,x
        lda #>kname
        sta ICBAL+1,x
        lda #4
        sta ICAX1,x
        lda #0
        sta ICAX2,x
        jsr CIOV
        sty status+1
        ldx #0                  ; player 0: a 16-line box
        txa
@clr:   sta PM+$400,x
        dex
        bne @clr
        ldx #15
        lda #$FF
@box:   sta PM+$400+100,x
        dex
        bpl @box
        lda #>PM
        sta PMBASE
        lda #$3A                ; normal playfield, players, one-line resolution, display list DMA
        sta SDMCTL
        lda #2
        sta GRACTL
        lda #$46
        sta PCOLR0
        lda #100
        sta boxx
        lda #7                  ; deferred VBI
        ldy #<vbi
        ldx #>vbi
        jsr SETVBV
loop:   lda CH                  ; a key waiting: GET CHARACTER from IOCB 1 (K:)
        cmp #$FF
        beq loop
        ldx #$10
        lda #7
        sta ICCOM,x
        lda #0
        sta ICBLL,x
        sta ICBLL+1,x
        jsr CIOV
        sta lastkey
        inc keys
        jmp loop

vbi:    inc frames
        lda STICK0
        and #8                  ; right (0 = pushed)
        bne @nr
        inc boxx
@nr:    lda STICK0
        and #4                  ; left
        bne @nl
        dec boxx
@nl:    lda boxx
        sta HPOSP0
        lda STRIG0
        bne @quiet
        lda #$40
        sta AUDF1
        lda #$AA
        sta AUDC1
        jmp XITVBV
@quiet: lda #0
        sta AUDC1
        jmp XITVBV

msg:    .byte "BEAMRACER 8-BIT TEST", $9B
kname:  .byte "K:", $9B
