using MdCore;
using NesCore.Inspect.Cpu;
using NesCore.Systems;

static partial class CpuDebugTest
{
    /// <summary>The master SH-2's program, put at 1400h of the 32X test cartridge (MarsBootTest.Demo) with the user header's
    /// master entry moved there: a table byte read through R1, a count in R3 and a call with its delay slot; the return's slot writes the cartridge (which
    /// ignores it), for the write breakpoint.</summary>
    const string Sh2Program = """
                .org 0x02001400
        master:
                mov.l tab_a,r1
                mov #0,r3
                mov #0,r4
        loop:
                mov.b @r1,r2
                add #1,r3
                bsr sub
                nop
                bra loop
                nop
        sub:
                add #1,r4
                rts
                mov.l r4,@r1
                .align 4
        tab_a:  .long 0x02001000
        """;

    const uint Sh2Base = 0x02001400;

    internal static byte[] Sh2Rom()
    {
        var rom = MarsBootTest.Demo();
        string file = Path.Combine(Path.GetTempPath(), $"cpudebugtest-{Environment.ProcessId}.s");
        File.WriteAllText(file, Sh2Program);
        byte[] code;
        try { code = new AsmSh2().Assemble(file, Sh2Base, 0x20); }
        finally { File.Delete(file); }
        code.CopyTo(rom, 0x1400);
        // the 32X user header's master entry (3E0h, big-endian)
        rom[0x3E0] = 0x02; rom[0x3E1] = 0x00; rom[0x3E2] = 0x14; rom[0x3E3] = 0x00;
        rom[0x1000] = 0x5A; // the table
        return rom;
    }

    static void MoreSh2()
    {
        var rom = Sh2Rom();
        (IConsoleCore, ICpuDebugger, Action) Make()
        {
            var m = new Md { SampleRate = 48000, MarsBiosOverride = MarsBios.BuiltIn };
            m.Load(rom, "debugtest.32x");
            return (m, m, m.RunFrame);
        }
        var (_, dbg, frame) = Make();
        var names = dbg.DebugCpus.Select(c => c.Name).ToArray();
        Check(names.Length == 4 && names[2] == "Master SH-2" && names[3] == "Slave SH-2", $"32X: the debugger lists both SH-2s after the 68000 and the Z80 ({string.Join(", ", names)})");
        Extras(new Probe("32X", 2, Sh2Base + 6, Sh2Base + 0x11, "R3 == 9", c => c.GetRegister(3) == 9, 0x1406, 0x1000, 0x1800), dbg, frame);
        LinkSteps("32X", Make, 2, Sh2Base + 0x0A, Sh2Base + 0x0E, Sh2Base + 0x12, 4);
        AccessSteps(new AccessProbe("32X", 2, Sh2Base + 6, 0x02001000, Sh2Base + 8, _ => (0x02001000, 0x02001003), Sh2Base + 0x0E, Sh2Base + 0x0E), Make);
        IdleTwin("32X (master SH-2)", Make, 2, 0x0203FFFE, 0x06000000, 0x0603FFFF, "PC == $1");
    }
}
