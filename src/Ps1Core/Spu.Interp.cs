using NesCore.Audio;

namespace Ps1Core;

/// <summary>
/// The output-only sample interpolation (<see cref="SampleInterpolation"/>): Gaussian is the console. Another choice changes only
/// the voices' share of the main mix; the voice's output used by pitch modulation, the capture buffers (voices 1 and 3, in
/// sound RAM), the reverb input (its work area is in sound RAM) and every register the CPU reads (the ADSR volume, the current
/// volumes, ENDX) stay the console's Gaussian result, so the emulated state is the same under every choice (the reverb is heard
/// as the console made it). The sinc reads five samples back and two ahead of the four the Gaussian reads: the previous block's
/// samples are kept here (not state; checked against the three the state keeps, and replaced by the oldest kept sample when they
/// do not match, after a state load) and the next block is decoded ahead from sound RAM without touching the voice or the IRQ.
/// </summary>
public sealed partial class Spu
{
    static volatile SampleInterpolation _default;

    /// <summary>The hosts' setting, used by every SPU whose <see cref="Interpolation"/> is null. Set
    /// from the UI thread, read once a sample by the emulation thread.</summary>
    public static SampleInterpolation DefaultInterpolation { get => _default; set => _default = value; }

    /// <summary>How this SPU's main mix reads between samples; null: <see cref="DefaultInterpolation"/>. Not state: it changes
    /// only the output.</summary>
    [NonState] public SampleInterpolation? Interpolation;

    /// <summary>Per voice the 28 samples of the block before the current one.</summary>
    [NonState] readonly short[] _prevBlock = new short[Voices * 28];
    /// <summary>Per voice the next block decoded ahead, and what it was decoded from (address, the two samples before it).</summary>
    [NonState] readonly short[] _ahead = new short[Voices * 28];
    [NonState] readonly int[] _aheadKey = new int[Voices * 3];
    [NonState] uint _aheadValid;

    /// <summary>The voice's sample <paramref name="j"/> counted from its current block's first (-28 to 55).</summary>
    int VoiceSample(int v, int j, bool prevOk)
    {
        int b = v * 31;
        if (j >= 28) return Ahead(v)[j - 28];
        if (j >= -3) return Decoded[b + 3 + j];
        return prevOk ? _prevBlock[v * 28 + 28 + j] : Decoded[b];
    }

    /// <summary>The next block of voice <paramref name="v"/> as it would decode now (the repeat address after an end block).</summary>
    ReadOnlySpan<short> Ahead(int v)
    {
        int next = (BlockFlags[v] & 1) != 0 ? Repeat[v] : (Addr[v] + 16) & (RamSize - 1);
        int p1 = Prev1[v], p2 = Prev2[v];
        var span = _ahead.AsSpan(v * 28, 28);
        int k = v * 3;
        if ((_aheadValid >> v & 1) != 0 && _aheadKey[k] == next && _aheadKey[k + 1] == p1 && _aheadKey[k + 2] == p2) return span;
        DecodeAdpcm(next & (RamSize - 16), p1, p2, span);
        _aheadKey[k] = next; _aheadKey[k + 1] = p1; _aheadKey[k + 2] = p2;
        _aheadValid |= 1u << v;
        return span;
    }

    /// <summary>The main mix's sample of voice <paramref name="v"/> before its envelope, by <paramref name="mode"/> (not
    /// Gaussian), at counter <paramref name="counter"/> (16 bits).</summary>
    int OtherSample(SampleInterpolation mode, int v, int counter)
    {
        int idx = counter >> 12, i = (counter >> 4) & 0xFF;
        int j0 = idx - 2; // sample 0 (fraction 0) counted from the block's first
        long acc;
        switch (mode)
        {
            case SampleInterpolation.Linear:
                {
                    int b = v * 31 + 3 + j0;
                    acc = (long)Decoded[b] * (256 - i) + (long)Decoded[b + 1] * i << 7;
                    break;
                }
            case SampleInterpolation.Cubic:
                {
                    var w = SampleInterpolator.Cubic;
                    int p = i * 4, b = v * 31 + 3 + j0;
                    acc = (long)w[p] * Decoded[b - 1] + (long)w[p + 1] * Decoded[b] + (long)w[p + 2] * Decoded[b + 1] + (long)w[p + 3] * Decoded[b + 2];
                    break;
                }
            default:
                {
                    var w = SampleInterpolator.Sinc;
                    int p = i * SampleInterpolator.SincTaps, first = j0 + SampleInterpolator.SincFirst;
                    acc = 0;
                    if (first >= -3 && first + SampleInterpolator.SincTaps <= 28)
                    {
                        int b = v * 31 + 3 + first;
                        for (int t = 0; t < SampleInterpolator.SincTaps; t++) acc += (long)w[p + t] * Decoded[b + t];
                    }
                    else
                    {
                        int pb = v * 28, b = v * 31;
                        bool prevOk = _prevBlock[pb + 25] == Decoded[b] && _prevBlock[pb + 26] == Decoded[b + 1] && _prevBlock[pb + 27] == Decoded[b + 2];
                        for (int t = 0; t < SampleInterpolator.SincTaps; t++) acc += (long)w[p + t] * VoiceSample(v, first + t, prevOk);
                    }
                    break;
                }
        }
        int s = (int)(acc >> 15);
        return s > 32767 ? 32767 : s < -32768 ? -32768 : s;
    }
}
