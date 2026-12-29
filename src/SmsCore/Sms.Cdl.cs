using NesCore.Inspect.Cpu;

namespace SmsCore;

// The code/data logger's and the raster steps' view of the Master System, Game Gear and SG-1000 (NesCore.Inspect.Cpu): the
// cartridge ROM through the mapper's 1 KiB pages at 0000h-BFFFh (not while the Game Gear's EEPROM is switched in there), the
// VDP's line. Reading these changes nothing.
public sealed partial class Sms : ICodeDataMap, IDebugRaster
{
    long ICodeDataMap.CdlRomLength => _rom.Length;

    long ICodeDataMap.CdlOffsetOf(int cpu, long address)
    {
        int a = (int)(address & 0xFFFF);
        if (a >= 0xC000 || _rom.Length == 0 || (_eepromOn && a >= 0x8000)) return -1;
        int o = _romPage[a >> 10];
        return o >= 0 ? o | (a & 0x3FF) : -1;
    }

    long IDebugRaster.DebugFrame => FrameCount;
    int IDebugRaster.DebugScanline => Vdp.Line;
}
