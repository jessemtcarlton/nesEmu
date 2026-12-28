using NesCore;
using NesCore.Inspect.Cpu;

namespace PceCore;

// The debugger's view of the HuC6280 (NesCore.Inspect.Cpu): logical addresses (the disassembly's), read through the MPRs without
// side effects. Reading it changes nothing.
public sealed partial class Pce : ICpuDebugger
{
    static readonly string[] DebugRegisters = ["A", "X", "Y", "S", "P", "PC", "MPR0", "MPR1", "MPR2", "MPR3", "MPR4", "MPR5", "MPR6", "MPR7"];

    [NonState] DebugCpu[]? _debugCpus;

    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??=
    [
        new DebugCpuOf("HuC6280", Disasm6502.HuC6280, 16, DebugRegisters,
            i => i switch { 0 => Cpu.A, 1 => Cpu.X, 2 => Cpu.Y, 3 => Cpu.S, 4 => Cpu.P, 5 => Cpu.PC, _ => Cpu.Mpr[i - 6] },
            () => Cpu.PC, () => 0x2100 | Cpu.S, () => Cpu.Cycles, a => Peek(Cpu.Physical((int)(a & 0xFFFF))), h => Cpu.Debug = h,
            flags: () => (Cpu.HighSpeed ? "7.16 MHz " : "1.79 MHz ") + DebugCpuOf.Flags(Cpu.P, "nvtbdizc"),
            digits: [2, 2, 2, 2, 2, 4, 2, 2, 2, 2, 2, 2, 2, 2],
            setRegister: (i, v) =>
            {
                switch (i)
                {
                    case 0: Cpu.A = (byte)v; break;
                    case 1: Cpu.X = (byte)v; break;
                    case 2: Cpu.Y = (byte)v; break;
                    case 3: Cpu.S = (byte)v; break;
                    case 4: Cpu.P = (byte)v; break;
                    case 5: Cpu.PC = (ushort)v; break;
                    default: return false; // the MPRs remap memory: set them through the program (TAM)
                }
                return true;
            }),
    ];
}
