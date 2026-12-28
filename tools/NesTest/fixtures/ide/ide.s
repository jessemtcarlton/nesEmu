; The program idedebugtest (tools/NesTest/IdeDebugTest.cs) debugs: NROM, 16 KiB at $C000. ide.dbg beside it is written by hand
; in ld65's debug file format for these lines, so line numbers here must not move.
        .org $C000
reset:  sei
        ldx #$FF
        txs
        lda #0
        sta $10
main:   jsr bump
        lda $10
        sta $0300
        jmp main
bump:   inc $10
        inc $11
        rts
nmi:    rti
        .org $FFFA
        .word nmi, reset, nmi
counter = $10           ; the zero-page variable ide.dbg names (a .res in ca65's ZEROPAGE segment)
