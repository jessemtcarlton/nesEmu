namespace NesCore.Audio;

/// <summary>
/// Streaming fine-ratio resampler for dynamic rate control: converts a block of samples by a ratio close to 1 (output
/// samples per input sample, e.g. 1.00265 when a 60.0988 Hz game is locked to a 59.94 Hz display). 4-point cubic Hermite
/// (Catmull-Rom) interpolation - for ratios within a fraction of a percent of 1 its error is far below the APU's own
/// 14 kHz low-pass, and it is continuous across blocks and ratio changes (the read position simply carries over).
/// At ratio 1 every output sample is an input sample (delayed by two samples).
/// </summary>
public sealed class RateResampler
{
    float[] _w = new float[4096];
    float[] _out = new float[4096];
    double _pos = 1; // read position in _w (history occupies _w[0..2])
    float _h0, _h1, _h2;

    public void Reset() { _pos = 1; _h0 = _h1 = _h2 = 0; }

    /// <summary>Resamples n input samples; returns the output buffer (valid until the next call) and its length in count.</summary>
    public float[] Process(float[] src, int n, double ratio, out int count)
    {
        int len = n + 3;
        if (_w.Length < len) _w = new float[len * 2];
        var w = _w;
        w[0] = _h0; w[1] = _h1; w[2] = _h2;
        Array.Copy(src, 0, w, 3, n);
        double step = 1.0 / Math.Clamp(ratio, 0.5, 2.0);
        int max = (int)(n * (1.0 / step)) + 4;
        if (_out.Length < max) _out = new float[max * 2];
        var o = _out;
        int c = 0;
        double p = _pos;
        int last = len - 3; // interpolation between w[i] and w[i+1] needs w[i-1] .. w[i+2]
        while (true)
        {
            int i = (int)p;
            if (i > last) break;
            float t = (float)(p - i);
            float xm = w[i - 1], x0 = w[i], x1 = w[i + 1], x2 = w[i + 2];
            // Catmull-Rom
            float a = -0.5f * xm + 1.5f * x0 - 1.5f * x1 + 0.5f * x2;
            float b = xm - 2.5f * x0 + 2f * x1 - 0.5f * x2;
            float cc = -0.5f * xm + 0.5f * x1;
            o[c++] = ((a * t + b) * t + cc) * t + x0;
            p += step;
        }
        _pos = p - last;
        _h0 = w[len - 3]; _h1 = w[len - 2]; _h2 = w[len - 1];
        count = c;
        return o;
    }
}
