# Built-in Game Boy boot programs provenance

`src/GbCore/Boot/dmg.s` (256 bytes, Game Boy) and `src/GbCore/Boot/cgb.s` (2304 bytes, Game Boy Color) are BeamRacer's own
boot programs, MIT licensed like the rest of BeamRacer. `NesTest gbboot build` assembles them with the small SM83 assembler in
`tools/NesTest/AsmSm83.cs` into `src/GbCore/GbBootRoms.Data.cs`; `NesTest gbboot` checks that the committed bytes are exactly
what the sources assemble to, then runs each program and compares the machine at the hand-over with the state GbCore sets up
when a game starts without a boot program (`GameBoy.SetPostBootState`).

## What they do

Each shows a short intro of its own (a horizontal beam line, the word BEAMRACER sliding in from the right in an original 8x8
font, a one- or two-note chime), then sets every register the documents list to its post-boot value and jumps to $0100 by
writing $FF50, as the console's own program does. The hand-over takes about 2.3 s (DMG) and 2.2 s (CGB).

Not done, on purpose:

- **No Nintendo logo.** The logo is Nintendo's artwork and trademark; it is not copied, drawn or shown. The cartridge's logo
  bytes ($0104-$0133) are never read.
- **No logo check and no header-checksum lock-up.** The console's program refuses cartridges whose logo differs; that check is a
  trademark-licensing device, not something a game relies on, and performing it would need the logo bytes in the program.
  Every cartridge starts. (Flag H and C after boot still follow the header checksum, as the documents give.)
- **No title-checksum palette table.** For an original Game Boy game on the Color, the console picks a palette by a table of
  title checksums. That table's only published source is the boot ROM itself (Pan Docs points to a disassembly and to an
  emulator's reimplementation), so it is not used: every such game gets palette ID 0 (`GbCompatPalettes.cs`, colours read off
  dmg-acid2's CGB reference picture), the same as GbCore's start without a boot program. Register B still holds the title
  checksum for Nintendo-licensed games and HL depends on it ($991A for checksums $43 and $58), as Pan Docs lists.

## The state at the hand-over

From Pan Docs "Power Up Sequence" (CPU registers per model and per CGB/DMG game, hardware registers, the "Monochrome
compatibility" mode, KEY0 and OPRI), Pan Docs "CGB Registers" and "Palettes", TCAGBD (DIV at the hand-over per model, LY and
the LCD position); the Mooneye Test Suite's `boot_regs`, `boot_hwio` and `boot_div` tests are run with the built-in programs
(`NesTest gbtest --boot builtin`).

What the programs match exactly (checked by `NesTest gbboot`): all CPU registers and flags, DIV's internal counter (DMG $ABC8,
CGB game $1E98, DMG game on CGB $2674), every I/O register, LY and the LCD mode, the sound frame sequencer's step, KEY0 / OPRI
and the compatibility switch, the BG and OBJ palette RAM.

What differs, and why a game cannot tell:

- VRAM holds the intro's tiles and its map row (the console's own program leaves its logo there in the same way; GbCore's
  direct start leaves the header's logo in tiles 1-24 and the ® mark in tile 0x19, as test programs such as Mealybug
  Tearoom expect). Games load their own graphics before turning the screen on.
- The LCD's position at the hand-over is 2 dots away from GbCore's model (70170 or 70166 dots into the frame against 70168).
  A program can only switch the LCD on at positions 2 mod 4, so 70168 cannot be reached; LY, STAT's mode and the next
  interrupt are the same. The PPU's pixel pipeline (and its place in the register history) still holds the last visible line's leftovers and the LYC flag is already
  up to date (both are recomputed on the next dot anyway).
- Sound: the chime leaves channel 1 on at volume 0 (as the console's own chime does) and the channels' internal timers where the
  notes left them; the next trigger reloads them.

## Timing

A tail at the end of each program switches the LCD off and on, writes DIV and hands over at fixed M-cycle distances from each
other (`D1`, `D2` in the sources), so DIV, LY and the frame sequencer are exactly where the documents put them. The distances
and the number of frames the intro holds (`HOLD`) were set by `NesTest gbboot tune`, which runs the program in GbCore and
adjusts them until the measured state matches.

## Not read

No boot ROM was disassembled, dumped or printed, and no disassembly or reimplementation of one (on the web or in an emulator)
was opened. No emulator source code was read. The original boot ROMs are not in the repository; `NesTest gbboot --original
<dmg.bin> <cgb.bin>` compares them black-box (only the machine state at $0100) when the user has their own copies; none were
available on the test machine when this was written.

## Settings

Emulation > Game Boy (desktop) and Settings > Game Boy (Android): start games directly (default, as before), start them with
BeamRacer's own intro, or choose the console's original boot ROM file per model (which then runs instead for that model).
