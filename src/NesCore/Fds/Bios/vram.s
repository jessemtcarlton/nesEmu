; BeamRacer FDS BIOS - PPU and VRAM helpers
; Part of BeamRacer, MIT License (see LICENSE). Written from public documentation only: docs/cleanroom/FDSBIOS.md.

; Sets the PPUCTRL mirror's increment bit from C (set = +32) and writes PPUCTRL. Keeps the other registers.
SetIncrement:
        pha
        lda ZP_CTRL
        and #$FB
        bcc @one
        ora #$04
@one:   sta ZP_CTRL
        sta PPUCTRL
        pla
        rts

; After a structure block at ($00): a palette block leaves the address at $3F00, then $0000 (observed). Keeps Y.
AfterPalette:
        tya
        pha
        ldy #$00
        lda ($00),y
        cmp #$3F
        bne @np
        sta PPUADDR
        sty PPUADDR
        sty PPUADDR
        sty PPUADDR
@np:    pla
        tay
        rts

; ---------------------------------------------------------------- VRAMStructWrite

; Inline: a structure of blocks [address high, address low, IFLLLLLL, data...] (I: +32, F: one byte repeated,
; L: length, 0 = 64), $4C addr = call a sub-structure, $60 = return from it, a byte with bit 7 set = end.
DoVRAMStructWrite:
        jsr FetchDirectPtr
@block: ldx PPUSTATUS           ; the address latch reset for every entry, call and return included; X keeps the
        ldy #$00                ; status, as the original leaves it after the end mark (observed)
        lda ($00),y
        cmp #$60
        beq @return
        cmp #$4C
        beq @call
        cmp #$80
        bcs @end
        sta PPUADDR
        iny
        lda ($00),y
        sta PPUADDR
        iny
        lda ($00),y
        asl a
        jsr SetIncrement
        lda ($00),y             ; X counts the bytes
        and #$3F
        tax
        bne @len
        ldx #$40
@len:   lda ($00),y
        iny
        and #$40
        bne @fill
@copy:  lda ($00),y
        sta PPUDATA
        iny
        dex
        bne @copy
        beq @next
@fill:  lda ($00),y
@fl:    sta PPUDATA
        dex
        bne @fl
        iny
@next:  jsr AfterPalette
        tya
        clc
        adc $00
        sta $00
        bcc @block
        inc $01
        jmp @block
@call:  clc                     ; push the address after the call, continue at its target. Sub-structures live on
        lda $00                 ; the stack, so their depth is limited (wiki); a return ($60) outside one, or an end
        adc #$03                ; mark inside one, leaves through the wrong stack bytes, as on the original
        pha
        lda $01
        adc #$00
        pha
        ldy #$01
        lda ($00),y
        pha
        iny
        lda ($00),y
        sta $01
        pla
        sta $00
        jmp @block
@return:
        pla
        sta $01
        pla
        sta $00
        jmp @block
@end:   and #$FF                ; as observed: A = the end mark (N set, C clear), Y = 0, X = the PPU status, whose
        clc                     ; low bits hold the last byte written
        rts

; ---------------------------------------------------------------- FetchDirectPtr

; For a routine called with a pointer after its JSR: $00/$01 = that pointer, and the routine's caller resumes after it.
DoFetchDirectPtr:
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
        clc
        lda $05
        adc #$02
        sta $0103,x
        lda $06
        adc #$00
        sta $0104,x
        rts

; ---------------------------------------------------------------- the VRAM buffer at $0300

; Writes the buffered strings [high, low, length, data...] from $0302 until a byte with bit 7 set, then empties the buffer.
DoWriteVRAMBuffer:
        clc
        jsr SetIncrement
        lda PPUSTATUS
        ldx #$00
@str:   lda VRAMBUF+2,x
        bmi @done
        sta PPUADDR
        lda VRAMBUF+3,x
        sta PPUADDR
        ldy VRAMBUF+4,x
        inx
        inx
        inx
@data:  lda VRAMBUF+2,x
        sta PPUDATA
        inx
        dey
        bne @data
        beq @str
@done:  lda #$FF
        sta VRAMBUF+2
        lda #$00
        sta VRAMBUF+1
        rts

