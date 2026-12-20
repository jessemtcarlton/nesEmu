; BeamRacer's built-in Game Boy Color boot program: 2304 bytes ($0000-$00FF and $0200-$08FF; the cartridge header shows
; through at $0100-$01FF while it runs), MIT licensed like the rest of BeamRacer. Assembled by `NesTest gbboot build`
; (tools/NesTest/AsmSm83.cs) into src/GbCore/GbBootRoms.Data.cs.
;
; Written from Pan Docs ("Power Up Sequence": CPU registers for CGB games and for DMG games on a CGB, the title checksum and
; licensee rule behind B and HL; "CGB Registers": KEY0, OPRI, palette ports; "Compatibility palettes") and TCAGBD (the
; divider at hand-over); the hand-over state is the one GbCore's skip-boot start uses (GameBoy.Boot.cs), checked field by
; field by `NesTest gbboot`. No Nintendo boot ROM was read or disassembled.
;
; It shows BeamRacer's wordmark in colour sliding in along a line, with a two-note chime, then hands over. It does not show or
; check the Nintendo logo, does not lock up on a bad header checksum, and gives every DMG game the same compatibility
; palette (the console's title-checksum palette table is not used: docs/cleanroom/GBBOOT.md).

D1C = 33139         ; CGB game: M-cycles from the LCD-on write to the DIV write (tuned by `NesTest gbboot tune`)
D2C = 1962          ; CGB game: M-cycles from the DIV write to the hand-over write (DIV ends at $1E98)
D1D = 32636         ; DMG game: the same two distances (DIV ends at $2674, 503 M-cycles later than for a CGB game)
D2D = 2465
HOLDC = 44          ; frames the finished wordmark stays (sets the sound frame sequencer's step at the hand-over)
HOLDD = 43

vB = $FF80          ; DMG game: B and HL at hand-over
vH = $FF81
vL = $FF82

    .org $0000
    ld sp, $FFFE
    jp Main

    .org $00FE
Final:
    ldh [$50], a            ; unmap: the next instruction is the cartridge's at $0100

    .org $0200
    .include "font.s"

Palette:                    ; BG palette 0 for the animation: white, beam orange, (unused), deep blue
    .word $7FFF, $021F, $3082, $3082
CompatBg:                   ; compatibility palettes (GbCompatPalettes.cs): BG 0, then OBJ 0 and 1
    .word $7FFF, $1BEF, $6180, $0000
CompatObj:
    .word $7FFF, $421F, $1CF2, $0000
    .word $7FFF, $421F, $1CF2, $0000

Main:
    ld a, 1
    ldh [$4F], a
    call ClearVram          ; VRAM bank 1: tile attributes 0
    ldh [$4F], a
    call ClearVram
    ld a, $80
    ldh [$26], a            ; sound on
    ld a, $BF
    ldh [$11], a            ; channel 1: 50 % duty
    ld a, $F3
    ldh [$12], a
    ldh [$25], a
    ld a, $77
    ldh [$24], a
    ld a, $FC
    ldh [$47], a
    ld a, $80               ; BG palette 0
    ldh [$68], a
    ld hl, Palette
    ld b, 8
@pal:
    ld a, [hl+]
    ldh [$69], a
    dec b
    jr nz, @pal
    ld de, Font
    ld hl, $8010
@tile:
    ld a, [de]
    ld [hl+], a
    ld [hl+], a
    inc de
    ld a, e
    cp FontEnd & $FF
    jr nz, @tile
    xor a                   ; the beam in colour 1: clear its second bit plane
    ld [$8079], a
    ld [$807B], a
    ld hl, $9940
    ld a, 7
@beam:
    ld [hl+], a
    bit 5, l
    jr z, @beam
    ld hl, $9914            ; row 8, column 20: just right of the screen while SCX = 0
@word:
    ld a, [de]
    inc de
    ld [hl+], a
    and a
    jr nz, @word
    ld a, $91
    ldh [$40], a
    ld bc, $3A00            ; 58 frames, SCX 0 -> $74: the word slides to the middle
@slide:
    call WaitFrame
    inc c
    inc c
    ld a, c
    ldh [$43], a
    dec b
    jr nz, @slide
    ld de, $879D            ; chime: two notes (channel 1 is silent, still on, at the hand-over)
    call Note
    ld b, 7
    call WaitFrames
    ld de, $87B5
    call Note
    ld a, [$0143]
    bit 7, a
    ld b, HOLDC
    jr nz, @hold
    ld b, HOLDD
@hold:
    call WaitFrames

    ; hand-over: LCD off in VBlank, set the palettes for the game, then the timed tail
    call WaitFrame
    xor a
    ldh [$40], a
    ldh [$43], a            ; SCX 0: the word is off the screen again, the line stays
    ld a, $FF
    ldh [$48], a
    ldh [$49], a
    ld a, $80               ; BG palettes all white
    ldh [$68], a
    ld b, 64
    ld a, $FF
@white:
    ldh [$69], a
    dec b
    jr nz, @white
    ld a, [$0143]
    bit 7, a
    jp z, DmgGame

    ; ---------------------------------------------------------------- a CGB game
    ldh [$4C], a            ; KEY0: the cartridge's CGB flag
    ld a, $88
    ldh [$68], a
    ld a, $90
    ldh [$6A], a
    ld a, $91
    ldh [$40], a            ; LCD on
    ld de, (D1C - 3 - 12) / 7
    call Delay - (D1C - 3 - 12) % 7
    ldh [$04], a            ; DIV = 0
    ld de, (D2C - 30 - 12) / 7
    call Delay - (D2C - 30 - 12) % 7
    ld bc, $1180
    push bc
    pop af
    ld bc, $0000
    ld de, $FF56
    ld hl, $000D
    jp Final

    ; ---------------------------------------------------------------- a DMG game: compatibility mode
DmgGame:
    ld a, $04
    ldh [$4C], a            ; KEY0: DMG compatibility (takes effect when the boot ROM unmaps itself)
    ld a, 1
    ldh [$6C], a            ; OPRI: objects by X like a DMG
    ld hl, CompatBg         ; BG palette 0 (the index is $80 again after the 64 writes)
    ld b, 8
@bg:
    ld a, [hl+]
    ldh [$69], a
    dec b
    jr nz, @bg
    ld a, $80
    ldh [$6A], a
    ld b, 16
@obj:
    ld a, [hl+]
    ldh [$6B], a
    dec b
    jr nz, @obj
    ; B = title checksum for a Nintendo game (old licensee $01, or $33 with new licensee "01"), else 0 (Pan Docs)
    ld c, 0
    ld a, [$014B]
    cp $01
    jr z, @nintendo
    cp $33
    jr nz, @sum
    ld a, [$0144]
    cp '0'
    jr nz, @sum
    ld a, [$0145]
    cp '1'
    jr nz, @sum
@nintendo:
    ld hl, $0134
    ld b, 16
@add:
    ld a, [hl+]
    add c
    ld c, a
    dec b
    jr nz, @add
@sum:
    ld a, c
    ldh [vB], a
    ld hl, $007C            ; HL = $991A for the two checksums Pan Docs lists, else $007C
    cp $43
    jr z, @hl
    cp $58
    jr nz, @keep
@hl:
    ld hl, $991A
@keep:
    ld a, h
    ldh [vH], a
    ld a, l
    ldh [vL], a
    ld a, $91
    ldh [$40], a            ; LCD on
    ld de, (D1D - 3 - 12) / 7
    call Delay - (D1D - 3 - 12) % 7
    ldh [$04], a            ; DIV = 0
    ld de, (D2D - 40 - 12) / 7
    call Delay - (D2D - 40 - 12) % 7
    ld bc, $1180
    push bc
    pop af
    ldh a, [vB]
    ld b, a
    ld c, $00
    ld de, $0008
    ldh a, [vH]
    ld h, a
    ldh a, [vL]
    ld l, a
    ld a, $11
    jp Final

; ---------------------------------------------------------------- subroutines

ClearVram:                  ; $8000-$9FFF of the selected bank = 0; returns A = 0
    xor a
    ld hl, $9FFF
@loop:
    ld [hl-], a
    bit 7, h
    jr nz, @loop
    ret

WaitFrame:                  ; returns at the start of line 145 (in VBlank)
@in:
    ldh a, [$44]
    cp 144
    jr nz, @in
@out:
    ldh a, [$44]
    cp 144
    jr z, @out
    ret

WaitFrames:                 ; B frames
    call WaitFrame
    dec b
    jr nz, WaitFrames
    ret

Note:                       ; channel 1 trigger with frequency DE (D = NR14, E = NR13)
    ld a, e
    ldh [$13], a
    ld a, d
    ldh [$14], a
    ret

    nop                     ; Delay - n: n more M-cycles
    nop
    nop
    nop
    nop
    nop
Delay:                      ; 7 * DE - 1 M-cycles plus the call and return
    dec de
    ld a, d
    or e
    jr nz, Delay
    ret
