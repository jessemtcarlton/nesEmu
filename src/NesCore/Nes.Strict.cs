using NesCore.Inspect.Cpu;
using NesCore.Inspect.Strict;

namespace NesCore;

// Strict-hardware rules of the NES (NesCore.Inspect.Strict) and its ROM banking for bank-aware symbols. Reading these changes
// nothing. Sources: the NESdev wiki's "PPU registers" (writes to $2004 and $2007 while rendering corrupt OAM and the address;
// $2000/$2001/$2003/$2005/$2006 are write only), "Open bus behavior", "APU DMC" (the DMC's DMA fetch re-reads $4016/$4017 and
// $2007 on the 2A03) and "PPU sprite evaluation" (eight sprites a line).
public sealed partial class Nes : IStrictHardware, IRomMapping
{
    /// <summary>The PRG ROM offset the CPU reads at <paramref name="address"/> now (-1 below $8000 or with no game).</summary>
    public long RomOffsetOf(int cpu, long address) => !IsLoaded || address is < 0x8000 or > 0xFFFF ? -1 : Mapper.CpuToPrgOffset((ushort)address);

    public StrictRules CreateStrictRules() => new NesStrictRules(this);

    sealed class NesStrictRules(Nes nes) : StrictRules
    {
        public override int RamSize(int cpu) => cpu == 0 ? 0x800 : 0;
        public override long RamIndex(int cpu, long address) => cpu == 0 && address < 0x2000 ? address & 0x7FF : -1;

        bool Drawing
        {
            get
            {
                var p = nes.Ppu;
                if ((p.Mask & 0x18) == 0) return false;
                int lines = nes.Region == Region.Ntsc ? 262 : 312;
                return p.Scanline < 240 || p.Scanline >= lines - 1;
            }
        }

        public override void Access(StrictMonitor m, int cpu, long address, int value, bool write, int size)
        {
            bool dummy = !write && DummyRead(cpu, address);
            if (!write && address is >= 0x100 and < 0x200) _stackReads++;
            if (dummy) return; // a bus cycle whose value the program never sees: not an open-bus or DMA-race read
            if (address is >= 0x2000 and < 0x4000)
            {
                int reg = (int)(address & 7);
                if (write && reg is 4 or 7 && Drawing && m.IsNew(StrictKind.VideoWriteWhileDrawing, 0, 0x2000 + reg))
                    m.Report(StrictKind.VideoWriteWhileDrawing, 0, 0x2000 + reg, reg == 7
                        ? "$2007 written while the PPU renders: the write goes to a garbled address (turn rendering off or wait for vblank)"
                        : "$2004 written while the PPU renders: OAM is corrupted (use OAM DMA in vblank)");
                else if (!write && reg is 0 or 1 or 3 or 5 or 6 && m.IsNew(StrictKind.OpenBusRead, 0, 0x2000 + reg))
                    m.Report(StrictKind.OpenBusRead, 0, 0x2000 + reg, $"read of ${0x2000 + reg:X4}, a write-only PPU register: the value is the PPU's open bus");
                if (!write && reg == 7 && nes.Apu.DmcBytesLeft > 0 && m.IsNew(StrictKind.DmaRace, 0, 0x2007))
                    m.Report(StrictKind.DmaRace, 0, 0x2007, "$2007 read while the DMC plays a sample: a DMC fetch can repeat the read and skip a byte");
                return;
            }
            if (address == 0x4014 && write && Drawing && m.IsNew(StrictKind.DmaRace, 0, 0x4014))
                m.Report(StrictKind.DmaRace, 0, 0x4014, "OAM DMA ($4014) while the PPU renders: the sprites being drawn are corrupted");
            if (!write && address is 0x4016 or 0x4017 && nes.Apu.DmcBytesLeft > 0 && m.IsNew(StrictKind.DmaRace, 0, address))
                m.Report(StrictKind.DmaRace, 0, address, $"controller read (${address:X4}) while the DMC plays a sample: a DMC fetch can clock the shift register twice (read the pad until two reads agree)", info: true);
            if (!write && address is >= 0x4000 and < 0x4015 && m.IsNew(StrictKind.OpenBusRead, 0, address))
                m.Report(StrictKind.OpenBusRead, 0, address, $"read of ${address:X4}, a write-only APU register: the value is open bus");
            if (!write && address is >= 0x6000 and < 0x8000 && nes.Cart is { HasPrgRam: false } && m.IsNew(StrictKind.OpenBusRead, 0, address))
                m.Report(StrictKind.OpenBusRead, 0, address, $"read of ${address:X4}: this board has no RAM at $6000-$7FFF, the value is open bus");
            if (write && address >= 0x8000 && nes.Cart is { MapperNumber: 0 } && m.IsNew(StrictKind.RomWrite, 0, address))
                m.Report(StrictKind.RomWrite, 0, address, $"write of ${value:X2} to ROM at ${address:X4}: NROM has no registers there, the write does nothing (bank switching code on the wrong board?)", info: true);
        }

