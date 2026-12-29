using NesCore;

namespace PmCore;

// Sound (Audio): one square wave from timer 3, high while its count is at or below the pivot (so the pivot sets the pulse width
// and the preset the pitch), at the volume of AUD_VOL ($71 bits 1-0: 0, 50 %, 50 %, 100 %); AUD_CTRL ($70) bits 1-0 not 0 mute
// it. The host gets the output averaged over each of its sample periods, with the DC removed, as interleaved stereo (the same
// on both sides).
public sealed partial class Pm
{
    [NonState] int _sampleRate = 48000;
    [NonState] long _audioPhase;
    [NonState] long _audioSum;
    [NonState] long _audioSumCycles;
    [NonState] float _hpIn, _hpOut;
    [NonState] readonly float[] _audioQueue = new float[32768];
    [NonState] int _audioHead, _audioCount;

    /// <summary>Drop the sound at its source (speculative frames).</summary>
    [NonState] public bool DiscardOutput;

    /// <summary>Output sample rate the host wants.</summary>
    public int SampleRate
    {
        get => _sampleRate;
        set => _sampleRate = Math.Clamp(value, 8000, 192000);
    }

    static ReadOnlySpan<byte> VolumeLevel => [0, 1, 1, 2];

    void ResetAudio()
    {
        _audioSum = _audioSumCycles = 0;
        _hpIn = _hpOut = 0;
    }

    void AdvanceAudio(int c)
    {
        // speculative frames leave the resampler as it was: after run-ahead's state load the next real frame's samples are
        // exactly those of a plain run (the resampler is not emulated state)
        if (DiscardOutput) return;
        int level = (_io[0x70] & 3) == 0 && _pivotReached && !SoundMuted ? VolumeLevel[_io[0x71] & 3] : 0; // SoundMuted: Pm.Inspect.cs
        long rate = _sampleRate;
        while (c > 0)
        {
            long need = (CpuClock - _audioPhase + rate - 1) / rate;
            int take = (int)Math.Min(c, Math.Max(1, need));
            _audioSum += level * take;
            _audioSumCycles += take;
            _audioPhase += take * rate;
            c -= take;
            if (_audioPhase < CpuClock) continue;
            _audioPhase -= CpuClock;
            float x = _audioSumCycles == 0 ? 0 : _audioSum / (2f * _audioSumCycles);
            _audioSum = _audioSumCycles = 0;
            float y = x - _hpIn + 0.996f * _hpOut;
            _hpIn = x;
            _hpOut = y;
            if (_soundHistory.On) RecordSoundHistory(y);
            if (_audioCount > _audioQueue.Length - 2) continue;
            float s = y * 0.6f;
            int tail = (_audioHead + _audioCount) % _audioQueue.Length;
            _audioQueue[tail] = s;
            _audioQueue[(tail + 1) % _audioQueue.Length] = s;
            _audioCount += 2;
        }
    }

    /// <summary>Moves queued samples (interleaved stereo) into <paramref name="dest"/>; returns how many.</summary>
    public int ReadSamples(float[] dest)
    {
        ArgumentNullException.ThrowIfNull(dest);
        int n = Math.Min(dest.Length & ~1, _audioCount);
        for (int i = 0; i < n; i++) dest[i] = _audioQueue[(_audioHead + i) % _audioQueue.Length];
        _audioHead = (_audioHead + n) % _audioQueue.Length;
        _audioCount -= n;
        return n;
    }

    /// <summary>Drops the queued samples.</summary>
    public void ClearAudio()
    {
        _audioHead = _audioCount = 0;
    }
}
