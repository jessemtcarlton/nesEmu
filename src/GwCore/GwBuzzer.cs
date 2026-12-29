namespace GwCore;

/// <summary>
/// The piezo buzzer as heard by the host: the level of the chip's buzzer outputs every instruction cycle (16,384 a second),
/// averaged down to the host's sample rate, with the DC taken out (the piezo only answers to changes) and written as the same
/// value on both sides. Only host-side state lives here: the level comes from the CPU's R latch each cycle.
/// </summary>
sealed class GwBuzzer
{
    const int RingFrames = 16384;
    const float Volume = 0.3f;

    /// <summary>Output rate the host wants.</summary>
    public int SampleRate = 48000;
    /// <summary>Drop all output (run-ahead, rollback, headless tests).</summary>
    public bool DiscardOutput;
    /// <summary>The audio viewer's waveform history (the buzzer, then the output); null until a viewer asks.</summary>
    public NesCore.Inspect.SoundHistory? History;
    float _level;

    long _resample;
    double _acc;
    int _accN;
    double _lastIn, _lastOut;
    readonly float[] _ring = new float[RingFrames * 2];
    int _ringHead, _ringCount;
    readonly Lock _ringLock = new();

    /// <summary>Adds <paramref name="cycles"/> instruction cycles at <paramref name="level"/> (0..1).</summary>
    public void Add(float level, int cycles)
    {
        if (DiscardOutput) return;
        _level = level;
        int rate = SampleRate <= 0 ? 48000 : SampleRate;
        for (int c = 0; c < cycles; c++)
        {
            _acc += level;
            _accN++;
            _resample += rate;
            while (_resample >= GwCpu.CycleHz)
            {
                _resample -= GwCpu.CycleHz;
                double x = _accN > 0 ? _acc / _accN : _lastIn;
                _acc = 0;
                _accN = 0;
                // one-pole high-pass: y = x - x' + 0.995 y'
                double y = x - _lastIn + (0.995 * _lastOut);
                _lastIn = x;
                _lastOut = y;
                float s = Math.Clamp((float)y * Volume, -1f, 1f);
                Push(s);
                if (History is { On: true } h) { h.Put(0, _level * 2 - 1); h.Put(1, s / Volume); h.Next(); }
            }
        }
    }

    void Push(float s)
    {
        lock (_ringLock)
        {
            int tail = (_ringHead + _ringCount) % RingFrames;
            _ring[tail * 2] = s;
            _ring[(tail * 2) + 1] = s;
            if (_ringCount < RingFrames) _ringCount++;
            else _ringHead = (_ringHead + 1) % RingFrames;
        }
    }

    /// <summary>Moves queued interleaved left / right samples into <paramref name="dest"/>; returns the floats written.</summary>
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
                dest[(i * 2) + 1] = _ring[(k * 2) + 1];
            }
            _ringHead = (_ringHead + n) % RingFrames;
            _ringCount -= n;
            return n * 2;
        }
    }

    /// <summary>Drops the queued samples.</summary>
    public void Clear()
    {
        lock (_ringLock) { _ringHead = _ringCount = 0; }
    }
}
