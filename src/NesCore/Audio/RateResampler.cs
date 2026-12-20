namespace NesCore.Audio;

/// <summary>
/// Streaming fine-ratio resampler for dynamic rate control: converts a block of samples by a ratio close to 1 (output
/// samples per input sample, e.g. 1.00265 when a 60.0988 Hz game is locked to a 59.94 Hz display). 4-point cubic Hermite
/// (Catmull-Rom) interpolation - for ratios within a fraction of a percent of 1 its error is far below the APU's own
/// 14 kHz low-pass, and it is continuous across blocks and ratio changes (the read position simply carries over).
/// At ratio 1 every output sample is an input sample (delayed by two samples).
/// <para>Mono or interleaved stereo (<see cref="Channels"/>): counts are in frames, and both channels of a frame are read at the
/// same position, so they keep their timing and their places.</para>
/// </summary>
public sealed class RateResampler
{
    float[] _w = new float[4096];
    float[] _out = new float[4096];
    double _pos = 1; // read position in frames of _w (history occupies frames 0..2)
    readonly float[] _h = new float[6]; // the last three input frames
    int _ch = 1;

    /// <summary>1 = mono, 2 = interleaved left/right. A change starts over (as <see cref="Reset"/>); setting the same value is
    /// free, so hosts set it before every block.</summary>
    public int Channels
    {
        get => _ch;
        set
        {
            if (value is not (1 or 2)) throw new ArgumentOutOfRangeException(nameof(value));
            if (value == _ch) return;
            _ch = value;
            Reset();
        }
    }

    public void Reset() { _pos = 1; Array.Clear(_h); }

    /// <summary>Resamples n input frames; returns the output buffer (valid until the next call) and its length in frames in count.</summary>
    public float[] Process(float[] src, int n, double ratio, out int count)
    {
        ArgumentNullException.ThrowIfNull(src);
        int ch = _ch;
        int len = n + 3;
        if (_w.Length < len * ch) _w = new float[len * ch * 2];
        var w = _w;
        Array.Copy(_h, w, 3 * ch);
        Array.Copy(src, 0, w, 3 * ch, n * ch);
        double step = 1.0 / Math.Clamp(ratio, 0.5, 2.0);
        int max = (int)(n * (1.0 / step)) + 4;
        if (_out.Length < max * ch) _out = new float[max * ch * 2];
        var o = _out;
        int c = 0;
        double p = _pos;
        int last = len - 3; // interpolation between w[i] and w[i+1] needs w[i-1] .. w[i+2]
        if (ch == 1)
        {
            while (true)
            {
                int i = (int)p;
                if (i > last) break;
                float t = (float)(p - i);
                o[c++] = CatmullRom(w[i - 1], w[i], w[i + 1], w[i + 2], t);
                p += step;
            }
        }
        else
        {
            while (true)
            {
                int i = (int)p;
                if (i > last) break;
                float t = (float)(p - i);
                int k = 2 * i;
                o[2 * c] = CatmullRom(w[k - 2], w[k], w[k + 2], w[k + 4], t);
                o[2 * c + 1] = CatmullRom(w[k - 1], w[k + 1], w[k + 3], w[k + 5], t);
                c++;
                p += step;
            }
        }
        _pos = p - last;
        Array.Copy(w, (len - 3) * ch, _h, 0, 3 * ch);
        count = c;
        return o;
    }

    static float CatmullRom(float xm, float x0, float x1, float x2, float t)
    {
        float a = -0.5f * xm + 1.5f * x0 - 1.5f * x1 + 0.5f * x2;
        float b = xm - 2.5f * x0 + 2f * x1 - 0.5f * x2;
        float cc = -0.5f * xm + 0.5f * x1;
        return ((a * t + b) * t + cc) * t + x0;
    }
}