; X = first read entry in page 3, Y = entries: each [high, low, byte] gets the byte at that VRAM address.
DoReadVRAMBuffer:
        lda PPUSTATUS
@entry: lda VRAMBUF,x
        sta PPUADDR
        lda VRAMBUF+1,x
        sta PPUADDR
        lda PPUDATA
        lda PPUDATA
        sta VRAMBUF+2,x
        inx
        inx
        inx
        dey
        bne @entry
        rts

; Adds the string at ($00) (length $04) for VRAM address $03/$02 (high, low) to the buffer. A = $FF, and the
; address moves down a row (+32, as observed), or A = 1 if it doesn't fit.
BufferString:
        ldx VRAMBUF+1
        txa
        pha                     ; where the string starts
        lda $03
        jsr BufferPut
        bcs @full
        lda $02
        jsr BufferPut
        bcs @full
        lda $04
        jsr BufferPut
        bcs @full
        ldy #$00
@copy:  cpy $04
        beq @end
        lda ($00),y
        jsr BufferPut
        bcs @full
        iny
        bne @copy
@end:   lda #$FF
        jsr BufferPut
        bcs @full
        dex
        stx VRAMBUF+1
        pla
        clc
        lda $02
        adc #$20
        sta $02
        bcc @row
        inc $03
@row:   dey
        lda #$FF
        rts
@full:  pla                     ; the bytes up to the limit stay; an end mark where the string began (observed)
        tax
        lda #$FF
        sta VRAMBUF+2,x
        dey
        lda #$01
        rts

; Puts A at buffer index X and moves on; C set (nothing written) when X has reached the limit in $0300.
BufferPut:
        cpx VRAMBUF
        bcs @over
        sta VRAMBUF+2,x
        inx
@over:  rts

; A = address high, X = low; inline: a block whose first byte is height (high nibble) and width (low nibble) in tiles,
; then the tiles row by row. One buffered string per row. A = $FF, or 1 if a row doesn't fit.
DoPrepareVRAMStrings:
        sta $03
        stx $02
        jsr FetchDirectPtr
        ldy #$00
        lda ($00),y
        and #$0F
        sta $04                 ; width
        lda ($00),y
        lsr a
        lsr a
        lsr a
        lsr a
        sta $05                 ; rows left
        inc $00
        bne @row
        inc $01
@row:   lda $05
        beq @ok
        jsr BufferString
        cmp #$01
        beq @ret
        clc                     ; next row: the data moves on (BufferString has moved the address)
        lda $00
        adc $04
        sta $00
        bcc @dec
        inc $01
@dec:   dec $05
        jmp @row
@ok:    lda #$FF
@ret:   rts

; X = the first read entry, Y = an entry number from 1, $00/$01 = a VRAM address (high, low). Looks at that one
; entry (observed): when it holds the address, C clear, A = its byte, X = the byte's index and Y = the entry's; else the
; address goes into it for ReadVRAMBuffer, C set, Y = the entry + 1.
DoGetVRAMBufferByte:
@seek:  dey
        beq @here
        inx
        inx
        inx
        jmp @seek
@here:  txa
        tay
        lda VRAMBUF,x
        cmp $00
        bne @new
        inx
        lda VRAMBUF,x
        cmp $01
        bne @new
        inx
        clc
        lda VRAMBUF,x
        rts
@new:   lda $00                 ; X stays where the comparison failed (observed)
        sta VRAMBUF,y
        iny
        lda $01
        sta VRAMBUF,y
        sec
        rts

; ---------------------------------------------------------------- coordinates

; $02 = Y, $03 = X (pixels) -> $00/$01 = address in the nametable at $2000 (high, low).
DoPixel2NamConv:
        lda $02
        lsr a
        lsr a
        lsr a
        pha
        lsr a
        lsr a
        lsr a
        ora #$20
        sta $00
        pla
        asl a
        asl a
        asl a
        asl a
        asl a
        sta $01
        lda $03
        lsr a
        lsr a
        lsr a
        ora $01
        sta $01
        rts

; $00/$01 = nametable address (high, low) -> $02 = Y, $03 = X (pixels).
DoNam2PixelConv:
        lda $01
        asl a
        asl a
        asl a
        sta $03
        lda $01
        and #$E0
        lsr a
        lsr a
        sta $02
        lda $00
        and #$03
        lsr a
        ror a
        ror a
        ora $02
        sta $02
        rts

