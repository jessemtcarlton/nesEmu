using NesCore;

namespace GbCore;

/// <summary>Mixer, high-pass filter and the host-side stereo ring buffer.</summary>
public sealed partial class GbApu
{
    const int BaseClock = 4194304;
    const int RingFrames = 16384;
    [NonState] readonly float[] _ring = new float[RingFrames * 2];
    [NonState] int _ringHead, _ringCount;
    [NonState] readonly object _lock = new();

    /// <summary>Running sums of the mixed output over the current host sample period, and the dots in it. Saved with the
    /// filter state so a loaded state continues with the same samples.</summary>
    double _accL, _accR;
    int _accDots;
    /// <summary>Dots × SampleRate since the last host sample (a sample is due every 4194304 of these).</summary>
    long _sampleClock;
    double _hpL, _hpR;
    /// <summary>High-pass charge factor per host sample, and the rate and model it was computed for.</summary>
    [NonState] double _charge;
    [NonState] int _chargeRate;
    [NonState] bool _chargeCgb;
    /// <summary>Output scale: 4 channels at ±1 times master volume 8/8 to about ±1.</summary>
    [NonState] public float OutputGain = 0.25f;
    /// <summary>Drop all output (fast-forward, headless tests).</summary>
    [NonState] public bool DiscardOutput;

    void Mix(int dots)
    {
        if (DiscardOutput) return;
        double l = 0, r = 0;
        bool anyDac = false;
        if (_power)
        {
            for (int c = 0; c < 4; c++)
            {
                if (!_dac[c]) continue;
                anyDac = true;
                if ((MuteMask >> c & 1) != 0) continue;
                double analog = 1.0 - _out[c] / 7.5;
                if ((_nr51 >> (4 + c) & 1) != 0) l += analog;
                if ((_nr51 >> c & 1) != 0) r += analog;
            }
            l *= ((_nr50 >> 4 & 7) + 1) / 8.0;
            r *= ((_nr50 & 7) + 1) / 8.0;
        }
        if (!anyDac) { l = 0; r = 0; }
        _accL += l * dots;
        _accR += r * dots;
        _accDots += dots;
        _sampleClock += (long)dots * SampleRate;
        if (_sampleClock < BaseClock) return;
        _sampleClock -= BaseClock;
        double inL = _accL / _accDots, inR = _accR / _accDots;
        _accL = _accR = 0; _accDots = 0;
        // high-pass per Pan Docs "Obscure Behavior": the capacitor charges toward the input
        if (_chargeRate != SampleRate || _chargeCgb != _gb.IsCgbHardware)
        {
            _chargeRate = SampleRate; _chargeCgb = _gb.IsCgbHardware;
            _charge = Math.Pow(_chargeCgb ? 0.998943 : 0.999958, (double)BaseClock / SampleRate);
        }
        double charge = _charge;
        double outL = 0, outR = 0;
        if (anyDac)
        {
            outL = inL - _hpL; _hpL = inL - outL * charge;
            outR = inR - _hpR; _hpR = inR - outR * charge;
        }
        Push((float)(outL * OutputGain), (float)(outR * OutputGain));
    }

    void Push(float l, float r)
    {
        lock (_lock)
        {
            int tail = (_ringHead + _ringCount) % RingFrames;
            _ring[tail * 2] = l;
            _ring[tail * 2 + 1] = r;
            if (_ringCount < RingFrames) _ringCount++;
            else _ringHead = (_ringHead + 1) % RingFrames; // full: drop the oldest
        }
    }

    /// <summary>Pending stereo frames.</summary>
    public int SamplesAvailable { get { lock (_lock) return _ringCount; } }

    /// <summary>Copies up to dest.Length pending samples as mono (the mean of left and right); returns the count.</summary>
    public int ReadSamples(float[] dest)
    {
        ArgumentNullException.ThrowIfNull(dest);
        lock (_lock)
        {
            int n = Math.Min(dest.Length, _ringCount);
            for (int i = 0; i < n; i++)
            {
                int k = (_ringHead + i) % RingFrames;
                dest[i] = (_ring[k * 2] + _ring[k * 2 + 1]) * 0.5f;
            }
            _ringHead = (_ringHead + n) % RingFrames;
            _ringCount -= n;
            return n;
        }
    }

    /// <summary>Copies up to dest.Length / 2 pending frames, interleaved left, right; returns the number of frames.</summary>
    public int ReadSamplesStereo(float[] dest)
    {
        ArgumentNullException.ThrowIfNull(dest);
        lock (_lock)
        {
            int n = Math.Min(dest.Length / 2, _ringCount);
            for (int i = 0; i < n; i++)
            {
                int k = (_ringHead + i) % RingFrames;
                dest[i * 2] = _ring[k * 2];
                dest[i * 2 + 1] = _ring[k * 2 + 1];
            }
            _ringHead = (_ringHead + n) % RingFrames;
            _ringCount -= n;
            return n;
        }
    }

    public void ClearAudioBuffer()
    {
        lock (_lock) { _ringHead = _ringCount = 0; }
    }
}
