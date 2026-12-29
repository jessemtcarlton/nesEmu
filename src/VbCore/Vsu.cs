using NesCore;

namespace VbCore;

/// <summary>
/// The Virtual Sound Unit: five channels playing 32-sample, 6-bit waveforms (channel 5 with frequency sweep / modulation) and a
/// noise channel, each with an envelope, stereo levels and an automatic shut-off. It is run in steps of its output rate (480 CPU
/// cycles, about 41.7 kHz, where the hardware samples its channels): each channel moves on by the base clocks of a step
/// (5 MHz, noise 500 kHz), the levels are mixed as documented (Output Procedure), and the DC-blocking RC filter (7.2 Hz) is
/// applied; the result is averaged down to the host's rate as interleaved stereo floats.
/// </summary>
public sealed partial class Vsu
{
    /// <summary>CPU cycles of one output step.</summary>
    public const int StepCycles = 480;
    /// <summary>Output steps a second (20 MHz / 480).</summary>
    public const double StepRate = Vb.CpuClock / (double)StepCycles;
    // the timing units of the registers, in output steps: 3.84 ms, 15.36 ms, 0.96 ms and 7.68 ms
    const int IntervalUnit = 160, EnvelopeUnit = 640, SweepFast = 40, SweepSlow = 320;
    const int RingFrames = 16384;

    /// <summary>Waveform RAM: 5 x 32 six-bit samples.</summary>
    public readonly byte[] Wave = new byte[5 * 32];
    /// <summary>Modulation RAM: 32 signed values.</summary>
    public readonly byte[] Mod = new byte[32];

    // per channel (0-5)
    readonly bool[] _active = new bool[6];
    readonly byte[] _int = new byte[6], _lrv = new byte[6], _ev0 = new byte[6], _ev1 = new byte[6], _ram = new byte[6];
    readonly ushort[] _freq = new ushort[6], _freqCur = new ushort[6];
    readonly int[] _freqCounter = new int[6], _pos = new int[6], _durCounter = new int[6], _envCounter = new int[6], _env = new int[6];
    // channel 5's sweep / modulation, channel 6's noise
    byte _swp;
    int _modCounter, _modPos, _nextFreq;
    int _lfsr, _noiseBit;

    long _syncedAt;
    int _phase;
    // the RC filter's last input and output, per side
    double _inL, _inR, _outL, _outR;

    /// <summary>Output rate the host wants.</summary>
    [NonState] public int SampleRate = 48000;
    /// <summary>Drop all output (run-ahead, rollback, headless tests).</summary>
    [NonState] public bool DiscardOutput;
    [NonState] long _resample;
    [NonState] double _accL, _accR;
    [NonState] int _accN;
    [NonState] float _lastL, _lastR;
    [NonState] readonly float[] _ring = new float[RingFrames * 2];
    [NonState] int _ringHead, _ringCount;
    [NonState] readonly Lock _ringLock = new();

    public void PowerOn()
    {
        Array.Clear(Wave);
        Array.Clear(Mod);
        _inL = _inR = _outL = _outR = 0;
    }

    /// <summary>Every channel stopped and every register zero (the state the console appears to start in).</summary>
    public void Reset(long now)
    {
        Array.Clear(_active); Array.Clear(_int); Array.Clear(_lrv); Array.Clear(_ev0); Array.Clear(_ev1); Array.Clear(_ram);
        Array.Clear(_freq); Array.Clear(_freqCur); Array.Clear(_freqCounter); Array.Clear(_pos); Array.Clear(_durCounter);
        Array.Clear(_envCounter); Array.Clear(_env);
        _swp = 0;
        _modCounter = _modPos = _nextFreq = 0;
        _lfsr = _noiseBit = 0;
        _syncedAt = now;
        _phase = 0;
    }

    /// <summary>Runs the sound unit up to CPU cycle <paramref name="now"/>.</summary>
    public void Sync(long now)
    {
        long n = now - _syncedAt;
        if (n <= 0) return;
        _syncedAt = now;
        _phase += (int)Math.Min(n, int.MaxValue / 2);
        while (_phase >= StepCycles)
        {
            _phase -= StepCycles;
            Step();
        }
    }

    bool AnyActive()
    {
        foreach (bool a in _active) if (a) return true;
        return false;
    }

