namespace NesCore.Display;

/// <summary>
/// CPU post-processing of a finished frame, in two stages. The signal stage (<see cref="DisplayOptions.Signal"/>,
/// <see cref="RenderSignal"/>) decodes the TV signal of the picture: the NES's composite from its palette indices
/// (<see cref="NtscFilter"/>), every other picture through the RGB encoder (<see cref="RgbSignal"/>); its output has more
/// columns than the console's pixels (about 683 a line) and one row per console line. The screen stage
/// (<see cref="DisplayOptions.Filter"/>) draws that picture, or the console's RGB: Nearest / Smooth need no CPU work (the drawing
/// API scales) unless the picture is turned or decoded. Scanlines and CRT render at an integer multiple k of the console's
/// (cropped) lines and pixels so the darkening lines up with output pixels, one scanline per console line whatever the decoded
/// picture's width. The output is turned as <see cref="DisplayOptions.Rotation"/> says; the scanline filters draw in the tube's
/// own frame (its rows are the scanlines, its columns the phosphor stripes) and then turn the tube as it is mounted
/// (<see cref="DisplayOptions.Tube"/>).
/// </summary>
public sealed class FrameFilter
{
    public uint[] Output = Array.Empty<uint>();
    public int OutW, OutH;
    public readonly NtscFilter Ntsc = new();
    /// <summary>The RGB encoder of the signal stage (every picture but the NES's palette-index composite).</summary>
    public readonly RgbSignal Rgb = new();
    /// <summary>The running console's video timing for the RGB encoder (the host sets it with the system).</summary>
    public SignalTiming Timing = SignalTiming.For(Systems.ConsoleSystem.Nes);
    /// <summary>The frame being drawn (the RGB encoder's carrier phase and the RF noise follow it; the host counts frames).</summary>
    public long Frame;
    bool _useParallel = true;
    /// <summary>Spreads the filters over the thread pool (off for single-threaded tests and recorders).</summary>
    public bool UseParallel { get => _useParallel; set { _useParallel = value; Ntsc.UseParallel = value; Rgb.UseParallel = value; } }
    uint[] _spare = [];  // the other buffer of a turn of the output (they trade places)
    uint[] _turned = []; // the cropped picture turned into the tube, for the scanline filters
    uint[] _sig = [];    // the signal stage's picture
    uint[]? _native;     // the console's picture at its own width (SetNative), or null
    int _nativeW, _nativeRows;

    /// <summary>The last picture of <see cref="RenderSignal"/>: <see cref="SignalWidth"/> x <see cref="SignalHeight"/>, the cropped
    /// picture with <see cref="SignalWidth"/> / <see cref="DisplayOptions.CroppedWidth"/> columns per console pixel and one row per line.</summary>
    public uint[] Signal => _sig;
    public int SignalWidth { get; private set; }
    public int SignalHeight { get; private set; }

    /// <summary>
    /// The console's picture at its own size for the RGB encoder (null: the front frame): <paramref name="width"/> columns for the
    /// front's 256 (a Mega Drive's 320, a Super NES hi-res 512) and <paramref name="rowsPerLine"/> rows per front line (2 for an
    /// interlaced 480-line frame, whose pairs of rows the encoder blends). The array is read at the next <see cref="RenderSignal"/>,
    /// not copied.
    /// </summary>
    public void SetNative(uint[]? picture, int width, int rowsPerLine)
    {
        _native = picture != null && width > 0 && rowsPerLine is >= 1 and <= 4 ? picture : null;
        _nativeW = width; _nativeRows = rowsPerLine;
    }

