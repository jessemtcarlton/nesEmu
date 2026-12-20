namespace GbaCore;

/// <summary>
/// The cartridge's 4-bit GPIO port at 0x080000C4-C9 (GBATEK "GBA Cart I/O Port (GPIO)") with the Seiko S-3511 real-time clock on
/// pins 0 (SCK), 1 (SIO) and 2 (CS) (GBATEK "GBA Cart Real-Time Clock", with the serial protocol of "DS Real-Time Clock"):
/// commands of 8 bits (the fixed code 0110 in the high nibble; both bit orders are accepted), then the parameter bytes, LSB
/// first; data goes out on the falling edge of SCK and is taken on the rising edge. Registers: control (1 byte), date and time
/// (7 bytes), time (3 bytes), reset, and the IRQ strobe. The time is the host's clock at power on (kept in the save state, so
/// every peer of a netplay session sees the same) plus the emulated time since, plus whatever offset the game set.
/// </summary>
public sealed class GbaGpio
{
    public bool Present;
    byte _data, _dir;
    bool _readable;

    // the clock
    /// <summary>Unix time (seconds) of the clock at <see cref="_baseCycle"/>.</summary>
    public long BaseTime;
    long _baseCycle;
    byte _control = 0x40;
    bool _cs, _sck;
    int _phase; // 0 command, 1 sending to the game, 2 receiving from the game
    int _cmd, _cmdBits;
    readonly byte[] _buf = new byte[8];
    int _bytes, _byteIndex, _bitIndex;
    byte _sioOut = 1;
    int _command;

    public void Configure(bool present, long unixTime)
    {
        Present = present;
        BaseTime = unixTime;
        Reset();
    }

    public void Reset()
    {
        _data = _dir = 0; _readable = false;
        _baseCycle = 0;
        _cs = _sck = false; _phase = 0; _cmd = _cmdBits = 0; _bytes = _byteIndex = _bitIndex = 0; _sioOut = 1; _command = 0;
        Array.Clear(_buf);
    }

    public bool ReadEnabled => Present && _readable;

    public ushort Read(uint off)
    {
        switch (off & 0xFE)
        {
            case 0xC4:
            {
                // output pins read back what was written; SIO as an input reads the clock
                int v = _data & _dir;
                if ((_dir & 2) == 0) v |= _sioOut << 1;
                return (ushort)v;
            }
            case 0xC6: return _dir;
            default: return (ushort)(_readable ? 1 : 0);
        }
    }

    public void Write(uint off, ushort v, long now)
    {
        if (!Present) return;
        switch (off & 0xFE)
        {
            case 0xC4:
                _data = (byte)((_data & ~_dir) | (v & _dir & 0xF));
                Pins(now);
                break;
            case 0xC6: _dir = (byte)(v & 0xF); break;
            case 0xC8: _readable = (v & 1) != 0; break;
        }
    }

    void Pins(long now)
    {
        bool cs = (_data & 4) != 0, sck = (_data & 1) != 0, sio = (_data & 2) != 0;
        if (!cs)
        {
            _cs = false; _sck = sck; _phase = 0; _cmd = _cmdBits = 0;
            return;
        }
        if (!_cs) { _cs = true; _sck = sck; _phase = 0; _cmd = _cmdBits = 0; return; }
        bool rising = !_sck && sck, falling = _sck && !sck;
        _sck = sck;
        if (falling && _phase == 1)
        {
            // next bit out
            if (_byteIndex < _bytes)
            {
                _sioOut = (byte)(_buf[_byteIndex] >> _bitIndex & 1);
                if (++_bitIndex == 8) { _bitIndex = 0; _byteIndex++; }
            }
            else _sioOut = 1;
        }
        if (!rising) return;
        if (_phase == 0)
        {
            _cmd = _cmd << 1 | (sio ? 1 : 0);
            if (++_cmdBits < 8) return;
            int c = _cmd & 0xFF;
            if ((c & 0xF0) != 0x60)
            {
                int r = 0;
                for (int i = 0; i < 8; i++) r |= (c >> i & 1) << (7 - i);
                c = r;
            }
            Command(c, now);
        }
        else if (_phase == 2)
        {
            if (_byteIndex >= _bytes) return;
            if (sio) _buf[_byteIndex] |= (byte)(1 << _bitIndex); else _buf[_byteIndex] &= (byte)~(1 << _bitIndex);
            if (++_bitIndex == 8)
            {
                _bitIndex = 0;
                if (++_byteIndex == _bytes) Store(now);
            }
        }
    }

