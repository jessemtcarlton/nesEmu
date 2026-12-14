namespace NesCore.Display;

/// <summary>
/// CPU post-processing of a finished frame for the desktop renderer. Nearest / Smooth need no CPU work (the drawing API scales).
/// Scanlines and CRT render at an integer multiple k of the (cropped) source so the darkening lines up with output pixels;
/// NTSC renders the composite-decoded image at ~2.33x horizontal.
/// </summary>
public sealed class FrameFilter
{
    public uint[] Output = Array.Empty<uint>();
    public int OutW, OutH;
    public readonly NtscFilter Ntsc = new();
    public bool UseParallel = true;

    /// <summary>
    /// Fills Output/OutW/OutH for the given filter. src is ARGB 256x240. scale is the integer vertical multiple wanted for
    /// Scanlines/CRT (ignored otherwise). Returns false if the filter needs no CPU pass (Nearest/Smooth) or its input is missing
    /// (NTSC without an index buffer).
    /// </summary>
    public bool Apply(DisplayOptions o, uint[] src, ushort[]? idx, int colorPhase, int scale, bool swapRb = false)
    {
        int cw = o.CroppedWidth, ch = o.CroppedHeight;
        switch (o.Filter)
        {
            case FilterMode.Scanlines:
            case FilterMode.Crt:
            {
                bool crt = o.Filter == FilterMode.Crt;
                int k = Math.Clamp(scale, crt ? 3 : 2, 6);
                Resize(cw * k, ch * k);
                RenderScan(o, src, k, crt, swapRb);
                return true;
            }
            case FilterMode.Ntsc:
            {
                if (idx == null) return false;
                Ntsc.UseParallel = UseParallel;
                Ntsc.MergeFields = o.NtscMergeFields;
                Resize(NtscFilter.OutputWidth(cw), ch);
                Ntsc.Render(idx, colorPhase, o, Output, swapRb);
                return true;
            }
            case FilterMode.SharpBilinear:
            {
                // integer nearest prescale; the caller scales the result bilinearly (= sharp bilinear)
                int k = Math.Clamp(scale, 1, 6);
                Resize(cw * k, ch * k);
                RenderNearest(o, src, k, swapRb);
                return true;
            }
            default: return false;
        }
    }

    void Resize(int w, int h)
    {
        OutW = w; OutH = h;
        if (Output.Length < w * h) Output = new uint[w * h];
    }

    void RenderNearest(DisplayOptions o, uint[] src, int k, bool swapRb)
    {
        int cw = o.CroppedWidth, ch = o.CroppedHeight, ow = cw * k;
        var dst = Output;
        for (int row = 0; row < ch; row++)
        {
            int s = (o.CropTop + row) * Ppu.Width + o.CropLeft, d = row * k * ow;
            for (int x = 0; x < cw; x++)
            {
                uint c = src[s + x] | 0xFF000000u;
                if (swapRb) c = (c & 0xFF00FF00u) | ((c & 0xFFu) << 16) | ((c >> 16) & 0xFFu);
                for (int i = 0; i < k; i++) dst[d + x * k + i] = c;
            }
            for (int r = 1; r < k; r++) Array.Copy(dst, d, dst, d + r * ow, ow);
        }
    }

    /// <summary>Per-row brightness for k output rows covering one source line (darkest row = 1 - strength).</summary>
    public static float[] ScanlineWeights(int k, int strengthPercent)
    {
        float s = strengthPercent / 100f;
        var w = new float[k];
        if (k <= 2) { for (int r = 0; r < k; r++) w[r] = r == k - 1 ? 1 - s : 1; return w; }
        float max = 0;
        var e = new float[k];
        for (int r = 0; r < k; r++) { float d = 2 * Math.Abs((r + 0.5f) / k - 0.5f); e[r] = d * d; max = Math.Max(max, e[r]); }
        for (int r = 0; r < k; r++) w[r] = 1 - s * e[r] / max;
        return w;
    }

    [ThreadStatic] static float[]? _line;