    /// <summary>
    /// The signal stage alone (<see cref="Signal"/>, not turned; the GPU renderers draw the screen stage over it). The NES's
    /// composite and RF come from its palette indices <paramref name="idx"/> (the PPU's carrier phase
    /// <paramref name="colorPhase"/>); without them, and for S-Video and every other console, the RGB picture
    /// <paramref name="src"/> (the 256x240 front, or the picture given to <see cref="SetNative"/>) goes through the RGB encoder.
    /// False for the RGB signal (nothing to do).
    /// </summary>
    public bool RenderSignal(DisplayOptions o, uint[] src, ushort[]? idx, int colorPhase, bool swapRb = false)
    {
        ArgumentNullException.ThrowIfNull(o);
        ArgumentNullException.ThrowIfNull(src);
        o = o.WithSignalStage();
        if (!o.SignalActive) return false;
        int cw = o.CroppedWidth, ch = o.CroppedHeight;
        if (cw <= 0 || ch <= 0) return false;
        bool rf = o.Signal == SignalMode.Rf;
        if (idx != null && o.WantsNesIndices)
        {
            Ntsc.MergeFields = o.NtscMergeFields;
            Ntsc.Sharpness = o.SignalSharpness / 100f * (rf ? RgbSignal.RfSharpness : 1);
            Ntsc.HueDegrees = o.SignalHue;
            Ntsc.SaturationScale = o.SignalSaturation / 100f;
            Ntsc.Noise = rf ? RgbSignal.RfNoise : 0;
            Ntsc.Frame = Frame;
            int nw = NtscFilter.OutputWidth(cw);
            EnsureSignal(nw, ch);
            Ntsc.Render(idx, colorPhase, o, _sig, swapRb);
            return true;
        }
        var set = RgbSignal.Settings.From(o, Timing, Frame);
        double cpp = Timing.ActiveCycles / Math.Max(1, o.SourceWidth); // cycles per front pixel
        if (_native is { } nat && o.CropLeft == 0 && o.CropRight == 0 && o.CropTop == 0 && (long)_nativeW * ch * _nativeRows <= nat.Length)
        {
            // the console's own pixels: the same width of the TV line, more pixels across it (and the interlaced frame's rows)
            int nw = Math.Clamp((int)Math.Round((double)cw * _nativeW / Math.Max(1, o.SourceWidth)), 1, _nativeW);
            double ncpp = Timing.ActiveCycles * cw / Math.Max(1, o.SourceWidth) / nw;
            EnsureSignal(RgbSignal.OutputWidth(nw, ncpp), ch);
            Rgb.Render(nat, _nativeW, 0, 0, nw, ch * _nativeRows, ch, ncpp, set, _sig, swapRb);
        }
        else
        {
            EnsureSignal(RgbSignal.OutputWidth(cw, cpp), ch);
            Rgb.Render(src, Ppu.Width, o.CropLeft, o.CropTop, cw, ch, ch, cpp, set, _sig, swapRb, o.CropTop);
        }
        return true;
    }

    void EnsureSignal(int w, int h)
    {
        if (_sig.Length < w * h) _sig = new uint[w * h];
        SignalWidth = w; SignalHeight = h;
    }

