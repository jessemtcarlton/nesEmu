namespace NesCore.Audio;

/// <summary>
/// Streaming WSOLA (waveform-similarity overlap-add) time stretcher for mono or interleaved stereo float audio: changes the
/// playback tempo without changing pitch. Written from scratch, no dependencies.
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
/// Stereo: positions, lengths and counts are in frames (one left/right pair); the search scores both channels together and
/// both are cut at the same place, so the image stays where it was and the channels never trade places. Mono is computed
/// exactly as before stereo existed (same arithmetic, same results).
///
/// The output queue is bounded (<see cref="MaxQueued"/>); on overflow the oldest samples are dropped.
/// </summary>
public sealed class TimeStretch
{
    readonly int _h, _w, _seek, _ch;
    readonly float[] _win;
    float[] _in;             // interleaved frames
    int _inLen;
    long _inBase;            // absolute frame index of _in[0]
    double _pos;             // nominal absolute start of the next analysis frame
    long _prev = -1;         // absolute start of the previous frame (-1: none yet)
    readonly float[] _tail;  // windowed second half of the previous frame, to be added to the next frame
    float[] _out;
    int _outHead, _outLen;
    double _tempo = 1;

    /// <param name="sampleRate">Samples (frames) per second.</param>
    /// <param name="channels">1 = mono, 2 = interleaved left/right.</param>
    public TimeStretch(int sampleRate = 44100, int channels = 1)
    {
        if (channels is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(channels));
        _ch = channels;
        _h = Math.Max(32, (int)Math.Round(sampleRate * 0.015));
        _w = 2 * _h;
        _seek = Math.Max(8, (int)Math.Round(sampleRate * 0.010));
        _win = new float[_w];
        for (int i = 0; i < _w; i++) _win[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / _w)); // periodic Hann: shifted halves sum to 1
        _tail = new float[_h * channels];
        _in = new float[16384 * channels];
        _out = new float[8192 * channels];
        MaxQueued = sampleRate / 4;
    }

    /// <summary>Tempo factor, clamped to 0.1..32. May change at any time.</summary>
    public double Tempo { get => _tempo; set => _tempo = Math.Clamp(value, 0.1, 32); }

    /// <summary>1 = mono, 2 = interleaved stereo (fixed at construction).</summary>
    public int Channels => _ch;

    /// <summary>Upper bound of the pending output (frames); the oldest are dropped beyond it.</summary>
    public int MaxQueued { get; set; }

    /// <summary>Output frames ready to <see cref="Pull"/>.</summary>
    public int Available => _outLen;

    /// <summary>Approximate latency in frames (input needed before output appears).</summary>
    public int Latency => _w + _seek * 2;

    /// <summary>Input needed after <see cref="Reset"/> before the first output appears (a frame plus the search margin).</summary>
    public int StartupInput => _w + _seek;

    /// <summary>Frame hop (also the length of the fade tail) in frames.</summary>
    public int HopSize => _h;

    /// <summary>Forgets all input, output and phase state.</summary>
    public void Reset()
    {
        _inLen = 0; _inBase = 0; _pos = 0; _prev = -1;
        Array.Clear(_tail);
        _outHead = _outLen = 0;
    }

    /// <summary>Copies the faded-out remainder of the last frame (H frames, zeros if none) into dest, then resets.</summary>
    public void TakeTail(float[] dest)
    {
        ArgumentNullException.ThrowIfNull(dest);
        if (_prev >= 0) Array.Copy(_tail, dest, _h * _ch); else Array.Clear(dest, 0, _h * _ch);
        Reset();
    }

    /// <summary>Appends <paramref name="frames"/> frames (frames x channels floats).</summary>
    public void Push(float[] samples, int frames) => Push(samples.AsSpan(0, frames * _ch));

    /// <summary>Appends whole frames: the length is a multiple of <see cref="Channels"/>.</summary>
    public void Push(ReadOnlySpan<float> samples)
    {
        Compact();
        int frames = samples.Length / _ch;
        if ((_inLen + frames) * _ch > _in.Length) Array.Resize(ref _in, Math.Max(_in.Length * 2, (_inLen + frames) * _ch));
        samples[..(frames * _ch)].CopyTo(_in.AsSpan(_inLen * _ch));
        _inLen += frames;
        Process();
    }

    /// <summary>Appends silence so that everything pushed so far can come out (end of stream).</summary>
    public void Flush() => Push(new float[(_w + _seek * 2 + (int)(_h * _tempo)) * _ch]);

    /// <summary>Copies up to dest.Length / <see cref="Channels"/> ready frames; returns the number of frames.</summary>
    public int Pull(Span<float> dest)
    {
        int n = Math.Min(dest.Length / _ch, _outLen);
        _out.AsSpan(_outHead * _ch, n * _ch).CopyTo(dest);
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
        Array.Copy(_in, drop * _ch, _in, 0, (_inLen - drop) * _ch);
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
    // Stereo scores the left and right products together (one cut for both channels).
    int BestMatch(int refPos, int lo, int hi)
    {
        var x = _in;
        int h = _h;
        bool stereo = _ch == 2;
        double Score(int cand, int step)
        {
            double dot = 0, en = 1e-9;
            if (stereo)
            {
                int c2 = cand * 2, r2 = refPos * 2;
                for (int i = 0; i < 2 * h; i += 2 * step)
                {
                    float sl = x[c2 + i], sr = x[c2 + i + 1];
                    dot += x[r2 + i] * sl + x[r2 + i + 1] * sr;
                    en += sl * sl + sr * sr;
                }
            }
            else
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
        int h = _h, ch = _ch;
        if ((_outHead + _outLen + h) * ch > _out.Length)
        {
            if (_outHead > 0) { Array.Copy(_out, _outHead * ch, _out, 0, _outLen * ch); _outHead = 0; }
            if ((_outLen + h) * ch > _out.Length) Array.Resize(ref _out, Math.Max(_out.Length * 2, (_outLen + h) * ch));
        }
        int o = _outHead + _outLen;
        if (ch == 1)
        {
            for (int i = 0; i < h; i++) _out[o + i] = _tail[i] + _in[c + i] * _win[i];
            for (int i = 0; i < h; i++) _tail[i] = _in[c + h + i] * _win[h + i];
        }
        else
        {
            int o2 = o * 2, c2 = c * 2, h2 = h * 2;
            for (int i = 0; i < h; i++)
            {
                float wv = _win[i];
                int k = 2 * i;
                _out[o2 + k] = _tail[k] + _in[c2 + k] * wv;
                _out[o2 + k + 1] = _tail[k + 1] + _in[c2 + k + 1] * wv;
            }
            for (int i = 0; i < h; i++)
            {
                float wv = _win[h + i];
                int k = 2 * i;
                _tail[k] = _in[c2 + h2 + k] * wv;
                _tail[k + 1] = _in[c2 + h2 + k + 1] * wv;
            }
        }
        _outLen += h;
        if (_outLen > MaxQueued) { int drop = _outLen - MaxQueued; _outHead += drop; _outLen -= drop; }
    }
}
