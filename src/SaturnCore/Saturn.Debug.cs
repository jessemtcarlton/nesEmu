using NesCore.Inspect.Cpu;
using Sh2Core;

namespace SaturnCore;

// The processor debugger's view of the Saturn (NesCore.Inspect.Cpu): the master and slave SH-2s at their own 32-bit addresses
// (the cache-through mirror at 20000000h reads the same memory, the cache's data array at C0000000h), and VDP2's frame and line.
// No code/data logger: games come on discs and run from work RAM (the BIOS is the user's own). Reading these changes nothing.
public sealed partial class Saturn : ICpuDebugger, IDebugRaster
{
    [NonState] DebugCpu[]? _debugCpus;

    /// <summary>The master SH-2, then the slave (listed while it is held in reset too; it then never reaches a breakpoint).</summary>
    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??=
    [
        DebugCpusSh2.Of("Master SH-2", Machine.Master, a => PeekSh2(Machine.Master, (uint)a)),
        DebugCpusSh2.Of("Slave SH-2", Machine.Slave, a => PeekSh2(Machine.Slave, (uint)a)),
    ];

    /// <summary>A byte at SH-2 address <paramref name="a"/> as <paramref name="cpu"/> would read it, without side effects: the
    /// bus below 40000000h (cached and cache-through alike), the data array at C0000000h; the on-chip registers and the cache's
    /// address array read as 0.</summary>
    byte PeekSh2(Sh2 cpu, uint a)
    {
        if (a >= 0x40000000) return (a >> 29) == 6 ? cpu.PeekDataArray(a) : (byte)0;
        return Machine.Peek8(a & 0x1FFFFFFF);
    }

    long IDebugRaster.DebugFrame => Frames;
    int IDebugRaster.DebugScanline => Machine.Line;
}
