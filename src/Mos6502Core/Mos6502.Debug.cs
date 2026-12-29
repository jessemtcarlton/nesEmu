using NesCore;
using NesCore.Inspect.Cpu;

namespace Mos6502Core;

public sealed partial class Mos6502
{
    /// <summary>The debugger's hook (NesCore.Inspect.Cpu); null when no debugger is open. Every bus read is reported to it
    /// (opcode fetches and dummy reads too), as on the SM83 and the SPC700.</summary>
    [NonState] public CpuDebugHook? Debug;
}

/// <summary>A 6502 as the debugger sees it, for every core that has one (the Commodore machines and the 1541, the Atari
/// machines).</summary>
public static class DebugCpus6502
{
    static readonly string[] Registers = ["A", "X", "Y", "S", "P", "PC"];

    /// <param name="name">The processor's name in the console ("6510", "1541 drive").</param>
    /// <param name="c">The processor.</param>
    /// <param name="peek">Its address space without side effects.</param>
    public static DebugCpu Of(string name, Mos6502 c, Func<long, byte> peek) =>
        new DebugCpuOf(name, c.Variant == Mos6502Variant.Nmos ? Disasm6502.Nmos : Disasm6502.Cmos, 16, Registers,
            i => i switch { 0 => c.A, 1 => c.X, 2 => c.Y, 3 => c.S, 4 => c.P, _ => c.PC },
            () => c.PC, () => 0x100 | c.S, () => c.Cycles, a => peek(a & 0xFFFF), h => c.Debug = h,
            flags: () => DebugCpuOf.Flags(c.P, "nv-bdizc"), digits: [2, 2, 2, 2, 2, 4],
            setRegister: (i, v) =>
            {
                switch (i)
                {
                    case 0: c.A = (byte)v; break;
                    case 1: c.X = (byte)v; break;
                    case 2: c.Y = (byte)v; break;
                    case 3: c.S = (byte)v; break;
                    case 4: c.P = (byte)(v | Mos6502.FlagU); break;
                    default: c.PC = (ushort)v; break;
                }
                return true;
            });
}
