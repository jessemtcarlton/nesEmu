using NesCore;

namespace CommodoreCore;

/// <summary>
/// The analogue half: the voice DACs and envelope multipliers, the filter, the master volume and the output, then the
/// band-limiting down to the host's sample rate. None of this feeds back into anything the CPU can read, so all of it is
/// <see cref="NonStateAttribute"/>: a save state restarts the filter and resampler from rest, which is inaudible.
/// <para>Resampling: per cycle, one pole at 28 kHz, then box-averaging into an intermediate stream at four times the host rate,
/// then a 96-tap Kaiser-windowed low-pass that keeps every fourth sample, then a DC blocker (the C64's output capacitor).
/// About 15 operations per cycle plus 96 multiply-adds per host sample.</para>
/// </summary>
public sealed partial class Sid
{
    const int FirTaps = 96, Oversample = 4;
    /// <summary>One voice at full swing (2048 x 255) maps to 1.0 inside the mixer.</summary>
    const float VoiceScale = 1f / (2048f * 255f);
    /// <summary>The mixer output at full volume with everything at full swing is several voices plus DC: scaled to leave headroom.</summary>
    const float OutGain = 0.3f;

    double _clockRate = 985248;
    int _sampleRate = 48000;

    /// <summary>Skip sample generation (run-ahead frames). The oscillators, noise and envelopes still run exactly.</summary>
    [NonState] public bool DiscardOutput;

    // filter and mixer (rebuilt from the registers and the model by EnsureCoefficients)
    [NonState] int _coefKey = -1;
    [NonState] float _f, _damp, _dc;
    [NonState] int _zero;
    [NonState] float _lp, _bp;
    // resampler
    [NonState] float _preA, _pre, _boxSum, _dcIn, _dcOut, _dcR;
    [NonState] int _boxN, _dec, _rpos;
    [NonState] ulong _phase, _step;
    [NonState] float[] _taps = [];
    [NonState] float[] _ring = new float[2 * FirTaps];
    [NonState] float[] _out = [];
    [NonState] int _outCount;

    /// <summary>The Φ2 clock in Hz: 985248 (PAL) or 1022727 (NTSC). Sets the pitch of everything and the filter's cutoff.</summary>
    public double ClockRate
    {
        get => _clockRate;
        set
        {
            if (!(value >= 100000 && value <= 10000000)) throw new ArgumentOutOfRangeException(nameof(value));
            _clockRate = value;
            SetupAudio();
        }
    }

    /// <summary>The host's output rate in Hz (e.g. 48000). Changing it clears the output buffer.</summary>
    public int SampleRate
    {
        get => _sampleRate;
        set
        {
            if (value is < 8000 or > 192000) throw new ArgumentOutOfRangeException(nameof(value));
            _sampleRate = value;
            SetupAudio();
        }
    }

    /// <summary>Copies up to dest.Length finished samples (mono, -1..1) into <paramref name="dest"/>, oldest first, and removes
    /// them from the buffer. Returns how many were copied. The buffer holds one second; samples beyond that are dropped.</summary>
    public int ReadSamples(float[] dest)
    {
        ArgumentNullException.ThrowIfNull(dest);
        int n = Math.Min(dest.Length, _outCount);
        Array.Copy(_out, dest, n);
        if (n < _outCount) Array.Copy(_out, n, _out, 0, _outCount - n);
        _outCount -= n;
        return n;
    }

    /// <summary>Discards the buffered samples (the filter and resampler keep running).</summary>
    public void ClearAudio() => _outCount = 0;

    void SetupAudio()
    {
        double inter = (double)_sampleRate * Oversample;
        if (inter > _clockRate) inter = _clockRate;
        _step = (ulong)(inter / _clockRate * 4294967296.0);
        _preA = (float)(1 - Math.Exp(-2 * Math.PI * 28000 / _clockRate));
        _dcR = (float)(1 - 2 * Math.PI * 8 / _sampleRate);
        _taps = BuildTaps(0.47 * _sampleRate / inter);
        if (_out.Length != _sampleRate) _out = new float[_sampleRate];
        _coefKey = -1;
        ResetAudio();
    }

    void ResetAudio()
    {
        _lp = _bp = _pre = _boxSum = _dcIn = _dcOut = 0;
        _boxN = _dec = _rpos = 0;
        _phase = 0;
        Array.Clear(_ring);
        _outCount = 0;
    }

    /// <summary>A low-pass FIR with the given cutoff (cycles per input sample), Kaiser window (beta 8, about -80 dB stop band),
    /// unity gain at DC.</summary>
    static float[] BuildTaps(double cutoff)
    {
        var t = new float[FirTaps];
        double sum = 0, mid = (FirTaps - 1) / 2.0, i0b = BesselI0(8);
        var h = new double[FirTaps];
        for (int i = 0; i < FirTaps; i++)
        {
            double x = i - mid;
            double sinc = x == 0 ? 2 * cutoff : Math.Sin(2 * Math.PI * cutoff * x) / (Math.PI * x);
            double r = x / mid;
            double w = BesselI0(8 * Math.Sqrt(Math.Max(0, 1 - r * r))) / i0b;
            h[i] = sinc * w;
            sum += h[i];
        }
        for (int i = 0; i < FirTaps; i++) t[i] = (float)(h[i] / sum);
        return t;
    }

