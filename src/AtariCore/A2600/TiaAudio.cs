namespace AtariCore;

/// <summary>
/// The TIA's two sound channels, clocked twice a line (about 31.4 kHz). Each channel divides that clock by AUDF + 1 and steps a
/// waveform chosen by AUDC: the 4-, 5- and 9-bit polynomial counters, pure tones divided by 2, 6, 31 and 93, and their
/// combinations, as the Stella Programmer's Guide's AUDC table lists them; AUDV is the volume. One sample per audio clock, the
/// two channels added.
/// </summary>
public sealed partial class TiaAudio
{
    public readonly byte[] Control = new byte[2], Frequency = new byte[2], Volume = new byte[2];
    public readonly byte[] Divider = new byte[2], Div3 = new byte[2], Div31 = new byte[2], Output = new byte[2];
    public readonly ushort[] Poly4 = new ushort[2], Poly5 = new ushort[2], Poly9 = new ushort[2];

    /// <summary>Samples made since the core last took them (0..30 per sample: the two volumes added).</summary>
    [NesCore.NonState] public readonly byte[] Samples = new byte[4096];
    [NesCore.NonState] public int SampleCount;

    public void PowerOn()
    {
        for (int c = 0; c < 2; c++)
        {
            Control[c] = Frequency[c] = Volume[c] = Divider[c] = Div3[c] = Div31[c] = Output[c] = 0;
            Poly4[c] = 0x0F; Poly5[c] = 0x1F; Poly9[c] = 0x1FF;
        }
        SampleCount = 0;
    }

    /// <summary>One audio clock: both channels step, one sample is kept.</summary>
    public void Clock()
    {
        int sum = 0;
        for (int c = 0; c < 2; c++)
        {
            if (++Divider[c] > Frequency[c])
            {
                Divider[c] = 0;
                Step(c);
            }
            if (Output[c] != 0 && (MuteMask >> c & 1) == 0) sum += Volume[c]; // debug mutes: TiaAudio.Inspect.cs
        }
        if (SampleCount < Samples.Length) Samples[SampleCount++] = (byte)sum;
        if (History is { On: true } h) RecordHistory(h, sum);
    }

    // x^4 + x^3 + 1 (period 15), x^5 + x^3 + 1 (period 31), x^9 + x^5 + 1 (period 511)
    static ushort StepPoly4(ushort p) => (ushort)((p >> 1) | (((p ^ (p >> 1)) & 1) << 3));
    static ushort StepPoly5(ushort p) => (ushort)((p >> 1) | (((p ^ (p >> 2)) & 1) << 4));
    static ushort StepPoly9(ushort p) => (ushort)((p >> 1) | (((p ^ (p >> 4)) & 1) << 8));

    /// <summary>The "div 31" pure tone: 13 steps high, 18 low.</summary>
    bool StepDiv31(int c)
    {
        if (++Div31[c] >= 31) Div31[c] = 0;
        return Div31[c] < 13;
    }

    void Step(int c)
    {
        switch (Control[c])
        {
            case 0x0 or 0xB:
                Output[c] = 1;
                break;
            case 0x1:
                Poly4[c] = StepPoly4(Poly4[c]);
                Output[c] = (byte)(Poly4[c] & 1);
                break;
            case 0x2:
                // the 4-bit poly clocked by the div 31 tone's edges
                {
                    bool before = Div31[c] < 13;
                    if (StepDiv31(c) != before) Poly4[c] = StepPoly4(Poly4[c]);
                    Output[c] = (byte)(Poly4[c] & 1);
                }
                break;
            case 0x3:
                Poly5[c] = StepPoly5(Poly5[c]);
                if ((Poly5[c] & 1) != 0) Poly4[c] = StepPoly4(Poly4[c]);
                Output[c] = (byte)(Poly4[c] & 1);
                break;
            case 0x4 or 0x5:
                Output[c] ^= 1;
                break;
            case 0x6 or 0xA:
                Output[c] = (byte)(StepDiv31(c) ? 1 : 0);
                break;
            case 0x7:
                Poly5[c] = StepPoly5(Poly5[c]);
                if ((Poly5[c] & 1) != 0) Output[c] ^= 1;
                break;
            case 0x8:
                Poly9[c] = StepPoly9(Poly9[c]);
                Output[c] = (byte)(Poly9[c] & 1);
                break;
            case 0x9:
                Poly5[c] = StepPoly5(Poly5[c]);
                Output[c] = (byte)(Poly5[c] & 1);
                break;
            case 0xC or 0xD:
                if (++Div3[c] >= 3) { Div3[c] = 0; Output[c] ^= 1; }
                break;
            case 0xE:
                if (++Div3[c] >= 3) { Div3[c] = 0; Output[c] = (byte)(StepDiv31(c) ? 1 : 0); }
                break;
            default: // 0xF: the 5-bit poly divided by 6
                if (++Div3[c] >= 3)
                {
                    Div3[c] = 0;
                    Poly5[c] = StepPoly5(Poly5[c]);
                    if ((Poly5[c] & 1) != 0) Output[c] ^= 1;
                }
                break;
        }
    }
}
