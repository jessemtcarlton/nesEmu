namespace FmTownsCore;

/// <summary>
/// The FM Towns calendar clock (an MSM58321B-compatible chip behind I/O 0070h data / 0080h command; FM TOWNS Technical Databook
/// 3.5): thirteen 4-bit BCD registers (seconds to years) selected by an address write, read and written with chip select and
/// strobes. The clock runs on emulated time from a fixed start (1 January 1994, 00:00:00) so that movies and netplay stay
/// deterministic; programs that set the clock change it like on the machine.
/// </summary>
public sealed class Rtc58321
{
    /// <summary>Seconds since 1 January 1994 00:00:00 (emulated).</summary>
    public long Seconds;
    /// <summary>Emulated microseconds into the current second.</summary>
    public long SubMicros;
    /// <summary>The selected register and the data latch written to 0070h.</summary>
    public int Address;
    public byte DataIn;
    /// <summary>The last command byte written to 0080h.</summary>
    public byte Command;
    /// <summary>24-hour mode (register 5 bit 3).</summary>
    public bool Hour24 = true;

    static readonly DateTime Epoch = new(1994, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);

    /// <summary>Advances the clock by <paramref name="micros"/> emulated microseconds.</summary>
    public void Advance(long micros)
    {
        SubMicros += micros;
        if (SubMicros >= 1_000_000)
        {
            Seconds += SubMicros / 1_000_000;
            SubMicros %= 1_000_000;
        }
    }

    DateTime Now => Epoch.AddSeconds(Math.Clamp(Seconds, 0, 3_000_000_000));

    int Digit(int reg)
    {
        var t = Now;
        int hour = t.Hour;
        return reg switch
        {
            0 => t.Second % 10,
            1 => t.Second / 10,
            2 => t.Minute % 10,
            3 => t.Minute / 10,
            4 => (Hour24 ? hour : (hour % 12 == 0 ? 12 : hour % 12)) % 10,
            5 => (Hour24 ? hour / 10 | 8 : (hour % 12 == 0 ? 12 : hour % 12) / 10 | (hour >= 12 ? 4 : 0)),
            6 => (int)t.DayOfWeek,
            7 => t.Day % 10,
            8 => t.Day / 10 | ((t.Year % 4) switch { 0 => 0, 3 => 4, 2 => 8, _ => 12 }),
            9 => t.Month % 10,
            10 => t.Month / 10,
            11 => t.Year % 10,
            12 => t.Year / 10 % 10,
            _ => 0,
        };
    }

    void SetDigit(int reg, int v)
    {
        var t = Now;
        int sec = t.Second, min = t.Minute, hour = t.Hour, day = t.Day, month = t.Month, year = t.Year;
        switch (reg)
        {
            case 0: sec = sec / 10 * 10 + v % 10; break;
            case 1: sec = (v & 7) * 10 + sec % 10; break;
            case 2: min = min / 10 * 10 + v % 10; break;
            case 3: min = (v & 7) * 10 + min % 10; break;
            case 4: hour = hour / 10 * 10 + v % 10; break;
            case 5:
                Hour24 = (v & 8) != 0;
                hour = (v & 3) * 10 + hour % 10 + (!Hour24 && (v & 4) != 0 ? 12 : 0);
                break;
            case 7: day = day / 10 * 10 + v % 10; break;
            case 8: day = (v & 3) * 10 + day % 10; break;
            case 9: month = month / 10 * 10 + v % 10; break;
            case 10: month = (v & 1) * 10 + month % 10; break;
            case 11: year = year / 10 * 10 + v % 10; break;
            case 12: year = 1900 + (v % 10) * 10 + year % 10; if (year < 1980) year += 100; break;
            case 13: SubMicros = 0; return;
            default: return;
        }
        month = Math.Clamp(month, 1, 12);
        year = Math.Clamp(year, 1980, 2079);
        day = Math.Clamp(day, 1, DateTime.DaysInMonth(year, month));
        var nt = new DateTime(year, month, day, Math.Clamp(hour, 0, 23), Math.Clamp(min, 0, 59), Math.Clamp(sec, 0, 59), DateTimeKind.Unspecified);
        Seconds = (long)(nt - Epoch).TotalSeconds;
    }

    /// <summary>0070h read: bit 7 ready, bits 3-0 the selected register while READ is strobed.</summary>
    public byte ReadData() => (byte)(0x80 | ((Command & 0x84) == 0x84 ? Digit(Address) & 0x0F : 0));

    /// <summary>0070h write: the data / address nibble.</summary>
    public void WriteData(byte v) => DataIn = (byte)(v & 0x0F);

    /// <summary>0080h write: bit 7 chip select, bit 2 READ, bit 1 WRITE, bit 0 ADDRESS WRITE.</summary>
    public void WriteCommand(byte v)
    {
        if ((v & 0x80) != 0)
        {
            if ((v & 1) != 0) Address = DataIn;
            if ((v & 2) != 0 && (Command & 2) == 0) SetDigit(Address, DataIn);
        }
        Command = v;
    }
}
