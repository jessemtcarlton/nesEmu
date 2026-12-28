using NesCore;

namespace SmsCore;

// Sound: the PSG ticks every 16 CPU cycles and is averaged over each 72-cycle period (the YM2413's sample period, about
// 49.7 kHz); the FM sample is added there; the result is resampled to the host rate (linear interpolation), DC-filtered and
// queued. Mono for the Master System and SG-1000, interleaved stereo for the Game Gear.
public sealed partial class Sms
{
    const int CyclesPerSample = 72;
    const int RingFrames = 16384;
    [NonState] readonly float[] _ring = new float[RingFrames * 2];
    [NonState] int _ringHead, _ringCount;
    [NonState] readonly object _ringLock = new();

    /// <summary>Output rate the host wants.</summary>
    [NonState] public int SampleRate = 48000;
    /// <summary>Drop all output (run-ahead, rollback, headless tests).</summary>
    [NonState] public bool DiscardOutput;

    long _audioAt;
    int _psgPhase;
    int _samplePhase;
    float _accL, _accR;
    float _prevL, _prevR, _curL, _curR;
    long _resamplePhase;
    double _hpL, _hpR;

    /// <summary>Sound channels the host gets: 2 for the Game Gear, 1 otherwise.</summary>
    public int Channels => Model == SmsModel.GameGear ? 2 : 1;

    /// <summary>Runs the sound chips up to CPU cycle <paramref name="until"/>.</summary>
    void RunAudio(long until)
    {
        bool stereo = Model == SmsModel.GameGear;
        while (_audioAt < until)
        {
            // the next PSG tick or sample boundary, whichever is first
            int toTick = 16 - _psgPhase, toSample = CyclesPerSample - _samplePhase;
            int step = (int)Math.Min(Math.Min(toTick, toSample), until - _audioAt);
            float l, r;
            if (stereo) Psg.StereoOut(out l, out r);
            else { l = Psg.Mono(); r = l; }
            _accL += l * step; _accR += r * step;
            _audioAt += step;
            _psgPhase += step;
            _samplePhase += step;
            if (_psgPhase == 16) { _psgPhase = 0; Psg.Tick(); }
            if (_samplePhase == CyclesPerSample)
            {
                _samplePhase = 0;
                float sl = _accL / CyclesPerSample, sr = _accR / CyclesPerSample;
                _accL = _accR = 0;
                if (_soundHistory.On) RecordSoundHistory(sl, sr); // the audio viewer (Sms.Inspect.cs)
                if (HasFm)
                {
                    float fm = Fm.Clock();
                    // port F2h: bit 0 = FM on, bit 1 = PSG muted unless set together with bit 0 (Japanese Master System)
                    bool fmOn = (_fmControl & 1) != 0, psgOn = _fmControl != 1 && _fmControl != 2;
                    if (!psgOn) sl = sr = 0;
                    if (fmOn) { sl += fm; sr += fm; }
                }
                MixSample(sl, sr);
            }
        }
    }

    void MixSample(float l, float r)
    {
        _prevL = _curL; _prevR = _curR;
        _curL = l; _curR = r;
        if (DiscardOutput) return;
        double inputRate = (Pal ? PalClock : NtscClock) / CyclesPerSample;
        int rate = SampleRate <= 0 ? 48000 : SampleRate;
        // output samples between the previous and this input sample, in units of 1 / (rate * inputRate)
        _resamplePhase += rate;
        long step = (long)inputRate;
        while (_resamplePhase >= step)
        {
            _resamplePhase -= step;
            float frac = 1f - (float)_resamplePhase / rate;
            float il = _prevL + (_curL - _prevL) * frac, ir = _prevR + (_curR - _prevR) * frac;
            // DC blocker (the consoles' output capacitors), about 10 Hz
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

    /// <summary>Copies pending sound: interleaved left / right for the Game Gear, mono otherwise; returns the floats written.</summary>
    public int ReadSamples(float[] dest)
    {
        ArgumentNullException.ThrowIfNull(dest);
        int ch = Channels;
        lock (_ringLock)
        {
            int n = Math.Min(dest.Length / ch, _ringCount);
            for (int i = 0; i < n; i++)
            {
                int k = (_ringHead + i) % RingFrames;
                if (ch == 2) { dest[i * 2] = _ring[k * 2]; dest[i * 2 + 1] = _ring[k * 2 + 1]; }
                else dest[i] = _ring[k * 2];
            }
            _ringHead = (_ringHead + n) % RingFrames;
            _ringCount -= n;
            return n * ch;
        }
    }

    public void ClearAudio()
    {
        lock (_ringLock) { _ringHead = _ringCount = 0; }
    }
}
