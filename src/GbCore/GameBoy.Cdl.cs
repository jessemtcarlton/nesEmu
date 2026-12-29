using NesCore.Inspect.Cpu;

namespace GbCore;

// The code/data logger's and the raster steps' view of the Game Boy (NesCore.Inspect.Cpu): the cartridge ROM through the MBC's
// banks at 0000-7FFF (the ROM as loaded, padded to a power of two), the PPU's line LY. Reading these changes nothing.
public sealed partial class GameBoy : ICodeDataMap, IDebugRaster
{
    long ICodeDataMap.CdlRomLength => Cart?.Rom.Length ?? 0;

    long ICodeDataMap.CdlOffsetOf(int cpu, long address) => RomOffsetOf(cpu, address);

    long IDebugRaster.DebugFrame => FrameCount;
    int IDebugRaster.DebugScanline => Ppu.Line;
}
