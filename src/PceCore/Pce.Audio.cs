using NesCore;

namespace PceCore;

// Sound: the PSG runs in steps of 16 sound clocks (96 master clocks, about 223.7 kHz); four steps are averaged into one sample
// (about 55.9 kHz), the CD unit's CD-DA and ADPCM are added there, and the result is resampled to the host's rate (linear
// interpolation), DC-filtered and queued as interleaved stereo.
public sealed partial class Pce
{
    const int MasterPerStep = 96, StepsPerSample = 4;
    const int RingFrames = 16384;
    [NonState] readonly float[] _ring = new float[RingFrames * 2];
    [NonState] int _ringHead, _ringCount;
    [NonState] readonly object _ringLock = new();

    /// <summary>Output rate the host wants.</summary>
    [NonState] public int SampleRate = 48000;
    /// <summary>Drop all output (run-ahead, rollback, headless tests).</summary>
    [NonState] public bool DiscardOutput;

    int _audioPending;
    int _stepPhase;
    float _accL, _accR;
    float _prevL, _prevR, _curL, _curR;
    long _resamplePhase;
    double _hpL, _hpR;

    void ResetAudio()
    {
        _audioPending = 0; _stepPhase = 0; _accL = _accR = 0;
        _prevL = _prevR = _curL = _curR = 0; _resamplePhase = 0; _hpL = _hpR = 0;
    }

    /// <summary>Runs the PSG up to the CPU's present (before a PSG write, and at the end of a frame).</summary>
    void RunAudio()
    {
        while (_audioPending >= MasterPerStep)
        {
            _audioPending -= MasterPerStep;
            Psg.Run(MasterPerStep / 6, out float l, out float r);
            _accL += l; _accR += r;
            if (++_stepPhase == StepsPerSample)
            {
                _stepPhase = 0;
                float sl = _accL / StepsPerSample, sr = _accR / StepsPerSample;
                _accL = _accR = 0;
                if (Cd != null) Cd.MixSample(ref sl, ref sr);
                MixSample(sl, sr);
                if (_soundHistory.On) RecordSoundHistory(sl, sr); // Pce.Inspect.cs
            }
        }
    }

    void FinishAudioFrame() => RunAudio();

    /// <summary>The rate of the mixed samples before resampling.</summary>
    public const double MixRate = MasterClock / (MasterPerStep * StepsPerSample);

    void MixSample(float l, float r)
    {
        _prevL = _curL; _prevR = _curR;
        _curL = l; _curR = r;
        if (DiscardOutput) return;
        int rate = SampleRate <= 0 ? 48000 : SampleRate;
        _resamplePhase += rate;
        const long Step = (long)MixRate;
        while (_resamplePhase >= Step)
        {
            _resamplePhase -= Step;
            float frac = 1f - (float)_resamplePhase / rate;
            float il = _prevL + (_curL - _prevL) * frac, ir = _prevR + (_curR - _prevR) * frac;
            // DC blocker, about 10 Hz (the PSG's output is unsigned)
            const double Pole = 0.9987;
            double ol = il - _hpL; _hpL = il - ol * Pole;
            double or = ir - _hpR; _hpR = ir - or * Pole;
            Push((float)ol, (float)or);
        }
    }

    void Push(float l, float r)
    {
        lock (_ringLock)
        {
            int tail = (_ringHead + _ringCount) % RingFrames;
            _ring[tail * 2] = l;
            _ring[tail * 2 + 1] = r;
            if (_ringCount < RingFrames) _ringCount++;
            else _ringHead = (_ringHead + 1) % RingFrames;
        }
    }

    /// <summary>Copies pending sound as interleaved left / right floats; returns the floats written.</summary>
    public int ReadSamples(float[] dest)
    {
        ArgumentNullException.ThrowIfNull(dest);
        lock (_ringLock)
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

    /// <summary>Drops the queued samples.</summary>
    public void ClearAudio()
    {
        lock (_ringLock) { _ringHead = _ringCount = 0; }
    }
}
