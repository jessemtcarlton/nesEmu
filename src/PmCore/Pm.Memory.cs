namespace PmCore;

// The 24-bit bus (Memory Map): BIOS 000000h-000FFFh, RAM 001000h-001FFFh, registers 002000h-0020FFh, the cartridge from 002100h
// (21 lines: everything from 200000h up mirrors it). Registers not in the register map read as open bus (the last byte on the
// data bus); the ones marked "returns 0" read 0.
public sealed partial class Pm
{
    internal byte CpuRead(uint a)
    {
        byte v = a switch
        {
            < 0x1000 => _bios[a],
            < 0x2000 => _ram[a - 0x1000],
            < 0x2100 => ReadIo((int)(a & 0xFF), false),
            _ => _rom[(int)(a & 0x1FFFFF) & _romMask],
        };
        _openBus = v;
        return v;
    }

    internal void CpuWrite(uint a, byte v)
    {
        _openBus = v;
        if (a < 0x1000) return;
        if (a < 0x2000) _ram[a - 0x1000] = v;
        else if (a < 0x2100) WriteIo((int)(a & 0xFF), v);
    }

    /// <summary>A byte of the bus without side effects (debuggers, RAM viewers, the PRC's reads).</summary>
    public byte Peek(uint address)
    {
        address &= 0xFFFFFF;
        return address switch
        {
            < 0x1000 => _bios[address],
            < 0x2000 => _ram[address - 0x1000],
            < 0x2100 => ReadIo((int)(address & 0xFF), true),
            _ => _rom.Length == 0 ? (byte)0 : _rom[(int)(address & 0x1FFFFF) & _romMask],
        };
    }

    /// <summary>Writes a byte as the CPU would.</summary>
    public void Poke(uint address, byte value) => CpuWrite(address & 0xFFFFFF, value);

    byte ReadIo(int r, bool peek)
    {
        switch (r)
        {
            case 0x00: case 0x01: case 0x02: return _io[r];
            case 0x08: return (byte)(_io[r] & 1);
            case 0x09: return (byte)_seconds;
            case 0x0A: return (byte)(_seconds >> 8);
            case 0x0B: return (byte)(_seconds >> 16);
            case 0x10: return (byte)(_io[r] & ~0x20); // battery never low
            case >= 0x18 and <= 0x1D: return _io[r];
            case >= 0x20 and <= 0x26: return _io[r];
            case >= 0x27 and <= 0x2A: return _irqActive[r - 0x27];
            case >= 0x30 and <= 0x3F: case >= 0x48 and <= 0x4F: return ReadTimer(r);
            case 0x40: return (byte)(_io[r] & 1);
            case 0x41: return _count256;
            case 0x44: case 0x45: case 0x46: case 0x47: case 0x50: case 0x51: case 0x54: case 0x55: case 0x62: return _io[r];
            case 0x52:
                if (!peek) _polled = true;
                return (byte)~_buttons;
            case 0x53: return (byte)(_io[r] & ~2); // CARD_N low: a cartridge is in
            case 0x60: return _io[r];
            case 0x61: return IoPortRead();
            case 0x70: case 0x71: return _io[r];
            case 0x80: case >= 0x82 and <= 0x89: return _io[r];
            case 0x81: return (byte)(_prcFrame << 4 | (_io[r] & 0x0F));
            case 0x8A: return _prcCount;
            case >= 0x8B and <= 0x8F: case >= 0xF0 and <= 0xF7: return 0;
            case 0xFE: return LcdStatus();
            case 0xFF: return LcdReadData(peek);
            default: return _openBus;
        }
    }

    void WriteIo(int r, byte v)
    {
        switch (r)
        {
            case 0x00: case 0x01: case 0x02: case 0x10: _io[r] = v; break;
            case 0x08:
                if ((v & 2) != 0) _seconds = 0;
                _io[r] = (byte)(v & 1);
                break;
            case >= 0x18 and <= 0x1D: _io[r] = v; break;
            case >= 0x20 and <= 0x26: _io[r] = v; UpdateIrq(); break;
            case >= 0x27 and <= 0x2A: _irqActive[r - 0x27] &= (byte)~v; UpdateIrq(); break;
            case >= 0x30 and <= 0x3F: case >= 0x48 and <= 0x4F: WriteTimer(r, v); break;
            case 0x40:
                if ((v & 2) != 0) _count256 = 0;
                _io[r] = (byte)(v & 1);
                break;
            case 0x44: case 0x45: case 0x46: case 0x47: case 0x50: case 0x51: case 0x54: case 0x55: case 0x62: case 0x53:
                _io[r] = v;
                break;
            case 0x60: case 0x61: _io[r] = v; IoPortChanged(); break;
            case 0x70: case 0x71: _io[r] = v; break;
            case >= 0x80 and <= 0x89: WritePrc(r, v); break;
            case 0xFE: LcdCommand(v); break;
            case 0xFF: LcdWriteData(v); break;
        }
    }
}
