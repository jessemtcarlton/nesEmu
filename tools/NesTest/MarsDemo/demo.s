; BeamRacer's 32X test program: a small cartridge written for the selftests (it is not a game). The 68000 side turns the
; adapter on, releases the SH-2s, waits for the boot programs' "M_OK" / "S_OK", gives the SH-2s the 32X VDP, clears the
; words and turns the Mega Drive picture on. The master SH-2 then draws a moving colour pattern in packed-pixel mode every
; frame, swaps the frame buffers in the vertical blank and counts frames in communication word 6 (A1512Ch / 2000402Ch).
; The 68000 code is hand-encoded as .word lines (each with its instruction); the SH-2 code is assembled.
; Assembled by `NesTest marsboot build` into src/NesEmu/MarsDemoRom.cs; the selftests and coretest run that image.

ROM_END   = 0x1FFF
SH_CART   = 0x02000000          ; the cartridge in the SH-2s' space (cached)

        .org 0
        .long 0x00FFFE00, 0x3F0         ; the 68000's stack and reset address before the adapter is on
        .fill 62, 0x3F0

        .org 0x100
        .ascii "SEGA 32X        "
        .ascii "(C)BEAMRACER    "
        .ascii "BEAMRACER 32X TEST                              "
        .ascii "BEAMRACER 32X TEST                              "
        .ascii "GM 00000000-00"
        .word 0                         ; checksum (this program does not check it)
        .ascii "J6              "
        .long 0, ROM_END, 0xFF0000, 0xFFFFFF
        .org 0x1F0
        .ascii "JUE             "

        ; the jump table the 32X's vector ROM points at (880200h + 6 x (n - 1)): reset to main, the rest to an RTE
        .org 0x200
        .word 0x4EF9
        .long 0x880410                  ; jmp main
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .word 0x4EF9
        .long 0x880380
        .org 0x380
        .word 0x4E73                    ; rte

        ; the 32X user header
        .org 0x3C0
        .ascii "MARS BEAMRACER  "
        .long 0                         ; version
        .long 0, 0, 0                   ; initial data: source, destination, size (none)
        .long SH_CART + master, SH_CART + slave
        .long SH_CART + master_vectors, SH_CART + slave_vectors

        ; 68000, from reset (at 3F0h, before the adapter is on)
        .org 0x3F0
        .word 0x4BF9, 0x00A1, 0x5100    ; lea $A15100,a5
        .word 0x1B7C, 0x0001, 0x0001    ; move.b #1,1(a5)         adapter on
        .word 0x4EF9, 0x0088, 0x0410    ; jmp $880410             (the cartridge, now at 880000h)
        .org 0x410
        .word 0x1B7C, 0x0003, 0x0001    ; main: move.b #3,1(a5)   release the SH-2s
        .word 0x0CAD, 0x4D5F, 0x4F4B, 0x0020 ; 416: cmp.l #"M_OK",$20(a5)
        .word 0x66F6                    ; bne.s 416
        .word 0x0CAD, 0x535F, 0x4F4B, 0x0024 ; 420: cmp.l #"S_OK",$24(a5)
        .word 0x66F6                    ; bne.s 420
        .word 0x1ABC, 0x0080            ; move.b #$80,(a5)        FM: the SH-2s get the 32X VDP
        .word 0x42AD, 0x0020            ; clr.l $20(a5)
        .word 0x42AD, 0x0024            ; clr.l $24(a5)
        .word 0x33FC, 0x8004, 0x00C0, 0x0004 ; move.w #$8004,$C00004
        .word 0x33FC, 0x8144, 0x00C0, 0x0004 ; move.w #$8144,$C00004   display on, mode 5
        .word 0x33FC, 0x8C81, 0x00C0, 0x0004 ; move.w #$8C81,$C00004   40 cells
        .word 0x60FE                    ; bra.s *

        ; the master SH-2: palette, then a pattern each frame
        .org 0x500
master:
        mov.l sys_a,r14
        mov.l vdp_a,r13
        mov #1,r0
        mov.w r0,@r13                   ; packed-pixel mode
        mov.l pal_a,r1
        mov #0,r2
        mov.w c256,r6
@pal:
        mov r2,r3
        shlr2 r3
        shlr r3                         ; v = i / 8
        mov #31,r0
        mov r2,r4
        and r0,r4
        shll2 r4
        shll2 r4
        shll r4                         ; (i & 31) << 5
        mov #31,r5
        sub r3,r5
        shll8 r5
        shll2 r5                        ; (31 - v) << 10
        or r3,r4
        or r5,r4
        mov.w r4,@r1
        add #2,r1
        dt r6
        bf/s @pal
        add #1,r2
        mov #0,r10                      ; the frame count
@frame:
        mov.w @(10,r13),r0              ; wait for the vertical blank
        cmp/pz r0
        bt @frame
        mov.l fb_a,r4                   ; the line table: line n at word 100h + 160 n
        mov.w c100,r2
        mov.w c224,r3
        mov.w c160,r5
@table:
        mov.w r2,@r4
        add #2,r4
        dt r3
        bf/s @table
        add r5,r2
        mov.l px_a,r4                   ; the pixels: byte (x + y + frame)
        mov #0,r6
        mov.w c224,r7
        mov.l k_bytes,r8
        mov.l k_ramp,r9
        mov.l k_step,r11
@line:
        mov r6,r0
        add r10,r0
        extu.b r0,r0
        mul.l r8,r0
        sts macl,r1
        add r9,r1
        mov #80,r3
@px:
        mov.l r1,@r4
        add #4,r4
        dt r3
        bf/s @px
        add r11,r1
        dt r7
        bf/s @line
        add #1,r6
        mov.w @(10,r13),r0              ; swap the buffers
        xor #1,r0
        mov.w r0,@(10,r13)
        add #1,r10
        mov r14,r1
        add #0x2C,r1
        mov.w r10,@r1                   ; the frame count in word 6
@vblank:
        mov.w @(10,r13),r0              ; until the vertical blank ends
        cmp/pz r0
        bf @vblank
        bra @frame
        nop

slave:
        bra slave
        nop

        .align 4
sys_a:   .long 0x20004000
vdp_a:   .long 0x20004100
pal_a:   .long 0x20004200
fb_a:    .long 0x24000000
px_a:    .long 0x24000200
k_bytes: .long 0x01010101
k_ramp:  .long 0x00010203
k_step:  .long 0x04040404
c256:    .word 256
c100:    .word 0x100
c224:    .word 224
c160:    .word 160

        .align 4
master_vectors:
        .long SH_CART + master, 0x06040000
slave_vectors:
        .long SH_CART + slave, 0x0603F000

        .assert * <= ROM_END, "the program is larger than the ROM"
        .org ROM_END
        .byte 0xFF