; ---------------------------------------------------------------- fills

; A = VRAM address high. Below $20: X fills 16 * Y tiles of pattern data. From $20: X fills that nametable and Y its
; attribute table.
DoVRAMFill:
        sta $00
        stx $01
        sty $02
        lda PPUSTATUS
        clc
        jsr SetIncrement
        lda $00
        sta PPUADDR
        lda #$00
        sta PPUADDR
        ldx #$04               ; a nametable: four pages of X, then the attributes again with Y (observed)
        lda $00
        cmp #$20
        bcs @fill
        ldx $02                ; pattern data: Y pages
@fill:  lda $01
        ldy #$00
@pb:    sta PPUDATA
        iny
        bne @pb
        dex
        bne @pb
        lda $00
        cmp #$20
        bcc @done
        adc #$02               ; C set: A + 3
        sta PPUADDR
        lda #$C0
        sta PPUADDR
        ldy #$40
        lda $02
@at:    sta PPUDATA
        dey
        bne @at
        lda #$C0                ; as observed: A = $C0 after a nametable, else A as given; X and Y kept, flags by X
        clc
@done:  ldy $02
        ldx $01
        rts

; A = value, X = first page, Y = last page: fills the pages.
DoMemFill:
        stx $01
        ldx #$00
        stx $00
        pha
        tya
        tax                     ; X = last page
        pla
        ldy #$00
@page:  sta ($00),y
        iny
        bne @page
        cpx $01
        beq @done
        inc $01
        bne @page
@done:  rts

; ---------------------------------------------------------------- LoadTileset

; A = AAAAMMDF (A: tile within the row, MM: plane layout, D: 1 = read from VRAM, F: fill bit), Y = VRAM address high,
; X = tiles; inline: RAM address. MM 0: two planes (16 bytes per tile); 1: data in plane 0, plane 1 = fill;
; 2: data in plane 1, plane 0 = fill; 3: plane 0 = data XOR fill, plane 1 = data. One-plane layouts use 8 bytes per tile.
DoLoadTileset:
        sta $02                 ; flags
        stx $03                 ; tiles
        sty $04                 ; address high
        jsr FetchDirectPtr
        lda PPUSTATUS
        clc
        jsr SetIncrement
        lda $04
        sta PPUADDR
        lda $02
        and #$F0
        sta PPUADDR
        lda $02
        and #$02
        beq @write
        lda PPUDATA             ; reading: fill the PPU's buffer first
@write: lda $02
        and #$0C
        bne @single
        ldy #$00                ; two planes
@two:   lda $02
        and #$02
        bne @r2
        lda ($00),y
        sta PPUDATA
        jmp @n2
@r2:    lda PPUDATA
        sta ($00),y
@n2:    iny
        cpy #$10
        bne @two
        lda #$10
        jmp @advance
@single:
        jsr OnePlaneTile
        lda #$08
@advance:
        ldy #$00
        clc
        adc $00
        sta $00
        lda $01
        adc #$00
        sta $01
        ldx $03                 ; X = 0 tiles means 256 (observed: A = the address high, X = Y = 0 at the end)
        dex
        stx $03
        bne @write
        rts

; One tile in a one-plane layout (flags in $02, data at ($00)).
OnePlaneTile:
        lda $02
        and #$01
        beq @nofill
        lda #$FF
@nofill:
        sta $04                 ; the fill byte
        lda #$00
        jsr OnePlane
        lda #$01
        ; fall through

; A = plane 0 or 1 of the tile: write (or read) its 8 bytes.
OnePlane:
        sta $05
        lda $02
        and #$0C
        cmp #$04
        beq @m1
        cmp #$08
        beq @m2
        lda $05                 ; mode 3: plane 0 = data XOR fill, plane 1 = data
        beq @xor
        lda #$00
        beq @data
@xor:   lda $04
@data:  sta $06
        ldy #$00
@d:     lda $02
        and #$02
        beq @dw
        lda $05
        bne @rd                ; reading plane 1
        lda $02
        and #$0C
        cmp #$0C
        beq @dw                ; layout 3, plane 0: written even when reading (observed)
@rd:    lda PPUDATA
        sta ($00),y
        jmp @dn
