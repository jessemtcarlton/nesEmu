; BeamRacer FDS BIOS
; Part of BeamRacer, MIT License (see LICENSE).
;
; A replacement for the Famicom Disk System's 8 KB BIOS ($E000-$FFFF), written from public documentation only (see
; docs/cleanroom/FDSBIOS.md for the sources and the method). It boots a disk, dispatches NMI and IRQ through the
; documented controls at $0100-$0103, and offers the documented calls at their documented addresses (entries.s).
; Build: NesTest fdsbiostest build (writes src/NesCore/Resources/fdsbios.bin); fdsbiostest checks the two agree.

        .include "defs.s"

        .org $E000
        .byte $00              ; Super Lode Runner (I and II) and Mahjong Kazoku checksum their program with a loop that
                                ; reads one byte too many, this one: their checksum holds only with $00 here (found by
                                ; summing the games' own memory at the check)
        .include "font.s"
MaskSet:                        ; the tail of EnPFObj, EnObj and EnPF (entries.s)
        ora ZP_MASK
        sta ZP_MASK
        sta PPUMASK
        rts
        .include "entries.s"
        .include "misc.s"
        .include "boot.s"
        .include "disk.s"
        .include "vram.s"

        .org $FFFA
        .word Nmi, Reset, Irq
