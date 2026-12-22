using System.Numerics;

/// <summary>
/// The measures lrcompare uses: pictures as luma scaled to a common size and compared by SSIM (8x8 windows, the usual
/// constants for 8-bit values), and sound as mono at 16 kHz compared per second by the shape of its spectrum (64 log-spaced
/// bands, 60 Hz - 8 kHz, correlation of their levels in dB) and by the lag of its loudness envelope.
/// </summary>
static class LrMetrics
{
    public const int LumaW = 160, LumaH = 120, AudioRate = 16000;

    /// <summary>A picture (0xRRGGBB, w x h) as luma at <see cref="LumaW"/> x <see cref="LumaH"/>, averaging the source area of each cell.
    /// <paramref name="cw"/>, <paramref name="ch"/> (when larger than the picture): the picture is first centred on a black canvas of that
    /// size, so two pictures of nearly the same size keep the same pixel scale (336 and 320 pixels wide, a wider border).</summary>
    public static byte[] Luma(ReadOnlySpan<byte> rgb, int w, int h, int cw = 0, int ch = 0)
    {
        var o = new byte[LumaW * LumaH];
        if (w <= 0 || h <= 0) return o;
        int W = Math.Max(w, cw), H = Math.Max(h, ch), ox = (W - w) / 2, oy = (H - h) / 2;
        for (int y = 0; y < LumaH; y++)
        {
            int y0 = y * H / LumaH, y1 = Math.Max(y0 + 1, (y + 1) * H / LumaH);
            for (int x = 0; x < LumaW; x++)
            {
                int x0 = x * W / LumaW, x1 = Math.Max(x0 + 1, (x + 1) * W / LumaW);
                long sum = 0; int n = 0;
                for (int yy = y0; yy < y1; yy++)
                    for (int xx = x0; xx < x1; xx++)
                    {
                        n++;
                        int sx = xx - ox, sy = yy - oy;
                        if ((uint)sx >= (uint)w || (uint)sy >= (uint)h) continue;
                        int p = (sy * w + sx) * 3;
                        sum += (rgb[p] * 77 + rgb[p + 1] * 150 + rgb[p + 2] * 29) >> 8;
                    }
                o[y * LumaW + x] = (byte)(sum / n);
            }
        }
        return o;
    }

    /// <summary>Mean SSIM of two luma pictures over 8x8 windows (step 4); <paramref name="dx"/>, <paramref name="dy"/> shift the second
    /// picture (its pixel at x + dx, y + dy is compared with the first's at x, y; only windows inside both count): two cores that
    /// show the same picture through a different visible window (overscan, borders) line up.</summary>
    public static double Ssim(byte[] a, byte[] b, int dx = 0, int dy = 0)
    {
        const double C1 = 6.5025, C2 = 58.5225; // (0.01*255)^2, (0.03*255)^2
        double total = 0; int windows = 0;
        for (int y = Math.Max(0, -dy); y + 8 <= Math.Min(LumaH, LumaH - dy); y += 4)
            for (int x = Math.Max(0, -dx); x + 8 <= Math.Min(LumaW, LumaW - dx); x += 4)
            {
                double sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0;
                for (int j = 0; j < 8; j++)
                    for (int i = 0; i < 8; i++)
                    {
                        int k = (y + j) * LumaW + x + i, kb = (y + j + dy) * LumaW + x + i + dx;
                        double va = a[k], vb = b[kb];
                        sa += va; sb += vb; saa += va * va; sbb += vb * vb; sab += va * vb;
                    }
                double ma = sa / 64, mb = sb / 64;
                double va2 = saa / 64 - ma * ma, vb2 = sbb / 64 - mb * mb, cov = sab / 64 - ma * mb;
                total += (2 * ma * mb + C1) * (2 * cov + C2) / ((ma * ma + mb * mb + C1) * (va2 + vb2 + C2));
                windows++;
            }
        return windows == 0 ? 1 : total / windows;
    }

    /// <summary>16-bit stereo at <paramref name="rate"/> as mono floats at <see cref="AudioRate"/> (linear interpolation after a
    /// box filter as wide as the step, so tones above 8 kHz fold in only weakly).</summary>
    public static float[] Mono16k(ReadOnlySpan<short> stereo, double rate)
    {
        int frames = stereo.Length / 2;
        if (frames == 0 || rate <= 0) return [];
        var mono = new float[frames];
        for (int i = 0; i < frames; i++) mono[i] = (stereo[2 * i] + stereo[2 * i + 1]) / 65536f;
        double step = rate / AudioRate;
        int box = Math.Max(1, (int)step);
        if (box > 1)
        {
            var sm = new float[frames];
            double acc = 0;
            for (int i = 0; i < frames; i++)
            {
                acc += mono[i];
                if (i >= box) acc -= mono[i - box];
                sm[i] = (float)(acc / Math.Min(i + 1, box));
            }
            mono = sm;
        }
        int n = (int)(frames / step);
        var o = new float[n];
        for (int i = 0; i < n; i++)
        {
            double p = i * step; int k = (int)p; double t = p - k;
            o[i] = (float)(k + 1 < frames ? mono[k] * (1 - t) + mono[k + 1] * t : mono[Math.Min(k, frames - 1)]);
        }
        return o;
    }

