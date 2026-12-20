; BeamRacer FDS BIOS - disk access
; Part of BeamRacer, MIT License (see LICENSE). Written from public documentation only: docs/cleanroom/FDSBIOS.md.
;
; Every byte moves on the drive's byte interrupt: DiskByte enables interrupts and waits, and IrqDiskByte (IRQ_SEL = $40)
; takes the byte read, hands the next byte to write, and returns to DiskByte's caller with I set again. A side is a single
; spiral track: block 1 (disk info), block 2 (file count), then a header (block 3) and data (block 4) per file, each
; preceded by a gap of zero bits ending in a 1 bit (the start mark) and followed by a CRC that the drive computes.
;
; Zero page while a disk call runs (the documented calls clobber $00-$0F):
;   $00/$01 disk ID   $02/$03 file list, file header or info buffer   $04/$05 file address   $06 file count
;   $07 attempts left  $08 file type   $09 match flag   $0A/$0B bytes left   $0C boot file code / position
;   $0D file ID        $0E files loaded / write position   $0F expected block, first error, store flag

GAP_BYTES = 122                 ; zero bytes written before a block's start mark (976 bits, as on retail disks)
DISK_RETRIES = 2                ; LoadFiles and WriteFile try twice (documented)

; ---------------------------------------------------------------- drive

; A = control bits; the nametable arrangement comes from the $4025 mirror, which is updated. Keeps A, X and Y.
DriveCtl:
        pha
        txa
        pha
        tsx
        lda ZP_DRIVE
        and #CTL_MIRR
        ora $0102,x            ; the bits asked for
        sta ZP_DRIVE
        sta FDSCTRL
        pla
        tax
        pla
        rts

; Waits for the next byte time. A = byte to write after the one going out now; returns the byte read. Uses X.
DiskByte:
        cli
@wait:  jmp @wait

; Motor on from the start of the side, wait until the head is at the first gap. C clear = ready; C set: A = error. Uses
; X and Y. The pauses (half a second stopped, 150 ms spinning up, 272 ms into the lead-in) are as observed: they set how
; long a load takes, which games' loading screens are timed by.
DriveStart:
        lda DRIVE
        lsr a
        bcs @none              ; no disk: nothing written (observed)
        lda #CTL_ONE|CTL_READ|CTL_STOP
        jsr DriveCtl
        ldy #$00
        jsr Delayms
        ldy #$00
        jsr Delayms
        jsr DriveSpin
        ldy #150
        jsr Delayms
        lda #$FF
        sta ZP_EXT
        sta EXTOUT
        lda EXTIN
        bpl @power
        lda #CTL_ONE|CTL_READ|CTL_STOP
        jsr DriveCtl
        jsr DriveSpin
@ready: lda DRIVE
        lsr a
        bcs @nodisk
        lsr a
        bcs @ready
        ldy #$00
        jsr Delayms
        ldy #16
        jsr Delayms
        clc
        rts
@power: jsr DriveStop
        lda #$02
        sec
        rts
@nodisk:
        jsr DriveStop
        lda #$01
        sec
        rts
@none:  lda #$01
        sec
        rts

; Motor on with the transfer held in reset, then released: the head goes back to the start of the side.
DriveSpin:
        lda #CTL_ONE|CTL_READ|CTL_STOP|CTL_SCAN
        jsr DriveCtl
        lda #CTL_ONE|CTL_READ|CTL_SCAN
        jmp DriveCtl

; Ends a disk access: transfer held in reset, the motor left to run out the side; nothing is written with no disk in
; the drive (as observed). Keeps A.
DriveStop:
        pha
        lda DRIVE
        lsr a
        pla
        bcs @none
        pha
        lda #CTL_ONE|CTL_READ|CTL_STOP|CTL_SCAN
        jsr DriveCtl
        pla
@none:  rts

; A = block code. Looks for the next start mark and reads the code. C set: A = error ($22-$25 for blocks 1-4).
BlockStart:
        sta $0F
        cmp #$01
        beq @go                 ; block 1: DriveStart has waited already
        lda DRIVE               ; then 5 ms into the gap (observed)
        txa
        pha
        tya
        pha
        ldy #5
        jsr Delayms
        pla
        tay
        pla
        tax
@go:    lda #CTL_ONE|CTL_READ|CTL_SCAN          ; start-mark detection off...
        jsr DriveCtl
        lda #CTL_GO|CTL_ONE|CTL_READ|CTL_SCAN   ; ...and on: the next byte after the mark is the code
        jsr DriveCtl
        lda #CTL_IRQ|CTL_GO|CTL_ONE|CTL_READ|CTL_SCAN
        jsr DriveCtl
        jsr DiskByte
        cmp $0F
        bne @wrong
        clc
        rts
