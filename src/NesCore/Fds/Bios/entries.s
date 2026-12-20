; BeamRacer FDS BIOS - the documented entry points
; Part of BeamRacer, MIT License (see LICENSE). Written from public documentation only: docs/cleanroom/FDSBIOS.md.
;
; Games call the BIOS at fixed addresses (NESdev wiki, "FDS BIOS"). Each entry sits at its documented address; most jump
; to the routine, the short ones are written in place. The assembler refuses an entry that runs into the next one.

        .org $E149
Delay131:                       ; 131-cycle pause (refresh watchdog)
        jmp DoDelay131

        .org $E153
Delayms:                        ; 1790 * Y + 5 cycles with the call; Y = 0 means 256. Uses X and Y.
@ms:    ldx #$FE
@inner: nop
        dex
        bne @inner
        nop
        nop
        sec                     ; (observed: C set at the end)
        dey
        bne @ms
        rts

; ---- rendering on/off through the PPUMASK mirror: A = the bits, then the shared tails
        .org $E161
DisPFObj:
        lda #$E7
MaskClear:
        and ZP_MASK
        sta ZP_MASK
        sta PPUMASK
        rts

        .org $E16B
EnPFObj:
        lda #$18
        bne MaskSet

        .org $E171
DisObj:
        lda #$EF
        bne MaskClear

        .org $E178
EnObj:
        lda #$10
        bne MaskSet

        .org $E17E
DisPF:
        lda #$F7
        bne MaskClear

        .org $E185
EnPF:
        lda #$08
        bne MaskSet

; ---- NMI: the entry at the address the original uses (black-box observation), NMI_SEL bits 7-6 pick the handler
        .org $E18B
Nmi:
        bit NMI_SEL
        bpl @low
        bvc @two
        jmp (GAME_NMI3)
@two:   jmp (GAME_NMI2)
@low:   bvc VintNmi
        jmp (GAME_NMI1)

; ---- VINTWait: NMI on, wait for it, NMI off. The NMI comes back here through NMI_SEL = 0.
        .org $E19D
VintNmi:                        ; the NMI that ends a VINTWait: drop its frame, so I stays set (documented)
        pla
        pla
        pla
        pla
        sta NMI_SEL             ; the caller's selection back
        lda ZP_CTRL
        and #$7F
        sta ZP_CTRL
        sta PPUCTRL
        lda PPUSTATUS
        pla
        rts

        .org $E1B2
VINTWait:
        pha
        lda NMI_SEL
        pha
        lda #$00
        sta NMI_SEL
        lda ZP_CTRL
        ora #$80
        sta ZP_CTRL
        sta PPUCTRL
@wait:  bne @wait               ; A is non-zero: spin until the NMI

; ---- IRQ: IRQ_SEL bits 7-6 pick the action (entry address as observed on the original)
        .org $E1C7
Irq:
        bit IRQ_SEL
        bmi IrqHigh
        bvc IrqSkipBytes

; ---- IRQ actions chosen by IRQ_SEL
        .org $E1CE
IrqDiskByte:                    ; one disk byte: read it, hand over the next one to write, return to DiskByte's caller
        ldx RDATA
        sta WDATA
        pla
        pla
        pla
        txa
        rts

        .org $E1D9
IrqSkipBytes:                   ; IRQ_SEL low 6 bits = bytes left to skip; the last one returns to the waiting caller
        bit RDATA               ; (X and Y kept)
        dec IRQ_SEL
        beq @last
        rti
@last:  jmp DoSkipDone
IrqHigh:
        bvc IrqAcknowledge
        jmp (GAME_IRQ)

        .org $E1EF
IrqAcknowledge:
        jmp DoIrqAcknowledge

; ---- disk calls
        .org $E1F8
LoadFiles:
        jmp DoLoadFiles

        .org $E237
AppendFile:                     ; = WriteFile at position $FF ("after the last file")
        lda #$FF
WriteFile:
        jmp DoWriteFile

        .org $E2B7
CheckFileCount:                 ; X selects the variant for the shared routine
        ldx #$00
        beq FileCountCommon
AdjustFileCount:
        ldx #$01
FileCountCommon:
        jmp DoFileCount

        .org $E301
SetFileCount1:                  ; count = A + 1
        clc
        adc #$01
        nop
SetFileCount:
        jmp DoSetFileCount

        .org $E32A
GetDiskInfo:
        jmp DoGetDiskInfo

; ---- addresses games call that the documents do not list (observed: Tobidase Daisakusen strings them into a loader of
; its own: E3E7, CheckDiskHeader, GetNumFiles, then E68F / FileMatchTest / E4F9 per file, then E778)
        .org $E3E7
FetchDiskPtrs:                  ; the disk ID and file list pointers after the call to the caller, into $00-$03
        tsx
        lda $0103,x
        sta $05
        lda $0104,x
        sta $06
        ldy #$01
        lda ($05),y
        sta $00
        iny
        lda ($05),y
        sta $01
        iny
        lda ($05),y
        sta $02
        iny
        lda ($05),y
        sta $03
        clc                     ; the caller returns past them
        lda $05
        adc #$04
        sta $0103,x
        lda $06
        adc #$00
        sta $0104,x
        dex
        stx $04
        lda DRIVE
        ldx #$01
        lda #$00
        rts

        .org $E445
