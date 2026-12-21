; BeamRacer's 32X 68000 vector ROM (256 bytes, at 000000h of the 68000's space while the adapter is on and RV is 0).
; As the 32X Hardware Manual's memory map gives it: each vector after the stack pointer points into the cartridge's jump
; table at 880200h (6 bytes an entry: a JMP to the game's handler), so vector n holds 880200h + 6 x (n - 1).
; Vectors 48-63 (C0h-FFh) are reserved by the 68000; C0h holds a 68000 subroutine games call with JSR $C0 while their own
; code runs from the cartridge: they put the cartridge's control register (A130F1h, save RAM on / write protect) in A1 and
; the value in D0, with the Z80 held, so the write is done from outside the cartridge's ROM (it may switch the ROM out).
; This program does that write and returns; it is inferred from those callers, not taken from Sega's ROM.
        .org 0
        .long 0x01000000                ; the stack pointer: the top of work RAM
        .long 0x880200, 0x880206, 0x88020C, 0x880212, 0x880218, 0x88021E, 0x880224, 0x88022A
        .long 0x880230, 0x880236, 0x88023C, 0x880242, 0x880248, 0x88024E, 0x880254, 0x88025A
        .long 0x880260, 0x880266, 0x88026C, 0x880272, 0x880278, 0x88027E, 0x880284, 0x88028A
        .long 0x880290, 0x880296, 0x88029C, 0x8802A2, 0x8802A8, 0x8802AE, 0x8802B4, 0x8802BA
        .long 0x8802C0, 0x8802C6, 0x8802CC, 0x8802D2, 0x8802D8, 0x8802DE, 0x8802E4, 0x8802EA
        .long 0x8802F0, 0x8802F6, 0x8802FC, 0x880302, 0x880308, 0x88030E, 0x880314
        .assert * == 0xC0, "48 vectors"
        .word 0x1280                    ; move.b d0,(a1)
        .word 0x4E75                    ; rts
        .long 0x880320, 0x880326, 0x88032C, 0x880332, 0x880338, 0x88033E, 0x880344, 0x88034A
        .long 0x880350, 0x880356, 0x88035C, 0x880362, 0x880368, 0x88036E, 0x880374
        .assert * == 0x100, "256 bytes"
