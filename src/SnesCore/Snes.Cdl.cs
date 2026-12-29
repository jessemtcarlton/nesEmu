using NesCore.Inspect.Cpu;

namespace SnesCore;

// The code/data logger's and the raster steps' view of the Super NES (NesCore.Inspect.Cpu): the cartridge ROM through the
// LoROM / HiROM / ExHiROM pages or the SA-1's Super MMC, for the main 65816 (0) and the SA-1 or the Super FX (2, the chip's own
// LoROM / HiROM view of banks 00-5Fh); the SPC700 (1) has no cartridge ROM. Reading these changes nothing.
public sealed partial class Snes : ICodeDataMap, IDebugRaster
{
    long ICodeDataMap.CdlRomLength => Cart?.Rom.Length ?? 0;

    long ICodeDataMap.CdlOffsetOf(int cpu, long address)
    {
        if (Cart == null || cpu == 1) return -1;
        if (cpu == 2 && _superFx != null) return _superFx.RomOffsetOf(address);
        uint addr = (uint)address & 0xFFFFFF;
        uint bank = addr >> 16;
        int a = (int)(addr & 0xFFFF);
        if (cpu == 0)
        {
            if ((bank & 0x40) == 0 && a < 0x6000) return -1; // work RAM and I/O
            if ((bank & 0xFE) == 0x7E) return -1;
            if (Board != null) return -1; // the add-on boards (Satellaview, Sufami Turbo) map their own memories: not logged
        }
        return _sa1 != null ? _sa1.RomOffsetAt(addr) : Cart.RomOffsetAt(addr);
    }

    long IDebugRaster.DebugFrame => FrameCount;
    int IDebugRaster.DebugScanline => _v;
}
