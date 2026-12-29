using NesCore;
using NesCore.Inspect.Cpu;

namespace M68kCore;

public sealed partial class M68k
{
    /// <summary>The debugger's hook (NesCore.Inspect.Cpu); null when no debugger is open.</summary>
    [NonState] public CpuDebugHook? Debug;
    /// <summary>The Lua hook (NesCore.Scripting); null when no script hooks this processor.</summary>
    [NonState] public NesCore.Scripting.ScriptCpuHook? Script;
}

/// <summary>A 68000 as the debugger sees it, for every core that has one.</summary>
public static class DebugCpus68k
{
    static readonly string[] Registers = ["D0", "D1", "D2", "D3", "D4", "D5", "D6", "D7", "A0", "A1", "A2", "A3", "A4", "A5", "A6", "A7", "USP", "SSP", "SR", "PC"];

    /// <param name="peek">The processor's 24-bit address space without side effects.</param>
    public static DebugCpu Of(string name, M68k c, Func<long, byte> peek) =>
        new DebugCpuOf(name, Disasm68000.Instance, 24, Registers,
            i => i < 8 ? c.D[i] : i < 16 ? c.A[i - 8] : i switch { 16 => (c.SR & 0x2000) != 0 ? c.USP : c.A[7], 17 => (c.SR & 0x2000) != 0 ? c.A[7] : c.SSP, 18 => c.SR, _ => c.PC },
            () => c.PC & 0xFFFFFF, () => c.A[7], () => c.Cycles, a => peek(a & 0xFFFFFF), h => c.Debug = h,
            flags: () => ((c.SR & 0x8000) != 0 ? "T" : "t") + ((c.SR & 0x2000) != 0 ? "S" : "s") + " I" + (c.SR >> 8 & 7) + " " + DebugCpuOf.Flags(c.SR & 0x1F, "xnzvc"),
            digits: [8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 4, 6],
            // D0-D7 and A0-A7 only: SR switches the stack pointers and PC has been prefetched
            setRegister: (i, v) =>
            {
                if (i < 8) c.D[i] = (uint)v;
                else if (i < 16) c.A[i - 8] = (uint)v;
                else return false;
                return true;
            });
}