    /// <summary>A byte written at VSU address <paramref name="a"/> (mirrored every 800h) at CPU cycle <paramref name="now"/>.</summary>
    public void Write(long now, uint a, byte v)
    {
        Sync(now);
        a &= 0x7FF;
        if (a < 0x280)
        {
            // waveform RAM takes writes only while every channel is silent
            if (!AnyActive()) Wave[(a >> 7) * 32 + ((a >> 2) & 31)] = (byte)(v & 63);
            return;
        }
        if (a < 0x300)
        {
            if (!_active[4]) Mod[(a >> 2) & 31] = v;
            return;
        }
        if (a == 0x580)
        {
            if ((v & 1) != 0) Array.Clear(_active);
            return;
        }
        if (a is < 0x400 or >= 0x580) return;
        int ch = (int)((a - 0x400) >> 6), reg = (int)((a >> 2) & 15);
        switch (reg)
        {
            case 0:
                _int[ch] = v;
                _active[ch] = (v & 0x80) != 0;
                _freqCounter[ch] = 2048 - _freqCur[ch];
                _pos[ch] = 0;
                _durCounter[ch] = ((v & 31) + 1) * IntervalUnit;
                _envCounter[ch] = ((_ev0[ch] & 7) + 1) * EnvelopeUnit;
                if (ch == 4)
                {
                    _modCounter = SweepPeriod();
                    _modPos = 0;
                    _nextFreq = NewFrequency();
                    if (_nextFreq > 2047) _active[4] = false;
                }
                if (ch == 5) _lfsr = 0;
                break;
            case 1: _lrv[ch] = v; break;
            case 2:
                _freq[ch] = (ushort)((_freq[ch] & 0x700) | v);
                _freqCur[ch] = (ushort)((_freqCur[ch] & 0x700) | v);
                break;
            case 3:
                _freq[ch] = (ushort)((_freq[ch] & 0xFF) | (v & 7) << 8);
                _freqCur[ch] = (ushort)((_freqCur[ch] & 0xFF) | (v & 7) << 8);
                break;
            case 4:
                _ev0[ch] = v;
                _env[ch] = v >> 4;
                break;
            case 5:
                _ev1[ch] = v;
                if (ch == 5) _lfsr = 0;
                break;
            case 6:
                if (ch < 5) _ram[ch] = (byte)(v & 7);
                break;
            case 7:
                if (ch == 4) _swp = v;
                break;
        }
    }

    int SweepPeriod() => ((_swp >> 4) & 7) * ((_swp & 0x80) != 0 ? SweepSlow : SweepFast);

    /// <summary>Channel 5's next frequency: the sweep shifts and adds / subtracts the current value; modulation adds the next
    /// modulation value to the frequency last written.</summary>
    int NewFrequency()
    {
        if ((_ev1[4] & 0x10) == 0)
        {
            int f = _freqCur[4], d = f >> (_swp & 7);
            return (_swp & 8) != 0 ? f + d : f - d;
        }
        return (_freq[4] + (sbyte)Mod[_modPos & 31]) & 0x7FF;
    }

    void Step()
    {
        int sumL = 0, sumR = 0;
        for (int ch = 0; ch < 6; ch++)
        {
            _channelOut[ch] = 0;
            if (!_active[ch]) continue;
            // the frequency counter: one sample every (2048 - frequency) base clocks
            int period = 2048 - _freqCur[ch];
            _freqCounter[ch] -= ch == 5 ? 12 : 120;
            if (_freqCounter[ch] <= 0)
            {
                int k = -_freqCounter[ch] / period + 1;
                _freqCounter[ch] += k * period;
                if (ch == 5) for (int i = 0; i < k; i++) NoiseStep();
                else _pos[ch] = (_pos[ch] + k) & 31;
            }
            // automatic shut-off
            if ((_int[ch] & 0x20) != 0 && --_durCounter[ch] <= 0)
            {
                _active[ch] = false;
                continue;
            }
            // envelope
            if (--_envCounter[ch] <= 0)
            {
                _envCounter[ch] = ((_ev0[ch] & 7) + 1) * EnvelopeUnit;
                if ((_ev1[ch] & 1) != 0)
                {
                    bool grow = (_ev0[ch] & 8) != 0;
                    if (!grow && _env[ch] > 0) _env[ch]--;
                    else if (grow && _env[ch] < 15) _env[ch]++;
                    else if ((_ev1[ch] & 2) != 0) _env[ch] = _ev0[ch] >> 4;
                }
            }
            if (ch == 4 && SweepPeriod() != 0 && --_modCounter <= 0) ModulationFrame();
            if (!_active[ch]) continue;
            int sample = ch == 5 ? _noiseBit * 63 : _ram[ch] <= 4 ? Wave[_ram[ch] * 32 + _pos[ch]] : 0;
            int e = _env[ch], lv = _lrv[ch] >> 4, rv = _lrv[ch] & 15;
            int al = (lv * e) >> 3, ar = (rv * e) >> 3;
            if (lv != 0 && e != 0) al++;
            if (rv != 0 && e != 0) ar++;
            _channelOut[ch] = (sample - 32) * (al + ar) / (2f * 32 * 16); // the audio viewer's scope (Vsu.Inspect.cs)
            if ((MuteMask >> ch & 1) != 0) continue; // a debug mute: the channel runs, its output is left out
            sumL += sample * al;
            sumR += sample * ar;
        }
        // the top 10 of 14 bits (at most 685), then the RC high-pass (Analog Output)
        int l = sumL >> 4, r = sumR >> 4;
        const double Alpha = 0.022 / (0.022 + 1 / StepRate);
        _outL = Alpha * (_outL + l - _inL); _inL = l;
        _outR = Alpha * (_outR + r - _inR); _inR = r;
        Output((float)(_outL / 700), (float)(_outR / 700));
        if (History is { On: true } h) RecordHistory(h, (float)((_outL + _outR) / 1400));
    }

