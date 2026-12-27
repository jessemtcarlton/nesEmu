using NesCore.Display;

namespace NesCore.Video;

/// <summary>
/// Makes the pictures of a recording from the console's frames, on the recorder's thread. The size is fixed when the recording
/// starts (<see cref="Setup"/>): the console's picture with its crop, pixel aspect and rotation, at <see cref="VideoOptions.Scale"/>
/// pixels per console line; "as displayed" adds the display filter (the CPU filters: <see cref="FrameFilter"/>, the NTSC
/// decoder) and the TV frame (<see cref="TvFrame"/>, painted once and blended over each picture). The GPU-only parts of the game
/// view are left out: the CRT curvature is flat here, and HD pack pictures and script overlays are not recorded. The output is
/// rounded up to a multiple of <c>align</c> pixels each way (H.264 encoders want even sizes, some phones multiples of 16) with
/// the picture centred on black.
/// </summary>
public sealed class VideoComposer
{
    /// <summary>The finished picture, <see cref="Width"/> x <see cref="Height"/>, 0xFFRRGGBB.</summary>
    public uint[] Output { get; private set; } = [];
    public int Width { get; private set; }
    public int Height { get; private set; }
    /// <summary>Where the console's picture goes in <see cref="Output"/>.</summary>
    public IntRect Picture { get; private set; }

    /// <summary>The largest output side (H.264 level 5.1 goes to 4096).</summary>
    public const int MaxSide = 4096;

    DisplayOptions _o = new();
    bool _displayed;
    uint[]? _tv;                 // the TV frame image (premultiplied), Width x Height, or null
    readonly FrameFilter _filter = new() { UseParallel = false };
    int[] _bx0 = [], _bx1 = [], _bwx = [];   // bilinear: per output column, the two source columns and the weight
    int _bsw, _bw;                           // ... for this source width / output width

    /// <summary>Spreads the filter, scaling and frame blending over the thread pool (the apps; off for single-threaded tests).</summary>
    public bool Parallel { get => _filter.UseParallel; set => _filter.UseParallel = value; }
    uint[] _turned = [];         // the cropped picture turned, for the plain scalers
    int[] _xs = [], _ys = [];    // nearest-neighbour source columns / rows per output column / row

    /// <summary>
    /// Fixes the recording's size for a console picture of <paramref name="srcW"/> x <paramref name="srcH"/> (the top-left of a
    /// 256x240 frame) and the display options in effect. <paramref name="align"/>: the output's width and height are multiples
    /// of it (2 or 16). <paramref name="system"/>: how the console's picture is shown (<see cref="DisplayOptions.ForSystem"/>);
    /// with <paramref name="frameRate"/> it gives the signal stage's timing (<see cref="SignalTiming.For"/>).
    /// </summary>
    public void Setup(VideoOptions video, DisplayOptions display, int srcW, int srcH, int align, Systems.ConsoleSystem system = Systems.ConsoleSystem.Nes,
        double frameRate = 60)
    {
        ArgumentNullException.ThrowIfNull(video);
        ArgumentNullException.ThrowIfNull(display);
        align = Math.Clamp(align, 2, 64);
        _displayed = video.Picture == VideoPicture.AsDisplayed;
        var o = display.ForSystem(system, srcW, srcH).Clone();
        if (!_displayed) { o = o.WithoutFrame(); o.Filter = FilterMode.Nearest; o.Signal = SignalMode.Rgb; }
        o = o.WithSignalStage();
        _filter.Timing = SignalTiming.For(system, frameRate);
        _filter.Frame = 0;
        o.IntegerScaling = true;
        _o = o;
        int scale = Math.Clamp(video.Scale, VideoOptions.MinScale, VideoOptions.MaxScale);
        var (pw, ph) = DisplayGeometry.ScaledSize(o, scale);
        int vw = pw, vh = ph;
        IntRect pic = new(0, 0, pw, ph);
        TvFrameLayout layout = default;
        var style = o.ActiveTvFrame;
        if (_displayed && style != TvFrameStyle.None)
        {
            (vw, vh) = TvFrame.ViewSizeFor(style, pw, ph);
            // a flat picture (the CPU filters do not curve it): the opening keeps square corners to match
            layout = TvFrame.Layout(style, o, vw, vh) with { Warp = 0, VerticalTube = false };
            if (layout.Valid) pic = layout.Picture;
            else (vw, vh) = (pw, ph);
        }
        int ow = Math.Min(MaxSide, (vw + align - 1) / align * align), oh = Math.Min(MaxSide, (vh + align - 1) / align * align);
        int dx = (ow - vw) / 2, dy = (oh - vh) / 2;
        Width = ow; Height = oh;
        Picture = new IntRect(pic.X + dx, pic.Y + dy, Math.Min(pic.W, ow), Math.Min(pic.H, oh));
        Output = new uint[ow * oh];
        Array.Fill(Output, 0xFF000000u);
        _tv = null;
        if (layout.Valid)
        {
            // painted once at the view's size, placed in the (aligned) output; the body never changes, so it is drawn here once
            // and only the part over the picture is blended again per frame
            var img = new uint[vw * vh];
            TvFrame.Render(style, layout, img, vw, vh);
            _tv = new uint[ow * oh];
            for (int y = 0; y < vh && y + dy < oh; y++)
                Array.Copy(img, y * vw, _tv, (y + dy) * ow + dx, Math.Min(vw, ow - dx));
            Blend(_tv, Output, 0, 0, ow, oh, ow);
        }
        _xs = []; _ys = [];
    }

