using NesCore;
using NesCore.Inspect.Cpu;

namespace GbCore;

// The debugger's view of the SM83 (NesCore.Inspect.Cpu). Reading it changes nothing.
public sealed partial class GameBoy : ICpuDebugger
{
    [NonState] DebugCpu[]? _debugCpus;

    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??=
    [
        new DebugCpuOf("SM83", DisasmSm83.Instance, 16, ["A", "F", "B", "C", "D", "E", "H", "L", "SP", "PC"],
            i => i switch { 0 => Cpu.A, 1 => Cpu.F, 2 => Cpu.B, 3 => Cpu.C, 4 => Cpu.D, 5 => Cpu.E, 6 => Cpu.H, 7 => Cpu.L, 8 => Cpu.SP, _ => Cpu.PC },
            () => Cpu.PC, () => Cpu.SP, () => CycleCount, a => RawPeek((int)(a & 0xFFFF)), h => Cpu.Debug = h,
            flags: () => DebugCpuOf.Flags(Cpu.F >> 4, "znhc"), digits: [2, 2, 2, 2, 2, 2, 2, 2, 4, 4]),
    ];
}