        public override void Frame(StrictMonitor m)
        {
            if ((nes.Ppu.Mask & 0x10) != 0) SpriteLines(m, nes, 240, 8, "PPU"); // sprites shown (PPUMASK bit 4)
        }

        // the 6502's dummy reads (the NESdev wiki's "6502 cycle times" and the MOS hardware manual's cycle tables): bus cycles whose
        // value the program never sees. JSR, RTS, RTI, PLA and PLP read the stack at S once before their real work. The indexed and
        // indirect modes read before the index's carry is added: abs,X and abs,Y at the address with the carry left out (the target
        // itself when no page is crossed; a store, and a read crossing a page, never use that value), zp,X and zp,Y the zero-page
        // base, (zp),Y like abs,Y. A store reads nothing of its target. The operand and pointer fetches are real reads.
        int _op = -1, _stackReads;
        long _pc = -1, _ea = -1, _ptr0 = -1, _ptr1 = -1;
        bool _indexed, _store;

        public override void Exec(StrictMonitor m, int cpu, long pc)
        {
            _op = nes.Peek((ushort)pc);
            _stackReads = 0;
            _pc = pc;
            _ptr0 = _ptr1 = -1;
            char mode = Cpu.ModeOf((byte)_op);
            _indexed = mode is 'b' or 'c' or 'd' or 'e' or 'f' or 'g' or 'h' or 's' or 't';
            _store = (_op & 0xE0) == 0x80; // STA, STX, STY, SAX and the SH* stores: every one with an indexed mode is a store
            if (!_indexed) { _ea = -1; return; }
            var c = nes.Cpu;
            int lo = nes.Peek((ushort)(pc + 1)), abs = lo | nes.Peek((ushort)(pc + 2)) << 8;
            switch (mode)
            {
                case 'b' or 'c': _ea = (abs + c.X) & 0xFFFF; break;
                case 'd' or 'e': _ea = (abs + c.Y) & 0xFFFF; break;
                case 's': _ea = (lo + c.X) & 0xFF; break;
                case 't': _ea = (lo + c.Y) & 0xFF; break;
                case 'f':
                    _ptr0 = (lo + c.X) & 0xFF; _ptr1 = (lo + c.X + 1) & 0xFF;
                    _ea = nes.Peek((ushort)_ptr0) | nes.Peek((ushort)_ptr1) << 8;
                    break;
                default: // (zp),Y
                    _ptr0 = lo; _ptr1 = (lo + 1) & 0xFF;
                    _ea = ((nes.Peek((ushort)_ptr0) | nes.Peek((ushort)_ptr1) << 8) + c.Y) & 0xFFFF;
                    break;
            }
        }

        public override bool DummyRead(int cpu, long address)
        {
            if (address is >= 0x100 and < 0x200 && _stackReads == 0 && _op is 0x20 or 0x60 or 0x40 or 0x68 or 0x28) return true;
            if (!_indexed || address == _ptr0 || address == _ptr1 || (address >= _pc && address <= _pc + 2)) return false;
            return _store || address != _ea;
        }
    }
}
