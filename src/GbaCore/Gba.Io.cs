namespace GbaCore;

/// <summary>
/// The I/O registers at 0x04000000 (GBATEK "GBA I/O Map"): reads and writes of 8, 16 and 32 bits are done as halfword
/// accesses with a byte mask, dispatched to the PPU, the sound unit, DMA, the timers and the system registers. Write-only and
/// unused registers read as GBATEK "Reading from Unused or Write-Only I/O Ports" describes: zero when the other half of the
/// 32-bit word is readable, otherwise open bus.
/// </summary>
public sealed partial class Gba
{
    /// <summary>Stored values of the registers that are kept as written (serial ports, unused bits, POSTFLG...).</summary>
    readonly ushort[] _io = new ushort[0x200];
    ushort _waitcnt;
    uint _memCtrl = 0x0D000020;
    byte _postflg;

    /// <summary>Readable bits of each halfword register at 0x000-0x3FE (0 = write-only or unused).</summary>
    static readonly ushort[] ReadMask = BuildReadMask();

    static ushort[] BuildReadMask()
    {
        var m = new ushort[0x200];
        void S(int addr, ushort mask) => m[addr >> 1] = mask;
        S(0x000, 0xFFFF); S(0x002, 0x0001); S(0x004, 0xFF3F); S(0x006, 0x00FF);
        S(0x008, 0xDFFF); S(0x00A, 0xDFFF); S(0x00C, 0xFFFF); S(0x00E, 0xFFFF);
        S(0x048, 0x3F3F); S(0x04A, 0x3F3F); S(0x050, 0x3FFF); S(0x052, 0x1F1F);
        S(0x060, 0x007F); S(0x062, 0xFFC0); S(0x064, 0x4000); S(0x068, 0xFFC0); S(0x06C, 0x4000);
        S(0x070, 0x00E0); S(0x072, 0xE000); S(0x074, 0x4000); S(0x078, 0xFF00); S(0x07C, 0x40FF);
        S(0x080, 0xFF77); S(0x082, 0x770F); S(0x084, 0x008F); S(0x088, 0xC3FE);
        for (int a = 0x90; a < 0xA0; a += 2) S(a, 0xFFFF);
        S(0x0BA, 0xF7E0); S(0x0C6, 0xF7E0); S(0x0D2, 0xF7E0); S(0x0DE, 0xFFE0);
        for (int a = 0x100; a < 0x110; a += 2) S(a, (a & 2) == 0 ? (ushort)0xFFFF : (ushort)0x00C7);
        for (int a = 0x120; a < 0x12C; a += 2) S(a, 0xFFFF);
        S(0x130, 0x03FF); S(0x132, 0xC3FF); S(0x134, 0xC1FF); S(0x140, 0x0047);
        for (int a = 0x150; a < 0x15A; a += 2) S(a, 0xFFFF);
        S(0x200, 0x3FFF); S(0x202, 0x3FFF); S(0x204, 0x5FFF); S(0x208, 0x0001); S(0x300, 0x0001);
        return m;
    }

    /// <summary>Registers inside the 32-bit word of a readable one that read as zero (unused halves of readable words).</summary>
    static bool HalfExists(int index) => ReadMask[index] != 0;

    void ResetIo()
    {
        Array.Clear(_io);
        _ie = _if = 0; _ime = false;
        _waitcnt = 0; SetWaitcnt(0);
        _memCtrl = 0x0D000020; SetMemoryControl(_memCtrl);
        _postflg = 0;
        _keycnt = 0;
        _io[0x134 >> 1] = 0x8000; // RCNT: general purpose mode after reset
    }

    uint IoRead32(uint a)
    {
        uint off = a & 0xFFFFFF;
        if ((off & 0xFFFC) == 0x800) return _memCtrl;
        if (off >= 0x400) return OpenBus();
        int i = (int)(off >> 1);
        if (ReadMask[i] == 0 && ReadMask[i + 1] == 0) return OpenBus();
        return IoRead16Raw(off) | (uint)IoRead16Raw(off + 2) << 16;
    }

    uint IoRead16(uint a)
    {
        uint off = a & 0xFFFFFF;
        if ((off & 0xFFFC) == 0x800) return _memCtrl >> (int)((off & 2) * 8) & 0xFFFF;
        if (off >= 0x400) return OpenBus() >> (int)((a & 2) * 8) & 0xFFFF;
        int i = (int)(off >> 1);
        if (!HalfExists(i) && !HalfExists(i ^ 1)) return OpenBus() >> (int)((a & 2) * 8) & 0xFFFF;
        return IoRead16Raw(off);
    }

    uint IoRead8(uint a) => IoRead16(a & ~1u) >> (int)((a & 1) * 8) & 0xFF;

    /// <summary>A register's value as the CPU reads it (no open bus; zero for write-only).</summary>
    ushort IoRead16Raw(uint off)
    {
        int i = (int)(off >> 1);
        ushort mask = ReadMask[i];
        if (mask == 0) return 0;
        switch (off)
        {
            case < 0x060: return (ushort)(Ppu.ReadRegister((int)off) & mask);
            case < 0x0B0:
                Apu.CatchUp(_now);
                return (ushort)(Apu.ReadRegister((int)off) & mask);
            case < 0x100: return (ushort)(DmaRead((int)off) & mask);
            case < 0x110: return (off & 2) == 0 ? TimerCounter((int)(off - 0x100) >> 2) : (ushort)(_io[i] & mask);
            case 0x130:
                _keyPolled = true;
                return (ushort)(~_buttons & 0x3FF);
            case 0x132: return _keycnt;
            case 0x200: return _ie;
            case 0x202: return _if;
            case 0x204: return (ushort)(_waitcnt & mask);
            case 0x208: return _ime ? (ushort)1 : (ushort)0;
            case 0x300: return _postflg;
            default: return (ushort)(_io[i] & mask);
        }
    }

