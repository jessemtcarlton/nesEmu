# NesEmu — cycle-accurate NES emulator (C# / .NET 11)

Built "from the chips up": each chip is its own class, wired together by a master-clock-driven motherboard.

| Chip | File | Notes |
|---|---|---|
| Motherboard / bus | `src/NesCore/Nes.cs` | 21.47 MHz master clock; each CPU bus access = 1 cycle, PPU run 3 dots/cycle split around the access; OAM + DMC DMA unit |
| 2A03 CPU | `src/NesCore/Cpu.cs` | All 256 opcodes, every dummy read/write, Mesen-style interrupt polling, NMI hijack |
| 2C02 PPU | `src/NesCore/Ppu.cs` | Dot-accurate fetch pipeline, sprite evaluation incl. overflow bug, VBL races, open-bus decay |
| 2A03 APU | `src/NesCore/Apu.cs` | Pulse/triangle/noise/DMC, exact frame counter, non-linear mixer, filtered 44.1 kHz output |
| Mappers | `src/NesCore/Mappers/` | 0-5,7,9-11,15,16,19,21-26,28,33,34,41,46,48,58,61,64-66,68-73,75-80,82,85-89,92-97,113,118,119,140,152,154,159,180,184,185,189,191,192,194,200-207,210,212,213,225-233,235,240,242,243,246,250 (MMC5 incl. vertical split mode) |
| Frontend | `src/NesEmu/` | WinForms, waveOut audio, keyboard + XInput |

## Run
    dotnet build -c Release
    src\NesEmu\bin\Release\net11.0-windows\NesEmu.exe testroms\240pee\240pee.nes

Keys: arrows, X = A, Z = B, Enter = Start, Right Shift/Space = Select, P = pause, F6 = frame advance, Tab = fast-forward, Ctrl+R = reset.
**Debug menu:** Memory Viewer (CPU/PPU/OAM/palette/CHR/PRG, live, editable), Pattern Tables & Sprites, Nametable (background) viewer with scroll rectangle, CPU/PPU status with disassembly.

## Tests
`testroms/` is the public [nes-test-roms](https://github.com/christopherpow/nes-test-roms) collection (gitignored).

    dotnet run --project tools/NesTest -c Release -- nestest testroms/other/nestest.nes testroms/other/nestest.log
    dotnet run --project tools/NesTest -c Release -- mappertest     # fake-cartridge bank/mirroring checks for every added mapper
    dotnet run --project tools/NesTest -c Release -- blargg $(cat suite.txt)
    dotnet run --project tools/NesTest -c Release -- shot <rom> <frames> out.png

PAL: region is taken from the header (NES 2.0 byte 12 / iNES byte 9), a `(E)`/`(PAL)` file-name tag, or a tiny known-ROM table; env `NES_REGION=pal|ntsc` overrides in the test runner. PAL = 16 master clocks per CPU cycle, 5 per dot, 312 lines, PAL APU tables.

Status: nestest matches all 8991 lines (incl. cycle counts); 124/126 of the suite pass (the two failures, `6-MMC3_alt`
and `5.MMC3_rev_A`, test the old MMC3A IRQ revision; NES 2.0 submapper 4 selects that mode).

## Android
`src/NesAndroid` is an Android frontend (net11.0-android, API 24+; arm64, x64 and arm). It is not part of `NesEmu.slnx`; it needs the .NET Android workload, so build it with an SDK that has it:

    $env:DOTNET_ROOT="C:\Android\dotnet"; $env:DOTNET_MULTILEVEL_LOOKUP="0"
    & C:\Android\dotnet\dotnet.exe build src\NesAndroid -c Release "-p:AndroidSdkDirectory=C:\Android\sdk" "-p:JavaSdkDirectory=C:\Android\jdk"

The installable APK is `src/NesAndroid/bin/Release/net11.0-android/com.example.nesemu-Signed.apk` (`adb install` it). No ROMs are bundled: use the menu (top-right) > Open ROM; the last ROM is reloaded on launch and battery saves live in the app's private files dir.
Controls: on-screen D-pad (with diagonals), A, B, Select, Start (multi-touch); gamepads (D-pad/hat, left stick, A/B/X/Y, Start, Select) and keyboards (arrows/WASD, X = A, Z = B, Enter = Start, Shift/Space = Select). The touch overlay hides while a gamepad is used and returns on touch. Menu also has Reset, Pause/Resume and an FPS toggle.
