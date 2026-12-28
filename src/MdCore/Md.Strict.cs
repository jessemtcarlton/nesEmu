using NesCore.Inspect.Strict;

namespace MdCore;

// Strict-hardware rules of the Mega Drive (NesCore.Inspect.Strict). Sources: the Sega Genesis Technical Overview's "Z80 control"
// (the 68000 reaches A00000-A0FFFF only after asking for the Z80's bus at A11100), its address map (ROM at 000000-3FFFFF), the
// M68000 Programmer's Reference Manual (a word or long access at an odd address is an address error) and the VDP chapter (20 sprites
// a line in 40-cell mode, 16 in 32-cell, of the sprites reached through the link list). A write to ROM, which nothing takes, is
// information. Reading these changes nothing.
public sealed partial class Md : IStrictHardware
{
    public StrictRules CreateStrictRules() => new MdStrictRules(this);

    sealed class MdStrictRules(Md md) : StrictRules
    {
        // the 68000's 64 KiB work RAM; the Z80's 8 KiB
        public override int RamSize(int cpu) => cpu == 0 ? 0x10000 : cpu == 1 ? 0x2000 : 0;

        public override long RamIndex(int cpu, long address) => cpu switch
        {
            0 => address >= 0xE00000 ? address & 0xFFFF : -1,
            1 => address < 0x4000 ? address & 0x1FFF : -1,
            _ => -1,
        };

        public override void Access(StrictMonitor m, int cpu, long address, int value, bool write, int size)
        {
            if (cpu != 0) return;
            if (size > 1 && (address & 1) != 0 && m.IsNew(StrictKind.Misaligned, 0, address))
                m.Report(StrictKind.Misaligned, 0, address, $"{size * 8}-bit {(write ? "write" : "read")} at odd address ${address:X6}: an address error on the 68000");
            if (address is >= 0xA00000 and < 0xA10000 && !md._z80BusReq && !md._z80Reset && m.IsNew(StrictKind.MapperMisuse, 0, address))
                m.Report(StrictKind.MapperMisuse, 0, address, $"{(write ? "write to" : "read of")} the Z80 area at ${address:X6} without the Z80's bus (write $0100 to A11100 and wait first)");
            if (write && address < 0x400000 && address < md._rom.Length && !InSave(address) && !(md.Cart?.Ssf2Mapper ?? false) && m.IsNew(StrictKind.RomWrite, 0, address))
                m.Report(StrictKind.RomWrite, 0, address, $"write of ${value:X} to ROM at ${address:X6}: the cartridge has nothing there to take it, the write does nothing", info: true);
        }

        bool InSave(long address) => md.Cart is { } c && c.Save != MdSaveKind.None && address >= c.SaveStart && address <= c.SaveEnd;

        // only the sprites of the link list: the VDP follows the links from sprite 0 and never looks at the others
        readonly Func<int, bool> _listed = md.Vdp.InspectListed;

        public override void Frame(StrictMonitor m)
        {
            if (md.Vdp.DisplayOn) SpriteLines(m, md, md.FrameHeight, md.FrameWidth >= 320 ? 20 : 16, "VDP", _listed); // display enabled (VDP register 1 bit 6)
        }
    }
}