    void ModulationFrame()
    {
        _modCounter = SweepPeriod();
        // the value computed at the start of the frame now becomes the frequency, then the next one is computed
        if ((_ev1[4] & 0x40) != 0)
        {
            _freqCur[4] = (ushort)(_nextFreq & 0x7FF);
            if ((_ev1[4] & 0x10) != 0)
            {
                _modPos++;
                if (_modPos >= 32) _modPos = (_ev1[4] & 0x20) != 0 ? 0 : 31;
            }
        }
        _nextFreq = NewFrequency();
        // a sweep past the top stops the channel at once
        if (_nextFreq > 2047) _active[4] = false;
    }

    void NoiseStep()
    {
        int tap = ((_ev1[5] >> 4) & 7) switch { 0 => 14, 1 => 10, 2 => 13, 3 => 4, 4 => 8, 5 => 6, 6 => 9, _ => 11 };
        int bit = ~((_lfsr >> 7) ^ (_lfsr >> tap)) & 1;
        _lfsr = ((_lfsr << 1) | bit) & 0x7FFF;
        _noiseBit = bit;
    }

    // ---------------------------------------------------------------- host output

    void Output(float l, float r)
    {
        if (DiscardOutput) return;
        _accL += l; _accR += r; _accN++;
        int rate = SampleRate <= 0 ? 48000 : SampleRate;
        // host samples per step = rate / (20 MHz / 480), in integers: rate * 480 against 20 MHz
        _resample += (long)rate * StepCycles;
        while (_resample >= Vb.CpuClock)
        {
            _resample -= Vb.CpuClock;
            if (_accN > 0)
            {
                _lastL = Math.Clamp((float)(_accL / _accN), -1f, 1f);
                _lastR = Math.Clamp((float)(_accR / _accN), -1f, 1f);
                _accL = _accR = 0;
                _accN = 0;
            }
            Push(_lastL, _lastR);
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

    /// <summary>Values a state could carry that the sound unit indexes with.</summary>
    internal bool IsConsistent()
    {
        for (int ch = 0; ch < 6; ch++)
            if (_pos[ch] is < 0 or > 31 || _ram[ch] > 7 || _env[ch] is < 0 or > 15 || _freqCur[ch] > 2047) return false;
        return _phase is >= 0 and < StepCycles && _modPos is >= 0 and < 32;
    }

    /// <summary>Feeds the sound registers and memories into a hash (<see cref="Vb.StateHash"/>).</summary>
    internal void Hash(ref uint h)
    {
        void B(ref uint x, int b) { x = (x ^ (byte)b) * 16777619; }
        foreach (byte b in Wave) B(ref h, b);
        foreach (byte b in Mod) B(ref h, b);
        for (int ch = 0; ch < 6; ch++)
        {
            B(ref h, _active[ch] ? 1 : 0); B(ref h, _int[ch]); B(ref h, _lrv[ch]); B(ref h, _ev0[ch]); B(ref h, _ev1[ch]);
            B(ref h, _freqCur[ch]); B(ref h, _freqCur[ch] >> 8); B(ref h, _pos[ch]); B(ref h, _env[ch]);
        }
        B(ref h, _lfsr); B(ref h, _lfsr >> 8);
    }
}
