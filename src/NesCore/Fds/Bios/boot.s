; BeamRacer FDS BIOS - reset, interrupt dispatch and the boot screen
; Part of BeamRacer, MIT License (see LICENSE). Written from public documentation only: docs/cleanroom/FDSBIOS.md.

; ---------------------------------------------------------------- interrupts

; The last skipped byte: back to the caller waiting for it, as observed: A = 0 (Mahjong Kazoku writes it to the drive
; next), I clear and Z, V and C set (Super Lode Runner checks them).
DoSkipDone:
        pla
        pla
        pla
        lda #$00
        sec
        bit BitV
        cli
        rts
BitV:   .byte $40

DoIrqAcknowledge:               ; reading $4030 acknowledges the timer and the refresh watchdog
        pha
        lda DSTATUS
        and #$02                ; watchdog: give the RAM its refresh time
        beq @done
        jsr Delay131
@done:  pla
        rti

; ---------------------------------------------------------------- reset

        .org $EE24             ; where the original starts too: some games jump here directly (black-box observation)
Reset:
        sei
        cld
        lda #$10
        sta PPUCTRL
        ldx #$FF
        txs
        lda #$00
        sta PPUMASK
        sta TIMERCTL            ; timer IRQ off
        sta MASTERIO            ; disk and sound registers reset...
        lda #$83
        sta MASTERIO            ; ...and on again, with the refresh watchdog
        lda #$C0
        sta JOY2                ; APU frame counter: 5-step, no IRQ
        lda #$00
        sta SNDCHN
        jsr InitMirrors
        bit PPUSTATUS           ; let the PPU warm up: two frames
@vbl1:  bit PPUSTATUS
        bpl @vbl1
@vbl2:  bit PPUSTATUS
        bpl @vbl2
        lda RST_FLAG            ; a game already loaded and not cleared: start it again
        cmp #$35
        bne ColdBoot
        lda RST_TYPE
        cmp #$53
        beq @again
        cmp #$AC
        bne ColdBoot
@again: lda #$53
        sta RST_TYPE
        jmp StartGame

; The documented power-on values of the register mirrors.
InitMirrors:
        lda #$FF
        sta EXTOUT
        sta ZP_EXT
        lda #$2E
        sta FDSCTRL
        sta ZP_DRIVE
        lda #$00
        sta JOY1
        sta ZP_JOY
        sta ZP_SCRY
        sta ZP_SCRX
        lda #$06
        sta ZP_MASK
        lda #$10
        sta ZP_CTRL
        rts

ColdBoot:
        lda #$00                ; clear the console RAM
        tax
@clear: sta $00,x
        sta $0100,x
        sta $0200,x
        sta $0300,x
        sta $0400,x
        sta $0500,x
        sta $0600,x
        sta $0700,x
        inx
        bne @clear
        jsr InitMirrors
        lda #$C0
        sta NMI_SEL
        lda #$80
        sta IRQ_SEL
        lda #$7D                ; VRAM buffer: $0302-$037F
        sta VRAMBUF
        lda #$FF
        sta VRAMBUF+2
        jsr ScreenInit

@load:  lda #MSG_LOADING
        jsr ScreenMessage
        jsr BootLoad
        beq @loaded
        cmp #$01
        bne @error
        lda #MSG_INSERT         ; no disk: wait for one
        jsr ScreenMessage
@wait:  lda DRIVE
        lsr a
        bcs @wait
        bcc @load
@error: jsr ScreenError         ; any other error: show it, wait for the disk to come out and go back in
@out:   lda DRIVE
        lsr a
        bcc @out
        lda #MSG_INSERT
        jsr ScreenMessage
        jmp @wait

@loaded:
@scan:   lda DRIVE               ; let the drive run to the end of the side first: games check that it is idle before
        and #$03               ; their own disk access (observed: the original starts them only after that, and Super
        beq @scan              ; Lode Runner and others misread the disk otherwise)
        lda #$35
        sta RST_FLAG
        lda #$AC
        sta RST_TYPE
        ; fall through

StartGame:                      ; rendering and NMI as the mirrors say, I clear, into the game's reset vector
        lda #$00
        sta PPUMASK
        lda ZP_CTRL
        sta PPUCTRL
        ldx #$FF
        txs
        cli
        jmp (GAME_RST)

