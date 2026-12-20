namespace CommodoreCore;

/// <summary>The waveform generators: what each voice puts on its 12-bit DAC input.</summary>
public sealed partial class Sid
{
    // Combined waveforms, one 4096-entry table per combination and model, indexed by the top 12 bits of the oscillator:
    // [0] saw+tri, [1] pulse+tri, [2] pulse+saw, [3] pulse+saw+tri (the pulse ones apply while the pulse is high).
    static readonly ushort[][] Combined6581 = BuildCombined(SidModel.Mos6581);
    static readonly ushort[][] Combined8580 = BuildCombined(SidModel.Mos8580);

    /// <summary>The voice's current 12-bit waveform output.</summary>
    int WaveOut(int v)
    {
        int c = _ctrl[v];
        int wf = c >> 4;
        if (wf == 0) return _held[v];
        int acc = _acc[v] & 0xFFFFFF;
        int saw = acc >> 12;
        int src = v == 0 ? 2 : v - 1;
        // ring modulation replaces the triangle's fold bit (the oscillator MSB) with MSB xor the source voice's MSB
        int msb = (acc ^ ((c & 0x04) != 0 ? _acc[src] : 0)) & 0x800000;
        int pulseHigh = (c & 0x08) != 0 || saw >= _pw[v] ? 1 : 0;
        int o;
        switch (wf & 7)
        {
            case 0: o = 0xFFF; break; // noise alone
            case 1: o = ((msb != 0 ? acc ^ 0x7FFFFF : acc) >> 11) & 0xFFE; break;
            case 2: o = saw; break;
            case 4: o = pulseHigh != 0 ? 0xFFF : 0; break;
            default:
                {
                    ushort[][] t = _model == SidModel.Mos6581 ? Combined6581 : Combined8580;
                    int idx = msb != (acc & 0x800000) ? saw ^ 0x800 : saw;
                    o = (wf & 7) switch
                    {
                        3 => t[0][saw],
                        5 => pulseHigh != 0 ? t[1][idx] : 0,
                        6 => pulseHigh != 0 ? t[2][saw] : 0,
                        _ => pulseHigh != 0 ? t[3][saw] : 0,
                    };
                    break;
                }
        }
        if ((wf & 8) != 0) o &= NoiseOut(_lfsr[v]);
        return o;
    }

    /// <summary>The 8 shift-register bits that drive the top 8 DAC bits in noise mode (bits 20, 18, 14, 11, 9, 5, 2, 0).</summary>
    static int NoiseOut(int r) =>
        ((r >> 9) & 0x800) | ((r >> 8) & 0x400) | ((r >> 5) & 0x200) | ((r >> 3) & 0x100) |
        ((r >> 2) & 0x080) | ((r << 1) & 0x040) | ((r << 3) & 0x020) | ((r << 4) & 0x010);

    /// <summary>The inverse of <see cref="NoiseOut"/>: the shift-register bits behind a set of output bits.</summary>
    static int NoiseBits(int o) =>
        ((o & 0x800) << 9) | ((o & 0x400) << 8) | ((o & 0x200) << 5) | ((o & 0x100) << 3) |
        ((o & 0x080) << 2) | ((o & 0x040) >> 1) | ((o & 0x020) >> 3) | ((o & 0x010) >> 4);

    /// <summary>
    /// An approximation of the combined waveforms as they are observed (not as the silicon makes them). Selecting two waveforms
    /// connects both generators to the same output lines, so a 0 from either pulls a line low: roughly a bitwise AND. Lines
    /// also pull on their neighbours, so a 1 survives only where enough of the nearby bits are 1 as well: isolated bits vanish
    /// and the output appears only in the parts of the cycle where both waveforms have long runs of ones (near the top of the
    /// sawtooth, the peak of the triangle). The 6581 pulls harder than the 8580, whose combined waveforms are louder.
    /// </summary>
    static ushort[][] BuildCombined(SidModel model)
    {
        bool old = model == SidModel.Mos6581;
        // the support (weighted count of 1 neighbours minus 0 neighbours, see Pull) a bit needs to stay high
        int[] need = old ? [6, 5, 7, 9] : [3, 1, 4, 6];
        var t = new ushort[4][];
        for (int k = 0; k < 4; k++) t[k] = new ushort[4096];
        for (int s = 0; s < 4096; s++)
        {
            int saw = s;
            int tri = ((s & 0x800) != 0 ? s ^ 0x7FF : s) << 1 & 0xFFE;
            t[0][s] = Pull(saw & tri, need[0]);
            t[1][s] = Pull(tri, need[1]);
            t[2][s] = Pull(saw, need[2]);
            t[3][s] = Pull(saw & tri, need[3]);
        }
        return t;
    }

    static ushort Pull(int raw, int need)
    {
        int o = 0;
        for (int i = 0; i < 12; i++)
        {
            if ((raw >> i & 1) == 0) continue;
            int support = 0;
            for (int d = 1; d <= 3; d++)
            {
                int w = 4 - d;
                if (i - d >= 0) support += (raw >> (i - d) & 1) != 0 ? w : -w;
                if (i + d < 12) support += (raw >> (i + d) & 1) != 0 ? w : -w;
            }
            if (support >= need) o |= 1 << i;
        }
        return (ushort)o;
    }
}
