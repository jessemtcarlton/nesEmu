namespace FmTownsCore;

/// <summary>
/// One Intel 8253 programmable interval timer (Intel 8253 datasheet): three 16-bit down counters with the control word (counter,
/// read/load mode, mode 0-5, BCD), counter latch, and the output of each mode. The FM Towns' gates are tied high (FM TOWNS
/// Technical Databook 3.4), so modes 1 and 5 never trigger. Counters advance in whole input clocks with <see cref="Advance"/>,
/// which also counts the output's rising edges (the board turns them into the timer interrupt).
/// </summary>
public sealed class Pit8253
{
    /// <summary>Per counter: mode (0-5), read/load mode (1 LSB, 2 MSB, 3 LSB then MSB), BCD.</summary>
    public readonly byte[] Mode = new byte[3], Rw = new byte[3];
    public readonly bool[] Bcd = new bool[3];
    /// <summary>Per counter: the count register (initial count, 0 = 65536) and the counting element.</summary>
    public readonly int[] Reload = new int[3], Count = new int[3];
    /// <summary>Per counter: the output line.</summary>
    public readonly bool[] Out = new bool[3];
    /// <summary>Per counter: counting has started (a count was loaded after the control word).</summary>
    public readonly bool[] Running = new bool[3];
    /// <summary>Per counter: a one-shot mode already reached terminal count.</summary>
    public readonly bool[] Fired = new bool[3];
    /// <summary>Per counter: latched value and whether a latch is held; the LSB / MSB toggles for reading and writing.</summary>
    public readonly int[] Latch = new int[3];
    public readonly bool[] Latched = new bool[3], ReadHigh = new bool[3], WriteHigh = new bool[3];
    /// <summary>Per counter: the LSB written first in LSB-then-MSB mode.</summary>
    public readonly byte[] LowByte = new byte[3];

    /// <summary>Power-on: every counter in mode 0 waiting for a count, outputs low.</summary>
    public void Reset()
    {
        for (int i = 0; i < 3; i++)
        {
            Mode[i] = 0; Rw[i] = 3; Bcd[i] = false;
            Reload[i] = Count[i] = 0x10000;
            Out[i] = false; Running[i] = false; Fired[i] = false;
            Latched[i] = ReadHigh[i] = WriteHigh[i] = false;
        }
    }

    /// <summary>A write to the control word register.</summary>
    public void WriteControl(byte v)
    {
        int c = v >> 6;
        if (c == 3) return;
        int rw = (v >> 4) & 3;
        if (rw == 0)
        {
            if (!Latched[c]) { Latch[c] = Count[c] & 0xFFFF; Latched[c] = true; ReadHigh[c] = false; }
            return;
        }
        Rw[c] = (byte)rw;
        int mode = (v >> 1) & 7;
        if (mode > 5) mode -= 4;
        Mode[c] = (byte)mode;
        Bcd[c] = (v & 1) != 0;
        Running[c] = false;
        Fired[c] = false;
        Latched[c] = ReadHigh[c] = WriteHigh[c] = false;
        Out[c] = mode != 0;
    }

    /// <summary>A write to counter <paramref name="c"/>'s data port.</summary>
    public void WriteCounter(int c, byte v)
    {
        int n;
        switch (Rw[c])
        {
            case 1: n = v; break;
            case 2: n = v << 8; break;
            default:
                if (!WriteHigh[c]) { LowByte[c] = v; WriteHigh[c] = true; if (Mode[c] == 0) Out[c] = false; return; }
                WriteHigh[c] = false;
                n = LowByte[c] | v << 8;
                break;
        }
        if (Bcd[c]) n = FromBcd(n);
        if (n == 0) n = Bcd[c] ? 10000 : 0x10000;
        Reload[c] = n;
        if (Mode[c] is 2 or 3 && Running[c]) return; // takes effect at the next reload
        Count[c] = n;
        Running[c] = Mode[c] is not (1 or 5);
        Fired[c] = false;
        Out[c] = Mode[c] != 0;
    }

    static int FromBcd(int n) => (n & 0xF) + ((n >> 4) & 0xF) * 10 + ((n >> 8) & 0xF) * 100 + ((n >> 12) & 0xF) * 1000;

    /// <summary>A read of counter <paramref name="c"/>'s data port (the latch if one is held, else the live count).</summary>
    public byte ReadCounter(int c)
    {
        int v = Latched[c] ? Latch[c] : Count[c] & 0xFFFF;
        byte r;
        switch (Rw[c])
        {
            case 1: r = (byte)v; Latched[c] = false; break;
            case 2: r = (byte)(v >> 8); Latched[c] = false; break;
            default:
                r = ReadHigh[c] ? (byte)(v >> 8) : (byte)v;
                if (ReadHigh[c]) Latched[c] = false;
                ReadHigh[c] = !ReadHigh[c];
                break;
        }
        return r;
    }

    /// <summary>Runs counter <paramref name="c"/> for <paramref name="ticks"/> input clocks; returns how many rising edges its
    /// output made.</summary>
    public int Advance(int c, int ticks)
    {
        if (!Running[c] || ticks <= 0) return 0;
        int n = Reload[c];
        switch (Mode[c])
        {
            case 0:
            case 4:
            {
                int cnt = Count[c];
                int edges = 0;
                if (!Fired[c] && ticks >= cnt)
                {
                    Fired[c] = true;
                    if (Mode[c] == 0) { if (!Out[c]) edges = 1; Out[c] = true; }
                    else edges = 1;
                }
                Count[c] = ((cnt - ticks) % 0x10000 + 0x10000) % 0x10000;
                if (Count[c] == 0) Count[c] = 0x10000;
                return edges;
            }
            case 2:
            case 3:
            {
                long elapsed = (long)(n - Count[c]) + ticks;
                int edges = (int)(elapsed / n);
                int phase = (int)(elapsed % n);
                Count[c] = n - phase;
                Out[c] = Mode[c] == 2 ? Count[c] != 1 : phase < (n + 1) / 2;
                return edges;
            }
            default:
                return 0;
        }
    }
}
