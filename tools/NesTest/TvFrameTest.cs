using System.Diagnostics;
using NesCore;
using NesCore.Display;

/// <summary>
///   NesTest tvframetest [--out dir] [--rom file] [--frames n]
/// Renders every TV frame style at several view sizes (desktop, fullscreen, portrait phone, small window) headless and checks
/// the layout (opening inside the image, picture inside the opening with the display aspect, integer scaling kept, window
/// sizing), the alpha (opaque frame, see-through glass), the cache (no regeneration for an unchanged view) and the pointer
/// mapping, and times the generation. With --out it writes previews: each style over a CRT-filtered game frame (the CPU CRT
/// filter, curved like the GPU shader) - by default Super Mario Bros. from the read-only library, else a test ROM.
/// </summary>
static class TvFrameTest
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        if (!ok) _fail++;
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
    }

    static readonly (int W, int H)[] Sizes = [(1280, 720), (1920, 1080), (2560, 1440), (1080, 2400), (800, 600)];

    public static int Run(string[] a)
    {
        int oi = Array.IndexOf(a, "--out"), ri = Array.IndexOf(a, "--rom"), fi = Array.IndexOf(a, "--frames");
        string? outDir = oi > 0 && oi + 1 < a.Length ? a[oi + 1] : null;
        uint[]? game = outDir != null ? SampleFrame(ri > 0 ? a[ri + 1] : null, fi > 0 ? int.Parse(a[fi + 1], System.Globalization.CultureInfo.InvariantCulture) : 0) : null;
        if (outDir != null) Directory.CreateDirectory(outDir);
        var styles = Enum.GetValues<TvFrameStyle>().Where(s => s != TvFrameStyle.None).ToArray();

        Console.WriteLine("options:");
        var so = new DisplayOptions { Filter = FilterMode.Crt, TvFrame = TvFrameStyle.Arcade };
        Check(DisplayOptions.Parse(so.Serialize(), new DisplayOptions()).TvFrame == TvFrameStyle.Arcade, "TvFrame survives Serialize/Parse");
        Check(new DisplayOptions().TvFrame == TvFrameStyle.None, "default is no frame");
        Check(new DisplayOptions { TvFrame = (TvFrameStyle)99 }.Normalize().TvFrame == TvFrameStyle.None, "unknown style normalizes to None");
        Check(new DisplayOptions { Filter = FilterMode.Nearest, TvFrame = TvFrameStyle.BlackTv }.ActiveTvFrame == TvFrameStyle.None, "no frame unless the CRT filter is on");
        var plain = new DisplayOptions { Filter = FilterMode.Scanlines, TvFrame = TvFrameStyle.BlackTv };
        Check(DisplayGeometry.ComputeDestRect(plain, 1280, 720) == DisplayGeometry.FitRect(plain, 1280, 720), "other filters: picture placement unchanged");

        // warm-up (JIT, thread pool) so the timings below are what a resize costs in a running app
        foreach (var style in styles) new TvFrameCache().Update(new DisplayOptions { Filter = FilterMode.Crt, TvFrame = style }, 640, 480);

        foreach (var style in styles)
        {
            Console.WriteLine($"{TvFrame.Name(style)}:");
            foreach (var aspect in new[] { AspectMode.Ntsc87, AspectMode.Stretch43, AspectMode.Square })
                foreach (bool integer in new[] { false, true })
                {
                    var o = new DisplayOptions { Filter = FilterMode.Crt, TvFrame = style, Aspect = aspect, IntegerScaling = integer, CropTop = 8, CropBottom = 8 };
                    foreach (var (w, h) in Sizes) CheckLayout(o, w, h);
                }
            // window sizing: a view made for "Nx" shows the picture at exactly N times with integer scaling on
            bool exact = true;
            foreach (var aspect in new[] { AspectMode.Ntsc87, AspectMode.Square })
                for (int n = 2; n <= 5; n++)
                {
                    var o = new DisplayOptions { Filter = FilterMode.Crt, TvFrame = style, Aspect = aspect, IntegerScaling = true };
                    int pw = (int)Math.Round(o.CroppedWidth * DisplayGeometry.PixelAspect(o) * n), ph = o.CroppedHeight * n;
                    var (vw, vh) = TvFrame.ViewSizeFor(style, pw, ph);
                    var l = TvFrame.Layout(style, o, vw, vh);
                    if (!l.Valid || l.Picture.W != pw || l.Picture.H != ph) { exact = false; Console.WriteLine($"    {aspect} {n}x: view {vw}x{vh} gives {l.Picture.W}x{l.Picture.H}, want {pw}x{ph}"); }
                }
            Check(exact, "ViewSizeFor(N x picture) lays the picture out at exactly N x");

            var opt = new DisplayOptions { Filter = FilterMode.Crt, TvFrame = style, Aspect = AspectMode.Ntsc87, IntegerScaling = false, CropTop = 8, CropBottom = 8 };
            foreach (var (w, h) in Sizes)
            {
                var cache = new TvFrameCache();
                var sw = Stopwatch.StartNew();
                bool shown = cache.Update(opt, w, h);
                double ms = sw.Elapsed.TotalMilliseconds;
                int v = cache.Version;
                Check(shown && cache.Width == w && cache.Height == h, $"{w}x{h}: frame generated in {ms:0.0} ms");
                Check(ms < 2000, $"{w}x{h}: generation under 2 s");
                Check(cache.Update(opt, w, h) && cache.Version == v, $"{w}x{h}: unchanged view reuses the image");
                CheckAlpha(cache, w, h);
                CheckRegions(cache, w, h);
                if (outDir != null && game != null)
                {
                    var px = Composite(cache, opt, game);
                    string name = $"tv-{style.ToString().ToLowerInvariant()}-{w}x{h}.png";
                    PngWriter.Save(Path.Combine(outDir, name), px, w, h);
                }
            }
            var c2 = new TvFrameCache();
            c2.Update(opt, 1280, 720); int v1 = c2.Version;
            c2.Update(opt, 1300, 720);
            Check(c2.Version != v1, "resize regenerates the image");
            var o2 = opt.Clone(); o2.Filter = FilterMode.Nearest;
            Check(!c2.Update(o2, 1300, 720), "switching away from CRT hides the frame");
            CheckBaker(opt);
            CheckParts(style);
        }
        if (outDir != null && game != null)
        {
            // the picture without a frame, for comparison
            var none = new DisplayOptions { Filter = FilterMode.Crt, Aspect = AspectMode.Ntsc87, IntegerScaling = false, CropTop = 8, CropBottom = 8 };
            PngWriter.Save(Path.Combine(outDir, "tv-none-1280x720.png"), Composite(null, none, game, 1280, 720), 1280, 720);
            Console.WriteLine("previews: " + Path.GetFullPath(outDir));
        }
        Console.WriteLine(_fail == 0 ? "tvframetest: all ok" : $"tvframetest: {_fail} failure(s)");
        return _fail == 0 ? 0 : 1;
    }

    /// <summary>
    /// Logical layout of a style's parts at many view sizes and picture settings (wide, tall, tiny, phones both ways): every
    /// part (a knob with its tick ring, a plate, a grille, a button, the screen surround) stays inside the part it sits on,
    /// and parts on the same parent don't overlap. Geometry only, nothing painted.
    /// </summary>
    static void CheckParts(TvFrameStyle style)
    {
        (int W, int H)[] sizes = [.. Sizes, (640, 480), (3440, 1440), (2400, 1080), (1080, 1920), (720, 1600), (1600, 600), (900, 1200), (420, 320), (5120, 1440)];
        int layouts = 0, problems = 0;
        var seen = new HashSet<string>();
        foreach (var aspect in new[] { AspectMode.Ntsc87, AspectMode.Stretch43, AspectMode.Square })
            foreach (bool integer in new[] { false, true })
                foreach (var (crop, (w, h)) in new[] { 0, 8 }.SelectMany(c => sizes.Select(z => (c, z))))
                {
                    var o = new DisplayOptions { Filter = FilterMode.Crt, TvFrame = style, Aspect = aspect, IntegerScaling = integer, CropTop = crop, CropBottom = crop };
                    var l = TvFrame.Layout(style, o, w, h);
                    if (!l.Valid) continue;
                    layouts++;
                    var parts = TvFrame.PartsOf(style, l, w, h);
                    var byName = parts.ToDictionary(q => q.Name);
                    foreach (var q in parts)
                    {
                        string? err = null;
                        if (q.X1 <= q.X0 || q.Y1 <= q.Y0) err = $"{q.Name} is empty";
                        else if (q.Parent == "view") { if (q.X0 < -0.5f || q.Y0 < -0.5f || q.X1 > w + 0.5f || q.Y1 > h + 0.5f) err = $"{q.Name} leaves the view"; }
                        else if (!byName.TryGetValue(q.Parent, out var par)) err = $"{q.Name}: no part \"{q.Parent}\"";
                        else if (q.X0 < par.X0 - 0.5f || q.Y0 < par.Y0 - 0.5f || q.X1 > par.X1 + 0.5f || q.Y1 > par.Y1 + 0.5f) err = $"{q.Name} sticks out of {q.Parent}";
                        if (err != null) { problems++; if (seen.Add(err)) Console.WriteLine($"    {w}x{h} {aspect}{(integer ? " integer" : "")} crop {crop}: {err}"); }
                    }
                    for (int i = 0; i < parts.Count; i++)
                        for (int j = i + 1; j < parts.Count; j++)
                        {
                            var (a, b) = (parts[i], parts[j]);
                            if (a.Parent != b.Parent) continue;
                            float ox = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0), oy = Math.Min(a.Y1, b.Y1) - Math.Max(a.Y0, b.Y0);
                            if (ox > 0.5f && oy > 0.5f)
                            {
                                problems++;
                                string err = $"{a.Name} overlaps {b.Name}";
                                if (seen.Add(err)) Console.WriteLine($"    {w}x{h} {aspect}{(integer ? " integer" : "")} crop {crop}: {err} ({ox:0.#} x {oy:0.#} px)");
                            }
                        }
                }
        Check(layouts > 100 && problems == 0, $"parts: inside their parents and clear of each other in {layouts} layouts ({problems} problems)");
    }

    /// <summary>Waits (bounded) for the baker to publish the image for this view; null on timeout.</summary>
    static TvFrameImage? Await(TvFrameBaker b, DisplayOptions o, int w, int h)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 10000)
        {
            if (b.Get(o, w, h) is { } img) return img;
            Thread.Sleep(5);
        }
        return null;
    }

    /// <summary>The background generator (rotation / resize without stopping the drawing thread): never blocks, gives the same
    /// pixels as the cache, keeps portrait and landscape, makes only the latest of a burst of sizes, and swaps to R,G,B,A.</summary>
    static void CheckBaker(DisplayOptions opt)
    {
        string tag = $"baker {opt.TvFrame}";
        var b = new TvFrameBaker();
        var sw = Stopwatch.StartNew();
        var first = b.Get(opt, 1080, 2400);
        double getMs = sw.Elapsed.TotalMilliseconds;
        Check(first == null && getMs < 20, $"{tag}: Get returns at once while generating ({getMs:0.0} ms)");
        var port = Await(b, opt, 1080, 2400);
        var cache = new TvFrameCache(); cache.Update(opt, 1080, 2400);
        bool same = port != null && port.Pixels.AsSpan().SequenceEqual(cache.Pixels.AsSpan(0, 1080 * 2400))
                    && port.Regions.SequenceEqual(cache.Regions) && port.Layout == cache.Layout;
        Check(same, $"{tag}: background image identical to the cache's (pixels, regions, layout; {port?.RenderMs:0} ms)");
        var land = Await(b, opt, 2400, 1080);
        Check(land != null && land.Version != port?.Version, $"{tag}: landscape generated");
        Check(ReferenceEquals(b.Get(opt, 1080, 2400), port) && ReferenceEquals(b.Get(opt, 2400, 1080), land),
              $"{tag}: both orientations kept (rotating back is immediate)");
        // a resize drag: many sizes asked in a row, only ones still wanted get made, and the last one arrives
        var drag = new TvFrameBaker();
        for (int w = 1000; w < 1400; w += 8) drag.Get(opt, w, 720);
        var last = Await(drag, opt, 1392, 720);
        Check(last != null && last.Width == 1392, $"{tag}: the last size of a resize drag is generated");
        // R,G,B,A order with a prepare step that drops the pixels
        int prepared = 0;
        var rgba = new TvFrameBaker(rgbaOrder: true, prepare: img =>
        {
            uint v = cache.Pixels[1080 * 1200 + 5], want = (v & 0xFF00FF00u) | ((v & 0xFFu) << 16) | ((v >> 16) & 0xFFu);
            if (img.Pixels[1080 * 1200 + 5] == want) Interlocked.Increment(ref prepared);
            img.HostData = "ok";
        }, keepPixels: false);
        var r = Await(rgba, opt, 1080, 2400);
        Check(r != null && prepared == 1 && r.Pixels.Length == 0 && (string?)r.HostData == "ok" && r.Regions.SequenceEqual(cache.Regions),
              $"{tag}: R,G,B,A order, prepare step runs before publishing, pixels dropped after it");
        var none = opt.Clone(); none.Filter = FilterMode.Nearest;
        Check(b.Get(none, 1080, 2400) == null && !b.Layout.Valid, $"{tag}: no frame without the CRT filter");
    }

    static void CheckLayout(DisplayOptions o, int w, int h)
    {
        var l = TvFrame.Layout(o.TvFrame, o, w, h);
        string tag = $"{w}x{h} {o.Aspect}{(o.IntegerScaling ? " integer" : "")}";
        var op = l.Opening; var p = l.Picture;
        bool ok = l.Valid && op.X >= 0 && op.Y >= 0 && op.Right <= w && op.Bottom <= h
            && p.X >= op.X && p.Y >= op.Y && p.Right <= op.Right && p.Bottom <= op.Bottom
            && l.BodyX >= -0.5f && l.BodyY >= -0.5f && l.BodyX + l.BodyW <= w + 0.5f && l.BodyY + l.BodyH <= h + 0.5f;
        double want = DisplayGeometry.DisplayAspect(o), got = p.W / (double)p.H;
        // the tube border is the same on all four sides, so the opening has the picture's shape plus that border
        int tl = p.X - op.X, tt = p.Y - op.Y, tr = op.Right - p.Right, tb = op.Bottom - p.Bottom;
        bool border = Math.Abs(tl - tt) <= 1 && Math.Abs(tr - tb) <= 1 && Math.Abs(tl - tr) <= 1 && tl > 0;
        bool aspect = Math.Abs(got / want - 1) < (o.IntegerScaling ? 0.01 : 0.012);
        bool integer = !o.IntegerScaling || p.H % o.CroppedHeight == 0 || p.H < o.CroppedHeight;
        bool same = DisplayGeometry.ComputeDestRect(o, w, h) == p;
        bool aim = DisplayGeometry.ViewToNes(o, w, h, p.X + p.W / 2.0, p.Y + p.H / 2.0, out int nx, out int ny) && Math.Abs(nx - 128) <= 1 && Math.Abs(ny - 120) <= 1
            && !DisplayGeometry.ViewToNes(o, w, h, op.X - 2, op.Y - 2, out _, out _);
        if (!(ok && border && aspect && integer && same && aim))
            Console.WriteLine($"    {tag}: opening {op} picture {p} aspect {got:0.000} want {want:0.000} border {tl}/{tt}/{tr}/{tb}");
        Check(ok && border && aspect && integer && same && aim, $"{tag}: layout (inside, aspect {got:0.000}, tube border, scaling, aiming)");
    }

    /// <summary>The draw regions cover every pixel that isn't fully transparent, once; the opaque ones are fully opaque.</summary>
    static void CheckRegions(TvFrameCache c, int w, int h)
    {
        var px = c.Pixels;
        var cover = new byte[w * h];
        bool opaqueOk = true;
        long opaqueArea = 0;
        foreach (var r in c.Regions)
            for (int y = r.Rect.Y; y < r.Rect.Y + r.Rect.H; y++)
                for (int x = r.Rect.X; x < r.Rect.X + r.Rect.W; x++)
                {
                    cover[y * w + x]++;
                    if (r.Opaque) { opaqueArea++; if (px[y * w + x] >> 24 != 255) opaqueOk = false; }
                }
        long drawn = 0, missed = 0, twice = 0;
        for (int i = 0; i < w * h; i++)
        {
            if (cover[i] > 1) twice++;
            if (cover[i] > 0) drawn++;
            else if (px[i] >> 24 != 0) missed++;
        }
        Check(missed == 0 && twice == 0 && opaqueOk,
            $"{w}x{h}: {c.Regions.Count} draw regions cover every visible pixel once ({100.0 * drawn / (w * h):0}% drawn, {100.0 * opaqueArea / (w * h):0}% without blending)");
    }

    static void CheckAlpha(TvFrameCache c, int w, int h)
    {
        var px = c.Pixels; var op = c.Layout.Opening; var p = c.Layout.Picture;
        long opaque = 0, outside = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (x >= op.X - 1 && x <= op.Right && y >= op.Y - 1 && y <= op.Bottom) continue;
                outside++;
                if (px[y * w + x] >> 24 == 255) opaque++;
            }
        Check(opaque == outside, $"{w}x{h}: frame opaque outside the opening ({outside - opaque} of {outside} px not)");
        // the middle of the picture: only the faint glass reflection
        int maxA = 0; long sum = 0, n = 0;
        for (int y = p.Y + p.H / 5; y < p.Bottom - p.H / 5; y++)
            for (int x = p.X + p.W / 5; x < p.Right - p.W / 5; x++)
            {
                int al = (int)(px[y * w + x] >> 24);
                maxA = Math.Max(maxA, al); sum += al; n++;
            }
        double mean = sum / (double)Math.Max(1, n);
        Check(maxA <= 40 && mean <= 16, $"{w}x{h}: screen see-through (glass alpha max {maxA}, mean {mean:0.0} of 255)");
        bool premul = true;
        for (int i = 0; i < w * h && premul; i += 97)
        {
            uint v = px[i]; uint al = v >> 24;
            premul = ((v >> 16) & 255) <= al && ((v >> 8) & 255) <= al && (v & 255) <= al;
        }
        Check(premul, $"{w}x{h}: pixels are premultiplied");
    }

    /// <summary>A game frame (0x00RRGGBB 256x240): the library's Super Mario Bros. title if present, else a test ROM.</summary>
    static uint[] SampleFrame(string? rom, int frames)
    {
        string[] candidates = rom != null ? [rom] :
            [@"X:\Emulators\Console\NES\Roms\Definitive\Super Mario Bros. (W).nes", "testroms/other/BladeBuster.nes", "testroms/other/BLOCKS.NES"];
        foreach (var r in candidates)
        {
            if (!File.Exists(r)) continue;
            var nes = new Nes();
            nes.LoadCartridge(Cartridge.Load(nes, r));
            int n = frames > 0 ? frames : 200;
            for (int i = 0; i < n; i++) nes.RunFrame();
            Console.WriteLine($"sample picture: {r} frame {n}");
            return (uint[])nes.Ppu.FrameBuffer.Clone();
        }
        Console.WriteLine("sample picture: synthetic (no ROM found)");
        var px = new uint[Ppu.Width * Ppu.Height];
        for (int y = 0; y < Ppu.Height; y++)
            for (int x = 0; x < Ppu.Width; x++) px[y * Ppu.Width + x] = (uint)((x << 16) | (y << 8) | ((x ^ y) & 255));
        return px;
    }

    /// <summary>What the screen shows: the CPU CRT filter, curved like the GPU shader, in the picture rect; then the frame over it.</summary>
    static uint[] Composite(TvFrameCache? c, DisplayOptions o, uint[] game, int w = 0, int h = 0)
    {
        if (c != null) { w = c.Width; h = c.Height; }
        var dst = new uint[w * h];
        Array.Fill(dst, 0xFF000000u);
        var d = DisplayGeometry.ComputeDestRect(o, w, h);
        var ff = new FrameFilter();
        ff.Apply(o, game, null, 0, d.H / o.CroppedHeight + 1);
        int sw = ff.OutW, sh = ff.OutH; var src = ff.Output;
        for (int y = 0; y < d.H; y++)
            for (int x = 0; x < d.W; x++)
            {
                var (u, v) = DisplayGeometry.CrtWarp((x + 0.5) / d.W, (y + 0.5) / d.H, 1.0);
                if (u < 0 || v < 0 || u >= 1 || v >= 1) continue;
                double fx = u * sw - 0.5, fy = v * sh - 0.5;
                int x0 = Math.Clamp((int)Math.Floor(fx), 0, sw - 1), y0 = Math.Clamp((int)Math.Floor(fy), 0, sh - 1);
                int x1 = Math.Min(sw - 1, x0 + 1), y1 = Math.Min(sh - 1, y0 + 1);
                double tx = Math.Clamp(fx - x0, 0, 1), ty = Math.Clamp(fy - y0, 0, 1);
                uint r = 0xFF000000u;
                for (int sh8 = 0; sh8 < 24; sh8 += 8)
                {
                    double a = ((src[y0 * sw + x0] >> sh8) & 255) * (1 - tx) + ((src[y0 * sw + x1] >> sh8) & 255) * tx;
                    double b = ((src[y1 * sw + x0] >> sh8) & 255) * (1 - tx) + ((src[y1 * sw + x1] >> sh8) & 255) * tx;
                    r |= (uint)Math.Clamp((int)(a * (1 - ty) + b * ty + 0.5), 0, 255) << sh8;
                }
                dst[(d.Y + y) * w + d.X + x] = r;
            }
        if (c == null) return dst;
        var f = c.Pixels;
        for (int i = 0; i < w * h; i++)
        {
            uint fp = f[i], al = fp >> 24;
            if (al == 0) continue;
            uint g = dst[i], inv = 255 - al, res = 0xFF000000u;
            for (int s8 = 0; s8 < 24; s8 += 8)
                res |= Math.Min(255u, ((fp >> s8) & 255) + (((g >> s8) & 255) * inv + 127) / 255) << s8;
            dst[i] = res;
        }
        return dst;
    }
}
