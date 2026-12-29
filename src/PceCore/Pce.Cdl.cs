using NesCore;
using NesCore.Inspect.Cpu;

namespace PceCore;

// The code/data logger's and the raster steps' view of the PC Engine (NesCore.Inspect.Cpu): the HuCard ROM (or the CD system
// card) at a logical address through the MPRs and the board's page map, and the line the frame loop runs. Reading these changes
// nothing.
public sealed partial class Pce : ICodeDataMap, IDebugRaster
{
    /// <summary>The line <see cref="RunLine"/> runs now (the debugger's line steps; not console state).</summary>
    [NonState] int _debugLine;

    long ICodeDataMap.CdlRomLength => _rom.Length;

    long ICodeDataMap.CdlOffsetOf(int cpu, long address)
    {
        int physical = Cpu.Physical((int)(address & 0xFFFF));
        int page = (physical >> 13) & 0xFF;
        return ReferenceEquals(_readMap[page], _rom) && _rom.Length > 0 ? _readOff[page] + (physical & 0x1FFF) : -1;
    }

    long IDebugRaster.DebugFrame => FrameCount;
    int IDebugRaster.DebugScanline => _debugLine;
}
