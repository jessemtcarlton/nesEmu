namespace NesCore.Audio;

/// <summary>
/// Turns the APU's per-frame samples into device-rate samples for any emulation speed. Both hosts keep the audio
/// device at a fixed rate; this class sits between <c>Apu.ReadSamples</c> and the device queue.
///
///  * speed == 1: samples pass straight through (no added latency).
///  * speed != 1 and <see cref="PitchCorrect"/>: samples go through a <see cref="TimeStretch"/> whose tempo is the
///    actual emulation speed, so the device receives about one second of audio per wall-clock second at the
///    original pitch. Above ~2x the stretcher plays cross-faded snippets of normal pitch (see TimeStretch); the
///    tempo is clamped to 32 and any surplus is dropped by the bounded queues.
///  * speed != 1 and not PitchCorrect: muted (the original behaviour).
///
/// Transitions are click free: leaving the stretcher cross-fades its faded-out tail with the direct signal, and a
/// restart after <see cref="Reset"/> fades in over 5 ms.
///
/// Mono or interleaved stereo (<see cref="Channels"/>): counts are in frames, and every gain (fades, cross-fades) is applied to
/// both samples of a frame alike, so left stays left.
/// </summary>
public sealed class SpeedAudio
{
    TimeStretch _ts;
    readonly int _rate;
    float[] _out = new float[16384];
    float[] _xt;            // cross-fade partner (zeros = plain fade-in), HopSize frames
    int _xi, _xn;           // cross-fade progress / length
    enum Mode { Idle, Direct, Stretch, Mute }
    Mode _mode;
    double _measured = 1;
    float[]? _silence;
    long _lastTicks;

    public SpeedAudio(int sampleRate, int channels = 1)
    {
        _rate = sampleRate;
        _ts = new TimeStretch(sampleRate, channels);
        _xt = new float[_ts.HopSize * channels];
        _xn = 0;
    }

    /// <summary>1 = mono, 2 = interleaved left/right. A change starts over (as <see cref="Reset"/>); setting the same value is
    /// free, so hosts set it before every frame.</summary>
    public int Channels
    {
        get => _ts.Channels;
        set
        {
            if (value == _ts.Channels) return;
            _ts = new TimeStretch(_rate, value); // a core or the stereo setting changed: rare, so the allocation is fine
            _xt = new float[_ts.HopSize * value];
            _silence = null;
            Reset();
        }
    }

    /// <summary>Pitch-corrected audio at non-1x speeds (default); off = muted at non-1x.</summary>
    public bool PitchCorrect { get; set; } = true;

    /// <summary>Speeds within this distance of 1 are treated as normal speed.</summary>
    const double Eps = 0.005;

    /// <summary>Drops all state; the next samples fade in. Call after seeking (load state, rewind, ROM change).</summary>
    public void Reset()
    {
        _ts.Reset();
        _mode = Mode.Idle;
        StartFade();
    }

    void StartFade()
    {
        Array.Clear(_xt);
        _xi = 0; _xn = Math.Min(_ts.HopSize, _rate / 200); // 5 ms (frames)
    }

    /// <summary>
    /// Running estimate of the real emulation speed for unthrottled ("max") mode: call once per emulated frame with
    /// the current tick count; returns the smoothed speed relative to <paramref name="nativeFps"/>, clamped to 1..16.
    /// </summary>
    public double MeasureSpeed(long ticks, long freq, double nativeFps)
    {
        if (_lastTicks != 0 && ticks > _lastTicks)
        {
            double dt = (ticks - _lastTicks) / (double)freq;
            double inst = 1.0 / (dt * nativeFps);
            _measured += (Math.Clamp(inst, 0.5, 64) - _measured) * 0.1;
        }
        _lastTicks = ticks;
        return Math.Clamp(_measured, 1, 16);
    }

    /// <summary>Forget the measured speed (the loop was idle).</summary>
    public void ResetMeasure() { _lastTicks = 0; _measured = 1; }

    /// <summary>Converts n emulator frames (n x <see cref="Channels"/> floats) at the given speed (1 = normal). Returns the output
    /// buffer (valid until the next call) and its length in frames.
    /// <paramref name="stretch"/>: time-stretch a non-1x speed even when <see cref="PitchCorrect"/> is off (a 50 Hz game paced at
    /// 60 Hz at 100% speed, NesCore.Pacing.HostRate: that is normal play, never muted).</summary>
    public float[] Process(float[] src, int n, double speed, out int count, bool stretch = false)
    {
        count = 0;
        bool direct = Math.Abs(speed - 1) < Eps;
        Mode target = direct ? Mode.Direct : PitchCorrect || stretch ? Mode.Stretch : Mode.Mute;
        int h = _ts.HopSize, ch = _ts.Channels;
        if (n * ch > _out.Length) Array.Resize(ref _out, n * ch);

        if (target == Mode.Direct)
        {
            if (_mode == Mode.Stretch)
            {
                _ts.TakeTail(_xt); // the stretched signal fades out while the direct signal fades in
                _xi = 0; _xn = h;
            }
            _mode = Mode.Direct;
            Array.Copy(src, _out, n * ch);
            ApplyFade(_out, n);
            count = n;
            return _out;
        }

        // leaving the direct signal: this frame is played with a fade-out so the cut is click free
        if (_mode == Mode.Direct)
        {
            Array.Copy(src, _out, n * ch);
            int len = Math.Min(n, h);
            for (int i = 0; i < len; i++)
            {
                float t = (i + 0.5f) / len;
                float g = 0.5f + 0.5f * MathF.Cos(MathF.PI * t);
                if (ch == 1) _out[n - len + i] *= g;
                else { int k = (n - len + i) * 2; _out[k] *= g; _out[k + 1] *= g; }
            }
            count = n;
        }
        else if (_mode == Mode.Stretch && target == Mode.Mute)
        {
            _ts.TakeTail(_out); // fade-out of the last stretched frame
            count = h;
        }

        if (target == Mode.Mute)
        {
            if (_mode != Mode.Mute) { _ts.Reset(); StartFade(); }
            _mode = Mode.Mute;
            return _out;
        }

        // Stretch
        if (_mode != Mode.Stretch)
        {
            _ts.Reset(); _mode = Mode.Stretch;
            // normal play through the stretcher (50 Hz game paced at 60 Hz): its first output needs a frame and a search
            // window of input (~40 ms), more than the device queue holds. Leading silence covers that wait, so the queue does
            // not run dry when the game starts, a state is loaded or rewinding ends.
            if (stretch) _ts.Push(_silence ??= new float[_ts.StartupInput * ch]);
        }
        _ts.Tempo = speed;
        _ts.Push(src, n);
        int avail = _ts.Available;
        if ((count + avail) * ch > _out.Length) Array.Resize(ref _out, (count + avail) * ch);
        count += _ts.Pull(_out.AsSpan(count * ch, avail * ch));
        return _out;
    }

    void ApplyFade(float[] buf, int n)
    {
        bool stereo = _ts.Channels == 2;
        for (int i = 0; i < n && _xi < _xn; i++, _xi++)
        {
            float t = (_xi + 0.5f) / _xn;
            float rise = 0.5f - 0.5f * MathF.Cos(MathF.PI * t);
            if (!stereo) buf[i] = buf[i] * rise + _xt[_xi];
            else
            {
                int k = 2 * i, x = 2 * _xi;
                buf[k] = buf[k] * rise + _xt[x];
                buf[k + 1] = buf[k + 1] * rise + _xt[x + 1];
            }
        }
    }
}