@dw:    lda ($00),y
        eor $06
        sta PPUDATA
@dn:    iny
        cpy #$08
        bne @d
        rts
@m1:    lda $05                 ; mode 1: data in plane 0
        beq @plain
        bne @fillp
@m2:    lda $05                 ; mode 2: data in plane 1
        bne @plain
@fillp: ldy #$08
@f:     lda $02
        and #$02
        bne @fread
        lda $04
        sta PPUDATA
        dey
        bne @f
        rts
@fread: lda PPUDATA
        dey
        bne @f
        rts
@plain: lda #$00
        sta $06
        ldy #$00
        jmp @d

; ---------------------------------------------------------------- UploadObject

; $00/$01 = object: [0] draw flag ($00 draw, $01-$7F leave, $80-$FF hide), [1] Y, [2] Y fraction, [3] X, [4] X fraction,
; [5] frame, [6/7] tiles (high, low: below $100 the first tile number, else the address of the tile list), [8] flips
; (bit 4 horizontal, bit 0 vertical), [9] palette, [10] height/width in tiles (nibbles), [11] OAM offset.
; Tiles run column by column; a flip reverses the order of the tiles, the sprites stay in place (observed). Hiding
; draws the object with every sprite at Y = $F4 (observed).
DoUploadObject:
        ldy #$00
        lda ($00),y
        sta $0C                 ; bit 7: hide
        beq @draw
        bmi @draw
        iny                     ; left alone: X = the object's Y, Y = 0, A = the flag (observed)
        lda ($00),y
        tax
        dey
        lda ($00),y
        rts
@draw:  ldy #$0A
        lda ($00),y
        and #$0F
        sta $02                 ; width
        lda ($00),y
        lsr a
        lsr a
        lsr a
        lsr a
        sta $03                 ; height
        ; first tile index = frame * width * height
        lda #$00
        ldx $03
@wh:    clc
        adc $02
        dex
        bne @wh
        sta $04                 ; tiles per frame
        ldy #$05
        lda ($00),y
        tax
        lda #$00
        cpx #$00
        beq @f0
@fr:    clc
        adc $04
        dex
        bne @fr
@f0:    sta $05                 ; tile index of this frame's first tile
        ldy #$09
        lda ($00),y
        and #$03
        sta $06
        ldy #$08
        lda ($00),y
        and #$10
        beq @nh
        lda #$40
@nh:    ora $06
        sta $06
        lda ($00),y
        and #$01
        beq @nv
        lda #$80
        ora $06
        sta $06
@nv:    ldy #$0B
        lda ($00),y
        tax                     ; OAM offset
        lda #$00
        sta $07                 ; column
@col:   lda #$00
        sta $08                 ; row
@row:   jsr ObjectTile
        inx
        inx
        inx
        inx
        inc $08
        lda $08
        cmp $03
        bne @row
        inc $07
        lda $07
        cmp $02
        bne @col
        ldx #$00                ; X = 0 at the end (observed; games keep using it)
        rts

; One sprite at OAM offset X for column $07, row $08 (the frame's first tile index in $05).
ObjectTile:
        lda $07                 ; the tile's column, reversed by a horizontal flip
        bit $06
        bvc @c
        eor #$FF
        clc
        adc $02
@c:     tay
        lda $05
@cm:    cpy #$00
        beq @cd
        clc
        adc $03
        dey
        jmp @cm
@cd:    sta $0B
        lda $08                 ; the tile's row, reversed by a vertical flip
        bit $06
        bpl @r
        eor #$FF
        clc
        adc $03
@r:     clc
        adc $0B
        sta $0B                 ; tile index
        ldy #$06
        lda ($00),y
        bne @list
        iny
        lda ($00),y
        clc
        adc $0B
        jmp @tile
@list:  sta $0A
        iny
        lda ($00),y
        sta $09
        ldy $0B
        lda ($09),y
@tile:  sta $0201,x
        lda $06
        sta $0202,x
        lda $08
        asl a
        asl a
        asl a
        ldy #$01
        clc
        adc ($00),y
        bit $0C
        bpl @y
        lda #$F4
@y:     sta $0200,x
        lda $07
        asl a
        asl a
        asl a
        ldy #$03
        clc
        adc ($00),y
        sta $0203,x
        rts
