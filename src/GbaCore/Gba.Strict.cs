using NesCore.Inspect.Strict;

namespace GbaCore;

// Strict-hardware rules of the Game Boy Advance (NesCore.Inspect.Strict). Sources: GBATEK "GBA Memory Map" (unused areas read as
// open bus; the BIOS reads back its last fetched opcode when read from outside it), "ARM CPU Memory Alignments" (a misaligned LDR
// rotates, a misaligned STR and the halfword forms drop the low bits), "GBA LCD VRAM Overview" / "LCD OBJ - OAM Attributes" (8-bit
// writes to palette RAM and background VRAM are written to both bytes of the halfword; to OAM and object VRAM they are ignored).
// A write to ROM (ignored) and a read of the BIOS from outside it (a fixed value the console always gives) are information. Work
// RAM written by DMA or the built-in BIOS counts as written. Reading these changes nothing.
public sealed partial class Gba : IStrictHardware
{
    public StrictRules CreateStrictRules() => new GbaStrictRules(this);

    sealed class GbaStrictRules : StrictRules
    {
        readonly Gba _gba;
        StrictMonitor? _m;

        public GbaStrictRules(Gba gba)
        {
            _gba = gba;
            gba.StrictWrote = Wrote; // DMA and the built-in BIOS's routines (CpuSet, the decompressors) write work RAM too
        }

        void Wrote(uint address, int size) { if (_m != null && RamIndex(0, address) is var r and >= 0) _m.MarkWritten(0, r, size); }

        // the built-in BIOS's emulator traps are undefined ARM opcodes by design (GbaBios.TrapBase)
        public override bool IsIllegalAt(int cpu, long pc, string text) => !(_gba.BuiltInBios && pc < GbaBios.Size) && IsIllegal(text);

        public override void Exec(StrictMonitor m, int cpu, long pc) => _m = m;

        public override void Detach() { if (_gba.StrictWrote == Wrote) _gba.StrictWrote = null; }

        // 256 KiB EWRAM, then 32 KiB IWRAM
        public override int RamSize(int cpu) => 0x40000 + 0x8000;

        public override long RamIndex(int cpu, long address) => (address >> 24) switch
        {
            2 => address & 0x3FFFF,
            3 => 0x40000 + (address & 0x7FFF),
            _ => -1,
        };

        public override void Access(StrictMonitor m, int cpu, long address, int value, bool write, int size)
        {
            _m = m;
            long region = address >> 24 & 0xFF;
            if (size > 1 && (address & (size - 1)) != 0 && m.IsNew(StrictKind.Misaligned, 0, address))
                m.Report(StrictKind.Misaligned, 0, address, $"{size * 8}-bit {(write ? "write" : "read")} at ${address:X8}, not a multiple of {size}: the ARM {(write || size == 2 ? "drops the low bits of the address" : "rotates the word read")}");
            if (write && size == 1 && region is 5 or 6 or 7 && m.IsNew(StrictKind.Misaligned, 0, address))
                m.Report(StrictKind.Misaligned, 0, address, $"8-bit write to {(region == 5 ? "palette RAM" : region == 6 ? "VRAM" : "OAM")} at ${address:X8}: {(region == 7 || (region == 6 && (address & 0x1FFFF) >= 0x10000) ? "ignored by the hardware" : "written to both bytes of the halfword")}");
            if (write && region is >= 8 and <= 0x0D && !(address is >= 0x080000C4 and <= 0x080000C9) && region != 0x0D && m.IsNew(StrictKind.RomWrite, 0, address))
                m.Report(StrictKind.RomWrite, 0, address, $"write to cartridge ROM at ${address:X8}: nothing takes it (only the GPIO port at 080000C4-C9 and EEPROM at 0D000000 take writes)", info: true);
            if (!write && (region == 1 || (region == 0 && address >= 0x4000) || region >= 0x10) && m.IsNew(StrictKind.OpenBusRead, 0, address))
                m.Report(StrictKind.OpenBusRead, 0, address, $"read of ${address:X8}: nothing answers there, the value is the last prefetched opcode");
            else if (!write && region == 0 && address < 0x4000 && m.CurrentPc(0) >= 0x4000 && m.IsNew(StrictKind.OpenBusRead, 0, address))
                m.Report(StrictKind.OpenBusRead, 0, address, $"read of the BIOS at ${address:X8} from code outside it: the BIOS answers with its last fetched opcode (a null pointer?)", info: true);
        }
    }
}
