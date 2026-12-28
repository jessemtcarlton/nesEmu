; inspect-scene.s: a Game Boy ROM whose picture is fixed: constant scroll, a window, one sprite, no per-line
; effects. inspecttest compares the viewers' background, window and sprite images with the picture exactly.
; Assembled by NesTest (AsmSm83) into 32 KB; the header checksum at $014D is set by the test, after assembling.

.org $0100
    nop
    jp Main

.org $0134
    .byte $49, $4E, $53, $50, $45, $43, $54, $00, $00, $00, $00, $00, $00, $00, $00   ; title, $0134-$0142
    .byte $00                                                                                     ; $0143 DMG
    .byte $00, $00                                                                                ; licensee
    .byte $00                                                                                     ; $0146 SGB
    .byte $00                                                                                     ; $0147 ROM only
    .byte $00                                                                                     ; $0148 32 KB
    .byte $00                                                                                     ; $0149 no RAM
    .byte $01                                                                                     ; $014A non-Japanese
    .byte $00, $00                                                                                ; old licensee, version
    .byte $00                                                                                     ; $014D checksum, set by the test

.org $0150
Main:
    di
    xor a
    ldh [$40], a            ; LCD off: VRAM and OAM are free to write
    ld hl, $8000            ; tiles 0-3 (64 bytes)
    ld de, Tiles
    ld bc, 64
CopyTiles:
    ld a, [de]
    ld [hl+], a
    inc de
    dec bc
    ld a, b
    or c
    jr nz, CopyTiles
    ld hl, $9800            ; both 32 x 32 maps (2048 bytes): tile = (x + y) & 3
    ld bc, 2048
FillMaps:
    ld a, l
    add a, h
    and 3
    ld [hl+], a
    dec bc
    ld a, b
    or c
    jr nz, FillMaps
    ld hl, $FE00            ; OAM: 160 bytes of zeros (every sprite off screen) ...
    ld b, 160
ClearOam:
    xor a
    ld [hl+], a
    dec b
    jr nz, ClearOam
    ld hl, $FE00            ; ... then sprite 0: screen (100, 100), tile 2, palette OBP0, in front
    ld a, 116
    ld [hl+], a
    ld a, 108
    ld [hl+], a
    ld a, 2
    ld [hl+], a
    xor a
    ld [hl+], a
    ld a, $E4
    ldh [$47], a            ; BGP
    ldh [$48], a            ; OBP0
    ld a, 3
    ldh [$43], a            ; SCX
    ld a, 5
    ldh [$42], a            ; SCY
    ld a, 50
    ldh [$4B], a            ; WX: the window starts at screen x 43
    ld a, 60
    ldh [$4A], a            ; WY
    ld a, $F3
    ldh [$40], a            ; LCD on, window on (map $9C00), OBJ on, unsigned tile data, BG map $9800, BG on
Hold:
    jr Hold

Tiles:
    .byte $05, $11, $10, $46, $1B, $7B, $26, $B0, $31, $E5, $3C, $1A, $47, $4F, $52, $84
    .byte $2A, $6C, $35, $A1, $40, $D6, $4B, $0B, $56, $40, $61, $75, $6C, $AA, $77, $DF
    .byte $4F, $C7, $5A, $FC, $65, $31, $70, $66, $7B, $9B, $86, $D0, $91, $05, $9C, $3A
    .byte $74, $22, $7F, $57, $8A, $8C, $95, $C1, $A0, $F6, $AB, $2B, $B6, $60, $C1, $95
