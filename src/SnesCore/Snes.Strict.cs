using NesCore.Inspect.Strict;

namespace SnesCore;

// Strict-hardware rules of the Super NES's main processor (NesCore.Inspect.Strict). Sources: the SNES Development Manual's PPU
// register chapter as summarised on the public SNESdev wiki ("PPU registers": VRAM, OAM and CGRAM are written through $2118/$2119,
// $2104 only during vertical blank or forced blank, $2122 also in horizontal blank; $2100-$2133 are write only) and "Sprites" (32
// sprites a line, by the range rule). Work RAM written through $2180 or by a DMA counts as written.
// Reading these changes nothing.
public sealed partial class Snes : IStrictHardware
{
    public StrictRules CreateStrictRules() => new SnesStrictRules(this);

    sealed class SnesStrictRules : StrictRules
    {
        readonly Snes _snes;
        StrictMonitor? _m;

        public SnesStrictRules(Snes snes)
        {
            _snes = snes;
            // work RAM cleared or filled through the $2180 port (often by a DMA from a fixed ROM byte) is written RAM too
            snes.StrictWramWrote = WramWrote;
            snes.StrictDmaWrote = DmaWrote;
        }

        void WramWrote(int offset) => _m?.MarkWritten(0, offset, 1);

        void DmaWrote(uint address) { if (_m != null && RamIndex(0, address) is var r and >= 0) _m.MarkWritten(0, r, 1); }

        public override int RamSize(int cpu) => cpu == 0 ? 0x20000 : 0;

        public override long RamIndex(int cpu, long address)
        {
            if (cpu != 0) return -1;
            long bank = address >> 16 & 0xFF, offset = address & 0xFFFF;
            if (bank is 0x7E or 0x7F) return (bank - 0x7E) << 16 | offset;
            if ((bank < 0x40 || bank is >= 0x80 and < 0xC0) && offset < 0x2000) return offset;
            return -1;
        }

        public override void Exec(StrictMonitor m, int cpu, long pc) => _m = m;

        public override void Detach()
        {
            if (_snes.StrictWramWrote == WramWrote) _snes.StrictWramWrote = null;
            if (_snes.StrictDmaWrote == DmaWrote) _snes.StrictDmaWrote = null;
        }

        public override void Access(StrictMonitor m, int cpu, long address, int value, bool write, int size)
        {
            if (cpu != 0) return;
            _m = m;
            long bank = address >> 16 & 0xFF, reg = address & 0xFFFF;
            if (!(bank < 0x40 || bank is >= 0x80 and < 0xC0) || reg is < 0x2100 or > 0x21FF) return;
            bool drawing = !_snes.Ppu.ForcedBlank && !_snes.InVblank;
            // CGRAM also takes writes in horizontal blank (SNESdev wiki "PPU registers", CGDATA); OAM and VRAM do not
            if (write && reg is 0x2104 or 0x2118 or 0x2119 or 0x2122 && drawing && !(reg == 0x2122 && _snes.InHblank) && m.IsNew(StrictKind.VideoWriteWhileDrawing, 0, reg))
                m.Report(StrictKind.VideoWriteWhileDrawing, 0, reg, $"${reg:X4} written during active display: {(reg == 0x2104 ? "OAM takes writes only in vblank or forced blank" : reg == 0x2122 ? "CGRAM takes writes only in vblank, hblank or forced blank" : "VRAM takes writes only in vblank or forced blank")} (the write is lost or lands elsewhere)");
            else if (!write && reg is >= 0x2100 and <= 0x2133 && m.IsNew(StrictKind.OpenBusRead, 0, reg))
                m.Report(StrictKind.OpenBusRead, 0, reg, $"read of ${reg:X4}, a write-only PPU register: the value is open bus");
        }

        public override void Frame(StrictMonitor m)
        {
            _m = m;
            if (_snes.Ppu.ForcedBlank) return; // nothing is drawn in forced blank
            // the PPU's range rule (SNESdev wiki "Sprites"): a sprite is on line y when (y - Y) mod 256 is within its height, and
            // counts unless it lies wholly left of the screen (X = -256 counts: the chip sees it at 0)
            var p = _snes.Ppu;
            int height = p.Overscan ? 239 : 224, sizeSel = p.Obsel >> 5;
            Span<byte> lines = stackalloc byte[240];
            lines.Clear();
            for (int n = 0; n < 128; n++)
            {
                int hi = p.Oam[0x200 + (n >> 2)] >> ((n & 3) * 2);
                bool large = (hi & 2) != 0;
                int w = SnesPpu.ObjW[sizeSel + (large ? 8 : 0)], h = SnesPpu.ObjH[sizeSel + (large ? 8 : 0)];
                int x = p.Oam[n * 4] | (hi & 1) << 8;
                if (x >= 256) x -= 512;
                if (x != -256 && x + w <= 0) continue;
                int y0 = p.Oam[n * 4 + 1];
                for (int r = 0; r < h; r++)
                {
                    int y = (y0 + r) & 0xFF; // the picture's row whose line v = row + 1 has (v - 1 - Y) & 0xFF = r
                    if (y < height && lines[y] < 255) lines[y]++;
                }
            }
            for (int y = 0; y < height; y++)
            {
                if (lines[y] <= 32) continue;
                if (m.IsNew(StrictKind.SpriteLimit, 0, -1, y))
                    m.Report(StrictKind.SpriteLimit, 0, -1, y, $"{lines[y]} sprites on line {y}: the PPU draws 32, the rest are not drawn", info: true);
                return;
            }
        }
    }
}