    void RenderScan(DisplayOptions o, uint[] src, int k, bool crt, bool swapRb)
    {
        int cw = o.CroppedWidth, ch = o.CroppedHeight, ow = cw * k;
        float[] wt = ScanlineWeights(k, o.ScanlineStrength);
        // Aperture grille: per output column, which channel is lit. Others are dimmed; brightness is restored with a gain.
        const float Dim = 0.72f, Gain = 1.0f / ((1f + 2 * Dim) / 3f);
        var dst = Output;
        int left = o.CropLeft, top = o.CropTop;
        void Row(int row)
        {
            int sy = top + row;
            var line = _line;
            if (line == null || line.Length < ow * 3) line = _line = new float[ow * 3];
            int sBase = sy * Ppu.Width + left;
            // horizontal pass: one RGB float triple per output column
            for (int x = 0; x < cw; x++)
            {
                uint c = src[sBase + x];
                if (!crt)
                {
                    float r = (c >> 16) & 0xFF, g = (c >> 8) & 0xFF, b = c & 0xFF;
                    for (int i = 0; i < k; i++) { int p = (x * k + i) * 3; line[p] = r; line[p + 1] = g; line[p + 2] = b; }
                    continue;
                }
                uint cp = src[sBase + (x > 0 ? x - 1 : x)], cn = src[sBase + (x < cw - 1 ? x + 1 : x)];
                for (int i = 0; i < k; i++)
                {
                    // linear interpolation between neighbouring source pixels (beam spot), then a faint bloom of the neighbours
                    float t = (i + 0.5f) / k - 0.5f;
                    uint o2 = t < 0 ? cp : cn;
                    float a = Math.Abs(t), bloom = 0.12f;
                    int p = (x * k + i) * 3;
                    for (int ch2 = 0; ch2 < 3; ch2++)
                    {
                        int sh = 16 - 8 * ch2;
                        float v = (float)((c >> sh) & 0xFF), n = (float)((o2 >> sh) & 0xFF);
                        v = v * (1 - a) + n * a;
                        float nb = ((cp >> sh) & 0xFF) + ((cn >> sh) & 0xFF);
                        line[p + ch2] = v * (1 - bloom) + nb * 0.5f * bloom * (v > 140 ? 1.6f : 1f);
                    }
                }
            }
            for (int r = 0; r < k; r++)
            {
                float wy = wt[r];
                int d = (row * k + r) * ow;
                for (int x = 0; x < ow; x++)
                {
                    float fr = line[x * 3] * wy, fg = line[x * 3 + 1] * wy, fb = line[x * 3 + 2] * wy;
                    if (crt)
                    {
                        int m = x % 3;
                        fr *= (m == 0 ? 1f : Dim) * Gain; fg *= (m == 1 ? 1f : Dim) * Gain; fb *= (m == 2 ? 1f : Dim) * Gain;
                    }
                    uint R = (uint)Math.Min(255, (int)(fr + 0.5f)), G = (uint)Math.Min(255, (int)(fg + 0.5f)), B = (uint)Math.Min(255, (int)(fb + 0.5f));
                    dst[d + x] = swapRb ? 0xFF000000u | (B << 16) | (G << 8) | R : 0xFF000000u | (R << 16) | (G << 8) | B;
                }
            }
        }
        if (UseParallel) Parallel.For(0, ch, Row);
        else for (int row = 0; row < ch; row++) Row(row);
    }

    /// <summary>
    /// Builds a multiply overlay (0xFFRRGGBB, destW x destH) that darkens a plainly scaled image into scanlines (and for CRT a
    /// vertical RGB aperture grille). Used by Android: draw the frame, then draw this bitmap with PorterDuff.Multiply.
    /// </summary>
    public static uint[] BuildOverlay(int destW, int destH, int croppedH, int strengthPercent, bool crt)
    {
        var o = new uint[destW * destH];
        float s = strengthPercent / 100f;
        double lineH = destH / (double)croppedH;
        const float Dim = 0.72f, Gain = 1.0f / ((1f + 2 * Dim) / 3f);
        var rowW = new float[destH];
        for (int y = 0; y < destH; y++)
        {
            double f = y / lineH; f -= Math.Floor(f);          // position within the source line
            float d = 2 * Math.Abs((float)f - 0.5f);           // 0 centre .. 1 edge
            rowW[y] = 1 - s * d * d;
        }
        for (int y = 0; y < destH; y++)
        {
            float wy = rowW[y];
            for (int x = 0; x < destW; x++)
            {
                float r = wy, g = wy, b = wy;
                if (crt && lineH >= 2.5)
                {
                    int m = x % 3;
                    r *= (m == 0 ? 1f : Dim) * Gain; g *= (m == 1 ? 1f : Dim) * Gain; b *= (m == 2 ? 1f : Dim) * Gain;
                }
                uint R = (uint)Math.Clamp((int)(r * 255f + 0.5f), 0, 255), G = (uint)Math.Clamp((int)(g * 255f + 0.5f), 0, 255), B = (uint)Math.Clamp((int)(b * 255f + 0.5f), 0, 255);
                o[y * destW + x] = 0xFF000000u | (R << 16) | (G << 8) | B;
            }
        }
        return o;
    }
}