    /// <summary>
    /// Fills Output/OutW/OutH for the given signal and screen. src is ARGB 256x240. scale is the integer multiple wanted per
    /// console line for Scanlines/CRT and sharp bilinear (ignored otherwise; <see cref="DisplayGeometry.LineScale"/>). Returns false
    /// if nothing needs a CPU pass (the RGB signal, Nearest/Smooth, an unturned picture). A decoded signal on a plain screen comes
    /// out at the signal's size, for the caller to scale smoothly. <paramref name="turn"/> false: the picture as the console made
    /// it, not turned (a GPU renderer turns it in its shader).
    /// </summary>
    public bool Apply(DisplayOptions o, uint[] src, ushort[]? idx, int colorPhase, int scale, bool swapRb = false, bool turn = true)
    {
        ArgumentNullException.ThrowIfNull(o);
        o = o.WithSignalStage();
        int cw = o.CroppedWidth, ch = o.CroppedHeight;
        int q = turn ? o.QuarterTurns : 0;
        if (o.SignalActive && RenderSignal(o, src, idx, colorPhase, swapRb && !o.ScanlineScreen))
        {
            if (o.ScanlineScreen)
            {
                // the screen stage over the decoded picture: one scanline per console line, k output pixels per console pixel
                bool crt = o.Filter == FilterMode.Crt;
                int k = Math.Clamp(scale, crt ? 3 : 2, 6);
                int tube = turn && o.VerticalScan ? 1 : 0, inTube = (q - tube) & 3;
                uint[] tex = _sig;
                int tw = SignalWidth, th = SignalHeight, lc = cw, ll = ch;
                if (inTube != 0)
                {
                    if (_turned.Length < tw * th) _turned = new uint[tw * th];
                    (tw, th) = Turn(_sig, SignalWidth, 0, 0, SignalWidth, SignalHeight, inTube, _turned);
                    tex = _turned;
                    if ((inTube & 1) != 0) (lc, ll) = (ll, lc);
                }
                Resize(lc * k, ll * k);
                RenderScanSignal(o, tex, tw, th, lc, ll, k, crt, swapRb);
                TurnOutput(tube);
                return true;
            }
            Resize(SignalWidth, SignalHeight);
            Array.Copy(_sig, Output, SignalWidth * SignalHeight);
            TurnOutput(q);
            return true;
        }
        switch (o.Filter)
        {
            case FilterMode.Scanlines:
            case FilterMode.Crt:
            {
                bool crt = o.Filter == FilterMode.Crt;
                int k = Math.Clamp(scale, crt ? 3 : 2, 6);
                // The picture as the tube holds it: turned by the rotation less the tube's own quarter turn. A tate game turned
                // upright on a tube on its side stands in the tube as the console made it, one scanline per emulated line.
                int tube = turn && o.VerticalScan ? 1 : 0, inTube = (q - tube) & 3;
                if (inTube == 0)
                {
                    Resize(cw * k, ch * k);
                    RenderScan(o, src, Ppu.Width, o.CropLeft, o.CropTop, cw, ch, k, crt, swapRb);
                }
                else
                {
                    if (_turned.Length < cw * ch) _turned = new uint[cw * ch];
                    var (tw, th) = Turn(src, Ppu.Width, o.CropLeft, o.CropTop, cw, ch, inTube, _turned);
                    Resize(tw * k, th * k);
                    RenderScan(o, _turned, tw, 0, 0, tw, th, k, crt, swapRb);
                }
                TurnOutput(tube);
                return true;
            }
            case FilterMode.SharpBilinear:
            {
                // integer nearest prescale; the caller scales the result bilinearly (= sharp bilinear)
                int k = Math.Clamp(scale, 1, 6);
                Resize(cw * k, ch * k);
                RenderNearest(o, src, k, swapRb);
                TurnOutput(q);
                return true;
            }
            default:
                if (q == 0) return false;
                // nearest / smooth of a turned picture: the cropped picture turned, the caller scales it
                Resize(cw, ch);
                RenderNearest(o, src, 1, swapRb);
                TurnOutput(q);
                return true;
        }
    }

    void Resize(int w, int h)
    {
        OutW = w; OutH = h;
        if (Output.Length < w * h) Output = new uint[w * h];
    }

    /// <summary>Turns the output <paramref name="quarterTurns"/> quarters clockwise (the spare buffer becomes the output).</summary>
    void TurnOutput(int quarterTurns)
    {
        if ((quarterTurns & 3) == 0) return;
        if (_spare.Length < OutW * OutH) _spare = new uint[OutW * OutH];
        var (w, h) = Turn(Output, OutW, 0, 0, OutW, OutH, quarterTurns, _spare);
        (Output, _spare) = (_spare, Output);
        OutW = w; OutH = h;
    }

