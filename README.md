# NesEmu — cycle-accurate NES emulator (C# / .NET 11)

Built "from the chips up": each chip is its own class, wired together by a master-clock-driven motherboard.

| Chip | File | Notes |
|---|---|---|
| Motherboard / bus | `src/NesCore/Nes.cs` | 21.47 MHz master clock; each CPU bus access = 1 cycle, PPU run 3 dots/cycle split around the access; OAM + DMC DMA unit |
| 2A03 CPU | `src/NesCore/Cpu.cs` | All 256 opcodes, every dummy read/write, Mesen-style interrupt polling, NMI hijack |
| 2C02 PPU | `src/NesCore/Ppu.cs` | Dot-accurate fetch pipeline, sprite evaluation incl. overflow bug, VBL races, open-bus decay |
| 2A03 APU | `src/NesCore/Apu.cs` | Pulse/triangle/noise/DMC, exact frame counter, non-linear mixer, filtered 44.1 kHz output |
| Mappers | `src/NesCore/Mappers/` | 0,1,2,3,4,7,9,10,11,28,34,66,71,206 |
| Frontend | `src/NesEmu/` | WinForms, waveOut audio, keyboard + XInput |

## Run
    dotnet build -c Release
    src\NesEmu\bin\Release\net11.0-windows\NesEmu.exe testroms\240pee\240pee.nes

Keys: arrows, X = A, Z = B, Enter = Start, Right Shift/Space = Select, P = pause, F6 = frame advance, Tab = fast-forward, Ctrl+R = reset.
**Debug menu:** Memory Viewer (CPU/PPU/OAM/palette/CHR/PRG, live, editable), Pattern Tables & Sprites, Nametable (background) viewer with scroll rectangle, CPU/PPU status with disassembly.

## Tests
`testroms/` is the public [nes-test-roms](https://github.com/christopherpow/nes-test-roms) collection (gitignored).

    dotnet run --project tools/NesTest -c Release -- nestest testroms/other/nestest.nes testroms/other/nestest.log
    dotnet run --project tools/NesTest -c Release -- blargg $(cat suite.txt)
    dotnet run --project tools/NesTest -c Release -- shot <rom> <frames> out.png

PAL: region is taken from the header (NES 2.0 byte 12 / iNES byte 9), a `(E)`/`(PAL)` file-name tag, or a tiny known-ROM table; env `NES_REGION=pal|ntsc` overrides in the test runner. PAL = 16 master clocks per CPU cycle, 5 per dot, 312 lines, PAL APU tables.

Status: nestest matches all 8991 lines (incl. cycle counts); 124/126 of the suite pass (the two failures, `6-MMC3_alt`
and `5.MMC3_rev_A`, test the old MMC3A IRQ revision; NES 2.0 submapper 4 selects that mode).
