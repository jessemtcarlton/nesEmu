namespace MsxCore;

/// <summary>
/// The Ricoh RP5C01 clock chip of the MSX2 (I/O B4h = register number, B5h = data, 4 bits each): block 0 the time and date,
/// block 1 the alarm, the 12 / 24-hour switch and the leap-year counter, blocks 2 and 3 battery RAM (the MSX2 keeps its screen
/// settings there); register 13 selects the block and starts the timer, 14 is the test register, 15 resets. As the MSX2
/// Technical Handbook's clock chapter describes it. The clock runs on emulated time from 1 January 2000, 00:00 (so runs repeat
/// exactly); programs can set it.
/// </summary>
public sealed class Rp5c01
{
    public int Address;
    public byte Mode = 0x08;
    /// <summary>Blocks 1-3 (13 registers each); block 0 is computed from the time fields.</summary>
    public readonly byte[] Ram = new byte[3 * 13];
    public int Year = 20, Month = 1, Day = 1, Hour, Minute, Second, DayOfWeek = 6; // year counts from 1980
    public long Cycles;

    public void PowerOn()
    {
        Array.Clear(Ram);
        Ram[10] = 1; // block 1, register 10: 24-hour clock
        Year = 20; Month = 1; Day = 1; Hour = Minute = Second = 0; DayOfWeek = 6;
        Mode = 0x08; Address = 0; Cycles = 0;
    }

    public void WriteAddress(byte v) => Address = v & 0x0F;

    public byte Read()
    {
        int r = Address;
        int v;
        if (r == 13) v = Mode;
        else if (r >= 14) v = 0x0F;
        else if ((Mode & 3) == 0) v = TimeRegister(r);
        else v = Ram[((Mode & 3) - 1) * 13 + r];
        return (byte)(0xF0 | (v & 0x0F));
    }

    public void Write(byte v)
    {
        v &= 0x0F;
        int r = Address;
        if (r == 13) { Mode = v; return; }
        if (r >= 14) return;
        if ((Mode & 3) == 0) SetTime(r, v);
        else Ram[((Mode & 3) - 1) * 13 + r] = v;
    }

    int TimeRegister(int r) => r switch
    {
        0 => Second % 10, 1 => Second / 10, 2 => Minute % 10, 3 => Minute / 10, 4 => Hour % 10, 5 => Hour / 10, 6 => DayOfWeek,
        7 => Day % 10, 8 => Day / 10, 9 => Month % 10, 10 => Month / 10, 11 => Year % 10, 12 => Year / 10 % 10, _ => 0,
    };

    void SetTime(int r, int v)
    {
        switch (r)
        {
            case 0: Second = Second / 10 * 10 + v; break;
            case 1: Second = v * 10 + Second % 10; break;
            case 2: Minute = Minute / 10 * 10 + v; break;
            case 3: Minute = v * 10 + Minute % 10; break;
            case 4: Hour = Hour / 10 * 10 + v; break;
            case 5: Hour = (v & 3) * 10 + Hour % 10; break;
            case 6: DayOfWeek = v & 7; break;
            case 7: Day = Day / 10 * 10 + v; break;
            case 8: Day = (v & 3) * 10 + Day % 10; break;
            case 9: Month = Month / 10 * 10 + v; break;
            case 10: Month = (v & 1) * 10 + Month % 10; break;
            case 11: Year = Year / 10 * 10 + v; break;
            case 12: Year = v * 10 + Year % 10; break;
        }
    }

    /// <summary>Advances the clock by CPU cycles (the timer runs while register 13 bit 3 is set).</summary>
    public void Advance(long cycles)
    {
        if ((Mode & 0x08) == 0) return;
        Cycles += cycles;
        while (Cycles >= (long)Msx.ClockHz)
        {
            Cycles -= (long)Msx.ClockHz;
            if (++Second < 60) continue;
            Second = 0;
            if (++Minute < 60) continue;
            Minute = 0;
            if (++Hour < 24) continue;
            Hour = 0;
            DayOfWeek = (DayOfWeek + 1) % 7;
            int[] days = [31, Year % 4 == 0 ? 29 : 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];
            if (++Day <= days[Math.Clamp(Month, 1, 12) - 1]) continue;
            Day = 1;
            if (++Month <= 12) continue;
            Month = 1;
            Year = (Year + 1) % 100;
        }
    }
}