    /// <summary>
    /// Copies the <paramref name="w"/> x <paramref name="h"/> block at (<paramref name="x0"/>, <paramref name="y0"/>) of
    /// <paramref name="src"/> (rows of <paramref name="stride"/>) into <paramref name="dst"/> turned <paramref name="quarterTurns"/>
    /// quarters clockwise, rows of the turned width. Returns the turned size (w and h swapped for a quarter turn).
    /// </summary>
    public static (int W, int H) Turn(ReadOnlySpan<uint> src, int stride, int x0, int y0, int w, int h, int quarterTurns, Span<uint> dst)
    {
        int q = quarterTurns & 3;
        if (w <= 0 || h <= 0 || x0 < 0 || y0 < 0 || x0 + w > stride || (long)(y0 + h - 1) * stride + x0 + w > src.Length)
            throw new ArgumentException($"block {w}x{h} at {x0},{y0} is outside the source");
        if (dst.Length < w * h) throw new ArgumentException($"turned buffer too small for {w}x{h}");
        int tw = (q & 1) != 0 ? h : w;
        for (int y = 0; y < h; y++)
        {
            var row = src.Slice((y0 + y) * stride + x0, w);
            switch (q)
            {
                case 0: row.CopyTo(dst.Slice(y * w, w)); break;
                case 1: for (int x = 0; x < w; x++) dst[x * tw + (h - 1 - y)] = row[x]; break;        // the bottom row comes to the left
                case 2: for (int x = 0; x < w; x++) dst[(h - 1 - y) * w + (w - 1 - x)] = row[x]; break;
                default: for (int x = 0; x < w; x++) dst[(w - 1 - x) * tw + y] = row[x]; break;      // the right column comes to the top
            }
        }
        return (tw, (q & 1) != 0 ? w : h);
    }

