; Strict-hardware mode's NES test program (idedebugtest): each marked line is something real hardware punishes.
        .org $C000
reset:  sei
        ldx #$FF
        txs
        lda $11         ; a read of RAM nothing wrote
        sta $8000       ; a write to ROM (NROM has no mapper registers)
        lda $2000       ; a read of a write-only PPU register
bad:    .byte $1A       ; an unofficial opcode (NOP)
        lda #$1E
loop:   sta $2001       ; rendering on (again: the PPU ignores it just after power-on)
        sta $2007       ; a VRAM write while the PPU draws (most of the time this loop runs)
        jmp loop
nmi:    rti
        .org $FFFA
        .word nmi, reset, nmi
