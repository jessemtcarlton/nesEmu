namespace MdCore;

// Lookup tables of the YM2612, built from the published descriptions (docs/cleanroom/MDCORE.md, "YM2612"): the operator's
// quarter-wave log-sine and its exponent table, the detune table of the OPN manuals, the envelope generator's increment
// patterns and the LFO dividers and depths.
public sealed partial class Ym2612
{
    /// <summary>Quarter-wave log-sine, 256 entries: -log2(sin) in 1/256 steps (4.8 fixed point), 12 bits.</summary>
    static readonly ushort[] LogSin = BuildLogSin();

    /// <summary>The fractional part of 2^-x in 1/256 steps as an 11-bit mantissa (1024..2042).</summary>
    static readonly ushort[] Exp = BuildExp();

    static ushort[] BuildLogSin()
    {
        var t = new ushort[256];
        for (int i = 0; i < 256; i++)
            t[i] = (ushort)Math.Round(-Math.Log2(Math.Sin((2 * i + 1) * Math.PI / 1024)) * 256);
        return t;
    }

    static ushort[] BuildExp()
    {
        var t = new ushort[256];
        for (int i = 0; i < 256; i++) t[i] = (ushort)Math.Round(Math.Pow(2, (255 - i) / 256.0) * 1024);
        return t;
    }

    /// <summary>Detune in phase-increment units for DT = 1, 2, 3 (rows) and key code 0..31 (the OPN manuals' table); DT 5-7
    /// subtract the same amounts, DT 0 and 4 add nothing.</summary>
    static readonly byte[] DetuneTable =
    [
        0, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 3, 3, 3, 4, 4, 4, 5, 5, 6, 6, 7, 8, 8, 8, 8,
        1, 1, 1, 1, 2, 2, 2, 2, 2, 3, 3, 3, 4, 4, 4, 5, 5, 6, 6, 7, 8, 8, 9, 10, 11, 12, 13, 14, 16, 16, 16, 16,
        2, 2, 2, 2, 2, 3, 3, 3, 4, 4, 4, 5, 5, 6, 6, 7, 8, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 20, 22, 22, 22, 22,
    ];

    /// <summary>Envelope increments: 8 steps per rate (64 rates). Rates 0-1 never move; below 48 the four patterns repeat by the
    /// rate's low 2 bits (rates 2-7 use the two slowest); from 48 up the increment doubles every 4 rates.</summary>
    static readonly byte[] EgIncrement = BuildEgIncrement();

    static byte[] BuildEgIncrement()
    {
        byte[][] low =
        [
            [0, 1, 0, 1, 0, 1, 0, 1],
            [0, 1, 0, 1, 1, 1, 0, 1],
            [0, 1, 1, 1, 0, 1, 1, 1],
            [0, 1, 1, 1, 1, 1, 1, 1],
        ];
        var t = new byte[64 * 8];
        for (int r = 0; r < 64; r++)
        {
            for (int s = 0; s < 8; s++)
            {
                int v;
                if (r < 2) v = 0;
                else if (r < 8) v = low[r < 6 ? 0 : 2][s];
                else if (r < 48) v = low[r & 3][s];
                else if (r >= 60) v = 8;
                else
                {
                    // 1 1 1 1 / 1 1 1 2 / 1 2 1 2 / 1 2 2 2 (per half), times 1, 2 or 4
                    int b = 1 << ((r - 48) >> 2);
                    bool high = (r & 3) switch
                    {
                        1 => (s & 3) == 3,
                        2 => (s & 1) != 0,
                        3 => (s & 3) != 0,
                        _ => false,
                    };
                    v = high ? b * 2 : b;
                }
                t[r * 8 + s] = (byte)v;
            }
        }
        return t;
    }

    /// <summary>LFO divider per frequency setting, in samples per step of the 7-bit LFO counter (3.98 .. 72.2 Hz at 53.2 kHz).</summary>
    static readonly int[] LfoPeriod = [108, 77, 71, 67, 62, 44, 8, 5];

    /// <summary>Vibrato depth per PMS (0, 3.4, 6.7, 10, 14, 20, 40, 80 cents at the peak) as the frequency-number fraction per LFO
    /// step, in 1/65536: the offset is fnum * depth * step / 65536 with step 0..7 over a quarter wave.</summary>
    static readonly int[] PmDepth = [0, 18, 36, 54, 76, 109, 219, 443];

    /// <summary>Tremolo shift per AMS: 0 dB, 1.4 dB, 5.9 dB, 11.8 dB at the peak of the 0..126 LFO level.</summary>
    static readonly int[] AmShift = [8, 3, 1, 0];

    /// <summary>Operator slot for register offsets +0, +4, +8, +C: operators 1, 3, 2, 4.</summary>
    static readonly int[] SlotOfOffset = [0, 2, 1, 3];
}