@wrong: lda $0F
        clc
        adc #$21
        sec
        rts

; After a block's last data byte: read the CRC and check it. C set: A = error ($27 CRC, $28 disk ended).
BlockEnd:
        lda #CTL_IRQ|CTL_GO|CTL_CRC|CTL_ONE|CTL_READ|CTL_SCAN
        jsr DriveCtl
        jsr DiskByte
        jsr DiskByte
        lda DSTATUS
        and #$50
        pha
        lda #CTL_ONE|CTL_READ|CTL_SCAN
        jsr DriveCtl
        pla
        beq @ok
        and #$10
        bne @crc
        lda #$28
        sec
        rts
@crc:   lda #$27
        sec
        rts
@ok:    clc
        rts

; A = block code: switch to writing, write the gap, the start mark and the code. Uses Y.
BlockWriteStart:
        sta $0F
        lda #$00
        sta WDATA
        lda #CTL_IRQ|CTL_GO|CTL_ONE|CTL_SCAN    ; write mode
        jsr DriveCtl
        ldy #GAP_BYTES
@gap:   lda #$00
        jsr DiskByte
        dey
        bne @gap
        lda #$80
        jsr DiskByte
        lda $0F
        jmp DiskByte

; After the last data byte was handed over: let it out, write the CRC, go back to reading. C set: A = error ($29/$30 disk full).
BlockWriteEnd:
        lda #$00
        jsr DiskByte                            ; the last data byte is being written
        lda #CTL_IRQ|CTL_GO|CTL_CRC|CTL_ONE|CTL_SCAN
        jsr DriveCtl
        jsr DiskByte                            ; CRC low
        lda DRIVE
        and #$02
        bne @full
        jsr DiskByte                            ; CRC high
        lda DRIVE
        and #$02
        bne @crcfull
        lda #CTL_ONE|CTL_READ|CTL_SCAN
        jsr DriveCtl
        clc
        rts
@full:  lda #$29
        sec
        rts
@crcfull:
        lda #$30
        sec
        rts

; C set and A = 3 when the disk is write protected (or out).
WriteProtectCheck:
        lda DRIVE
        and #$04
        beq @ok
        lda #$03
        sec
        rts
@ok:    clc
        rts

; ---------------------------------------------------------------- blocks 1 and 2

HvcText:
        .byte "*NINTENDO-HVC*"
IdErrors:                       ; error for a mismatch in each disk ID byte
        .byte $04, $05, $05, $05, $05, $06, $07, $08, $09, $10

; Starts the drive, reads block 1 and compares the disk ID at ($00) ($FF bytes match anything). A = error, Z set if 0.
DoCheckDiskHeader:
        jsr DriveStart
        bcs @ret
        lda #$01
        jsr BlockStart
        bcs @ret
        ldy #$00
@hvc:   jsr DiskByte
        cmp HvcText,y
        bne @nothvc
        iny
        cpy #14
        bne @hvc
        lda #$00
        sta $0F                 ; first error
        ldy #$00
@id:    jsr DiskByte
        sta $0D
        lda ($00),y
        cmp #$FF
        beq @next
        cmp $0D
        beq @next
        lda $0F
        bne @next
        lda IdErrors,y
        sta $0F
@next:  iny
        cpy #10
        bne @id
        jsr DiskByte            ; boot file code
        sta $0C
        ldy #30                 ; the rest of block 1
@rest:  jsr DiskByte
        dey
        bne @rest
        lda $0F
        pha
        jsr BlockEnd
        tax
        pla
        bne @ret
        bcc @ret                ; A = 0
        txa
@ret:   ora #$00
        rts
@nothvc:
        lda #$21
        rts

; Reads block 2: $06 = number of files. A = error.
DoGetNumFiles:
        lda #$02
        jsr BlockStart
        bcs @ret
        jsr DiskByte
        sta $06
        jsr BlockEnd
        bcs @ret
        lda #$00
@ret:   ora #$00
        rts

; Writes block 2 with A files, in the gap after block 1. A = error.
DoSetNumFiles:
        pha
        jsr WriteProtectCheck
        bcs @drop
        lda #$02
        jsr BlockWriteStart
        pla
        jsr DiskByte
        jsr BlockWriteEnd
        bcs @ret
        lda #$00
@ret:   ora #$00
        rts
@drop:  tax
        pla
        txa
        rts

; ---------------------------------------------------------------- files

