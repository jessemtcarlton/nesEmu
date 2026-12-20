namespace GbCore.Mbcs;

/// <summary>
/// MBC3 (Pan Docs "MBC3"): 7-bit ROM bank (0 reads as 1), RAM banks 0-3 (0-7 for MBC30's 64 KiB), and on MBC3+TIMER a real-time
/// clock whose registers 0x08-0x0C are mapped at 0xA000 instead of RAM. Latching (writing 0 then 1 to 0x6000-0x7FFF) copies the
/// running clock into the registers the CPU reads.
/// The clock runs on emulated time (<see cref="ClockSecond"/>, called by the console once per 4194304 base clocks), so runs are
/// deterministic; a host that wants wall-clock time adds the time the game was closed with <see cref="AdvanceRtc"/>.
/// </summary>
public sealed class Mbc3 : Mbc
{
    byte _romBank = 1, _select;
    bool _latchArmed;
    readonly bool _hasRtc;
    /// <summary>Running clock: seconds, minutes, hours, day low, day high (bit 0 day bit 8, bit 6 halt, bit 7 day carry).</summary>
    readonly byte[] _rtc = new byte[5];
    /// <summary>The latched copy the CPU reads.</summary>
    readonly byte[] _latched = new byte[5];

    public Mbc3(byte[] rom, int ramSize, bool battery, bool rtc) : base(rom, ramSize, battery)
    {
        _hasRtc = rtc;
        Clocked = rtc;
        BankXOffset = (1 & RomBankMask) * 0x4000;
    }

    public bool HasRtc => _hasRtc;

    public override void PowerOn()
    {
        base.PowerOn();
        _romBank = 1; _select = 0; _latchArmed = false;
    }

    public override void WriteRom(ushort addr, byte value)
    {
        switch (addr >> 13)
        {
            case 0: RamEnabled = (value & 0x0F) == 0x0A; break;
            case 1:
                _romBank = (byte)(value & 0x7F);
                if (_romBank == 0) _romBank = 1;
                BankXOffset = (_romBank & RomBankMask) * 0x4000;
                break;
            case 2:
                _select = (byte)(value & 0x0F);
                if (_select < 8 && Ram.Length > 0) RamOffset = _select * 0x2000 % Ram.Length;
                break;
            default:
                if (value == 0) _latchArmed = true;
                else
                {
                    if (value == 1 && _latchArmed) Array.Copy(_rtc, _latched, 5);
                    _latchArmed = false;
                }
                break;
        }
    }

    public override byte ReadRam(ushort addr)
    {
        if (_select < 8) return base.ReadRam(addr);
        if (!RamEnabled || !_hasRtc || _select > 0x0C) return 0xFF;
        int i = _select - 8;
        return (byte)(_latched[i] | UnusedBits(i));
    }

    public override void WriteRam(ushort addr, byte value)
    {
        if (_select < 8) { base.WriteRam(addr, value); return; }
        if (!RamEnabled || !_hasRtc || _select > 0x0C) return;
        int i = _select - 8;
        value = (byte)(value & ~UnusedBits(i));
        _rtc[i] = value;
        _latched[i] = value;
        if (i == 0) _subSecond = 0; // writing the seconds restarts the second (Pan Docs: set Halt before writing the registers)
    }

    /// <summary>Bits a register does not have (they read as 1): seconds and minutes are 6 bits, hours 5, DH bits 0, 6 and 7.</summary>
    static int UnusedBits(int i) => i switch { 0 or 1 => 0xC0, 2 => 0xE0, 4 => 0x3E, _ => 0 };

    /// <summary>Base clocks into the current second (the console adds them; <see cref="ClockSecond"/> carries).</summary>
    int _subSecond;

    /// <summary>Adds <paramref name="baseClocks"/> 4.194304 MHz clocks of emulated time.</summary>
    public void AddClocks(int baseClocks)
    {
        if (!_hasRtc) return;
        _subSecond += baseClocks;
        while (_subSecond >= 4194304)
        {
            _subSecond -= 4194304;
            ClockSecond();
        }
    }

    public override void MCycle(int dots) => AddClocks(dots);

    public override void ClockSecond()
    {
        if (!_hasRtc || (_rtc[4] & 0x40) != 0) return; // halted
        // a register holding a value the counter never reaches (seconds 60-63, written by a program) counts on to 63 and wraps
        // to 0 without a carry; only the normal limit carries
        _rtc[0] = (byte)((_rtc[0] + 1) & 0x3F);
        if (_rtc[0] != 60) return;
        _rtc[0] = 0;
        _rtc[1] = (byte)((_rtc[1] + 1) & 0x3F);
        if (_rtc[1] != 60) return;
        _rtc[1] = 0;
        _rtc[2] = (byte)((_rtc[2] + 1) & 0x1F);
        if (_rtc[2] != 24) return;
        _rtc[2] = 0;
        int day = (_rtc[4] & 1) << 8 | _rtc[3];
        day++;
        if (day > 0x1FF) { day = 0; _rtc[4] |= 0x80; }
        _rtc[3] = (byte)day;
        _rtc[4] = (byte)((_rtc[4] & 0xFE) | (day >> 8));
    }

    /// <summary>Lets the clock run for <paramref name="seconds"/> of time that passed outside the emulator (game closed).</summary>
    public void AdvanceRtc(long seconds)
    {
        if (!_hasRtc || seconds <= 0) return;
        seconds = Math.Min(seconds, 512L * 86400 * 2); // past two day-counter wraps nothing changes but the carry bit
        for (long s = 0; s < seconds; s++) ClockSecond();
    }

    /// <summary>RAM, then (MBC3+TIMER) the clock in the 48-byte trailer most emulators use: the five running registers and the five
    /// latched ones as 32-bit little-endian words, then the 64-bit Unix time the file was written.</summary>
    public override byte[] SaveBattery()
    {
        if (!_hasRtc) return base.SaveBattery();
        var data = new byte[Ram.Length + 48];
        Ram.CopyTo(data, 0);
        for (int i = 0; i < 5; i++)
        {
            BitConverter.TryWriteBytes(data.AsSpan(Ram.Length + i * 4), (int)_rtc[i]);
            BitConverter.TryWriteBytes(data.AsSpan(Ram.Length + 20 + i * 4), (int)_latched[i]);
        }
        BitConverter.TryWriteBytes(data.AsSpan(Ram.Length + 40), DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        return data;
    }

    /// <summary>Unix time stored in the last loaded battery file's clock trailer (0 = none), for <see cref="AdvanceRtc"/>.</summary>
    public long SavedUnixTime { get; private set; }

    public override void LoadBattery(ReadOnlySpan<byte> data)
    {
        base.LoadBattery(data);
        SavedUnixTime = 0;
        if (!_hasRtc || data.Length < Ram.Length + 44) return;
        var t = data[Ram.Length..];
        for (int i = 0; i < 5; i++)
        {
            _rtc[i] = (byte)(BitConverter.ToInt32(t[(i * 4)..]) & ~UnusedBits(i) & 0xFF);
            _latched[i] = (byte)(BitConverter.ToInt32(t[(20 + i * 4)..]) & ~UnusedBits(i) & 0xFF);
        }
        if (t.Length >= 48) SavedUnixTime = BitConverter.ToInt64(t[40..]);
        else if (t.Length >= 44) SavedUnixTime = BitConverter.ToUInt32(t[40..]); // 32-bit time variant
    }

    public override bool StateIsConsistent() =>
        _romBank is >= 1 and <= 0x7F && _select <= 0x0F && _subSecond is >= 0 and < 4194304 && base.StateIsConsistent();
}
