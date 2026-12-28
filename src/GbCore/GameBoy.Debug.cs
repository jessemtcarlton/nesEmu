using NesCore;
using NesCore.Inspect.Cpu;

namespace GbCore;

// The debugger's view of the SM83 (NesCore.Inspect.Cpu). Reading it changes nothing.
public sealed partial class GameBoy : ICpuDebugger, IRomMapping
{
    [NonState] DebugCpu[]? _debugCpus;

    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??=
    [
        new DebugCpuOf("SM83", DisasmSm83.Instance, 16, ["A", "F", "B", "C", "D", "E", "H", "L", "SP", "PC"],
            i => i switch { 0 => Cpu.A, 1 => Cpu.F, 2 => Cpu.B, 3 => Cpu.C, 4 => Cpu.D, 5 => Cpu.E, 6 => Cpu.H, 7 => Cpu.L, 8 => Cpu.SP, _ => Cpu.PC },
            () => Cpu.PC, () => Cpu.SP, () => CycleCount, a => RawPeek((int)(a & 0xFFFF)), h => Cpu.Debug = h,
            flags: () => DebugCpuOf.Flags(Cpu.F >> 4, "znhc"), digits: [2, 2, 2, 2, 2, 2, 2, 2, 4, 4],
            setRegister: SetSm83Register),
    ];

    /// <summary>The ROM offset of a code address through the MBC's current banks (-1 outside 0000-7FFF).</summary>
    public long RomOffsetOf(int cpu, long address) => Cart == null || address is < 0 or > 0x7FFF ? -1 : Cart.RomOffsetOf((ushort)address);

    bool SetSm83Register(int i, long v)
    {
        byte b = (byte)v;
        switch (i)
        {
            case 0: Cpu.A = b; break;
            case 1: Cpu.F = (byte)(b & 0xF0); break; // the low nibble of F is always 0 on the SM83
            case 2: Cpu.B = b; break;
            case 3: Cpu.C = b; break;
            case 4: Cpu.D = b; break;
            case 5: Cpu.E = b; break;
            case 6: Cpu.H = b; break;
            case 7: Cpu.L = b; break;
            case 8: Cpu.SP = (ushort)v; break;
            default: Cpu.PC = (ushort)v; break;
        }
        return true;
    }
}
