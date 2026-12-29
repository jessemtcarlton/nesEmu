using Mos6502Core;
using NesCore;
using NesCore.Inspect.Cpu;

namespace AtariCore;

// The debugger's view of the Atari 2600 (NesCore.Inspect.Cpu): the 6507 (a 6502 with 13 address lines) through the side-effect-free
// peek, the cartridge ROM through the board's four 1 KiB slices for the code/data logger (the boards with their own memories,
// Supercharger and DPC, as the slices show them), the TIA's line. Reading these changes nothing.
public sealed partial class Atari2600 : ICpuDebugger, ICodeDataMap, IDebugRaster
{
    [NonState] DebugCpu[]? _debugCpus;

    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??= [DebugCpus6502.Of("6507", Cpu, a => Peek((int)a))];

    long ICodeDataMap.CdlRomLength => Cart.Rom.Length;

    long ICodeDataMap.CdlOffsetOf(int cpu, long address)
    {
        int a = (int)address & 0x1FFF;
        if ((a & 0x1000) == 0 || Cart.Rom.Length == 0) return -1;
        long off = Cart.Slice[(a & 0xFFF) >> 10] + (a & 0x3FF);
        return off < Cart.Rom.Length ? off : -1;
    }

    long IDebugRaster.DebugFrame => FrameCount;
    int IDebugRaster.DebugScanline => Tia.Line;
}
