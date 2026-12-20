; BeamRacer FDS BIOS - names for the hardware and the documented RAM
; Part of BeamRacer, MIT License (see LICENSE). Written from public documentation only: docs/cleanroom/FDSBIOS.md.

PPUCTRL   = $2000
PPUMASK   = $2001
PPUSTATUS = $2002
OAMADDR   = $2003
PPUSCROLL = $2005
PPUADDR   = $2006
PPUDATA   = $2007
OAMDMA    = $4014
SNDCHN    = $4015
JOY1      = $4016
JOY2      = $4017            ; read: pad 2; write: APU frame counter

TIMERLO   = $4020            ; timer reload, low
TIMERHI   = $4021            ; timer reload, high
TIMERCTL  = $4022            ; bit 0 repeat, bit 1 enable
MASTERIO  = $4023            ; bit 0 disk registers, bit 1 sound registers, bit 7 refresh watchdog
WDATA     = $4024            ; byte to write
FDSCTRL   = $4025            ; drive control
EXTOUT    = $4026
DSTATUS   = $4030            ; bit 4 CRC error, bit 6 end of head
RDATA     = $4031            ; byte read
DRIVE     = $4032            ; bit 0 no disk, bit 1 not ready, bit 2 write protected
EXTIN     = $4033            ; bit 7 drive power good

; FDSCTRL bits
CTL_SCAN  = $01              ; 1 = transfer, 0 = reset the transfer
CTL_STOP  = $02              ; 1 = motor stopped
CTL_READ  = $04              ; 1 = read, 0 = write
CTL_MIRR  = $08              ; nametable arrangement (kept from the $FA mirror)
CTL_CRC   = $10              ; transfer the CRC
CTL_ONE   = $20              ; always set
CTL_GO    = $40              ; start-mark detection / CRC running
CTL_IRQ   = $80              ; IRQ on every byte

; zero page shared with games (documented)
ZP_PADX   = $F1              ; $F1-$F4 newly pressed (ReadDownExpPads)
ZP_PAD1   = $F5
ZP_PAD2   = $F6
ZP_PAD1D  = $F7
ZP_PAD2D  = $F8
ZP_EXT    = $F9              ; mirror of $4026
ZP_DRIVE  = $FA              ; mirror of $4025
ZP_JOY    = $FB              ; mirror of $4016 (latch bits)
ZP_SCRY   = $FC              ; PPUSCROLL Y
ZP_SCRX   = $FD              ; PPUSCROLL X
ZP_MASK   = $FE              ; mirror of PPUMASK
ZP_CTRL   = $FF              ; mirror of PPUCTRL

; interrupt and reset controls at the bottom of the stack page (documented)
NMI_SEL   = $0100            ; bits 7-6: 00 VINTWait, 01/10/11 game NMI vector 1/2/3
IRQ_SEL   = $0101            ; bits 7-6: 00 skip bytes, 01 disk byte, 10 acknowledge, 11 game IRQ vector
RST_FLAG  = $0102            ; $35 once the game has been loaded
RST_TYPE  = $0103            ; $AC first start, $53 after a reset

VRAMBUF   = $0300            ; $0300 limit, $0301 end, $0302... buffered VRAM strings

; the game's vectors in PRG RAM
GAME_NMI1 = $DFF6
GAME_NMI2 = $DFF8
GAME_NMI3 = $DFFA
GAME_RST  = $DFFC
GAME_IRQ  = $DFFE
