using NesCore.Inspect.Strict;

namespace SnesCore;

// Strict-hardware rules of the Super NES's main processor (NesCore.Inspect.Strict). Sources: the SNES Development Manual's PPU
// register chapter as summarised on the public SNESdev wiki ("PPU registers": VRAM, OAM and CGRAM are written through $2118/$2119,
// $2104 and $2122 only during vertical blank or forced blank; $2100-$2133 are write only) and "Sprites" (32 sprites a line).
// Reading these changes nothing.
public sealed partial class Snes : IStrictHardware
{
    public StrictRules CreateStrictRules() => new SnesStrictRules(this);

    sealed class SnesStrictRules(Snes snes) : StrictRules
    {
        public override int RamSize(int cpu) => cpu == 0 ? 0x20000 : 0;

        public override long RamIndex(int cpu, long address)
        {
            if (cpu != 0) return -1;
            long bank = address >> 16 & 0xFF, offset = address & 0xFFFF;
            if (bank is 0x7E or 0x7F) return (bank - 0x7E) << 16 | offset;
            if ((bank < 0x40 || bank is >= 0x80 and < 0xC0) && offset < 0x2000) return offset;
            return -1;
        }

        public override void Access(StrictMonitor m, int cpu, long address, int value, bool write, int size)
        {
            if (cpu != 0) return;
            long bank = address >> 16 & 0xFF, reg = address & 0xFFFF;
            if (!(bank < 0x40 || bank is >= 0x80 and < 0xC0) || reg is < 0x2100 or > 0x21FF) return;
            bool drawing = !snes.Ppu.ForcedBlank && !snes.InVblank;
            if (write && reg is 0x2104 or 0x2118 or 0x2119 or 0x2122 && drawing && m.IsNew(StrictKind.VideoWriteWhileDrawing, 0, reg))
                m.Report(StrictKind.VideoWriteWhileDrawing, 0, reg, $"${reg:X4} written during active display: {(reg == 0x2104 ? "OAM" : reg == 0x2122 ? "CGRAM" : "VRAM")} takes writes only in vblank or forced blank (the write is lost or lands elsewhere)");
            else if (!write && reg is >= 0x2100 and <= 0x2133 && m.IsNew(StrictKind.OpenBusRead, 0, reg))
                m.Report(StrictKind.OpenBusRead, 0, reg, $"read of ${reg:X4}, a write-only PPU register: the value is open bus");
        }

        public override void Frame(StrictMonitor m)
        {
            if (!snes.Ppu.ForcedBlank) SpriteLines(m, snes, snes.Ppu.Overscan ? 239 : 224, 32, "PPU"); // nothing is drawn in forced blank
        }
    }
}
