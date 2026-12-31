using NesCore;
using NesCore.Audio;

namespace SnesCore;

/// <summary>
/// The output-only sample interpolation (<see cref="SampleInterpolation"/>): Gaussian is the console. Another choice changes only
/// the dry mix the host plays; the voices' OUTX and ENVX, the pitch modulation (which reads the previous voice's output), the
/// echo input (written to the echo buffer in audio RAM, which the SPC700 can read) and every other register stay the console's
/// Gaussian result, so the emulated state is the same under every choice (the echo is heard as the console made it). The sinc
/// reads five samples back and two ahead of the four the Gaussian reads: the previous block's samples are kept here (not state;
/// checked against the three the state keeps, and replaced by the oldest kept sample when they do not match, after a state load)
/// and the next block is decoded ahead from audio RAM without touching the voice.
/// </summary>
public sealed partial class SnesDsp
{
    static volatile SampleInterpolation _default;

    /// <summary>The hosts' setting (the SPC player's too), used by every S-DSP whose <see cref="Interpolation"/> is null. Set
    /// from the UI thread, read once a sample by the emulation thread.</summary>
    public static SampleInterpolation DefaultInterpolation { get => _default; set => _default = value; }

    /// <summary>How this S-DSP's dry mix reads between samples; null: <see cref="DefaultInterpolation"/>. Not state: it changes
    /// only the output.</summary>
    [NonState] public SampleInterpolation? Interpolation;

    /// <summary>Per voice the 16 samples of the block before the current one.</summary>
    [NonState] readonly short[] _prevBlock = new short[8 * 16];
    /// <summary>Per voice the next block decoded ahead, and what it was decoded from (address, the two samples before it).</summary>
    [NonState] readonly short[] _ahead = new short[8 * 16];
    [NonState] readonly int[] _aheadKey = new int[8 * 3];
    [NonState] int _aheadValid;

    /// <summary>The voice's sample <paramref name="j"/> counted from its current block's first (-16 to 31).</summary>
    int VoiceSample(int v, int j, bool prevOk)
    {
        int b = v * 19;
        if (j >= 16) return Ahead(v)[j - 16];
        if (j >= -3) return _buf[b + 3 + j];
        return prevOk ? _prevBlock[v * 16 + 16 + j] : _buf[b];
    }

    /// <summary>The next block of voice <paramref name="v"/> as it would decode now (a loop's start after an end block).</summary>
    ReadOnlySpan<short> Ahead(int v)
    {
        int b = v * 19;
        int next = (_header[v] & 1) != 0 ? DirEntry(Regs[v * 16 + 4], 2) : (_addr[v] + 9) & 0xFFFF;
        int old = _buf[b + 18], older = _buf[b + 17];
        var span = _ahead.AsSpan(v * 16, 16);
        int k = v * 3;
        if ((_aheadValid >> v & 1) != 0 && _aheadKey[k] == next && _aheadKey[k + 1] == old && _aheadKey[k + 2] == older) return span;
        DecodeBrr(next, old, older, span);
        _aheadKey[k] = next; _aheadKey[k + 1] = old; _aheadKey[k + 2] = older;
        _aheadValid |= 1 << v;
        return span;
    }

    /// <summary>The dry mix's sample of voice <paramref name="v"/> before its envelope, by <paramref name="mode"/> (not
    /// Gaussian), at counter <paramref name="counter"/>: 15 bits, as the Gaussian's.</summary>
    int OtherSample(SampleInterpolation mode, int v, int counter)
    {
        int pos = counter >> 12, i = counter >> 4 & 0xFF;
        int j0 = pos - 2; // sample 0 (fraction 0) counted from the block's first
        long acc;
        switch (mode)
        {
            case SampleInterpolation.Linear:
                {
                    int b = v * 19 + 3 + j0;
                    acc = (long)_buf[b] * (256 - i) + (long)_buf[b + 1] * i << 7;
                    break;
                }
            case SampleInterpolation.Cubic:
                {
                    var w = SampleInterpolator.Cubic;
                    int p = i * 4, b = v * 19 + 3 + j0;
                    acc = (long)w[p] * _buf[b - 1] + (long)w[p + 1] * _buf[b] + (long)w[p + 2] * _buf[b + 1] + (long)w[p + 3] * _buf[b + 2];
                    break;
                }
            default:
                {
                    var w = SampleInterpolator.Sinc;
                    int p = i * SampleInterpolator.SincTaps, first = j0 + SampleInterpolator.SincFirst;
                    acc = 0;
                    if (first >= -3 && first + SampleInterpolator.SincTaps <= 16)
                    {
                        int b = v * 19 + 3 + first;
                        for (int t = 0; t < SampleInterpolator.SincTaps; t++) acc += (long)w[p + t] * _buf[b + t];
                    }
                    else
                    {
                        int pb = v * 16, b = v * 19;
                        bool prevOk = _prevBlock[pb + 13] == _buf[b] && _prevBlock[pb + 14] == _buf[b + 1] && _prevBlock[pb + 15] == _buf[b + 2];
                        for (int t = 0; t < SampleInterpolator.SincTaps; t++) acc += (long)w[p + t] * VoiceSample(v, first + t, prevOk);
                    }
                    break;
                }
        }
        int s = (int)(acc >> 15);
        return s > 16383 ? 16383 : s < -16384 ? -16384 : s;
    }
}
