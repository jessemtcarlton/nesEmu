using GwCore;
using NesCore.Inspect.Cpu;
using NesCore.Systems;

static partial class CpuDebugTest
{
    const int GwMain = 0x37, GwSub = 0x30; // the SM510's ACL page (Pu 3, PM 7) and the subroutine's

    /// <summary>An SM510 program ROM (4 KB; written here, not a game's) in execution order from the ACL address: LAX 0 / loop:
    /// ADX 1 / SKIP / TML sub / T loop; sub (page 30h): INCB / SKIP / RTN0. The SKIPs take up the skips ADX and INCB make.</summary>
    internal static byte[] GwRom()
    {
        var rom = new byte[Gw.Sm510RomSize];
        void At(int page, int index, params byte[] b)
        {
            for (int i = 0; i < b.Length; i++) rom[page * 64 + DisasmSm510.StepAt(index + i)] = b[i];
        }
        At(GwMain, 0, 0x20, 0x31, 0x00, 0x7C, (byte)(3 << 6 | DisasmSm510.StepAt(0)), (byte)(0x80 | DisasmSm510.StepAt(1)));
        At(GwSub, 0, 0x64, 0x00, 0x6E);
        return rom;
    }

    static void MoreGw()
    {
        var rom = GwRom();
        (IConsoleCore, ICpuDebugger, Action) Make()
        {
            var g = new Gw();
            g.Load(rom);
            return (g, g, g.RunFrame);
        }
        long Main(int index) => GwMain * 64 + index;
        var (_, dbg, frame) = Make();
        Check(dbg.DebugCpus[0].Name == "SM510" && dbg.DebugCpus[0].Pc == Main(0),
            $"Game & Watch: the SM510 starts at its ACL address, in execution order (${dbg.DebugCpus[0].Pc:X3})");
        Extras(new Probe("Game & Watch", 0, Main(1), Main(5), "ACC == 9", c => c.GetRegister(4) == 9,
            DisasmSm510.RomOffset(Main(1)), -1, 0x100), dbg, frame);
        LinkSteps("Game & Watch", Make, 0, Main(3), Main(5), GwSub * 64, 6);
        // the data memory is inside the chip: run to cursor only
        AccessSteps(new AccessProbe("Game & Watch", 0, Main(1), -1, 0, null, 0, Main(5)), Make);
        IdleTwin("Game & Watch (SM510)", Make, 0, 0xFFF, 0, 0x7F, "PC == $1");
    }
}
