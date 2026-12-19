namespace NesCore.Audio;

/// <summary>
/// Streaming WSOLA (waveform-similarity overlap-add) time stretcher for mono float audio: changes the playback
/// tempo without changing pitch. Written from scratch, no dependencies.
///
/// Usage: set <see cref="Tempo"/> (output duration = input duration / tempo; 2 = twice as fast, 0.5 = half speed),
/// <see cref="Push(ReadOnlySpan{float})"/> input as it arrives, <see cref="Pull"/> whatever output is ready.
///
/// Algorithm: the input is cut into Hann-windowed frames of 2H samples (H = 15 ms) that are overlap-added at a fixed
/// synthesis hop of H. The nominal analysis hop is H*tempo; for every frame the start is searched within +-10 ms
/// of the nominal position for the segment that best continues the waveform of the previous frame (normalised
/// cross-correlation against the samples that naturally followed it), which keeps periodic tones in phase at the
/// seams. At tempo 1 the best match is exactly the natural continuation, so the output equals the input (delayed).
/// For tempo greater than 2 the analysis hop exceeds the frame length, so whole stretches of input are skipped:
/// the output is then a sequence of short cross-faded snippets of normal pitch. That is the intended behaviour
/// at very high fast-forward speeds. Latency is about 2H + search = 40 ms.
///
/// The output queue is bounded (<see cref="MaxQueued"/>); on overflow the oldest samples are dropped.
/// </summary>
public sealed class TimeStretch
{
    readonly int _h, _w, _seek;
    readonly float[] _win;
    float[] _in = new float[16384];
    int _inLen;
    long _inBase;            // absolute index of _in[0]
    double _pos;             // nominal absolute start of the next analysis frame
    long _prev = -1;         // absolute start of the previous frame (-1: none yet)
    readonly float[] _tail;  // windowed second half of the previous frame, to be added to the next frame
    float[] _out = new float[8192];
    int _outHead, _outLen;
    double _tempo = 1;