; Reads a file header (block 3): $0D = ID, $04/$05 = address, $0A/$0B = size, $08 = type. Then $09 = 0 when the ID is
; in the list at ($02) (or, for a list starting with $FF, when it is at most the boot file code), else $FF; $0E counts
; the matches. A = error.
HeaderMatch:
        lda #$03
        jsr BlockStart
        bcc DoFileMatchTest
        rts
; The rest of a file header (its block code read already), then the match test.
DoFileMatchTest:
        jsr DiskByte            ; file number
        jsr DiskByte
        sta $0D
        ldy #$08
@name:  jsr DiskByte
        dey
        bne @name
        jsr DiskByte
        sta $04
        jsr DiskByte
        sta $05
        jsr DiskByte
        sta $0A
        jsr DiskByte
        sta $0B
        jsr DiskByte
        sta $08
        jsr BlockEnd
        bcs @ret
        ldy #$00
        lda ($02),y
        cmp #$FF
        bne @list
        lda $0C                 ; boot list: IDs up to the boot file code
        cmp $0D
        bcs @match
        bcc @nomatch
@list:  lda ($02),y
        cmp #$FF
        beq @nomatch
        cmp $0D
        beq @match
        iny
        cpy #20
        bne @list
@nomatch:
        lda #$FF
        sta $09
        lda #$00
        rts
@match: lda #$00
        sta $09
        inc $0E
@ret:   ora #$00
        rts

; Reads block 4 into the place the header gave: CPU memory for type 0 (outside $0200-$07FF, its $1200-$17FF mirror
; and $2000-$FFFF the bytes are read and dropped, as are files that would run past $FFFF), else VRAM through $2006/$2007.
; A = error.
LoadFileData:
        lda #$04
        jsr BlockStart
        bcs @ret
        lda $08
        bne @ppu
        jsr CpuDestination
        ldy #$00
@cpu:   lda $0A
        ora $0B
        beq @end
        jsr DiskByte
        ldx $0F
        beq @drop
        sta ($04),y
@drop:  iny
        bne @cnt
        inc $05
@cnt:   jsr CountDown
        jmp @cpu
@ppu:   lda ZP_MASK              ; rendering off while VRAM is written (observed), the mirror kept
        and #$E7
        sta PPUMASK
        lda PPUSTATUS
        lda $05
        sta PPUADDR
        lda $04
        sta PPUADDR
@vram:  lda $0A
        ora $0B
        beq @end
        jsr DiskByte
        sta PPUDATA
        jsr CountDown
        jmp @vram
@end:   jsr BlockEnd
        bcs @ret
        lda #$00
@ret:   ora #$00
        rts

; $0A/$0B minus one.
CountDown:
        lda $0A
        bne @low
        dec $0B
@low:   dec $0A
        rts

; $0F = 1 when a type 0 file at $04/$05 of size $0A/$0B is stored, 0 when it is read and dropped.
CpuDestination:
        lda #$00
        sta $0F
        clc
        lda $04
        adc $0A
        lda $05
        adc $0B
        bcc @fits
        ora $04                 ; ends exactly at $FFFF: still fits
        bne @no
@fits:  lda $05
        cmp #$20
        bcs @yes
        and #$07                ; below $2000 only the start address counts: dropped when it falls in the
        cmp #$02                ; first $200 bytes of console RAM or a mirror of them (observed; the wiki lists
        bcc @no                 ; $0200-$07FF and $1200-$17FF as kept)
@yes:   inc $0F
@no:    rts

; Block 4 of the file just matched: loaded when $09 = 0, else read and dropped. A = error.
DoFileData:
        lda $09
        bne SkipFileData
        jmp LoadFileData

; Reads block 4 and drops it. A = error.
SkipFileData:
        lda #$04
        jsr BlockStart
        bcs @ret
@skip:  lda $0A
        ora $0B
        beq @end
        jsr DiskByte
        jsr CountDown
        jmp @skip
@end:   jsr BlockEnd
        bcs @ret
        lda #$00
@ret:   ora #$00
        rts

; Skips $06 files (header and data). A = error.
DoSkipFiles:
        lda $06
        beq @done
        jsr ReadFileHeader
        bne @ret
        jsr SkipFileData
        bne @ret
        dec $06
        jmp DoSkipFiles
@done:  lda #$00
@ret:   rts

; A file header without the match test. A = error.
ReadFileHeader:
        lda $02
        pha
        lda $03
        pha
        lda #<SkipList          ; an empty list: nothing matches
        sta $02
        lda #>SkipList
        sta $03
        lda $0E
        pha
        jsr HeaderMatch
        tax
        pla
        sta $0E
        pla
        sta $03
        pla
        sta $02
        txa
        rts
