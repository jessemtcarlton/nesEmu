using NesCore;
using NesCore.Inspect.Cpu;
using Z80Core;

namespace MsxCore;

// The debugger's view of the MSX (NesCore.Inspect.Cpu): the Z80 through the slots as they are selected now, the first
// cartridge's ROM for the code/data logger (through its mapper's banks, wherever its slot is selected), the line the frame loop
// runs. Reading these changes nothing.
public sealed partial class Msx : ICpuDebugger, ICodeDataMap, IDebugRaster
{
    [NonState] DebugCpu[]? _debugCpus;

    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??= [DebugCpusZ80.Of("Z80", Cpu, a => Peek((ushort)a), 16)];

    long ICodeDataMap.CdlRomLength => Cart?.RomSize ?? 0;

    long ICodeDataMap.CdlOffsetOf(int cpu, long address)
    {
        ushort a = (ushort)address;
        return Cart != null && ReferenceEquals(_page[a >> 14], Cart) && a != 0xFFFF ? Cart.RomOffsetAt(a) : -1;
    }

    long IDebugRaster.DebugFrame => Frames;
    int IDebugRaster.DebugScanline => Line;
}