    /// <summary>
    /// Draws one frame: <paramref name="frame"/> is a 256x240 front frame (rows of 256, the console's picture in its top-left
    /// corner, <see cref="FrontFrame"/>), <paramref name="indices"/> the NES's palette indices for the NTSC filter (or null) and
    /// <paramref name="colorPhase"/> its colour phase.
    /// </summary>
    public void Compose(uint[] frame, ushort[]? indices, int colorPhase)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var o = _o;
        var r = Picture;
        if (r.W <= 0 || r.H <= 0) return;
        int lines = (int)Math.Round(DisplayGeometry.LineScale(o, r));
        // the signal stage (any signal but RGB) and the screen stage: Apply decodes the signal and draws scanlines / CRT over it
        bool filtered = _displayed && (o.SignalActive || o.Filter is FilterMode.Scanlines or FilterMode.Crt or FilterMode.SharpBilinear)
            && _filter.Apply(o, frame, indices, colorPhase, Math.Max(1, lines));
        _filter.Frame++;
        if (filtered)
        {
            // the filter's output is turned already; it is drawn at the picture's size (exact for scanlines at an integer scale)
            if (_filter.OutW == r.W && _filter.OutH == r.H) CopyRect(_filter.Output, _filter.OutW, Output, Width, r);
            else Bilinear(_filter.Output, _filter.OutW, _filter.OutH, r);
        }
        else
        {
            int n = o.CroppedWidth * o.CroppedHeight;
            if (_turned.Length < n) _turned = new uint[n];
            var (tw, th) = FrameFilter.Turn(frame, Ppu.Width, o.CropLeft, o.CropTop, o.CroppedWidth, o.CroppedHeight, o.QuarterTurns, _turned);
            if (_displayed && o.Filter == FilterMode.Smooth) Bilinear(_turned, tw, th, r);
            else ScaleNearest(_turned, tw, th, r);
        }
        if (_tv != null) Rows(r.Y, r.H, (y0, y1) => Blend(_tv, Output, r.X, y0, r.W, y1 - y0, Width));
    }

    /// <summary>Runs <paramref name="band"/> over rows [y, y + h) in bands (in parallel when <see cref="Parallel"/>).</summary>
    void Rows(int y, int h, Action<int, int> band)
    {
        if (!Parallel || h < 64) { band(y, y + h); return; }
        int bands = Math.Min(Environment.ProcessorCount, 8);
        System.Threading.Tasks.Parallel.For(0, bands, b => band(y + h * b / bands, y + h * (b + 1) / bands));
    }

    /// <summary><see cref="ScaleBilinear"/> into <see cref="Output"/> with the column tables kept from frame to frame.</summary>
    void Bilinear(uint[] src, int sw, int sh, IntRect r)
    {
        if (_bsw != sw || _bw != r.W)
        {
            _bsw = sw; _bw = r.W;
            _bx0 = new int[r.W]; _bx1 = new int[r.W]; _bwx = new int[r.W];
            for (int x = 0; x < r.W; x++)
            {
                double fx = Math.Clamp((x + 0.5) * sw / r.W - 0.5, 0, sw - 1);
                _bx0[x] = (int)fx; _bx1[x] = Math.Min(sw - 1, (int)fx + 1); _bwx[x] = (int)((fx - (int)fx) * 256);
            }
        }
        var dst = Output;
        int stride = Width;
        Rows(0, r.H, (ya, yb) =>
        {
            for (int y = ya; y < yb; y++)
            {
                double fy = Math.Clamp((y + 0.5) * sh / r.H - 0.5, 0, sh - 1);
                int y0 = (int)fy, wy = (int)((fy - y0) * 256);
                int row0 = y0 * sw, row1 = Math.Min(sh - 1, y0 + 1) * sw, d = (r.Y + y) * stride + r.X;
                for (int x = 0; x < r.W; x++)
                    dst[d + x] = Mix(src[row0 + _bx0[x]], src[row0 + _bx1[x]], src[row1 + _bx0[x]], src[row1 + _bx1[x]], _bwx[x], wy);
            }
        });
    }

    /// <summary>The bilinear blend of four pixels with 8-bit weights (opaque result).</summary>
    static uint Mix(uint a, uint b, uint c, uint e, int wx, int wy)
    {
        uint p = 0xFF000000u;
        for (int sh2 = 0; sh2 <= 16; sh2 += 8)
        {
            int ca = (int)(a >> sh2) & 0xFF, cb = (int)(b >> sh2) & 0xFF, cc = (int)(c >> sh2) & 0xFF, ce = (int)(e >> sh2) & 0xFF;
            int top = ca * (256 - wx) + cb * wx, bot = cc * (256 - wx) + ce * wx;
            p |= (uint)(((top * (256 - wy) + bot * wy) + (1 << 15)) >> 16) << sh2;
        }
        return p;
    }

    static void CopyRect(uint[] src, int sw, uint[] dst, int dstStride, IntRect r)
    {
        for (int y = 0; y < r.H; y++)
        {
            int s = y * sw, d = (r.Y + y) * dstStride + r.X;
            for (int x = 0; x < r.W; x++) dst[d + x] = src[s + x] | 0xFF000000u;
        }
    }

    void ScaleNearest(uint[] src, int sw, int sh, IntRect r)
    {
        if (_xs.Length != r.W || _ys.Length != r.H)
        {
            _xs = new int[r.W]; _ys = new int[r.H];
            for (int x = 0; x < r.W; x++) _xs[x] = Math.Min(sw - 1, (int)((x + 0.5) * sw / r.W));
            for (int y = 0; y < r.H; y++) _ys[y] = Math.Min(sh - 1, (int)((y + 0.5) * sh / r.H));
        }
        var dst = Output;
        int stride = Width, prev = -1;
        for (int y = 0; y < r.H; y++)
        {
            int d = (r.Y + y) * stride + r.X, sy = _ys[y];
            if (sy == prev) { Array.Copy(dst, d - stride, dst, d, r.W); continue; } // same source row: copy the row above
            prev = sy;
            int s = sy * sw;
            for (int x = 0; x < r.W; x++) dst[d + x] = src[s + _xs[x]] | 0xFF000000u;
        }
    }

    /// <summary>Bilinear scaling of <paramref name="src"/> (sw x sh) into the rectangle <paramref name="r"/> of <paramref name="dst"/>
    /// (pixel centres aligned, 8-bit weights).</summary>
    public static void ScaleBilinear(uint[] src, int sw, int sh, uint[] dst, int dstStride, IntRect r)
    {
        ArgumentNullException.ThrowIfNull(src);
        ArgumentNullException.ThrowIfNull(dst);
        for (int y = 0; y < r.H; y++)
        {
            double fy = Math.Clamp((y + 0.5) * sh / r.H - 0.5, 0, sh - 1);
            int y0 = (int)fy, y1 = Math.Min(sh - 1, y0 + 1), wy = (int)((fy - y0) * 256);
            int d = (r.Y + y) * dstStride + r.X;
            for (int x = 0; x < r.W; x++)
            {
                double fx = Math.Clamp((x + 0.5) * sw / r.W - 0.5, 0, sw - 1);
                int x0 = (int)fx, x1 = Math.Min(sw - 1, x0 + 1), wx = (int)((fx - x0) * 256);
                dst[d + x] = Mix(src[y0 * sw + x0], src[y0 * sw + x1], src[y1 * sw + x0], src[y1 * sw + x1], wx, wy);
            }
        }
    }

    /// <summary>Blends the premultiplied frame image over <paramref name="dst"/> in the given rectangle.</summary>
    static void Blend(uint[] tv, uint[] dst, int x0, int y0, int w, int h, int stride)
    {
        for (int y = y0; y < y0 + h; y++)
        {
            int i = y * stride + x0;
            for (int x = 0; x < w; x++, i++)
            {
                uint f = tv[i];
                uint a = f >> 24;
                if (a == 0) continue;
                if (a == 255) { dst[i] = f; continue; }
                uint d = dst[i], k = 255 - a;
                uint rr = Math.Min(255u, ((f >> 16) & 0xFF) + (((d >> 16) & 0xFF) * k + 127) / 255);
                uint gg = Math.Min(255u, ((f >> 8) & 0xFF) + (((d >> 8) & 0xFF) * k + 127) / 255);
                uint bb = Math.Min(255u, (f & 0xFF) + ((d & 0xFF) * k + 127) / 255);
                dst[i] = 0xFF000000u | (rr << 16) | (gg << 8) | bb;
            }
        }
    }
}
