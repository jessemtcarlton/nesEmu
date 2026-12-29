using NesCore.Inspect.Cpu;

namespace GbaCore;

// The code/data logger's and the raster steps' view of the Game Boy Advance (NesCore.Inspect.Cpu): the Game Pak ROM in its three
// wait-state mirrors (08000000h-0DFFFFFFh, the Classic NES Series' mirror as the cartridge makes it), the PPU's VCOUNT. Reading
// these changes nothing.
public sealed partial class Gba : ICodeDataMap, IDebugRaster
{
    long ICodeDataMap.CdlRomLength => Cart?.Rom.Length ?? 0;

    long ICodeDataMap.CdlOffsetOf(int cpu, long address)
    {
        uint a = (uint)address;
        if (Cart == null || (a >> 24) is < 0x08 or > 0x0D) return -1;
        uint off = a & 0x1FFFFFF;
        if (Cart.Mirrored) off &= (uint)Cart.Rom.Length - 1;
        return off < (uint)Cart.Rom.Length ? off : -1;
    }

    long IDebugRaster.DebugFrame => FrameCount;
    int IDebugRaster.DebugScanline => Ppu.VCount;
}
