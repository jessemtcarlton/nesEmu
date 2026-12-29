using NesCore;

namespace CommodoreCore;

// The sound. Registers 10-13 (900Ah-900Dh): bit 7 turns the voice on, bits 0-6 (X) set its pitch; register 14 (900Eh) bits 0-3 is
// the volume of the sum. The Programmer's Reference Guide / data sheet formula: f = Φ2 / (D x (127 - X)) with D = 256 (bass,
// 900Ah), 128 (alto), 64 (soprano) and 32 (noise), so each voice is an octave above the one before.
public sealed partial class Vic6560
{
    // Each voice is a 7-bit counter counting up from X; when it reaches 127 it reloads X and the square wave flips, so it flips
    // every (127 - X) steps. The steps come every 128 (bass), 64, 32 and 16 (noise) cycles: one whole period is D x (127 - X).
    readonly byte[] _count = new byte[4];
    int _flips; // bit v: the square wave of voice v (for the noise voice: the clock of its shift register)
    ushort _lfsr = 0xACE1;
    int _audioDiv;

    // Output: the 0..60 level summed over the cycles of one host sample (a box filter, enough to tame the aliasing of squares
    // at 1 MHz), then a DC blocker standing in for the VIC-20's AC-coupled audio output.
    /// <summary>No sound output while set (the machine's speculative frames): the voices still run, the output path stands still.</summary>
    [NonState] public bool MuteAudio;
    [NonState] int _sampleRate = 44100;
    [NonState] int _samplePhase, _accCycles;
    [NonState] long _acc;
    [NonState] float _dcIn, _dcOut;
    [NonState] readonly float[] _ring = new float[16384];
    [NonState] int _ringRead, _ringCount;

    /// <summary>Host sample rate of <see cref="ReadSamples"/> (default 44100).</summary>
    public int SampleRate
    {
        get => _sampleRate;
        set { _sampleRate = Math.Clamp(value, 8000, 192000); ClearAudio(); }
    }

    void ResetAudio()
    {
        Array.Clear(_count);
        _flips = 0;
        _lfsr = 0xACE1;
        _audioDiv = 0;
        ClearAudio();
    }

    /// <summary>Drops the samples not yet read and restarts the output filter (after a reset, a state load or a pause).</summary>
    public void ClearAudio()
    {
        _samplePhase = _accCycles = 0;
        _acc = 0;
        _dcIn = _dcOut = 0;
        _ringRead = _ringCount = 0;
    }

    /// <summary>Copies the mono samples (-1..1) made since the last call into <paramref name="dest"/>; returns how many. Samples
    /// that do not fit stay for the next call (the buffer keeps about 0.35 s and drops the oldest beyond that).</summary>
    public int ReadSamples(float[] dest)
    {
        ArgumentNullException.ThrowIfNull(dest);
        int n = Math.Min(dest.Length, _ringCount);
        for (int i = 0; i < n; i++)
        {
            dest[i] = _ring[_ringRead];
            _ringRead = (_ringRead + 1) & (_ring.Length - 1);
        }
        _ringCount -= n;
        return n;
    }

    void AudioCycle()
    {
        _audioDiv = (_audioDiv + 1) & 127;
        if ((_audioDiv & 15) == 0)
        {
            // Noise every 16 cycles, soprano every 32, alto every 64, bass every 128.
            StepVoice(3);
            if ((_audioDiv & 31) == 0) StepVoice(2);
            if ((_audioDiv & 63) == 0) StepVoice(1);
            if ((_audioDiv & 127) == 0) StepVoice(0);
        }
        // speculative frames (run-ahead) make no sound: the output path stands still, so after the rollback it carries on
        // exactly where the real frames left it
        if (MuteAudio) return;
        _acc += Level();
        _accCycles++;
        _samplePhase += _sampleRate;
        if (_samplePhase >= ClockHz)
        {
            _samplePhase -= ClockHz;
            EmitSample();
        }
    }

    void StepVoice(int v)
    {
        byte x = (byte)(Regs[10 + v] & 0x7F);
        int c = (_count[v] + 1) & 0x7F;
        if (c == 0x7F)
        {
            c = x;
            _flips ^= 1 << v;
            // The noise voice clocks a shift register on each of its flips (BeamRacer's own 16-bit maximal-length register; the
            // real one's length and taps are not documented, see COMMODORE-VIC.md).
            if (v == 3) _lfsr = (ushort)(_lfsr >> 1 ^ (-(_lfsr & 1) & 0xB400));
        }
        _count[v] = (byte)c;
    }

    int Level()
    {
        int vol = Regs[14] & 15;
        if (vol == 0) return 0;
        int on = ((Regs[10] >> 7) | (Regs[11] >> 7) << 1 | (Regs[12] >> 7) << 2) & _flips & ~MuteMask; // debug mutes: Vic6560.Inspect.cs
        int n = (on & 1) + ((on >> 1) & 1) + ((on >> 2) & 1) + ((Regs[13] & 0x80) != 0 && (MuteMask & 8) == 0 ? _lfsr & 1 : 0);
        return n * vol;
    }

    void EmitSample()
    {
        float x = _accCycles == 0 ? 0 : _acc / (60f * _accCycles);
        _acc = 0;
        _accCycles = 0;
        // DC blocker, corner about 20 Hz at 44.1 kHz.
        float y = x - _dcIn + 0.997f * _dcOut;
        _dcIn = x;
        _dcOut = y;
        y = Math.Clamp(y * 1.6f, -1f, 1f);
        int w = (_ringRead + _ringCount) & (_ring.Length - 1);
        _ring[w] = y;
        if (_ringCount == _ring.Length) _ringRead = (_ringRead + 1) & (_ring.Length - 1);
        else _ringCount++;
        if (History is { On: true } h) RecordHistory(h, y);
    }
}
