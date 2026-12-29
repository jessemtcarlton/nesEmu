using NesCore;
using MdCore;

namespace FmTownsCore;

// Sound: the YM2612 (the Mega Drive core's, FM TOWNS Technical Databook 5.4) on an 8 MHz clock, one sample every 144 of its
// clocks (55.56 kHz; the clock is the commonly cited one, unverified); the RF5C68 PCM at 8 MHz / 384 (20.83 kHz, unverified)
// held between its samples; CD-DA from the drive at 44.1 kHz. All three are added at the output rate of the YM2612, resampled to
// the host rate (linear interpolation), DC-filtered and queued as interleaved stereo. FM and PCM interrupts are IRQ 13.
public sealed partial class Towns
{
    const int FmRate = 8_000_000 / 144;
    const int PcmRate = 8_000_000 / 384;
    const int CdRate = 44_100;

    public readonly Ym2612 Fm = new() { Ladder = false };
    public readonly Rf5c68 Pcm = new();
    public byte SoundMute, AudioReg, PcmIrqMask, PcmIrqFlags;
    public readonly byte[] Volume = new byte[4];

    /// <summary>CPU clock up to which sound has been made, and the fractional sample clocks.</summary>
    long _soundAt;
    long _fmRem;
    int _pcmAcc, _cdAcc;
    int _cdL, _cdR;

    const int RingFrames = 16384;
    [NonState] readonly float[] _ring = new float[RingFrames * 2];
    [NonState] int _ringHead, _ringCount;
    [NonState] readonly Lock _ringLock = new();
    [NonState] public int SampleRate = 48000;
    [NonState] public bool DiscardOutput;
    [NonState] float _prevL, _prevR, _curL, _curR;
    [NonState] long _resamplePhase;
    [NonState] double _hpL, _hpR;

    bool SoundIrq => (PcmIrqFlags & PcmIrqMask) != 0 || (Fm.ReadStatus() & 3) != 0;

    byte SoundIrqCause() => (byte)(((PcmIrqFlags & PcmIrqMask) != 0 ? 8 : 0) | ((Fm.ReadStatus() & 3) != 0 ? 1 : 0));

    void ResetSound()
    {
        Fm.Reset();
        Pcm.Reset();
        SoundMute = 0;
        AudioReg = 0;
        PcmIrqMask = PcmIrqFlags = 0;
        Array.Clear(Volume);
        _soundAt = Cpu.Cycles;
        _fmRem = 0;
        _pcmAcc = _cdAcc = 0;
        _cdL = _cdR = 0;
    }

    byte PcmWaveRead(int o) => Pcm.Wave[Pcm.Bank * 0x1000 + o];

    void PcmWaveWrite(int o, byte v) => Pcm.Wave[Pcm.Bank * 0x1000 + o] = v;

    void PcmWrite(int reg, byte v) => Pcm.Write(reg, v);

    /// <summary>Makes sound up to the CPU's clock.</summary>
    void RunSound()
    {
        long now = Cpu.Cycles;
        long d = now - _soundAt;
        if (d <= 0) return;
        _soundAt = now;
        _fmRem += d * FmRate;
        int n = (int)(_fmRem / CpuClock);
        _fmRem -= (long)n * CpuClock;
        for (int i = 0; i < n; i++)
        {
            Fm.Clock();
            _pcmAcc += PcmRate;
            if (_pcmAcc >= FmRate)
            {
                _pcmAcc -= FmRate;
                Pcm.Clock();
                if (Pcm.RegionFlags != 0)
                {
                    PcmIrqFlags |= Pcm.RegionFlags;
                    Pcm.RegionFlags = 0;
                }
            }
            _cdAcc += CdRate;
            while (_cdAcc >= FmRate)
            {
                _cdAcc -= FmRate;
                CdAudioSample(out _cdL, out _cdR);
            }
            if (History is { On: true } h) RecordSoundHistory(h); // the audio viewer (Towns.Inspect.cs)
            if (DiscardOutput) continue;
            float l = 0, r = 0;
            if ((SoundMute & 2) != 0) { l += Fm.Left / 65536f; r += Fm.Right / 65536f; }
            if ((SoundMute & 1) != 0) { l += Pcm.Left / 65536f; r += Pcm.Right / 65536f; }
            l += _cdL / 65536f;
            r += _cdR / 65536f;
            MixSample(l, r);
        }
    }

    void MixSample(float l, float r)
    {
        _prevL = _curL; _prevR = _curR;
        _curL = l; _curR = r;
        int rate = SampleRate <= 0 ? 48000 : SampleRate;
        _resamplePhase += rate;
        while (_resamplePhase >= FmRate)
        {
            _resamplePhase -= FmRate;
            float frac = 1f - (float)_resamplePhase / rate;
            float il = _prevL + (_curL - _prevL) * frac, ir = _prevR + (_curR - _prevR) * frac;
            const double Pole = 0.9987;
            double ol = il - _hpL; _hpL = il - ol * Pole;
            double or = ir - _hpR; _hpR = ir - or * Pole;
            lock (_ringLock)
            {
                int tail = (_ringHead + _ringCount) % RingFrames;
                _ring[tail * 2] = (float)ol;
                _ring[tail * 2 + 1] = (float)or;
                if (_ringCount < RingFrames) _ringCount++;
                else _ringHead = (_ringHead + 1) % RingFrames;
            }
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

    /// <summary>Drops queued sound.</summary>
    public void ClearAudio()
    {
        lock (_ringLock) { _ringHead = _ringCount = 0; }
    }
}
