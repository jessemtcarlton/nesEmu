using NesCore.Inspect.Cpu;
using NesCore.Systems;
using SnesCore;

static partial class CpuDebugTest
{
    /// <summary>A Super FX cartridge (LoROM, chipset 13h, 32 KB of game RAM) whose 65816 program gives the chip the ROM and RAM
    /// buses, starts it at 00:8100 and waits in work RAM; the chip's program reads a ROM table byte through the ROM buffer in a
    /// loop: IWT R14,#9000h / loop: GETB / INC R1 / a call / BRA loop; the call stores a byte in game RAM.</summary>
    internal static byte[] SuperFxRom()
    {
        var rom = new byte[0x10000];
        byte[] cpu =
        [
            0x78, // SEI
            0xA9, 0x18, 0x8D, 0x3A, 0x30, // LDA #18h / STA SCMR: RON and RAN, the chip has both buses
            0xA9, 0x00, 0x8D, 0x34, 0x30, // LDA #0 / STA PBR
            0xA9, 0x80, 0x8D, 0x00, 0x00, 0xA9, 0xFE, 0x8D, 0x01, 0x00, // BRA * in work RAM at 0000h
            0xA9, 0x00, 0x8D, 0x1E, 0x30, 0xA9, 0x81, 0x8D, 0x1F, 0x30, // R15 = 8100h: the high byte's write starts the chip
            0x4C, 0x00, 0x00, // JMP 0000h (the ROM is the chip's now)
        ];
        cpu.CopyTo(rom, 0);
        // IWT R14,#9000h / loop: GETB / INC R1 / LINK #4 / IWT R15,#sub / NOP (the slot) / BRA loop / NOP / sub: INC R2 / STB (R1) /
        // JMP R11 / NOP (STB writes R0's low byte to game RAM at 70:R1, for the write breakpoint)
        byte[] gsu = [0xFE, 0x00, 0x90, 0xEF, 0xD1, 0x94, 0xFF, 0x0D, 0x81, 0x01, 0x05, 0xF7, 0x01, 0xD2, 0x3D, 0x31, 0x9B, 0x01];
        gsu.CopyTo(rom, 0x100);
        rom[0x1000] = 0x5A; // the table
        System.Text.Encoding.ASCII.GetBytes("SUPER FX DEBUG TEST  ").CopyTo(rom, 0x7FC0);
        rom[0x7FBD] = 5; // 32 KB of game RAM (the extended header)
        rom[0x7FD5] = 0x20; // LoROM
        rom[0x7FD6] = 0x13; // Super FX with RAM
        rom[0x7FD7] = 0x06; // 64 KB
        rom[0x7FD9] = 0x01;
        rom[0x7FDA] = 0x33; // the extended header is there
        rom[0x7FFC] = 0x00; rom[0x7FFD] = 0x80;
        return rom;
    }

    static void MoreSuperFx()
    {
        (IConsoleCore, ICpuDebugger, Action) Make()
        {
            var s = new Snes();
            s.Apu.DiscardOutput = true;
            s.Load(SuperFxRom());
            return (s, s, s.RunFrame);
        }
        var (_, dbg, frame) = Make();
        var names = dbg.DebugCpus.Select(c => c.Name).ToArray();
        Check(names.Length == 3 && names[2] == "Super FX", $"Super NES: a Super FX cartridge lists the chip as the third processor ({string.Join(", ", names)})");
        Extras(new Probe("Super NES", 2, 0x8103, 0x810C, "R1 == 9", c => c.GetRegister(1) == 9, 0x103, 0x1000, 0x2000), dbg, frame);
        // LINK only sets R11: step into it stops at the jump after it; step out counts JMP R11 and lands after its slot
        LinkSteps("Super NES", Make, 2, 0x8105, 0x810A, 0x8106, 2);
        AccessSteps(new AccessProbe("Super NES", 2, 0x8103, 0x009000, 0x8104, _ => (0x700000, 0x70FFFF), 0x8110, 0x810A), Make);
        IdleTwin("Super NES (Super FX)", Make, 2, 0x5FFFFF, 0x700000, 0x70FFFF, "PC == $1");
    }
}
