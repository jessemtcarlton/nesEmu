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
        var mask = DisplayGeometry.CrtMaskOf(o);
        float maskAmount = DisplayGeometry.CrtMaskAmount(o), bloom = 0.12f * o.CrtBloom / 50f; // 50 % = the original glow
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
                    float a = Math.Abs(t);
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
                        var (mr, mg, mb) = MaskAt(mask, maskAmount, x, row * k + r);
                        fr *= mr; fg *= mg; fb *= mb;
                    }
                    uint R = (uint)Math.Min(255, (int)(fr + 0.5f)), G = (uint)Math.Min(255, (int)(fg + 0.5f)), B = (uint)Math.Min(255, (int)(fb + 0.5f));
                    dst[d + x] = swapRb ? 0xFF000000u | (B << 16) | (G << 8) | R : 0xFF000000u | (R << 16) | (G << 8) | B;
                }
            }
        }
        if (UseParallel) Parallel.For(0, ch, Row);
        else for (int row = 0; row < ch; row++) Row(row);
    }

    // Phosphor masks of the CPU CRT filter (the shader's Mask in filters.fxh, gentler): per output pixel, the lit channel at
    // full strength and the others dimmed, brightness restored with a gain. Slot mask: one dark row in four, staggered by
    // two rows between neighbouring triads. Shadow mask: two-pixel dots, every other pair of rows shifted by half a triad.
    const float Dim = 0.72f, Gain = 1.0f / ((1f + 2 * Dim) / 3f);
    // the slot rows carry the brightness of the dark row too: 3/4 * lit rows + 1/4 * Dim = 1 on average
    const float SlotGain = (1 - 0.25f * Dim) / (0.75f * (1f + 2 * Dim) / 3f);

    /// <summary>The mask's per-channel factors at output pixel (x, y), at <paramref name="amount"/> (0 = no mask, 1 = full).</summary>
    static (float R, float G, float B) MaskAt(CrtMask mask, float amount, int x, int y)
    {
        var (r, g, b) = MaskAt(mask, x, y);
        return (1 + (r - 1) * amount, 1 + (g - 1) * amount, 1 + (b - 1) * amount);
    }

    static (float R, float G, float B) MaskAt(CrtMask mask, int x, int y)
    {
        int m;
        float g = Gain;
        switch (mask)
        {
            case CrtMask.ShadowMask: m = (x + (y >> 1 & 1) * 3) % 6 >> 1; break;
            case CrtMask.SlotMask:
                m = x % 3;
                if ((y + 2 * (x / 3)) % 4 == 3) return (Dim, Dim, Dim);
                g = SlotGain;
                break;
            default: m = x % 3; break;
        }
        return ((m == 0 ? 1f : Dim) * g, (m == 1 ? 1f : Dim) * g, (m == 2 ? 1f : Dim) * g);
    }

    /// <summary>
    /// Builds a multiply overlay (0xFFRRGGBB, destW x destH) that darkens a plainly scaled image into scanlines (and for CRT
    /// the phosphor mask). Used by Android: draw the frame, then draw this bitmap with PorterDuff.Multiply.
    /// </summary>
    public static uint[] BuildOverlay(int destW, int destH, int croppedH, int strengthPercent, bool crt, CrtMask mask = CrtMask.ApertureGrille, float maskAmount = 1)
    {
        var o = new uint[destW * destH];
        float s = strengthPercent / 100f;
        double lineH = destH / (double)croppedH;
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
                    var (mr, mg, mb) = MaskAt(mask, maskAmount, x, y);
                    r *= mr; g *= mg; b *= mb;
                }
                uint R = (uint)Math.Clamp((int)(r * 255f + 0.5f), 0, 255), G = (uint)Math.Clamp((int)(g * 255f + 0.5f), 0, 255), B = (uint)Math.Clamp((int)(b * 255f + 0.5f), 0, 255);
                o[y * destW + x] = 0xFF000000u | (R << 16) | (G << 8) | B;
            }
        }
        return o;
    }
}
