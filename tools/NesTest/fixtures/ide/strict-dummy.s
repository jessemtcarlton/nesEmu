; Strict-hardware mode's dummy-read test program (idedebugtest): the 6502's dummy reads are not reads of RAM or of open bus.
        .org $C000
reset:  sei
        ldx #$FF
        txs
        ldx #$10
        ldy #$0C
        lda #$00
        sta $0600,x     ; a store: its dummy read of $0610 is no read of RAM
        sta $4000,y     ; a store: its dummy read of $400C is no read of open bus
        ldx #$20
        lda $05F0,x     ; crosses a page: the dummy read of $0510 is not seen, the read of $0610 is of written RAM
        ldx #$05
        lda $40,x       ; zp,X: the dummy read of $40 is not seen, the read of $45 is a real read of RAM nothing wrote
        lda $0520       ; a real read of RAM nothing wrote
loop:   jmp loop
nmi:    rti
        .org $FFFA
        .word nmi, reset, nmi
