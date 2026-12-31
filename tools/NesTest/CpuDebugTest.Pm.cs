using NesCore.Inspect.Cpu;
using NesCore.Systems;
using PmCore;

static partial class CpuDebugTest
{
    /// <summary>A Pokémon mini cartridge whose reset entry (2102h) jumps to 2300h: LD HL,#3000h / LD B,#0 / loop: LD A,[HL] /
    /// INC B / CARS sub / JRS loop / sub: INC BR / RET. The other interrupt entries return at once (RETE).</summary>
    internal static byte[] PmRom()
    {
        var rom = new byte[0x10000];
        Array.Fill(rom, (byte)0xFF);
        rom[0x2100] = (byte)'M'; rom[0x2101] = (byte)'N';
        rom[0x2102] = 0xF3; rom[0x2103] = 0xFC; rom[0x2104] = 0x01; // JRL 2300h
        for (int n = 1; n < 32; n++) rom[0x2102 + n * 6] = 0xF9; // RETE
        byte[] code = [0xC5, 0x00, 0x30, 0xB1, 0x00, 0x45, 0x81, 0xF0, 0x03, 0xF1, 0xFB, 0x84, 0xF8];
        code.CopyTo(rom, 0x2300);
        rom[0x3000] = 0x5A; // the table
        return rom;
    }

    static void MorePm()
    {
        var rom = PmRom();
        (IConsoleCore, ICpuDebugger, Action) Make()
        {
            var pm = new Pm { DiscardOutput = true };
            pm.Load(rom);
            return (pm, pm, pm.RunFrame);
        }
        var (_, dbg, frame) = Make();
        Extras(new Probe("Pokémon mini", 0, 0x2305, 0x230A, "B == 9", c => c.GetRegister(1) == 9, 0x2305, 0x3000, 0x3800), dbg, frame);
        LinkSteps("Pokémon mini", Make, 0, 0x2307, 0x2309, 0x230B, 10);
        AccessSteps(new AccessProbe("Pokémon mini", 0, 0x2305, 0x3000, 0x2306, BelowStack, 0x230B, 0x2309), Make); // CARS pushes its return
        IdleTwin("Pokémon mini (S1C88)", Make, 0, 0x1FFFFF, 0x1000, 0x1FFF, "PC == $1");
    }
}