    void Command(int c, long now)
    {
        _command = c >> 1 & 7;
        bool read = (c & 1) != 0;
        _bytes = _command switch { 1 => 1, 2 => 7, 3 => 3, 0 or 6 => 0, _ => 1 };
        _byteIndex = _bitIndex = 0;
        Array.Clear(_buf);
        if (_command == 0)
        {
            // reset: registers cleared, the date becomes 2000-01-01 00:00:00
            _control = 0;
            BaseTime = 946684800;
            _baseCycle = now;
            _phase = 0;
            return;
        }
        if (_command == 6) { _phase = 0; return; }
        if (read)
        {
            Fill(now);
            _phase = 1;
            _sioOut = 1;
        }
        else _phase = 2;
    }

    void Fill(long now)
    {
        var t = Now(now);
        switch (_command)
        {
            case 1: _buf[0] = _control; break;
            case 2:
                _buf[0] = Bcd(t.Year % 100); _buf[1] = Bcd(t.Month); _buf[2] = Bcd(t.Day); _buf[3] = (byte)(int)t.DayOfWeek;
                Time(t, 4);
                break;
            case 3: Time(t, 0); break;
            default: _buf[0] = 0xFF; break;
        }
    }

    void Time(DateTime t, int at)
    {
        int h = t.Hour;
        bool pm = h >= 12;
        if ((_control & 0x40) == 0) h %= 12;
        _buf[at] = (byte)(Bcd(h) | (pm ? 0x80 : 0));
        _buf[at + 1] = Bcd(t.Minute);
        _buf[at + 2] = Bcd(t.Second);
    }

    void Store(long now)
    {
        switch (_command)
        {
            case 1: _control = (byte)(_buf[0] & 0x6A); break;
            case 2:
            {
                int y = 2000 + Math.Min(99, FromBcd(_buf[0])), mo = Math.Clamp(FromBcd(_buf[1]), 1, 12);
                int d = Math.Clamp(FromBcd(_buf[2]), 1, DateTime.DaysInMonth(y, mo));
                Set(now, new DateTime(y, mo, d, Math.Min(23, FromBcd(_buf[4] & 0x3F)), Math.Min(59, FromBcd(_buf[5])), Math.Min(59, FromBcd(_buf[6])), DateTimeKind.Utc));
                break;
            }
            case 3:
            {
                var t = Now(now);
                Set(now, new DateTime(t.Year, t.Month, t.Day, Math.Min(23, FromBcd(_buf[0] & 0x3F)), Math.Min(59, FromBcd(_buf[1])), Math.Min(59, FromBcd(_buf[2])), DateTimeKind.Utc));
                break;
            }
        }
        _phase = 0;
    }

    DateTime Now(long now)
    {
        long secs = BaseTime + (now - _baseCycle) / Gba.ClockRate;
        if (secs < 0) secs = 0;
        return DateTime.UnixEpoch.AddSeconds(Math.Min(secs, 4102444799)); // up to 2099
    }

    void Set(long now, DateTime t)
    {
        BaseTime = (long)(t - DateTime.UnixEpoch).TotalSeconds;
        _baseCycle = now;
    }

    static byte Bcd(int v) => (byte)(v / 10 << 4 | v % 10);
    static int FromBcd(int v) => (v >> 4 & 0xF) * 10 + (v & 0xF);

    /// <summary>Power cycle: the time so far is folded into <see cref="BaseTime"/> (the console's cycle count restarts).</summary>
    public void Fold(long now)
    {
        BaseTime += (now - _baseCycle) / Gba.ClockRate;
        _baseCycle = 0;
    }

    /// <summary>The clock moved on by real time spent switched off (the host adds it after loading a save).</summary>
    public void Advance(long seconds) => BaseTime += seconds;

    internal bool StateIsConsistent() => _byteIndex is >= 0 and <= 8 && _bytes is >= 0 and <= 8 && _bitIndex is >= 0 and < 8 && _buf.Length == 8;
}
