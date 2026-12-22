; boot8: a boot disk's first three sectors for BeamRacer's Atari 400/800/XL/XE tests (MIT, like the rest of the
; repository). The documented boot header (flags, sector count, load address, init address) loads the three sectors at $0700;
; the code at load + 6 returns with carry clear (boot succeeded) after setting DOSVEC to its run address. The program then
; reads sector 4 through DSKINV into $0800 and copies its first 20 bytes to the screen (SAVMSC), as a disk-loaded game would.
; RAM: $0680 DSKINV status, $0681 runs.

DOSVEC  = $0A
DOSINI  = $0C
SAVMSC  = $58
DUNIT   = $0301
DCOMND  = $0302
DBUFLO  = $0304
DAUX1   = $030A
DSKINV  = $E453

        .org $0700
        .byte 0, 3              ; flags, sectors to load
        .word $0700, init       ; load address, DOSINI
boot:   lda #<run               ; the boot's own code: DOSVEC = run, carry clear
        sta DOSVEC
        lda #>run
        sta DOSVEC+1
        clc
init:   rts

run:    lda #1
        sta DUNIT
        lda #$52                ; read
        sta DCOMND
        lda #<$0800
        sta DBUFLO
        lda #>$0800
        sta DBUFLO+1
        lda #4
        sta DAUX1
        lda #0
        sta DAUX1+1
        jsr DSKINV
        sty $0680
        inc $0681
        ldy #19
@copy:  lda $0800,y
        sta (SAVMSC),y
        dey
        bpl @copy
@wait:  jmp @wait
