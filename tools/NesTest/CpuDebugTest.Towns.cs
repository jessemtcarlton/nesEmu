using FmTownsCore;
using NesCore.Inspect.Cpu;
using NesCore.Systems;

static partial class CpuDebugTest
{
    /// <summary>A stand-in FM Towns boot ROM (not the console's: a few instructions written here) whose reset vector jumps to
    /// FFFFFF00h, in real mode: mov sp,$8000 / loop: mov al,cs:[$FE00] / inc bx / call sub / jmp loop / nop / sub: inc cx / ret. The machine
    /// starts it with the test boot floppy in the drive (which it never reads).</summary>
    internal static TownsRoms TownsStandIn()
    {
        var sys = new byte[TownsRoms.SystemSize];
        byte[] code = [0xBC, 0x00, 0x80, 0x2E, 0xA0, 0x00, 0xFE, 0x43, 0xE8, 0x03, 0x00, 0xEB, 0xF6, 0x90, 0x41, 0xC3];
        code.CopyTo(sys, 0x3FF00);
        sys[0x3FFF0] = 0xE9; sys[0x3FFF1] = 0x0D; sys[0x3FFF2] = 0xFF; // jmp $FF00
        sys[0x3FE00] = 0x5A; // the table
        return new TownsRoms(sys, new byte[TownsRoms.DosSize], new byte[TownsRoms.FontSize]);
    }

    static void MoreTowns()
    {
        var roms = TownsStandIn();
        string path = Path.Combine(Path.GetTempPath(), $"cpudebugtest-towns-{Environment.ProcessId}.hdm");
        File.WriteAllBytes(path, FmTownsTest.BootFloppy());
        try
        {
            (IConsoleCore, ICpuDebugger, Action) Make()
            {
                var t = FmTownsTest.MakeBooted(roms, path, 0)!;
                return (t, t, () => t.RunFrame());
            }
            var (_, dbg, frame) = Make();
            const long loop = 0xFFFFFF03;
            Extras(new Probe("FM Towns", 0, loop, loop + 9, "EBX == 9", c => c.GetRegister(3) == 9), dbg, frame);
            LinkSteps("FM Towns", Make, 0, loop + 5, loop + 8, loop + 0x0B, 1);
            AccessSteps(new AccessProbe("FM Towns", 0, loop, 0xFFFFFE00, loop + 4, BelowStack, loop + 0x0B, loop + 8), Make); // CALL pushes its return // SP starts at 8000h: a stack that wraps past 0 would end a step out early
            IdleTwin("FM Towns (i386)", Make, 0, 0xFFFFFFFE, 0x0000, 0xFFFF, "PC == $1", 10);
        }
        finally { File.Delete(path); }
    }
}
