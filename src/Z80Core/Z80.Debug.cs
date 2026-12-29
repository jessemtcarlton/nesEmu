using NesCore;
using NesCore.Inspect.Cpu;

namespace Z80Core;

public sealed partial class Z80
{
    /// <summary>The debugger's hook (NesCore.Inspect.Cpu); null when no debugger is open.</summary>
    [NonState] public CpuDebugHook? Debug;
    /// <summary>The Lua hook (NesCore.Scripting); null when no script hooks this processor.</summary>
    [NonState] public NesCore.Scripting.ScriptCpuHook? Script;
}

/// <summary>A Z80 as the debugger sees it, for every core that has one.</summary>
public static class DebugCpusZ80
{
    static readonly string[] Registers = ["AF", "BC", "DE", "HL", "IX", "IY", "SP", "PC", "AF'", "BC'", "DE'", "HL'", "I", "R"];

    /// <param name="peek">The processor's address space without side effects.</param>
    public static DebugCpu Of(string name, Z80 c, Func<long, byte> peek, int addressBits) =>
        new DebugCpuOf(name, DisasmZ80.Instance, addressBits, Registers,
            i => i switch
            {
                0 => c.AF, 1 => c.BC, 2 => c.DE, 3 => c.HL, 4 => c.IX, 5 => c.IY, 6 => c.SP, 7 => c.PC,
                8 => c.AF2, 9 => c.BC2, 10 => c.DE2, 11 => c.HL2, 12 => c.I, _ => c.R,
            },
            () => c.PC, () => c.SP, () => c.Cycles, a => peek(a & 0xFFFF), h => c.Debug = h,
            flags: () => DebugCpuOf.Flags(c.AF & 0xFF, "szyhxpnc"), digits: [4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 2, 2],
            setRegister: (i, v) => Set(c, i, (ushort)v));

    static bool Set(Z80 c, int i, ushort v)
    {
        switch (i)
        {
            case 0: c.AF = v; break;
            case 1: c.BC = v; break;
            case 2: c.DE = v; break;
            case 3: c.HL = v; break;
            case 4: c.IX = v; break;
            case 5: c.IY = v; break;
            case 6: c.SP = v; break;
            case 7: c.PC = v; break;
            default: return false; // the shadow set, I and R are shown only
        }
        return true;
    }
}
