namespace MdCore;

/// <summary>
/// The two-wire serial EEPROM of Sega's save cartridges (an X24C01: 128 bytes, the 7-bit word address and the read / write bit
/// in the first byte after the start condition, no device address; four-byte write pages). Bits are taken on SCL's rising edge
/// and the chip changes its SDA output while SCL is low; it pulls SDA low to acknowledge each byte it takes. Start = SDA falling
/// while SCL is high, stop = SDA rising while SCL is high. Writes complete at once. Source: the X24C01 data sheet (Xicor), as
/// summarised on plutiedev.com "Saving: EEPROM" (docs/cleanroom/MDCORE.md).
/// </summary>
public sealed class MdEeprom
{
    /// <summary>The 128 bytes (the battery save); erased to FFh.</summary>
    public readonly byte[] Data = new byte[128];
    bool _scl = true, _sda = true, _out = true;
    // 0 idle, 1 receiving the address byte, 2 its acknowledge, 3 receiving data, 4 its acknowledge, 5 sending data, 6 the
    // master's acknowledge
    int _phase;
    int _bits, _shift, _addr;
    bool _read;

    public MdEeprom() => Clear();

    /// <summary>An erased chip.</summary>
    public void Clear() { Array.Fill(Data, (byte)0xFF); Reset(); }

    public void Reset()
    {
        _scl = _sda = _out = true;
        _phase = _bits = _shift = _addr = 0;
        _read = false;
    }

    /// <summary>The SDA line as the console reads it (the chip's output wired with the console's).</summary>
    public byte Read() => (byte)(_out && _sda ? 1 : 0);

    /// <summary>The console drives SCL and SDA.</summary>
    public void Write(bool scl, bool sda)
    {
        if (scl && _scl && sda != _sda)
        {
            if (!sda) { _phase = 1; _bits = 0; _shift = 0; _out = true; }   // start
            else { _phase = 0; _out = true; }                               // stop
        }
        else if (scl && !_scl) Rise(sda);
        else if (!scl && _scl) Fall();
        _scl = scl;
        _sda = sda;
        _addr &= 0x7F;
    }

    void Rise(bool sda)
    {
        switch (_phase)
        {
            case 1:
            case 3:
                _shift = (_shift << 1 | (sda ? 1 : 0)) & 0xFF;
                _bits++;
                break;
            case 6:
                // a master that does not acknowledge ends the read
                if (sda) _phase = 0;
                break;
        }
    }

    void Fall()
    {
        switch (_phase)
        {
            case 1:
                if (_bits == 8)
                {
                    _addr = _shift >> 1;
                    _read = (_shift & 1) != 0;
                    _phase = 2;
                    _out = false;
                }
                break;
            case 2:
                if (_read) { _phase = 5; _shift = Data[_addr]; _bits = 0; _out = (_shift & 0x80) != 0; }
                else { _phase = 3; _bits = 0; _shift = 0; _out = true; }
                break;
            case 3:
                if (_bits == 8)
                {
                    Data[_addr] = (byte)_shift;
                    _addr = (_addr & ~3) | ((_addr + 1) & 3);
                    _phase = 4;
                    _out = false;
                }
                break;
            case 4:
                _phase = 3; _bits = 0; _shift = 0; _out = true;
                break;
            case 5:
                _bits++;
                if (_bits == 8) { _phase = 6; _out = true; }
                else _out = (_shift << _bits & 0x80) != 0;
                break;
            case 6:
                _addr = (_addr + 1) & 0x7F;
                _phase = 5; _shift = Data[_addr]; _bits = 0; _out = (_shift & 0x80) != 0;
                break;
        }
    }

    /// <summary>Values a save state could carry that the chip indexes with.</summary>
    public bool IsConsistent() => Data.Length == 128 && _phase is >= 0 and <= 6 && _addr is >= 0 and < 128 && _bits is >= 0 and <= 8;
}
