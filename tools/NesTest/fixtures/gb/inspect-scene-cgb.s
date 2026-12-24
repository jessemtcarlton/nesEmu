; inspect-scene-cgb.s: the Game Boy Color version of inspect-scene.s. Constant scroll, a window, one sprite, colour RAM palettes,
; both VRAM banks and map attributes (palette, flips, bank) in use, and no per-line effects, so inspecttest compares the viewers'
; layers, sprites and palettes exactly with the picture. Assembled by NesTest (AsmSm83) into 32 KB; the test sets the checksum.

.org $0100
    nop
    jp Main

.org $0134
    .byte $49, $4E, $53, $50, $45, $43, $54, $00, $00, $00, $00, $00, $00, $00, $00   ; title, $0134-$0142
    .byte $80                                                                                     ; $0143 CGB compatible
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
    ldh [$40], a            ; LCD off
    ld a, $80
    ldh [$68], a            ; BCPS: background colour RAM, auto-increment from 0
    ld hl, BgPalettes
    ld bc, 64
BgPalLoop:
    ld a, [hl+]
    ldh [$69], a
    dec bc
    ld a, b
    or c
    jr nz, BgPalLoop
    ld a, $80
    ldh [$6A], a            ; OCPS: object colour RAM
    ld hl, ObjPalettes
    ld bc, 64
ObjPalLoop:
    ld a, [hl+]
    ldh [$6B], a
    dec bc
    ld a, b
    or c
    jr nz, ObjPalLoop
    xor a
    ldh [$4F], a            ; VBK 0: tile data bank 0
    ld hl, $8000
    ld de, Bank0Tiles
    ld bc, 64
CopyBank0:
    ld a, [de]
    ld [hl+], a
    inc de
    dec bc
    ld a, b
    or c
    jr nz, CopyBank0
    ld a, 1
    ldh [$4F], a            ; VBK 1: tile data bank 1
    ld hl, $8000
    ld de, Bank1Tiles
    ld bc, 64
CopyBank1:
    ld a, [de]
    ld [hl+], a
    inc de
    dec bc
    ld a, b
    or c
    jr nz, CopyBank1
    xor a
    ldh [$4F], a            ; VBK 0: tile numbers of both maps (2048 bytes): tile = (x + y) & 3
    ld hl, $9800
    ld bc, 2048
FillTiles:
    ld a, l
    add a, h
    and 3
    ld [hl+], a
    dec bc
    ld a, b
    or c
    jr nz, FillTiles
    ld a, 1
    ldh [$4F], a            ; VBK 1: attributes: palette = x & 7, X flip = x bit 3, bank 1 = x bit 4
    ld hl, $9800
    ld bc, 2048
FillAttrs:
    ld a, l
    and 7
    ld c, a
    ld a, l
    and 8
    sla a
    sla a
    or c
    ld c, a
    ld a, l
    and 16
    srl a
    or c
    ld [hl+], a
    dec bc
    ld a, b
    or c
    jr nz, FillAttrs
    xor a
    ldh [$4F], a            ; VBK 0 again
    ld hl, $FE00
    ld b, 160
ClearOam:
    xor a
    ld [hl+], a
    dec b
    jr nz, ClearOam
    ld hl, $FE00            ; sprite 0: screen (100, 100), tile 2, object palette 0, in front
    ld a, 116
    ld [hl+], a
    ld a, 108
    ld [hl+], a
    ld a, 2
    ld [hl+], a
    xor a
    ld [hl+], a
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

Bank0Tiles:
    .byte $05, $11, $10, $46, $1B, $7B, $26, $B0, $31, $E5, $3C, $1A, $47, $4F, $52, $84
    .byte $2A, $6C, $35, $A1, $40, $D6, $4B, $0B, $56, $40, $61, $75, $6C, $AA, $77, $DF
    .byte $4F, $C7, $5A, $FC, $65, $31, $70, $66, $7B, $9B, $86, $D0, $91, $05, $9C, $3A
    .byte $74, $22, $7F, $57, $8A, $8C, $95, $C1, $A0, $F6, $AB, $2B, $B6, $60, $C1, $95
Bank1Tiles:
    .byte $69, $75, $74, $AA, $7F, $DF, $8A, $14, $95, $49, $A0, $7E, $AB, $B3, $B6, $E8
    .byte $8E, $D0, $99, $05, $A4, $3A, $AF, $6F, $BA, $A4, $C5, $D9, $D0, $0E, $DB, $43
    .byte $B3, $2B, $BE, $60, $C9, $95, $D4, $CA, $DF, $FF, $EA, $34, $F5, $69, $00, $9E
    .byte $D8, $86, $E3, $BB, $EE, $F0, $F9, $25, $04, $5A, $0F, $8F, $1A, $C4, $25, $F9
BgPalettes:
    .byte $A3, $24, $0A, $5A, $71, $0F, $D8, $40, $3F, $76, $86, $2B, $ED, $5C, $54, $12
    .byte $BB, $47, $02, $79, $69, $2E, $D0, $63, $37, $15, $9E, $4A, $E5, $7F, $4C, $31
    .byte $B3, $66, $1A, $18, $61, $4D, $C8, $02, $2F, $34, $96, $69, $FD, $1E, $44, $50
    .byte $AB, $05, $12, $3B, $79, $6C, $C0, $21, $27, $57, $8E, $08, $F5, $3D, $5C, $73
    .byte $A3, $24, $0A, $5A, $71, $0F, $D8, $40, $3F, $76, $86, $2B, $ED, $5C, $54, $12
    .byte $BB, $47, $02, $79, $69, $2E, $D0, $63, $37, $15, $9E, $4A, $E5, $7F, $4C, $31
    .byte $B3, $66, $1A, $18, $61, $4D, $C8, $02, $2F, $34, $96, $69, $FD, $1E, $44, $50
    .byte $AB, $05, $12, $3B, $79, $6C, $C0, $21, $27, $57, $8E, $08, $F5, $3D, $5C, $73
ObjPalettes:
    .byte $A3, $24, $0A, $5A, $71, $0F, $D8, $40, $3F, $76, $86, $2B, $ED, $5C, $54, $12
    .byte $BB, $47, $02, $79, $69, $2E, $D0, $63, $37, $15, $9E, $4A, $E5, $7F, $4C, $31
    .byte $B3, $66, $1A, $18, $61, $4D, $C8, $02, $2F, $34, $96, $69, $FD, $1E, $44, $50
    .byte $AB, $05, $12, $3B, $79, $6C, $C0, $21, $27, $57, $8E, $08, $F5, $3D, $5C, $73
    .byte $A3, $24, $0A, $5A, $71, $0F, $D8, $40, $3F, $76, $86, $2B, $ED, $5C, $54, $12
    .byte $BB, $47, $02, $79, $69, $2E, $D0, $63, $37, $15, $9E, $4A, $E5, $7F, $4C, $31
    .byte $B3, $66, $1A, $18, $61, $4D, $C8, $02, $2F, $34, $96, $69, $FD, $1E, $44, $50
    .byte $AB, $05, $12, $3B, $79, $6C, $C0, $21, $27, $57, $8E, $08, $F5, $3D, $5C, $73
