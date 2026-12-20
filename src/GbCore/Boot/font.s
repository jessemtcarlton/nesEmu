; BeamRacer's own wordmark letters for the built-in boot programs: one bit a pixel, 8 rows a tile, top row first.
; Tile 1 B, 2 E, 3 A, 4 M, 5 R, 6 C, 7 the beam line. Drawn for this project.
Font:
    .byte $FC, $C6, $C6, $FC, $C6, $C6, $FC, $00    ; B
    .byte $FE, $C0, $C0, $FC, $C0, $C0, $FE, $00    ; E
    .byte $38, $6C, $C6, $C6, $FE, $C6, $C6, $00    ; A
    .byte $C6, $EE, $FE, $D6, $C6, $C6, $C6, $00    ; M
    .byte $FC, $C6, $C6, $FC, $D8, $CC, $C6, $00    ; R
    .byte $7C, $C6, $C0, $C0, $C0, $C6, $7C, $00    ; C
    .byte $00, $00, $00, $00, $FF, $FF, $00, $00    ; beam
FontEnd:
; "BEAMRACER" as tile numbers, 0-terminated
Word:
    .byte 1, 2, 3, 4, 5, 3, 6, 2, 5, 0
