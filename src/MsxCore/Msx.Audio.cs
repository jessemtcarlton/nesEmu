using NesCore;

namespace MsxCore;

// Sound: the PSG and the cartridges' sound chips step every 32 CPU cycles (the PSG's counting rate), the FM unit every 72 (the
// YM2413's sample period), the key click is port C bit 7; the sum is averaged down to the host rate, DC-filtered and queued. Mono.
public sealed partial class Msx
{
    const int TickCycles = 32;
    const int RingFrames = 16384;
    [NonState] readonly float[] _ring = new float[RingFrames];
    [NonState] int _ringHead, _ringCount;
    [NonState] readonly object _ringLock = new();
    [NonState] int _sampleRate = 48000;
    /// <summary>Drop all output (run-ahead, rollback, headless tests).</summary>
    [NonState] public bool DiscardOutput;

    long _audioAt;
    int _tickPhase, _fmPhase;
    float _fmOut;
    double _acc;
    int _accTicks;
    double _outPhase;
    double _hp;

    public int SampleRate { get => _sampleRate; set => _sampleRate = value <= 0 ? 48000 : value; }

    void RunAudio(long until)
    {
        while (_audioAt < until)
        {
            int step = (int)Math.Min(TickCycles - _tickPhase, until - _audioAt);
            _audioAt += step;
            _tickPhase += step;
            _fmPhase += step;
            if (FmUnit && _fmPhase >= 72) { _fmPhase -= 72; _fmOut = Fm.Clock(); }
            if (_tickPhase < TickCycles) continue;
            _tickPhase = 0;
            Psg.Tick();
            float s = Psg.Output();
            if (Cart is { HasSound: true } c) s += c.SoundTick();
            if ((PortC & 0x80) != 0) s += 0.1f;
            if (FmUnit) s += _fmOut * 0.8f;
            _acc += s;
            _accTicks++;
            // one output sample every ClockHz / TickCycles / SampleRate ticks
            _outPhase += SampleRate;
            const double TickRate = ClockHz / TickCycles;
            if (_outPhase >= TickRate)
            {
                _outPhase -= TickRate;
                double v = _acc / _accTicks;
                _acc = 0; _accTicks = 0;
                // DC blocker (the output capacitor), about 10 Hz
                double o = v - _hp; _hp = v - o * 0.9987;
                if (!DiscardOutput) Push((float)o);
                if (_soundHistory.On) RecordSoundHistory((float)o); // the audio viewer (Msx.Inspect.cs)
            }
        }
    }

    void Push(float v)
    {
        lock (_ringLock)
        {
            int tail = (_ringHead + _ringCount) % RingFrames;
            _ring[tail] = v;
            if (_ringCount < RingFrames) _ringCount++;
            else _ringHead = (_ringHead + 1) % RingFrames;
        }
    }

    public int ReadSamples(float[] dest)
    {
        ArgumentNullException.ThrowIfNull(dest);
        lock (_ringLock)
        {
            int n = Math.Min(dest.Length, _ringCount);
            for (int i = 0; i < n; i++) dest[i] = _ring[(_ringHead + i) % RingFrames];
            _ringHead = (_ringHead + n) % RingFrames;
            _ringCount -= n;
            return n;
        }
    }

    public void ClearAudio()
    {
        lock (_ringLock) { _ringHead = _ringCount = 0; }
    }
}
