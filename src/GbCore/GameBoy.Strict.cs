using GbCore.Mbcs;
using NesCore.Inspect.Strict;

namespace GbCore;

// Strict-hardware rules of the Game Boy (NesCore.Inspect.Strict). Sources: Pan Docs "Accessing VRAM and OAM" (VRAM is locked in
// mode 3, OAM in modes 2 and 3, and the colour palettes in mode 3), "OAM DMA Transfer" (only HRAM is reachable during the transfer),
// "Memory Map" (FEA0-FEFF is not usable), "MBCs" (cartridge RAM must be enabled first; a ROM-only cartridge has no registers) and
// "OAM" (ten objects a line). Reading these changes nothing.
public sealed partial class GameBoy : IStrictHardware
{
    public StrictRules CreateStrictRules() => new GbStrictRules(this);

    sealed class GbStrictRules(GameBoy gb) : StrictRules
    {
        // C000-DFFF work RAM (E000-FDFF echoes it), then FF80-FFFE high RAM after it
        public override int RamSize(int cpu) => 0x2000 + 0x80;

        public override long RamIndex(int cpu, long address) => address switch
        {
            >= 0xC000 and < 0xFE00 => (address - 0xC000) & 0x1FFF,
            >= 0xFF80 and < 0xFFFF => 0x2000 + (address - 0xFF80),
            _ => -1,
        };

        public override void Access(StrictMonitor m, int cpu, long address, int value, bool write, int size)
        {
            var ppu = gb.Ppu;
            int mode = ppu.Mode;
            if (gb.OamDmaActive && address is < 0xFF80 or > 0xFFFE && m.IsNew(StrictKind.DmaRace, 0, address))
                m.Report(StrictKind.DmaRace, 0, address, $"{(write ? "write to" : "read of")} ${address:X4} during OAM DMA: only HRAM (FF80-FFFE) can be reached, the bus sees the DMA's byte");
            if (address is >= 0x8000 and < 0xA000 && ppu.LcdOn && mode == 3 && m.IsNew(StrictKind.VideoWriteWhileDrawing, 0, address))
                m.Report(StrictKind.VideoWriteWhileDrawing, 0, address, $"VRAM {(write ? "write" : "read")} at ${address:X4} in mode 3: the PPU owns VRAM, the {(write ? "write is lost" : "read gives FF")}");
            else if (address is >= 0xFE00 and < 0xFEA0 && ppu.LcdOn && mode is 2 or 3 && m.IsNew(StrictKind.VideoWriteWhileDrawing, 0, address))
                m.Report(StrictKind.VideoWriteWhileDrawing, 0, address, $"OAM {(write ? "write" : "read")} at ${address:X4} in mode {mode}: the PPU owns OAM (use OAM DMA, or wait for mode 0 or 1)");
            else if (address is 0xFF69 or 0xFF6B && write && gb.CgbMode && ppu.LcdOn && mode == 3 && m.IsNew(StrictKind.VideoWriteWhileDrawing, 0, address))
                m.Report(StrictKind.VideoWriteWhileDrawing, 0, address, $"palette write (${address:X4}) in mode 3: colour RAM is locked, the write is lost");
            else if (address is >= 0xFEA0 and < 0xFF00 && m.IsNew(StrictKind.OpenBusRead, 0, address))
                m.Report(StrictKind.OpenBusRead, 0, address, $"{(write ? "write to" : "read of")} ${address:X4}: FEA0-FEFF is not usable, models answer differently");
            else if (address < 0x8000 && write && gb.Cart is RomOnly && m.IsNew(StrictKind.RomWrite, 0, address))
                m.Report(StrictKind.RomWrite, 0, address, $"write of ${value:X2} to ROM at ${address:X4}: a cartridge without an MBC has no registers");
            else if (address is >= 0xA000 and < 0xC000 && gb.Cart is { RamAnswers: false } && m.IsNew(StrictKind.MapperMisuse, 0, address))
                m.Report(StrictKind.MapperMisuse, 0, address, $"cartridge RAM {(write ? "write" : "read")} at ${address:X4} while it is disabled (write $0A to 0000-1FFF first){(gb.Cart.Ram.Length == 0 ? "; this cartridge has no RAM" : "")}");
        }

        public override void Frame(StrictMonitor m)
        {
            if (gb.Ppu.LcdOn && (gb.Ppu.Lcdc & 0x02) != 0) SpriteLines(m, gb, GbPpu.Height, 10, "PPU"); // sprites on (LCDC bits 7 and 1)
        }
    }
}
