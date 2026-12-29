using NesCore;

namespace MdCore;

// Sound: the YM2612 makes one stereo sample every 144 68000 clocks (1008 master clocks, about 53.3 kHz); the SN76489 ticks every
// 16 Z80 clocks (240 master clocks) and is averaged over each YM2612 sample. The two are added at the console's relative level,
// optionally low-passed like the Model 1's output stage, resampled to the host rate (linear interpolation), DC-filtered and
// queued as interleaved stereo.
public sealed partial class Md
{
    const int YmClocks = 1008, PsgClocks = 240;
    const int RingFrames = 16384;
    [NonState] readonly float[] _ring = new float[RingFrames * 2];
    [NonState] int _ringHead, _ringCount;
    [NonState] readonly object _ringLock = new();

    /// <summary>Output rate the host wants.</summary>
    [NonState] public int SampleRate = 48000;
    /// <summary>Drop all output (run-ahead, rollback, headless tests); the chips still run.</summary>
    [NonState] public bool DiscardOutput;
    /// <summary>The Model 1's output low-pass (about 3.4 kHz, one pole; a host setting that changes only the sound).</summary>
    [NonState] public bool LowPass = true;

    /// <summary>Level of the FM sum (YM2612 units) and of the PSG (<see cref="SmsCore.SmsPsg.Mono"/> units, -1..1) in the mix.</summary>
    const float FmGain = 1f / 32768f, PsgGain = 0.125f;
    /// <summary>Level of the 32X's PWM output (-0.5..0.5 at full swing) in the mix.</summary>
    const float PwmGain = 0.8f;
    const double LowPassHz = 3390.0;

    long _audioAt;
    int _ymPhase, _psgPhase;
    /// <summary>The Sega CD's PCM (32.552 kHz) and CD-DA (44.1 kHz) clocks against the master clock, and the CD-DA sample held.</summary>
    long _pcmAcc, _cddaAcc;
    int _cddaL, _cddaR;
    /// <summary>Level of the Sega CD's PCM and CD-DA (16-bit full scale) in the mix (an assumption: about the FM's level).</summary>
    const float PcmGain = 0.6f / 32768f, CddaGain = 0.6f / 32768f;
    float _psgAcc;
    [NonState] float _lpL, _lpR;
    [NonState] float _prevL, _prevR, _curL, _curR;
    [NonState] long _resamplePhase;
    [NonState] double _hpL, _hpR;

    void ResetAudio()
    {
        _ymPhase = _psgPhase = 0;
        _psgAcc = 0;
        _pcmAcc = _cddaAcc = 0;
        _cddaL = _cddaR = 0;
        _lpL = _lpR = _prevL = _prevR = _curL = _curR = 0;
        _resamplePhase = 0;
        _hpL = _hpR = 0;
    }

    /// <summary>Runs the sound chips up to master clock <paramref name="until"/>.</summary>
    void RunAudio(long until)
    {
        while (_audioAt < until)
        {
            int step = (int)Math.Min(Math.Min(PsgClocks - _psgPhase, YmClocks - _ymPhase), until - _audioAt);
            _psgAcc += Psg.Mono() * step;
            _audioAt += step;
            if (Mcd is { } cd)
            {
                long master = Pal ? (long)PalMaster : (long)NtscMaster;
                _pcmAcc += step * (long)MegaCd.SubClock;
                if (_pcmAcc >= Rf5c164.ClocksPerSample * master) { _pcmAcc -= Rf5c164.ClocksPerSample * master; cd.Pcm.Clock(); }
                _cddaAcc += step * 44100L;
                if (_cddaAcc >= master) { _cddaAcc -= master; cd.CddaSample(out _cddaL, out _cddaR); }
            }
            _psgPhase += step;
            _ymPhase += step;
            if (_psgPhase == PsgClocks) { _psgPhase = 0; Psg.Tick(); }
            if (_ymPhase == YmClocks)
            {
                _ymPhase = 0;
                Ym.Clock();
                float psg = _psgAcc * (PsgGain / YmClocks);
                _psgAcc = 0;
                if (_soundHistory.On) RecordSoundHistory(psg); // the audio viewer (Md.Inspect.cs)
                float pl = 0, pr = 0;
                Mars?.PwmOut(_audioAt, out pl, out pr);
                if ((PwmMuteMask & 1) != 0) pl = 0; // debug mutes (Md.Inspect.cs)
                if ((PwmMuteMask & 2) != 0) pr = 0;
                float cl = 0, cr = 0;
                if (Mcd is { } c)
                {
                    cl = c.Pcm.Left * PcmGain + _cddaL * CddaGain;
                    cr = c.Pcm.Right * PcmGain + _cddaR * CddaGain;
                }
                if (!DiscardOutput) MixSample(Ym.Left * FmGain + psg + pl * PwmGain, Ym.Right * FmGain + psg + pr * PwmGain, cl, cr);
            }
        }
    }

    /// <summary>One sample: the console's sound (<paramref name="l"/>, <paramref name="r"/>, through the Model 1's filter when
    /// on) and the Sega CD's (<paramref name="cdL"/>, <paramref name="cdR"/>, mixed after it).</summary>
    void MixSample(float l, float r, float cdL = 0, float cdR = 0)
    {
        if (LowPass)
        {
            float k = (float)(1 - Math.Exp(-2 * Math.PI * LowPassHz / ((Pal ? PalMaster : NtscMaster) / YmClocks)));
            _lpL += (l - _lpL) * k; _lpR += (r - _lpR) * k;
            l = _lpL; r = _lpR;
        }
        l += cdL; r += cdR;
        _prevL = _curL; _prevR = _curR;
        _curL = l; _curR = r;
        double inputRate = (Pal ? PalMaster : NtscMaster) / YmClocks;
        int rate = SampleRate <= 0 ? 48000 : SampleRate;
        _resamplePhase += rate;
        long step = (long)inputRate;
        while (_resamplePhase >= step)
        {
            _resamplePhase -= step;
            float frac = 1f - (float)_resamplePhase / rate;
            float il = _prevL + (_curL - _prevL) * frac, ir = _prevR + (_curR - _prevR) * frac;
            // DC blocker (the console's output capacitors), about 10 Hz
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

    /// <summary>Copies pending sound, interleaved left / right; returns the floats written.</summary>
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

    public void ClearAudio()
    {
        lock (_ringLock) { _ringHead = _ringCount = 0; }
    }
}
