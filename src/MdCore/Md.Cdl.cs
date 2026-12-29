using NesCore.Inspect.Cpu;

namespace MdCore;

// The code/data logger's and the raster steps' view of the Mega Drive (NesCore.Inspect.Cpu): the cartridge ROM below 400000h
// (through the SSF2 mapper's banks) for the main 68000 (0) and for the Z80 through its 68000 window at 8000h-FFFFh (1). With a
// Sega CD disc there is no cartridge ROM to log; with the 32X, the SH-2s (2 and 3) read it at 02000000h. The VDP's line counts from the top of the frame. Reading these changes nothing.
public sealed partial class Md : ICodeDataMap, IDebugRaster
{
    long ICodeDataMap.CdlRomLength => Mcd != null ? 0 : _rom.Length;

    long ICodeDataMap.CdlOffsetOf(int cpu, long address)
    {
        if (Mcd != null || _rom.Length == 0) return -1;
        uint a;
        if (cpu >= 2 && Mars != null)
        {
            // the SH-2s see the cartridge at 02000000h-03FFFFFFh (and its cache-through mirror at 22000000h)
            uint p = (uint)address & 0x1FFFFFFF;
            if ((uint)address >= 0x40000000 || p >> 24 is not (2 or 3)) return -1;
            long off = p & 0x3FFFFF;
            return off < _rom.Length ? off : -1;
        }
        if (cpu == 0) a = (uint)address & 0xFFFFFF;
        else if (cpu == 1 && (address & 0xFFFF) >= 0x8000) a = (uint)(_z80Bank << 15 | (int)(address & 0x7FFF));
        else return -1;
        if (a >= 0x400000) return -1;
        int o = RomOffset(a);
        return o < _rom.Length ? o : -1;
    }

    long IDebugRaster.DebugFrame => FrameCount;
    int IDebugRaster.DebugScanline => Vdp.Line;
}