    /// <summary>The stored value of a register for debugger views (no side effects).</summary>
    ushort IoPeek16(uint a)
    {
        uint off = a & 0x3FE;
        return off switch
        {
            < 0x060 => Ppu.ReadRegister((int)off),
            < 0x0B0 => Apu.ReadRegister((int)off),
            0x130 => (ushort)(~_buttons & 0x3FF),
            0x200 => _ie,
            0x202 => _if,
            0x204 => _waitcnt,
            0x208 => _ime ? (ushort)1 : (ushort)0,
            _ => _io[off >> 1],
        };
    }

    void IoWrite8(uint a, byte v)
    {
        uint off = a & 0xFFFFFF;
        // HALTCNT is a byte register next to POSTFLG
        if (off == 0x301) { Halt(v); return; }
        if (off == 0x300) { _postflg = (byte)(v & 1); return; }
        ushort mask = (a & 1) == 0 ? (ushort)0x00FF : (ushort)0xFF00;
        ushort val = (a & 1) == 0 ? v : (ushort)(v << 8);
        IoWrite16(a & ~1u, val, mask);
    }

    /// <summary>Writes the bits of <paramref name="mask"/> of a halfword register (an 8-bit write sets one byte's mask).</summary>
    void IoWrite16(uint a, ushort v, ushort mask)
    {
        uint off = a & 0xFFFFFF;
        if ((off & 0xFFFC) == 0x800)
        {
            int shift = (int)((off & 2) * 8);
            uint m = (uint)mask << shift;
            _memCtrl = (_memCtrl & ~m) | ((uint)v << shift & m);
            SetMemoryControl(_memCtrl);
            return;
        }
        if (off >= 0x400) return;
        int i = (int)(off >> 1);
        // the registers kept outside _io merge an 8-bit write with their own value (a byte write leaves the other byte alone:
        // Konchuu Monster sets IE's upper byte with STRB, which must keep VBlank and serial on)
        ushort cur = off switch
        {
            0x132 => _keycnt,
            0x200 => _ie,
            0x204 => _waitcnt,
            0x208 => _ime ? (ushort)1 : (ushort)0,
            _ => _io[i],
        };
        ushort merged = (ushort)((cur & ~mask) | (v & mask));
        switch (off)
        {
            case < 0x060:
                _io[i] = merged;
                Ppu.WriteRegister((int)off, merged, mask, _now);
                return;
            case < 0x0B0:
                Apu.CatchUp(_now);
                Apu.WriteRegister((int)off, v, mask);
                return;
            case < 0x0E0:
                _io[i] = merged;
                DmaWrite((int)off, merged);
                return;
            case >= 0x100 and < 0x110:
                TimerWrite((int)(off - 0x100), merged, _io[i]);
                _io[i] = merged;
                return;
            case 0x128:
                _io[i] = merged;
                SerialControl();
                return;
            case 0x132:
                _keycnt = (ushort)(merged & 0xC3FF);
                CheckKeypadIrq();
                return;
            case 0x200:
                _ie = (ushort)(merged & 0x3FFF);
                UpdateIrq();
                return;
            case 0x202:
                // writing 1 acknowledges a request
                _if &= (ushort)~(v & mask);
                UpdateIrq();
                return;
            case 0x204:
                _waitcnt = (ushort)(merged & 0x5FFF);
                SetWaitcnt(_waitcnt);
                return;
            case 0x208:
                _ime = (merged & 1) != 0;
                UpdateIrq();
                return;
            case 0x300:
                if ((mask & 0xFF) != 0) _postflg = (byte)(v & 1);
                if ((mask & 0xFF00) != 0) Halt((byte)(v >> 8));
                return;
            default:
                _io[i] = merged;
                return;
        }
    }

    /// <summary>HALTCNT: bit 7 clear = halt until (IE AND IF) != 0; set = stop (taken as halt: video and sound keep running).</summary>
    void Halt(byte v)
    {
        _ = v;
        if ((_ie & _if & 0x3FFF) == 0) Cpu.Halted = true;
    }

    /// <summary>SIOCNT written: a transfer that is started completes at once as if no other GBA were connected (the link cable
    /// is not emulated): received data reads as all ones, and the serial IRQ fires if enabled.</summary>
    void SerialControl()
    {
        int i = 0x128 >> 1;
        ushort cnt = _io[i];
        if ((cnt & 0x80) == 0) return;
        bool multi = (_io[0x134 >> 1] & 0x8000) == 0 && (cnt & 0x2000) != 0;
        if (multi)
        {
            // multiplayer: this GBA is the only one; slots of absent players read FFFF
            _io[0x120 >> 1] = _io[0x12A >> 1];
            _io[0x122 >> 1] = 0xFFFF; _io[0x124 >> 1] = 0xFFFF; _io[0x126 >> 1] = 0xFFFF;
        }
        else
        {
            // normal mode: with the internal clock the bits shift out and ones shift in; with an external clock nothing happens
            if ((cnt & 1) == 0) return;
            if ((cnt & 0x1000) != 0) { _io[0x120 >> 1] = 0xFFFF; _io[0x122 >> 1] = 0xFFFF; }
            else _io[0x12A >> 1] = 0xFFFF;
        }
        _io[i] = (ushort)(cnt & ~0x80);
        if ((cnt & 0x4000) != 0) RaiseIrq(IrqSerial);
    }
}
