# GbCore provenance

`src/GbCore` (the Game Boy / Game Boy Color core) was written from public hardware documentation and test-ROM sources only. No
emulator source code was read (SameBoy, Gambatte, mGBA, BGB, the Mooneye-GB emulator crates, Mesen, binjgb or any other), and
pages that quote emulator code were skipped.

Documents used:

- **Pan Docs** (gbdev.io/pandocs, the markdown sources): memory map, hardware register list, CPU registers and flags,
  instruction set, interrupts and interrupt sources, HALT, timer and divider registers with "Timer obscure behaviour", serial
  transfer, joypad, LCDC, STAT, rendering, pixel FIFO, scrolling, window, tile data and maps, OAM, OAM DMA, VRAM DMA, palettes,
  CGB registers, OAM corruption bug, audio overview, audio registers, audio details, the cartridge header, MBCs (no MBC, MBC1,
  MBC2, MBC3, MBC5), power-up sequence, reducing power consumption (STOP).
- **Game Boy: Complete Technical Reference** (Gekkio, gbctr.pdf): SM83 instruction timing per M-cycle, interrupt dispatch,
  OAM DMA timing and bus conflicts, MBC behaviour.
- **The Cycle-Accurate Game Boy Docs** (AntonioND, TCAGBD.pdf): STAT/LY/LYC timing tables per model, timer edge cases, initial
  divider values, speed switch, LCD on/off.
- **gb-opcodes** (gbdev.io/gb-opcodes, Opcodes.json): opcode table, lengths and cycle counts.
- **Test ROM sources and READMEs** (test code, not emulators): Mooneye Test Suite (`.s` sources and their descriptions),
  blargg's test READMEs, dmg-acid2 / cgb-acid2 and Mealybug Tearoom READMEs. Timing constants that the documents leave open
  (for example the wave channel's start delay) were set from test results.

Not used: the CGB boot ROM's title-checksum palette table (Pan Docs points to a boot ROM disassembly and to an emulator's boot
ROM reimplementation; the third suggested source, TCRF, could not be read). DMG games on a CGB therefore all get palette ID 0,
whose colours were read off dmg-acid2's CGB reference picture (`GbCompatPalettes.cs`).

Added on 2026-12-28 (branch gb-fixes), for the mode 3 register-write timing and the post-boot VRAM:

- **Mealybug Tearoom Tests** at commit `70e88fb`: the `.asm` sources of the PPU tests, the README and Matt Currie's
  "The Comprehensive Game Boy PPU Documentation" (his notes from his tests: SCY read in all three fetch steps on DMG and CGB
  up to revision C, CGB writes taking effect later). The expected pictures were used as black-box results: each delay in
  `GbPpu.History.cs` and the ® tile in `GameBoy.Boot.cs` (`UnpackLogo`) was set from which pixels of a picture change.
- **Kevin Horton, "Nitty Gritty Gameboy Cycle Timing"** (v0.01): the fetch pattern and the LCD clock, as background.
- **Pan Docs** "Power Up Sequence" (the logo is unpacked into VRAM), "The Cartridge Header" (the logo's encoding) and
  "Pixel FIFO" (the object fetch pauses the background fetcher).
- **Mooneye `hblank_ly_scx_timing-GS.s`**: the M-cycle steps of the HBlank interrupt for each SCX (sets the interrupt 3 dots
  before mode 0).
- Errata: [the VRAM the boot ROMs leave, and SCY in the tile data fetch](../site/errata.md).

Added on 2026-12-31 (the pixel fetcher and FIFO rework), for the dot each mode 3 write takes effect:

- **Pan Docs** "Pixel FIFO" (the fetcher's steps, the object penalty, "Object Fetch Canceling", the upper object address
  read after the object fetch), "Window" ("Window rendering criteria": the counter equal to WX, WX 0 and the fine scroll)
  and "Rendering" (mode 3 lengths).
- **Mealybug Tearoom Tests** at `70e88fb` again: the `.asm` sources (which write lands on which dot), the PPU notes'
  sections on WIN_EN (the window switched off ends after the current tile; set again, the next row) and TILE_SEL, and the
  expected pictures as black-box results. Each new delay and step (`GbPpu.History.cs`, `GbPpu.Render.cs`) was set from which
  pixels of a picture change, with the other tests held where they were.
- **Kevin Horton, "Nitty Gritty Gameboy Cycle Timing"**: the B01 / B01s fetch cycle and the window restarting the fetch.
- No emulator source and no page quoting one was read.
- Errata: [the Color's window enable and the WY condition](../site/errata.md).

The optional built-in boot programs (`src/GbCore/Boot`, `GbBootRoms`) have their own provenance note:
[GBBOOT.md](GBBOOT.md).
