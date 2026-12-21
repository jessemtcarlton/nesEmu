namespace AtariCore;

// The DPC (Display Processor Chip) of Pitfall II, from Kevin Horton's DPC description: 8 KB of program (two banks switched at
// 1FF8h / 1FF9h), 2 KB of graphics read through eight data fetchers, a random number generator and three music voices made
// by fetchers 5-7 in music mode.
public sealed partial class Cart2600
{
    public readonly byte[] DfTop = new byte[8], DfBottom = new byte[8], DfFlag = new byte[8];
    public readonly ushort[] DfCounter = new ushort[8];
    public readonly bool[] DfMusic = new bool[8];
    public byte Random;
    /// <summary>CPU cycles left over from the music oscillator (about 20 kHz: one step every 60 CPU cycles).</summary>
    public int MusicPhase;

    const int DisplayBase = 0x2000, MusicDivider = 60;

    void InitDpc() { }

    void PowerOnDpc()
    {
        Array.Clear(DfTop); Array.Clear(DfBottom); Array.Clear(DfFlag); Array.Clear(DfCounter); Array.Clear(DfMusic);
        Random = 1;
        MusicPhase = 0;
    }

    bool DpcConsistent() => Rom.Length >= DisplayBase + 0x800 && MusicPhase is >= 0 and < MusicDivider;

    /// <summary>One CPU cycle: the music fetchers count at the oscillator's rate.</summary>
    public void TickDpc()
    {
        if (++MusicPhase < MusicDivider) return;
        MusicPhase = 0;
        for (int i = 5; i < 8; i++)
        {
            if (!DfMusic[i]) continue;
            // in music mode the counter's low byte counts down to 0 and reloads the top: the flag is the square wave
            int lo = DfCounter[i] & 0xFF;
            if (lo == 0)
            {
                lo = DfTop[i];
                DfFlag[i] ^= 0xFF;
            }
            else lo--;
            DfCounter[i] = (ushort)(DfCounter[i] & 0x700 | lo);
        }
    }

    void StepRandom()
    {
        // an 8-bit shift register with feedback from bits 7, 5, 4 and 3
        int b = (Random >> 7 ^ Random >> 5 ^ Random >> 4 ^ Random >> 3) & 1;
        Random = (byte)(Random << 1 | (b ^ 1));
    }

    void FetcherStep(int i)
    {
        int lo = DfCounter[i] & 0xFF;
        if (lo == DfTop[i]) DfFlag[i] = 0xFF;
        if (lo == DfBottom[i]) DfFlag[i] = 0;
        DfCounter[i] = (ushort)((DfCounter[i] - 1) & 0x7FF);
    }

    byte ReadDpc(int a)
    {
        int i = a & 7;
        switch (a >> 3)
        {
            case 0:
                if (i < 4) { byte r = Random; StepRandom(); return r; }
                {
                    // music: the three voices' flags as an amplitude
                    int n = 0;
                    for (int v = 5; v < 8; v++) if (DfMusic[v] && DfFlag[v] != 0) n++;
                    return (byte)(n * 5);
                }
            default:
                {
                    byte data = Rom[DisplayBase + (0x7FF - (DfCounter[i] & 0x7FF))];
                    byte flag = DfFlag[i];
                    byte r = (a >> 3) switch
                    {
                        1 => data,
                        2 => (byte)(data & flag),
                        3 => (byte)(((data & flag) >> 4 | (data & flag) << 4) & 0xFF),
                        4 => Reverse((byte)(data & flag)),
                        5 => (byte)((data & flag) >> 1),
                        6 => (byte)((data & flag) << 1),
                        _ => flag,
                    };
                    if (!(i >= 5 && DfMusic[i])) FetcherStep(i);
                    return r;
                }
        }
    }

    static byte Reverse(byte b)
    {
        int r = 0;
        for (int k = 0; k < 8; k++) r |= (b >> k & 1) << (7 - k);
        return (byte)r;
    }

    void WriteDpc(int a, byte v)
    {
        int i = a & 7;
        switch ((a >> 3) & 7)
        {
            case 0: DfTop[i] = v; DfFlag[i] = 0; break;
            case 1: DfBottom[i] = v; break;
            case 2: DfCounter[i] = (ushort)(DfCounter[i] & 0x700 | v); break;
            case 3:
                DfCounter[i] = (ushort)(DfCounter[i] & 0xFF | (v & 7) << 8);
                if (i >= 5) DfMusic[i] = (v & 0x10) != 0;
                break;
            case 6: Random = 1; break;
            default: break;
        }
    }
}