SkipList:
        .byte $FF, $FF

; ---------------------------------------------------------------- LoadFiles

; Inline: disk ID, file list. Loads every listed file on the side (in disk order). A = error, Y = files loaded.
DoLoadFiles:
        jsr FetchDirectPtr      ; disk ID
        lda $00
        sta $07
        lda $01
        sta $08
        jsr FetchDirectPtr      ; file list
        lda $00
        sta $02
        lda $01
        sta $03
        lda $07
        sta $00
        lda $08
        sta $01
        lda IRQ_SEL
        pha
        lda #$40
        sta IRQ_SEL
        lda #DISK_RETRIES
        sta $07
@try:   jsr LoadPass
        beq @done
        dec $07
        bne @try
@done:  tax
        pla
        sta IRQ_SEL
        ldy $0E
        txa
        rts

LoadPass:
        lda #$00
        sta $0E
        jsr DoCheckDiskHeader
        bne @stop
        jsr DoGetNumFiles
        bne @stop
@file:  lda $06
        beq @stop
        jsr HeaderMatch
        bne @stop
        jsr DoFileData
        bne @stop
        dec $06
        jmp @file
@stop:  pha
        jsr DriveStop
        pla
        rts

; ---------------------------------------------------------------- writing

; A = position ($FF: after the last file); inline: disk ID, file header. A = error.
DoWriteFile:
        sta $0C
        jsr FetchDirectPtr      ; disk ID
        lda $00
        sta $0A
        lda $01
        sta $0B
        jsr FetchDirectPtr      ; file header
        lda $00
        sta $02
        lda $01
        sta $03
        lda $0A
        sta $00
        lda $0B
        sta $01
        lda IRQ_SEL
        pha
        lda #$40
        sta IRQ_SEL
        lda $0C                 ; the position stays on the stack for the second attempt
        pha
        lda #DISK_RETRIES
        sta $07
@try:   pla
        pha
        sta $0E
        jsr WritePass
        beq @done
        dec $07
        bne @try
@done:  tax
        pla
        pla
        sta IRQ_SEL
        txa
        rts

; $0E = position ($FF: append). A = error.
WritePass:
        lda $0E
        cmp #$FF
        bne @write
        jsr DoCheckDiskHeader   ; appending: the file count first
        bne @stop
        jsr DoGetNumFiles
        bne @stop
        lda $06
        sta $0E
        jsr DriveStop
@write: jsr DoCheckDiskHeader
        bne @stop
        ldx $0E
        inx
        txa
        jsr DoSetNumFiles
        bne @stop
        lda $0E
        sta $06
        jsr DoSkipFiles
        bne @stop
        jsr WriteFileBlocks
        bne @stop
        jsr DriveStop
        jsr VerifyPass
        beq @stop
        jsr DoCheckDiskHeader   ; the new file did not read back: hide it again
        bne @failed
        lda $0E
        jsr DoSetNumFiles
@failed:
        lda #$26
@stop:  pha
        jsr DriveStop
        pla
        rts

; Writes the header at ($02) as file number $0E: block 3, then block 4 from RAM or VRAM. A = error.
WriteFileBlocks:
        jsr WriteProtectCheck
        bcc @go
        rts
@go:
        lda #$03
        jsr BlockWriteStart
        lda $0E
        jsr DiskByte
        ldy #$00
@head:  lda ($02),y
        jsr DiskByte
        iny
        cpy #14
        bne @head
        jsr BlockWriteEnd
        bcs @ret
        ldy #$0B
        lda ($02),y
        sta $0A
        iny
        lda ($02),y
        sta $0B
        iny
        iny
        lda ($02),y
        sta $04
        iny
        lda ($02),y
        sta $05
        iny
        lda ($02),y
        sta $08
        lda #$04
        jsr BlockWriteStart
        lda $08
        beq @ram
        lda ZP_MASK              ; rendering off while VRAM is read (observed)
        and #$E7
        sta PPUMASK
        lda PPUSTATUS
        lda $05
        sta PPUADDR
        lda $04
        sta PPUADDR
        lda PPUDATA             ; the first read only fills the PPU's buffer
@vram:  lda $0A
        ora $0B
        beq @end
        lda PPUDATA
        jsr DiskByte
        jsr CountDown
        jmp @vram
@ram:   ldy #$00
@rl:    lda $0A
        ora $0B
        beq @end
        lda ($04),y
        jsr DiskByte
        iny
        bne @rc
        inc $05
@rc:    jsr CountDown
        jmp @rl