CheckDiskHeader:                ; also selects the disk-transfer IRQ, which the low-level calls rely on (observed)
        lda #$40
        sta IRQ_SEL
        jmp DoCheckDiskHeader

        .org $E484
GetNumFiles:
        jmp DoGetNumFiles

        .org $E492
SetNumFiles:
        jmp DoSetNumFiles

        .org $E4A0
FileMatchTest:
        jmp DoFileMatchTest

        .org $E4DA
SkipFiles:
        jmp DoSkipFiles

        .org $E4F9
FileData:                       ; the data block of the file FileMatchTest looked at: loaded when $09 = 0, else skipped
        jmp DoFileData

        .org $E68F
ReadBlockStart:                 ; A = block code: waits for that block and reads its code
        jmp BlockStart

; ---- (observed: also called by Xevious, Pac-Man, Galaxian and others)
        .org $E778
DiskEnd:                        ; ends a disk access: transfer reset, ready and IRQ off; A = X = 0, interrupts on
        lda ZP_DRIVE
        and #$3F
        ora #CTL_STOP
        sta ZP_DRIVE
        sta FDSCTRL
        ldx #$00
        txa
        cli
        rts

; ---- PPU and VRAM helpers
        .org $E7BB
VRAMStructWrite:
        jmp DoVRAMStructWrite

        .org $E844
FetchDirectPtr:
        jmp DoFetchDirectPtr

        .org $E86A
WriteVRAMBuffer:
        jmp DoWriteVRAMBuffer

        .org $E8B3
ReadVRAMBuffer:
        jmp DoReadVRAMBuffer

        .org $E8D2
PrepareVRAMString:              ; A = address high, X = low, Y = length; inline: the data
        sta $03
        stx $02
        sty $04
        jsr FetchDirectPtr
        .org $E8DB                     ; (the four instructions above fill $E8D2-$E8DA exactly)
BufferStringEntry:              ; (observed: Big Challenge! Dogfight Spirit) the same with $00-$04 set by the caller
        jmp BufferString

        .org $E8E1
PrepareVRAMStrings:
        jmp DoPrepareVRAMStrings

        .org $E94F
GetVRAMBufferByte:
        jmp DoGetVRAMBufferByte

        .org $E97D
Pixel2NamConv:
        jmp DoPixel2NamConv

        .org $E997
Nam2PixelConv:
        jmp DoNam2PixelConv

        .org $E9B1
Random:
        jmp DoRandom

        .org $E9C8
SpriteDMA:
        lda #$00
        sta OAMADDR
        lda #$02
        sta OAMDMA
        rts

        .org $E9D3
CounterLogic:
        jmp DoCounterLogic

; ---- controllers
        .org $E9EB
ReadPads:                       ; pads to $F5/$F6, expansion pads to $00/$01; first button read ends in bit 7
        ldx ZP_JOY
        inx
        stx JOY1
        dex
        stx JOY1
        ldx #$08
@bit:   lda JOY1
        lsr a
        rol ZP_PAD1
        lsr a
        rol $00
        lda JOY2
        lsr a
        rol ZP_PAD2
        lsr a
        rol $01
        dex
        bne @bit
        rts

        .org $EA0D
OrPads:
        lda $00
        ora ZP_PAD1
        sta ZP_PAD1
        lda $01
        ora ZP_PAD2
        sta ZP_PAD2
        rts

        .org $EA1A
ReadDownPads:
        jsr ReadPads
        beq PadsDown            ; ReadPads ends with X = 0
ReadOrDownPads:
        jsr ReadPads
        jsr OrPads
PadsDown:                       ; $F5/$F6 = buttons newly down, $F7/$F8 = buttons held
        jmp DoPadsDown

        .org $EA36
ReadDownVerifyPads:
        jmp DoReadDownVerifyPads

        .org $EA4C
ReadOrDownVerifyPads:
        jmp DoReadOrDownVerifyPads

        .org $EA68
ReadDownExpPads:
        jmp DoReadDownExpPads

        .org $EA84
VRAMFill:
        jmp DoVRAMFill

        .org $EAD2
MemFill:
        jmp DoMemFill

        .org $EAEA
SetScroll:
        lda PPUSTATUS
        lda ZP_SCRX
        sta PPUSCROLL
        lda ZP_SCRY
        sta PPUSCROLL
        lda ZP_CTRL
        sta PPUCTRL
        rts

        .org $EAFD
JumpEngine:                     ; A = index into the table of addresses after the JSR
        asl a
        tay
        pla
        sta $00
        pla
        sta $01
        iny
        lda ($00),y
        tax
        iny
        lda ($00),y
        sta $01
        stx $00
        jmp ($0000)

        .org $EB13
ReadKeyboard:
        jmp DoReadKeyboard

        .org $EBAF
LoadTileset:
        jmp DoLoadTileset

        .org $EC22
UploadObject:
        jmp DoUploadObject
