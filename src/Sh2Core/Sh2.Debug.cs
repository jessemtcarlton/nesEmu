using NesCore;
using NesCore.Inspect.Cpu;

namespace Sh2Core;

// The processor debugger's view of an SH-2 (NesCore.Inspect.Cpu): its registers, the hook it calls before each instruction (a
// delayed branch and its slot are one step, as the CPU runs them) and its reads and writes at its own addresses. The console
// supplies the side-effect-free view of the bus (DebugCpusSh2.Of). Nothing here is state.
public sealed partial class Sh2
{
    /// <summary>The debugger's hook; null when no debugger is open.</summary>
    [NonState] public CpuDebugHook? Debug;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    void Watch(uint a, int v, bool write, int size)
    {
        if (Debug is { WatchesAccess: true } d) d.Access(a, v, write, size);
    }

    /// <summary>A byte of the cache's data array (C0000000h-C0000FFFh), without side effects.</summary>
    public byte PeekDataArray(uint a) => _dataArray[a & 0xFFF];
}

/// <summary>An SH-2 as the debugger sees it.</summary>
public static class DebugCpusSh2
{
    static readonly string[] Registers =
        ["R0", "R1", "R2", "R3", "R4", "R5", "R6", "R7", "R8", "R9", "R10", "R11", "R12", "R13", "R14", "R15",
         "PC", "SR", "GBR", "VBR", "MACH", "MACL", "PR"];

    /// <param name="name">The processor's name in the console ("Master SH-2").</param>
    /// <param name="c">The processor.</param>
    /// <param name="peek">Its 32-bit address space without side effects.</param>
    public static DebugCpu Of(string name, Sh2 c, Func<long, byte> peek)
    {
        ArgumentNullException.ThrowIfNull(c);
        return new DebugCpuOf(name, DisasmSh2.Instance, 32, Registers,
            i => i < 16 ? c.R[i] : i switch { 16 => c.PC, 17 => c.SR, 18 => c.GBR, 19 => c.VBR, 20 => c.MACH, 21 => c.MACL, _ => c.PR },
            () => c.PC, () => c.R[15], () => c.Cycles, peek, h => c.Debug = h,
            flags: () => DebugCpuOf.Flags((int)(c.SR >> 8 & 3), "mq") + " I" + (c.SR >> 4 & 15) + " " + DebugCpuOf.Flags((int)(c.SR & 3), "st"),
            digits: [.. Enumerable.Repeat(8, 23)],
            // the general registers and GBR, VBR, MACH, MACL, PR; PC has been read for the instruction about to run, SR holds the
            // interrupt mask the CPU checks before it
            setRegister: (i, v) =>
            {
                uint u = (uint)v;
                switch (i)
                {
                    case < 16: c.R[i] = u; return true;
                    case 18: c.GBR = u; return true;
                    case 19: c.VBR = u; return true;
                    case 20: c.MACH = u; return true;
                    case 21: c.MACL = u; return true;
                    case 22: c.PR = u; return true;
                    default: return false;
                }
            },
            linkRegister: true, returnAddress: DisasmSh2.ReturnAddress);
    }
}