@end:   jsr BlockWriteEnd
        bcs @ret
        lda #$00
@ret:   ora #$00
        rts

; Reads the disk up to and through file $0E, checking every CRC. A = 0 when it all reads back.
VerifyPass:
        jsr DoCheckDiskHeader
        bne @ret
        jsr DoGetNumFiles
        bne @ret
        lda $0E
        sta $06
        jsr DoSkipFiles
        bne @ret
        jsr ReadFileHeader
        bne @ret
        jsr SkipFileData
@ret:   pha
        jsr DriveStop
        pla
        rts

; ---------------------------------------------------------------- file count

; X = 0: CheckFileCount (count = A), X = 1: AdjustFileCount (count = count - A). Inline: disk ID. A = error,
; $31 when A is more than the files on the disk.
DoFileCount:
        sta $0E
        stx $09
        jsr FetchDirectPtr
        lda IRQ_SEL
        pha
        lda #$40
        sta IRQ_SEL
        jsr DoCheckDiskHeader
        bne @stop
        jsr DoGetNumFiles
        bne @stop
        jsr DriveStop
        lda $06
        cmp $0E
        bcc @toomany
        lda $09
        beq @set
        lda $06
        sec
        sbc $0E
        sta $0E
@set:   lda $0E
        jsr SetCountPass
        jmp @stop
@toomany:
        lda #$31
@stop:  tax
        jsr DriveStop
        pla
        sta IRQ_SEL
        txa
        rts

; A = file count; inline: disk ID. A = error.
DoSetFileCount:
        sta $0C
        jsr FetchDirectPtr
        lda IRQ_SEL
        pha
        lda #$40
        sta IRQ_SEL
        lda $0C
        jsr SetCountPass
        tax
        pla
        sta IRQ_SEL
        txa
        rts

; Block 1 then a new block 2 with A files. A = error.
SetCountPass:
        sta $0E
        jsr DoCheckDiskHeader
        bne @stop
        lda $0E
        jsr DoSetNumFiles
@stop:  pha
        jsr DriveStop
        pla
        rts

; ---------------------------------------------------------------- GetDiskInfo

; Inline: buffer. Fills it with the disk ID (10 bytes), the file count, ID and name of each file (9 bytes each) and
; the size of the files (high byte first). A = error.
DoGetDiskInfo:
        jsr FetchDirectPtr
        lda $00
        sta $02
        lda $01
        sta $03
        lda IRQ_SEL
        pha
        lda #$40
        sta IRQ_SEL
        jsr InfoPass
        tax
        jsr DriveStop
        pla
        sta IRQ_SEL
        txa
        rts

InfoPass:
        lda #$00
        sta $04
        sta $05
        jsr DriveStart
        bcc @started
        rts
@started:
        lda #$01
        jsr BlockStart
        bcc @block
        rts
@block: ldy #$00
@hvc:   jsr DiskByte
        cmp HvcText,y
        beq @same
        lda #$21
        rts
@same:
        iny
        cpy #14
        bne @hvc
        ldy #$00
@id:    jsr DiskByte
        sta ($02),y
        iny
        cpy #10
        bne @id
        jsr DiskByte
        sta $0C
        ldy #30
@rest:  jsr DiskByte
        dey
        bne @rest
        jsr BlockEnd
        bcs @ret
        jsr DoGetNumFiles
        bne @ret
        ldy #10
        lda $06
        jsr InfoPut
@file:  lda $06
        beq @total
        lda #$03
        jsr BlockStart
        bcs @ret
        jsr DiskByte            ; file number
        ldx #$09                ; ID and name
@name:  stx $0D
        jsr DiskByte
        jsr InfoPut
        ldx $0D
        dex
        bne @name
        jsr DiskByte            ; address
        jsr DiskByte
        jsr DiskByte
        sta $0A
        jsr DiskByte
        sta $0B
        jsr DiskByte            ; type
        jsr BlockEnd
        bcs @ret
        clc                     ; the size counts each file's data plus 261 bytes of headers and gaps (observed)
        lda $04
        adc $0A
        sta $04
        lda $05
        adc $0B
        sta $05
        clc
        lda $04
        adc #$05
        sta $04
        lda $05
        adc #$01
        sta $05
        sty $0D
        jsr SkipFileData
        bne @ret
        ldy $0D
        dec $06
        jmp @file
@total: lda $05
        jsr InfoPut
        lda $04
        jsr InfoPut
        lda #$00
@ret:   ora #$00
        rts

; Stores A at ($02),Y and moves on.
InfoPut:
        sta ($02),y
        iny
        bne @ok
        inc $03
@ok:    rts