; Loads the boot files: every file whose ID is at most the disk's boot file code, from side A of the first disk.
BootLoad:
        lda #$00
        sta PPUMASK             ; the files may go to VRAM: no rendering while loading
        jsr LoadFiles
        .word BootDiskId, BootFileList
        rts

BootDiskId:
        .byte $FF, $FF, $FF, $FF, $FF, $FF, $00, $00, $FF, $FF
BootFileList:
        .byte $FF

; ---------------------------------------------------------------- boot screen

MSG_LOADING = 0
MSG_INSERT  = 1
MSG_ERROR   = 2

; tile numbers of the font: digits 0-9, letters from $0A, blank $24
T_ = $24

ScreenTitle:                    ; "BEAMRACER DISK BIOS"
        .byte $0B, $0E, $0A, $16, $1B, $0A, $0C, $0E, $1B, T_, $0D, $12, $1C, $14, T_, $0B, $12, $18, $1C
SCREEN_TITLE_LEN = 19

ScreenTexts:                    ; 11 tiles each
        .byte $15, $18, $0A, $0D, $12, $17, $10, T_, T_, T_, T_     ; LOADING
        .byte $12, $17, $1C, $0E, $1B, $1D, T_, $0D, $12, $1C, $14   ; INSERT DISK
        .byte $0D, $12, $1C, $14, T_, $0E, $1B, $1B, $18, $1B, T_    ; DISK ERROR
SCREEN_TEXT_LEN = 11

; Font into background pattern table $1000 (plane 0: colour 1), palette, blank nametable, title, rendering on.
ScreenInit:
        lda #$00
        sta PPUMASK
        lda PPUSTATUS
        lda #$10
        sta PPUADDR
        lda #$00
        sta PPUADDR
        lda #<FontGlyphs
        sta $00
        lda #>FontGlyphs
        sta $01
        ldx #FONT_GLYPHS
@glyph: ldy #$00
@plane0:
        lda ($00),y
        sta PPUDATA
        iny
        cpy #$08
        bne @plane0
        lda #$00
        ldy #$08
@plane1:
        sta PPUDATA
        dey
        bne @plane1
        clc
        lda $00
        adc #$08
        sta $00
        bcc @next
        inc $01
@next:  dex
        bne @glyph
        lda #$3F                ; palette: black, white text
        sta PPUADDR
        lda #$00
        sta PPUADDR
        ldx #$08
@pal:   lda #$0F
        sta PPUDATA
        lda #$30
        sta PPUDATA
        sta PPUDATA
        sta PPUDATA
        dex
        bne @pal
        lda #$20                ; nametable $2000 blank, attributes 0
        ldx #T_
        ldy #$00
        jsr VRAMFill
        lda #$21                ; title on row 10, centred
        sta PPUADDR
        lda #$46
        sta PPUADDR
        ldx #$00
@title: lda ScreenTitle,x
        sta PPUDATA
        inx
        cpx #SCREEN_TITLE_LEN
        bne @title
        ; fall through: show the screen

ScreenOn:                       ; wait for vblank, scroll 0, rendering on
        bit PPUSTATUS
@vbl:   bit PPUSTATUS
        bpl @vbl
        lda #$00
        sta PPUSCROLL
        sta PPUSCROLL
        lda ZP_CTRL
        and #$FC
        sta PPUCTRL
        lda #$0A                ; background only, left column too
        sta PPUMASK
        rts

; A = message number: written on row 14 during vblank.
ScreenMessage:
        tax
        lda ScreenTextStart,x
        tax
        bit PPUSTATUS
@vbl:   bit PPUSTATUS
        bpl @vbl
        lda #$21
        sta PPUADDR
        lda #$CA
        sta PPUADDR
        ldy #SCREEN_TEXT_LEN
@chr:   lda ScreenTexts,x
        sta PPUDATA
        inx
        dey
        bne @chr
        jmp ScreenOn

ScreenTextStart:
        .byte 0, SCREEN_TEXT_LEN, SCREEN_TEXT_LEN*2

; A = error number (BCD): "DISK ERROR nn"
ScreenError:
        pha
        lda #MSG_ERROR
        jsr ScreenMessage
        bit PPUSTATUS
@vbl:   bit PPUSTATUS
        bpl @vbl
        lda #$21
        sta PPUADDR
        lda #$D5
        sta PPUADDR
        pla
        pha
        lsr a
        lsr a
        lsr a
        lsr a
        sta PPUDATA
        pla
        and #$0F
        sta PPUDATA
        jmp ScreenOn