    const int Fft = 2048, Bands = 64;

    /// <summary>Band levels (dB) of one stretch of sound, Welch-averaged over half-overlapping Hann windows.</summary>
    public static double[] Bands64(ReadOnlySpan<float> s)
    {
        var power = new double[Fft / 2];
        var buf = new Complex[Fft];
        int count = 0;
        for (int start = 0; start + Fft <= s.Length; start += Fft / 2)
        {
            for (int i = 0; i < Fft; i++) buf[i] = new Complex(s[start + i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Fft - 1))), 0);
            Transform(buf);
            for (int i = 0; i < Fft / 2; i++) power[i] += buf[i].Real * buf[i].Real + buf[i].Imaginary * buf[i].Imaginary;
            count++;
        }
        var bands = new double[Bands];
        double lo = Math.Log(60), hi = Math.Log(8000);
        for (int b = 0; b < Bands; b++)
        {
            double f0 = Math.Exp(lo + (hi - lo) * b / Bands), f1 = Math.Exp(lo + (hi - lo) * (b + 1) / Bands);
            int i0 = (int)(f0 * Fft / AudioRate), i1 = Math.Max(i0 + 1, (int)(f1 * Fft / AudioRate));
            double e = 0;
            for (int i = i0; i < i1 && i < Fft / 2; i++) e += power[i];
            bands[b] = 10 * Math.Log10(e / Math.Max(1, count) + 1e-9);
        }
        return bands;
    }

    /// <summary>RMS of a stretch.</summary>
    public static double Rms(ReadOnlySpan<float> s)
    {
        double e = 0;
        foreach (var v in s) e += v * v;
        return s.Length == 0 ? 0 : Math.Sqrt(e / s.Length);
    }

    /// <summary>How alike two spectra are: the correlation of their band levels, 1 when both are silent.</summary>
    public static double SpectrumSimilarity(double[] a, double[] b, double rmsA, double rmsB)
    {
        const double Quiet = 1e-3;
        if (rmsA < Quiet && rmsB < Quiet) return 1;
        if (rmsA < Quiet || rmsB < Quiet) return 0;
        double ma = a.Average(), mb = b.Average(), num = 0, da = 0, db = 0;
        for (int i = 0; i < a.Length; i++) { num += (a[i] - ma) * (b[i] - mb); da += (a[i] - ma) * (a[i] - ma); db += (b[i] - mb) * (b[i] - mb); }
        return da <= 0 || db <= 0 ? 0 : Math.Max(0, num / Math.Sqrt(da * db));
    }

    /// <summary>The lag (in 10 ms steps, within ±<paramref name="maxSteps"/>) where two loudness envelopes line up best, and the
    /// normalized correlation there.</summary>
    public static (int Lag, double Corr) EnvelopeLag(float[] a, float[] b, int maxSteps)
    {
        double[] Env(float[] s)
        {
            int step = AudioRate / 100;
            var e = new double[s.Length / step];
            for (int i = 0; i < e.Length; i++) e[i] = Rms(s.AsSpan(i * step, step));
            double m = e.Length > 0 ? e.Average() : 0;
            for (int i = 0; i < e.Length; i++) e[i] -= m;
            return e;
        }
        var ea = Env(a); var eb = Env(b);
        int best = 0; double bestC = double.NegativeInfinity;
        for (int lag = -maxSteps; lag <= maxSteps; lag++)
        {
            double num = 0, da = 0, db = 0;
            for (int i = 0; i < ea.Length; i++)
            {
                int j = i + lag;
                if (j < 0 || j >= eb.Length) continue;
                num += ea[i] * eb[j]; da += ea[i] * ea[i]; db += eb[j] * eb[j];
            }
            double c = da > 0 && db > 0 ? num / Math.Sqrt(da * db) : 0;
            if (c > bestC) { bestC = c; best = lag; }
        }
        return (best, double.IsFinite(bestC) ? bestC : 0);
    }

    /// <summary>In-place radix-2 FFT.</summary>
    static void Transform(Complex[] x)
    {
        int n = x.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (x[i], x[j]) = (x[j], x[i]);
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            var w = Complex.FromPolarCoordinates(1, -2 * Math.PI / len);
            for (int i = 0; i < n; i += len)
            {
                var wk = Complex.One;
                for (int k = 0; k < len / 2; k++)
                {
                    var u = x[i + k]; var v = x[i + k + len / 2] * wk;
                    x[i + k] = u + v; x[i + k + len / 2] = u - v;
                    wk *= w;
                }
            }
        }
    }
}
