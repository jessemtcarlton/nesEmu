; BeamRacer's built-in Game Boy (DMG) boot program: 256 bytes at $0000-$00FF, MIT licensed like the rest of BeamRacer.
; Assembled by `NesTest gbboot build` (tools/NesTest/AsmSm83.cs) into src/GbCore/GbBootRoms.Data.cs.
;
; Written from Pan Docs ("Power Up Sequence": the registers and hardware registers at PC = $0100, the boot ROM's unmapping
; through $FF50) and TCAGBD (the divider at hand-over); the hand-over state is the one GbCore's skip-boot start uses
; (GameBoy.Boot.cs), checked field by field by `NesTest gbboot`. No Nintendo boot ROM was read or disassembled.
;
; It shows BeamRacer's own wordmark sliding in along a line, with a chime, then hands over. It does not show or check the
; Nintendo logo in the cartridge header, and does not lock up on a bad header checksum (docs/cleanroom/GBBOOT.md).
;
; Timing: the whole program takes the same time whatever the cartridge. After the animation the LCD is switched off in
; VBlank and on again, and DIV is reset, at fixed cycle distances from the hand-over, so that the divider and the LCD
; position at $0100 are those of the skip-boot start; HOLD sets the sound frame sequencer's step (tuned by `gbboot tune`).

D1 = 24104          ; M-cycles from the LCD-on write to the DIV write (tuned by `NesTest gbboot tune`)
D2 = 10988          ; M-cycles from the DIV write to the hand-over write at $00FE
HOLD = 51           ; frames the finished wordmark stays

    .org $0000
    ld sp, $FFFE
    jr Start

    .include "font.s"

; ---------------------------------------------------------------- subroutines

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

PAD = 1
    .res PAD, 0

Start:
    xor a                   ; VRAM $8000-$9FFF = 0
    ld hl, $9FFF
@clear:
    ld [hl-], a
    bit 7, h
    jr nz, @clear
    ld a, $80
    ldh [$26], a            ; sound on
    ld a, $BF
    ldh [$11], a            ; channel 1: 50 % duty
    ld a, $F3
    ldh [$12], a            ; channel 1: full volume, fading out (it is silent, still on, at the hand-over)
    ldh [$25], a
    ld a, $77
    ldh [$24], a
    ld a, $FC
    ldh [$47], a            ; BGP: colour 0 white, the rest black
    ld de, Font             ; letters to tiles 1-7, both bit planes (colour 3)
    ld hl, $8010
@tile:
    ld a, [de]
    ld [hl+], a
    ld [hl+], a
    inc de
    ld a, e
    cp FontEnd & $FF
    jr nz, @tile
    ld hl, $9940            ; row 10: the beam line across the whole map
    ld a, 7
@beam:
    ld [hl+], a
    bit 5, l
    jr z, @beam
    ld hl, $9914            ; row 8, column 20: the wordmark, just right of the screen while SCX = 0
@word:
    ld a, [de]
    inc de
    ld [hl+], a
    and a
    jr nz, @word
    ld a, $91
    ldh [$40], a            ; LCD on
    ld bc, $3A00            ; 58 frames, SCX 0 -> $74: the word slides to the middle
@slide:
    call WaitFrame
    inc c
    inc c
    ld a, c
    ldh [$43], a
    dec b
    jr nz, @slide
    ld a, $9D               ; chime
    ldh [$13], a
    ld a, $87
    ldh [$14], a
    ld b, HOLD
@hold:
    call WaitFrame
    dec b
    jr nz, @hold

    ; hand-over: LCD off in VBlank, then the timed tail
    call WaitFrame
    xor a
    ldh [$40], a
    ldh [$43], a            ; SCX 0: the word is off the screen again, the line stays
    ldh [$00], a            ; joypad select lines as the skip-boot start leaves them
    ld a, [$014D]           ; F: H and C set when the header checksum byte is not 0 (Pan Docs)
    add $FF
    sbc a
    and $30
    or $80
    ld c, a
    ld a, $FF               ; OBP0 / OBP1 as the skip-boot start leaves them
    ldh [$48], a
    ldh [$49], a
    ld a, $91
    ldh [$40], a            ; LCD on
    ld de, (D1 - 3 - 12) / 7
    call Delay - (D1 - 3 - 12) % 7
    ldh [$04], a            ; DIV = 0
    ld de, (D2 - 15 - 12) / 7
    call Delay - (D2 - 15 - 12) % 7
    ld b, $01
    push bc
    pop af
    ld bc, $0013
    ld de, $00D8
    ld hl, $014D
TAIL_END:
    .assert TAIL_END == $00FE, "the hand-over write must be at $00FE"
    ldh [$50], a            ; unmap: the next instruction is the cartridge's at $0100
