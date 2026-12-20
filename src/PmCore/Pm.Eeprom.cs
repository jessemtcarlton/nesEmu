using NesCore;

namespace PmCore;

// The I/O port (I/O Port; IO_DIR $60, IO_DATA $61): bit 0 IR transmit, 1 IR receive, 2 EEPROM data, 3 EEPROM clock, 4 rumble,
// 5 IR disable, 6 reads 1. A pin set to output drives its IO_DATA bit; an input reads the outside. The rumble motor runs while
// its pin drives 1. The IR port has no partner: its receiver reads idle (1).
//
// The EEPROM is a 24xx64-style 8 KiB serial EEPROM on an I2C bus (clock and open-drain data, pulled up): START (data falls while
// the clock is high), the device byte 1010xxxR, two address bytes (13 bits), then data bytes written into a 32-byte page, or
// (after a repeated START with R = 1) read out one after another while the master acknowledges; STOP ends. The EEPROM pulls
// data low to acknowledge each byte it receives. Writes take effect at once (the chip's write time is not modelled).
public sealed partial class Pm
{
    /// <summary>EEPROM size.</summary>
    public const int EepromSize = 0x2000;

    const int EeIdle = 0, EeDevice = 1, EeAddrHi = 2, EeAddrLo = 3, EeWrite = 4, EeRead = 5;

    readonly byte[] _eeprom = new byte[EepromSize];
    int _eeState, _eeBit, _eeAddr;
    byte _eeShift, _eeOutByte;
    /// <summary>The bus lines as last seen, the EEPROM's own data output (true = released), reading out, master acknowledged.</summary>
    bool _eeScl = true, _eeSda = true, _eeOut = true, _eeSending, _eeMasterAck;
    bool _rumble;

    /// <summary>The rumble motor runs (IO_DATA bit 4 driven high).</summary>
    public bool Rumble => _rumble;

    /// <summary>Raised on the emulation thread when <see cref="Rumble"/> changes (not while speculating).</summary>
    [field: NonState]
    public event Action<bool>? RumbleChanged;

    void ResetEeprom()
    {
        _eeState = EeIdle;
        _eeBit = 0;
        _eeShift = _eeOutByte = 0;
        _eeScl = _eeSda = _eeOut = true;
        _eeSending = _eeMasterAck = false;
    }

    bool SclLine => (_io[0x60] & 8) == 0 || (_io[0x61] & 8) != 0;
    bool SdaLine => ((_io[0x60] & 4) == 0 || (_io[0x61] & 4) != 0) && _eeOut;

    byte IoPortRead()
    {
        int dir = _io[0x60];
        int outside = 0x40 | 0x03 | (SdaLine ? 4 : 0) | (SclLine ? 8 : 0);
        return (byte)((_io[0x61] & dir) | (outside & ~dir));
    }

    void IoPortChanged()
    {
        EepromLines(SclLine, SdaLine);
        bool rumble = (_io[0x60] & _io[0x61] & 0x10) != 0;
        if (rumble == _rumble) return;
        _rumble = rumble;
        if (_specDepth == 0) RumbleChanged?.Invoke(rumble);
    }

    void EepromLines(bool scl, bool sda)
    {
        if (scl && _eeScl && sda != _eeSda)
        {
            if (!sda)
            {
                _eeState = EeDevice; // START (or repeated START)
                _eeBit = 0;
                _eeShift = 0;
                _eeSending = false;
            }
            else _eeState = EeIdle; // STOP
            _eeOut = true;
        }
        else if (scl && !_eeScl) EepromRise(sda);
        else if (!scl && _eeScl) EepromFall();
        _eeScl = scl;
        _eeSda = SdaLine;
    }

    void EepromRise(bool sda)
    {
        if (_eeState == EeIdle) return;
        if (_eeBit < 8)
        {
            if (!_eeSending) _eeShift = (byte)(_eeShift << 1 | (sda ? 1 : 0));
            _eeBit++;
        }
        else
        {
            if (_eeSending) _eeMasterAck = !sda;
            _eeBit = 9;
        }
    }

    void EepromFall()
    {
        if (_eeState == EeIdle) return;
        if (_eeBit == 8)
        {
            if (_eeSending) { _eeOut = true; return; } // let the master acknowledge
            if (EepromReceive(_eeShift)) _eeOut = false;
            else { _eeState = EeIdle; _eeOut = true; }
            return;
        }
        if (_eeBit == 9)
        {
            _eeBit = 0;
            _eeShift = 0;
            _eeOut = true;
            if (_eeSending && !_eeMasterAck) { _eeSending = false; _eeState = EeIdle; return; }
            if (_eeState == EeRead)
            {
                _eeSending = true;
                _eeOutByte = _eeprom[_eeAddr];
                _eeAddr = (_eeAddr + 1) & (EepromSize - 1);
                _eeOut = (_eeOutByte & 0x80) != 0;
            }
            return;
        }
        if (_eeSending) _eeOut = ((_eeOutByte >> (7 - _eeBit)) & 1) != 0;
    }

    /// <summary>A byte from the master; false to not acknowledge it.</summary>
    bool EepromReceive(byte b)
    {
        switch (_eeState)
        {
            case EeDevice:
                if ((b & 0xF0) != 0xA0) return false;
                _eeState = (b & 1) != 0 ? EeRead : EeAddrHi;
                return true;
            case EeAddrHi:
                _eeAddr = (b & 0x1F) << 8 | (_eeAddr & 0xFF);
                _eeState = EeAddrLo;
                return true;
            case EeAddrLo:
                _eeAddr = (_eeAddr & 0x1F00) | b;
                _eeState = EeWrite;
                return true;
            case EeWrite:
                _eeprom[_eeAddr] = b;
                _eeAddr = (_eeAddr & ~0x1F) | ((_eeAddr + 1) & 0x1F);
                return true;
            default:
                return false;
        }
    }
}