    /// <summary>A w x h picture (rows of w) turned <paramref name="quarterTurns"/> quarters clockwise, as a new array (screenshots).</summary>
    public static uint[] Turned(uint[] px, int w, int h, int quarterTurns, out int turnedW, out int turnedH)
    {
        ArgumentNullException.ThrowIfNull(px);
        var dst = new uint[w * h];
        (turnedW, turnedH) = Turn(px, w, 0, 0, w, h, quarterTurns, dst);
        return dst;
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

    /// <summary>The scanline / CRT filter of the cw x ch block at (left, top) of src (rows of stride), k output pixels per source
    /// pixel each way, scanlines along the rows.</summary>
    void RenderScan(DisplayOptions o, uint[] src, int stride, int left, int top, int cw, int ch, int k, bool crt, bool swapRb)
    {
        int ow = cw * k;
        float[] wt = ScanlineWeights(k, o.ScanlineStrength);
        var mask = DisplayGeometry.CrtMaskOf(o);
        float maskAmount = DisplayGeometry.CrtMaskAmount(o), bloom = 0.12f * o.CrtBloom / 50f; // 50 % = the original glow
        var dst = Output;
        void Row(int row)
        {
            int sy = top + row;
            var line = _line;
            if (line == null || line.Length < ow * 3) line = _line = new float[ow * 3];
            int sBase = sy * stride + left;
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

    int[] _c0 = [], _cl = [], _cr = [];   // RenderScanSignal: per output column, the texel to the left of it, its left and right neighbour's
    float[] _cf = [], _clf = [], _crf = []; // ... and the weights of the texel to their right

    /// <summary>
    /// The scanline / CRT filter of a decoded picture <paramref name="tex"/> (<paramref name="tw"/> x <paramref name="th"/> texels,
    /// the tube's frame) that shows <paramref name="cols"/> x <paramref name="lines"/> console pixels: k output rows per console line
    /// with the scanline profile, the texels resampled linearly across (and for CRT a bloom of the console pixels either side).
    /// </summary>
    void RenderScanSignal(DisplayOptions o, uint[] tex, int tw, int th, int cols, int lines, int k, bool crt, bool swapRb)
    {
        int ow = cols * k;
        if (_c0.Length < ow) { _c0 = new int[ow]; _cl = new int[ow]; _cr = new int[ow]; _cf = new float[ow]; _clf = new float[ow]; _crf = new float[ow]; }
        double per = (double)tw / ow, pix = (double)tw / cols;
        for (int x = 0; x < ow; x++)
        {
            double u = (x + 0.5) * per - 0.5;
            Col(u, out _c0[x], out _cf[x]);
            Col(u - pix, out _cl[x], out _clf[x]);
            Col(u + pix, out _cr[x], out _crf[x]);
        }
        void Col(double u, out int i, out float f)
        {
            u = Math.Clamp(u, 0, tw - 1);
            i = Math.Min((int)u, tw - 2 < 0 ? 0 : tw - 2);
            f = tw < 2 ? 0 : (float)(u - i);
        }
        float[] wt = ScanlineWeights(k, o.ScanlineStrength);
        var mask = DisplayGeometry.CrtMaskOf(o);
        float maskAmount = DisplayGeometry.CrtMaskAmount(o), bloom = 0.12f * o.CrtBloom / 50f;
        var dst = Output;
        int[] c0 = _c0, cl = _cl, cr = _cr;
        float[] cf = _cf, clf = _clf, crf = _crf;
        void Row(int row)
        {
            var line = _line;
            if (line == null || line.Length < ow * 3) line = _line = new float[ow * 3];
            int ty = Math.Min(th - 1, (int)((row + 0.5) * th / lines)); // the texel row at the console line's centre
            int b = ty * tw;
            int x1 = tw > 1 ? 1 : 0;
            for (int x = 0; x < ow; x++)
            {
                int p = x * 3;
                for (int c = 0; c < 3; c++)
                {
                    int sh = 16 - 8 * c;
                    float v = Lerp(tex, b + c0[x], x1, cf[x], sh);
                    if (crt)
                    {
                        float nb = Lerp(tex, b + cl[x], x1, clf[x], sh) + Lerp(tex, b + cr[x], x1, crf[x], sh);
                        v = v * (1 - bloom) + nb * 0.5f * bloom * (v > 140 ? 1.6f : 1f);
                    }
                    line[p + c] = v;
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
        if (UseParallel) Parallel.For(0, lines, Row);
        else for (int row = 0; row < lines; row++) Row(row);
    }

    /// <summary>Channel <paramref name="shift"/> of texel <paramref name="at"/> blended with the next one (<paramref name="next"/> texels on) by <paramref name="f"/>.</summary>
    static float Lerp(uint[] tex, int at, int next, float f, int shift)
    {
        float a = (tex[at] >> shift) & 0xFF;
        if (f == 0) return a;
        float b = (tex[at + next] >> shift) & 0xFF;
        return a + (b - a) * f;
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
    /// the phosphor mask). Used by Android: draw the frame, then draw this bitmap with PorterDuff.Multiply. <paramref name="lines"/>:
    /// scanlines across the picture (<see cref="DisplayGeometry.ScanLines"/>); <paramref name="vertical"/>: the tube is on its
    /// side, the scanlines run down the screen and the mask is turned with them.
    /// </summary>
    public static uint[] BuildOverlay(int destW, int destH, int lines, int strengthPercent, bool crt, CrtMask mask = CrtMask.ApertureGrille, float maskAmount = 1, bool vertical = false)
    {
        var o = new uint[destW * destH];
        // in the tube's frame: tw x th, rows are scanlines; a tube on its side is the screen turned a quarter clockwise
        int tw = vertical ? destH : destW, th = vertical ? destW : destH;
        float s = strengthPercent / 100f;
        double lineH = th / (double)Math.Max(1, lines);
        var rowW = new float[th];
        for (int y = 0; y < th; y++)
        {
            double f = y / lineH; f -= Math.Floor(f);          // position within the source line
            float d = 2 * Math.Abs((float)f - 0.5f);           // 0 centre .. 1 edge
            rowW[y] = 1 - s * d * d;
        }
        for (int y = 0; y < th; y++)
        {
            float wy = rowW[y];
            for (int x = 0; x < tw; x++)
            {
                float r = wy, g = wy, b = wy;
                if (crt && lineH >= 2.5)
                {
                    var (mr, mg, mb) = MaskAt(mask, maskAmount, x, y);
                    r *= mr; g *= mg; b *= mb;
                }
                uint R = (uint)Math.Clamp((int)(r * 255f + 0.5f), 0, 255), G = (uint)Math.Clamp((int)(g * 255f + 0.5f), 0, 255), B = (uint)Math.Clamp((int)(b * 255f + 0.5f), 0, 255);
                int at = vertical ? x * destW + (th - 1 - y) : y * destW + x; // tube (x, y) lands at screen (th - 1 - y, x)
                o[at] = 0xFF000000u | (R << 16) | (G << 8) | B;
            }
        }
        return o;
    }
}