    public TimeStretch(int sampleRate = 44100)
    {
        _h = Math.Max(32, (int)Math.Round(sampleRate * 0.015));
        _w = 2 * _h;
        _seek = Math.Max(8, (int)Math.Round(sampleRate * 0.010));
        _win = new float[_w];
        for (int i = 0; i < _w; i++) _win[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / _w)); // periodic Hann: shifted halves sum to 1
        _tail = new float[_h];
        MaxQueued = sampleRate / 4;
    }

    /// <summary>Tempo factor, clamped to 0.1..32. May change at any time.</summary>
    public double Tempo { get => _tempo; set => _tempo = Math.Clamp(value, 0.1, 32); }

    /// <summary>Upper bound of the pending output (samples); the oldest are dropped beyond it.</summary>
    public int MaxQueued { get; set; }

    /// <summary>Output samples ready to <see cref="Pull"/>.</summary>
    public int Available => _outLen;

    /// <summary>Approximate latency in samples (input needed before output appears).</summary>
    public int Latency => _w + _seek * 2;

    /// <summary>Input needed after <see cref="Reset"/> before the first output appears (a frame plus the search margin).</summary>
    public int StartupInput => _w + _seek;

    /// <summary>Frame hop (also the length of the fade tail) in samples.</summary>
    public int HopSize => _h;

    /// <summary>Forgets all input, output and phase state.</summary>
    public void Reset()
    {
        _inLen = 0; _inBase = 0; _pos = 0; _prev = -1;
        Array.Clear(_tail);
        _outHead = _outLen = 0;
    }

    /// <summary>Copies the faded-out remainder of the last frame (H samples, zeros if none) into dest, then resets.</summary>
    public void TakeTail(float[] dest)
    {
        if (_prev >= 0) Array.Copy(_tail, dest, _h); else Array.Clear(dest, 0, _h);
        Reset();
    }

    public void Push(float[] samples, int count) => Push(samples.AsSpan(0, count));

    public void Push(ReadOnlySpan<float> samples)
    {
        Compact();
        if (_inLen + samples.Length > _in.Length) Array.Resize(ref _in, Math.Max(_in.Length * 2, _inLen + samples.Length));
        samples.CopyTo(_in.AsSpan(_inLen));
        _inLen += samples.Length;
        Process();
    }

    /// <summary>Appends silence so that everything pushed so far can come out (end of stream).</summary>
    public void Flush() => Push(new float[_w + _seek * 2 + (int)(_h * _tempo)]);

    /// <summary>Copies up to dest.Length ready samples; returns the count.</summary>
    public int Pull(Span<float> dest)
    {
        int n = Math.Min(dest.Length, _outLen);
        _out.AsSpan(_outHead, n).CopyTo(dest);
        _outHead += n; _outLen -= n;
        if (_outLen == 0) _outHead = 0;
        return n;
    }

    void Compact()
    {
        long keep = _prev >= 0 ? Math.Min(_prev + _h, (long)_pos - _seek) : (long)_pos - _seek;
        keep = Math.Max(keep - 1, _inBase);
        int drop = (int)Math.Min(keep - _inBase, _inLen);
        if (drop <= 0) return;
        Array.Copy(_in, drop, _in, 0, _inLen - drop);
        _inLen -= drop; _inBase += drop;
    }

    void Process()
    {
        long end = _inBase + _inLen;
        while (true)
        {
            long nominal = (long)Math.Round(_pos);
            if (nominal + _seek + _w > end) break;
            long c;
            if (_prev < 0) c = Math.Max(nominal, _inBase);
            else
            {
                // reference: the samples that naturally followed the previous frame's first half
                long lo = Math.Max(nominal - _seek, _inBase), hi = nominal + _seek;
                long refPos = _prev + _h;
                if (refPos < _inBase) refPos = _inBase; // skipped far ahead and compacted: degrade gracefully
                c = BestMatch((int)(refPos - _inBase), (int)(lo - _inBase), (int)(hi - _inBase)) + _inBase;
            }
            Emit((int)(c - _inBase));
            _prev = c;
            _pos += _h * _tempo;
        }
    }

    // Normalised cross-correlation search: coarse (step 2, every other sample), then refined +-1 at full resolution.
    int BestMatch(int refPos, int lo, int hi)
    {
        var x = _in;
        int h = _h;
        double Score(int cand, int step)
        {
            double dot = 0, en = 1e-9;
            for (int i = 0; i < h; i += step) { float s = x[cand + i]; dot += x[refPos + i] * s; en += s * s; }
            return dot / Math.Sqrt(en);
        }
        int best = (lo + hi) / 2;
        double bs = double.NegativeInfinity;
        for (int c = lo; c <= hi; c += 2)
        {
            double s = Score(c, 2);
            if (s > bs) { bs = s; best = c; }
        }
        int b2 = best; bs = double.NegativeInfinity;
        for (int c = Math.Max(lo, best - 1); c <= Math.Min(hi, best + 1); c++)
        {
            double s = Score(c, 1);
            if (s > bs) { bs = s; b2 = c; }
        }
        return b2;
    }

    void Emit(int c)
    {
        int h = _h;
        if (_outHead + _outLen + h > _out.Length)
        {
            if (_outHead > 0) { Array.Copy(_out, _outHead, _out, 0, _outLen); _outHead = 0; }
            if (_outLen + h > _out.Length) Array.Resize(ref _out, Math.Max(_out.Length * 2, _outLen + h));
        }
        int o = _outHead + _outLen;
        for (int i = 0; i < h; i++) _out[o + i] = _tail[i] + _in[c + i] * _win[i];
        for (int i = 0; i < h; i++) _tail[i] = _in[c + h + i] * _win[h + i];
        _outLen += h;
        if (_outLen > MaxQueued) { int drop = _outLen - MaxQueued; _outHead += drop; _outLen -= drop; }
    }
}