    static double BesselI0(double x)
    {
        double s = 1, term = 1, q = x * x / 4;
        for (int k = 1; k < 40; k++)
        {
            term *= q / (k * k);
            s += term;
            if (term < 1e-12 * s) break;
        }
        return s;
    }

    /// <summary>
    /// Filter cutoff of the 6581 against the 11-bit FC register, approximated from published measurements of real chips: the
    /// curve is far from the data sheet's straight line. It barely moves over the bottom third of the range (a floor of about
    /// 200 Hz), then rises steeply. Individual chips differ by a factor of two or more; this is a typical one.
    /// </summary>
    static readonly (int Fc, double Hz)[] Cutoff6581 =
    [
        (0, 200), (256, 210), (512, 240), (768, 340), (1024, 700), (1280, 1700), (1536, 4000), (1792, 8000), (2047, 13000),
    ];

    static double CutoffHz(SidModel model, int fc)
    {
        // the 8580's cutoff is close to linear: about 30 Hz to 12 kHz
        if (model == SidModel.Mos8580) return 30 + fc * (12000.0 - 30) / 2047;
        for (int i = 1; i < Cutoff6581.Length; i++)
        {
            if (fc > Cutoff6581[i].Fc) continue;
            var (f0, h0) = Cutoff6581[i - 1];
            var (f1, h1) = Cutoff6581[i];
            double u = (double)(fc - f0) / (f1 - f0);
            return h0 * Math.Pow(h1 / h0, u); // interpolate on a log scale, as the curves are drawn
        }
        return Cutoff6581[^1].Hz;
    }

    void EnsureCoefficients()
    {
        int fc = (Regs[0x15] & 7) | Regs[0x16] << 3;
        int res = Regs[0x17] >> 4;
        int key = fc | res << 11 | (int)_model << 15;
        if (key == _coefKey) return;
        _coefKey = key;
        double hz = Math.Min(CutoffHz(_model, fc), _clockRate / 8);
        _f = (float)(2 * Math.Sin(Math.PI * hz / _clockRate));
        // resonance: the 8580's is strong and roughly exponential in the register, the 6581's is milder (both approximate)
        double q = _model == SidModel.Mos8580 ? 0.707 * Math.Pow(2, res / 7.5) : 0.707 + res * 0.07;
        _damp = (float)(1 / q);
        // The 6581's waveform DACs idle well below mid-scale and its mixer carries a large DC offset, so the master volume
        // also scales a constant: writing the volume register plays 4-bit samples (game speech and drums rely on it). The
        // 8580 is nearly centred and the same trick is barely audible.
        _zero = _model == SidModel.Mos6581 ? 0x380 : 0x800;
        _dc = _model == SidModel.Mos6581 ? 1.0f : 0.06f;
    }

    void AudioCycle()
    {
        int route = Regs[0x17], mode = Regs[0x18];
        int zero = _zero, filt = 0, direct = 0;
        // a voice whose envelope is at zero contributes nothing whatever its waveform: skip the waveform work
        int mute = MuteMask; // the audio viewer's debug mutes (Sid.Inspect.cs): a muted voice is left out like a silent one
        int e0 = (mute & 1) != 0 ? 0 : _env[0], e1 = (mute & 2) != 0 ? 0 : _env[1], e2 = (mute & 4) != 0 ? 0 : _env[2];
        int s0 = e0 == 0 ? 0 : (WaveOut(0) - zero) * e0;
        int s1 = e1 == 0 ? 0 : (WaveOut(1) - zero) * e1;
        int s2 = e2 == 0 ? 0 : (WaveOut(2) - zero) * e2;
        if ((route & 1) != 0) filt += s0; else direct += s0;
        if ((route & 2) != 0) filt += s1; else direct += s1;
        if ((route & 4) != 0) filt += s2; else if ((mode & 0x80) == 0) direct += s2; // 3OFF mutes voice 3 unless filtered
        // two-integrator state-variable filter, one step per cycle
        float x = filt * VoiceScale;
        float hp = x - _lp - _damp * _bp;
        _bp += _f * hp;
        _lp += _f * _bp;
        float fo = 0;
        if ((mode & 0x10) != 0) fo += _lp;
        if ((mode & 0x20) != 0) fo += _bp;
        if ((mode & 0x40) != 0) fo += hp;
        float mix = (direct * VoiceScale + fo + _dc) * (mode & 15) * (OutGain / 15f);
        _pre += _preA * (mix - _pre);
        _boxSum += _pre;
        _boxN++;
        _phase += _step;
        if (_phase >= 0x100000000UL)
        {
            _phase -= 0x100000000UL;
            Emit(_boxSum / _boxN);
            _boxSum = 0;
            _boxN = 0;
        }
    }

    void Emit(float x)
    {
        float[] ring = _ring;
        int p = _rpos;
        ring[p] = x;
        ring[p + FirTaps] = x;
        p = p + 1 == FirTaps ? 0 : p + 1;
        _rpos = p;
        if (++_dec < Oversample) return;
        _dec = 0;
        float[] taps = _taps;
        float y = 0;
        for (int k = 0; k < taps.Length; k++) y += taps[k] * ring[p + k];
        // DC blocker: the C64's output coupling capacitor
        float o = y - _dcIn + _dcR * _dcOut;
        _dcIn = y;
        _dcOut = o;
        if (_outCount < _out.Length) _out[_outCount++] = Math.Clamp(o, -1f, 1f);
        if (History is { On: true } h) RecordHistory(h, o);
    }
}
