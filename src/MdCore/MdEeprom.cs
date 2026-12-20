namespace MdCore;

/// <summary>
/// The two-wire serial EEPROMs of Mega Drive save cartridges. Mode 1 (X24C01, 128 bytes): the 7-bit word address and the read /
/// write bit in the first byte after the start condition, no device address, four-byte write pages. Mode 2 (24C02-24C16, 256
/// bytes to 2 KB): a device byte 1010 b b b R (on the larger chips the b bits are the address's top bits), then one word address
/// byte; 8- or 16-byte pages. Mode 3 (24C64, 8 KB): the device byte, then two address bytes; 32-byte pages. Bits are taken on
/// SCL's rising edge and the chip changes its SDA output while SCL is low; it pulls SDA low to acknowledge each byte it takes.
/// Start = SDA falling while SCL is high, stop = SDA rising while SCL is high. Writes complete at once. Sources: the X24C01 and
/// 24Cxx data sheets; the per-game chip and wiring list in docs/cleanroom/MDCORE.md.
/// </summary>
public sealed class MdEeprom
{
    /// <summary>The chip's bytes (the battery save); erased to FFh.</summary>
    public byte[] Data = new byte[128];
    int _mode = 1, _page = 4;
    bool _scl = true, _sda = true, _out = true;
    // 0 idle, 1 receiving a byte, 2 its acknowledge, 3 sending a byte, 4 the console's acknowledge
    int _phase;
    // what the received byte is: 0 mode 1's address byte, 1 a device byte, 2 an address's high byte, 3 its low byte, 4 data
    int _expect;
    int _bits, _shift, _addr, _block;
    bool _read;

    public MdEeprom() => Clear();

    /// <summary>Sets the chip: its size and addressing mode (1-3).</summary>
    public void Configure(int size, int mode)
    {
        if (size is not (128 or 256 or 512 or 1024 or 2048 or 8192) || mode is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(size));
        Data = new byte[size];
        _mode = mode;
        _page = size switch { 128 => 4, 256 => 8, 8192 => 32, _ => 16 };
        Clear();
    }

    /// <summary>An erased chip.</summary>
    public void Clear() { Array.Fill(Data, (byte)0xFF); Reset(); }

    public void Reset()
    {
        _scl = _sda = _out = true;
        _phase = _bits = _shift = _addr = _expect = _block = 0;
        _read = false;
    }

    /// <summary>The SDA line as the console reads it (the chip's output wired with the console's).</summary>
    public byte Read() => (byte)(_out && _sda ? 1 : 0);

    /// <summary>The console drives SCL and SDA.</summary>
    public void Write(bool scl, bool sda)
    {
        if (scl && _scl && sda != _sda)
        {
            if (!sda) { _phase = 1; _expect = _mode == 1 ? 0 : 1; _bits = 0; _shift = 0; _out = true; } // start
            else { _phase = 0; _out = true; }                                                           // stop
        }
        else if (scl && !_scl) Rise(sda);
        else if (!scl && _scl) Fall();
        _scl = scl;
        _sda = sda;
    }

    void Rise(bool sda)
    {
        if (_phase == 1) { _shift = (_shift << 1 | (sda ? 1 : 0)) & 0xFF; _bits++; }
        else if (_phase == 4 && sda) _phase = 0; // a console that does not acknowledge ends the read
    }

    void Fall()
    {
        int mask = Data.Length - 1;
        switch (_phase)
        {
            case 1:
                if (_bits < 8) break;
                switch (_expect)
                {
                    case 0:
                        _addr = (_shift >> 1) & mask;
                        _read = (_shift & 1) != 0;
                        _expect = 4;
                        break;
                    case 1:
                        if ((_shift & 0xF0) != 0xA0) { _phase = 0; return; } // not addressed to a memory: no acknowledge
                        _read = (_shift & 1) != 0;
                        _block = (_shift >> 1) & 7;
                        _expect = _mode == 3 ? 2 : 3;
                        break;
                    case 2:
                        _addr = (_shift << 8) & mask;
                        _expect = 3;
                        break;
                    case 3:
                        _addr = (_mode == 3 ? (_addr & 0xFF00) | _shift : _block << 8 | _shift) & mask;
                        _expect = 4;
                        break;
                    default:
                        Data[_addr] = (byte)_shift;
                        _addr = (_addr & ~(_page - 1)) | ((_addr + 1) & (_page - 1));
                        break;
                }
                _phase = 2;
                _out = false;
                break;
            case 2:
                if (_read) { _phase = 3; _shift = Data[_addr]; _bits = 0; _out = (_shift & 0x80) != 0; }
                else { _phase = 1; _bits = 0; _shift = 0; _out = true; }
                break;
            case 3:
                _bits++;
                if (_bits == 8) { _phase = 4; _out = true; }
                else _out = (_shift << _bits & 0x80) != 0;
                break;
            case 4:
                _addr = (_addr + 1) & mask;
                _phase = 3; _shift = Data[_addr]; _bits = 0; _out = (_shift & 0x80) != 0;
                break;
        }
    }

    /// <summary>Values a save state could carry that the chip indexes with.</summary>
    public bool IsConsistent() => Data.Length is 128 or 256 or 512 or 1024 or 2048 or 8192 && _mode is >= 1 and <= 3
        && _page is 4 or 8 or 16 or 32 && _phase is >= 0 and <= 4 && _expect is >= 0 and <= 4 && _addr >= 0 && _addr < Data.Length
        && _bits is >= 0 and <= 8 && _block is >= 0 and <= 7;
}
