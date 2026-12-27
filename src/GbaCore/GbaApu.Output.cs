using NesCore;

namespace GbaCore;

/// <summary>The 32768 Hz mixer, the resampler to the host rate (linear interpolation), the high-pass filter and the
/// host-side stereo ring buffer.</summary>
public sealed partial class GbaApu
{
    const int InputRate = 32768;
    const int RingFrames = 16384;
    [NonState] readonly float[] _ring = new float[RingFrames * 2];
    [NonState] int _ringHead, _ringCount;
    [NonState] readonly object _lock = new();

    /// <summary>Output rate the host wants.</summary>
    [NonState] public int SampleRate = 48000;
    /// <summary>Drop all output (run-ahead, rollback, headless tests).</summary>
    [NonState] public bool DiscardOutput;

    /// <summary>The previous and the current 32768 Hz sample (centred, about -1..1), and how far (in units of 1/SampleRate of
    /// an input sample, times SampleRate) the next output sample lies past the previous input sample.</summary>
    float _prevL, _prevR, _curL, _curR;
    long _resamplePhase;
    double _hpL, _hpR;
    [NonState] double _charge;
    [NonState] int _chargeRate;

    void ResetOutput()
    {
        _prevL = _prevR = _curL = _curR = 0;
        _resamplePhase = 0;
        _hpL = _hpR = 0;
    }

    void MixSample()
    {
        int left = 0, right = 0;
        if (_power)
        {
            int psgL = 0, psgR = 0;
            for (int c = 0; c < 4; c++)
            {
                int o = (MuteMask >> c & 1) != 0 ? 0 : ChannelOutput(c); // a debug mute (GbaApu.Inspect.cs)
                if ((_nr51 >> (4 + c) & 1) != 0) psgL += o;
                if ((_nr51 >> c & 1) != 0) psgR += o;
            }
            psgL *= (_nr50 >> 4 & 7) + 1;
            psgR *= (_nr50 & 7) + 1;
            int ratio = _soundcntH & 3;
            int shift = ratio >= 2 ? 0 : 2 - ratio;
            left = psgL >> shift;
            right = psgR >> shift;
            for (int f = 0; f < 2; f++)
            {
                int s = (MuteMask >> (4 + f) & 1) != 0 ? 0 : _fifoSample[f] * ((_soundcntH >> (2 + f) & 1) != 0 ? 4 : 2);
                if ((_soundcntH >> (8 + f * 4) & 1) != 0) right += s;
                if ((_soundcntH >> (9 + f * 4) & 1) != 0) left += s;
            }
        }
        int bias = _bias & 0x3FE;
        int l = Math.Clamp(left + bias, 0, 0x3FF), r = Math.Clamp(right + bias, 0, 0x3FF);
        _prevL = _curL; _prevR = _curR;
        _curL = (l - 0x200) / 512f;
        _curR = (r - 0x200) / 512f;
        if (History.On) RecordHistory();
        if (DiscardOutput) return;
        // output samples that fall between the previous and this input sample
        int rate = SampleRate <= 0 ? 48000 : SampleRate;
        if (_chargeRate != rate)
        {
            _chargeRate = rate;
            _charge = Math.Pow(0.999958, 4194304.0 / rate);
        }
        _resamplePhase += rate;
        while (_resamplePhase >= InputRate)
        {
            _resamplePhase -= InputRate;
            // position of the output sample between prev (0) and cur (1)
            float frac = 1f - (float)_resamplePhase / rate;
            float il = _prevL + (_curL - _prevL) * frac, ir = _prevR + (_curR - _prevR) * frac;
            double outL = il - _hpL; _hpL = il - outL * _charge;
            double outR = ir - _hpR; _hpR = ir - outR * _charge;
            Push((float)outL, (float)outR);
        }
    }

    void Push(float l, float r)
    {
        lock (_lock)
        {
            int tail = (_ringHead + _ringCount) % RingFrames;
            _ring[tail * 2] = l;
            _ring[tail * 2 + 1] = r;
            if (_ringCount < RingFrames) _ringCount++;
            else _ringHead = (_ringHead + 1) % RingFrames;
        }
    }

    /// <summary>Pending stereo frames.</summary>
    public int SamplesAvailable { get { lock (_lock) return _ringCount; } }

    /// <summary>Copies up to dest.Length / 2 pending frames, interleaved left, right; returns the number of floats written.</summary>
    public int ReadSamples(float[] dest)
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
            return n * 2;
        }
    }

    public void ClearAudio()
    {
        lock (_lock) { _ringHead = _ringCount = 0; }
    }
}
