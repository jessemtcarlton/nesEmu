using NesCore;
using NesCore.Display;

/// <summary>
///   NesTest rotationtest
/// The picture's rotation (<see cref="DisplayOptions.Rotation"/>) and the emulated tube's mounting (<see cref="DisplayOptions.Tube"/>):
/// settings round trip, the layout (aspect, integer scaling, TV frame opening), pointer aiming turned back under every
/// rotation (flat and through the curved CRT's warp), the slowdown mark's corner, the shader parameters, and the CPU filters:
/// a turned picture is the console's picture turned, the scanlines of a tube on its side become columns, and a tate game on a
/// tube on its side is exactly a normal game on a normal tube with the whole screen turned.
/// </summary>
static class RotationTest
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        if (!ok) _fail++;
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
    }

    static readonly PictureRotation[] Turns = Enum.GetValues<PictureRotation>();

    public static int Run()
    {
        Options();
        Layout();
        Aiming();
        Mark();
        Shader();
        CpuFilters();
        Overlay();
        Console.WriteLine(_fail == 0 ? "rotationtest: all ok" : $"rotationtest: {_fail} failure(s)");
        return _fail == 0 ? 0 : 1;
    }

    static void Options()
    {
        Console.WriteLine("options:");
        var d = new DisplayOptions();
        Check(d.Rotation == PictureRotation.None && d.Tube == TubeOrientation.Horizontal && !d.Sideways && d.QuarterTurns == 0,
              "defaults: no rotation, tube standing (today's picture)");
        bool trip = true;
        foreach (var r in Turns)
            foreach (var t in Enum.GetValues<TubeOrientation>())
            {
                var o = DisplayOptions.Parse(new DisplayOptions { Rotation = r, Tube = t }.Serialize(), new DisplayOptions());
                trip &= o.Rotation == r && o.Tube == t;
            }
        Check(trip, "every rotation and mounting survives Serialize/Parse");
        Check(DisplayOptions.Parse("a=1;f=3", new DisplayOptions()).Rotation == PictureRotation.None, "settings saved before the option: no rotation");
        var bad = new DisplayOptions { Rotation = (PictureRotation)7, Tube = (TubeOrientation)5 }.Normalize();
        Check(bad.Rotation == PictureRotation.None && bad.Tube == TubeOrientation.Horizontal, "unknown values normalize to the defaults");
        var json = System.Text.Json.JsonSerializer.Deserialize<DisplayOptions>(System.Text.Json.JsonSerializer.Serialize(new DisplayOptions { Rotation = PictureRotation.Cw270, Tube = TubeOrientation.Vertical }))!;
        Check(json.Rotation == PictureRotation.Cw270 && json.Tube == TubeOrientation.Vertical, "desktop settings (JSON) keep both");
        var s = new DisplayOptions { Rotation = PictureRotation.Cw90, CropTop = 8, CropBottom = 8, CropLeft = 4 };
        Check(s.Sideways && s.TurnedWidth == 224 && s.TurnedHeight == 252, $"turned size {s.TurnedWidth}x{s.TurnedHeight} (crop 224 lines x 252 columns)");
        Check(!new DisplayOptions { Tube = TubeOrientation.Vertical, Filter = FilterMode.Nearest }.VerticalScan
              && new DisplayOptions { Tube = TubeOrientation.Vertical, Filter = FilterMode.Scanlines }.VerticalScan
              && new DisplayOptions { Tube = TubeOrientation.Vertical, Filter = FilterMode.Crt }.VerticalScan,
              "the mounting matters to the scanline filters only");
        var gb = new DisplayOptions { Rotation = PictureRotation.Cw90 }.ForSource(160, 144);
        Check(gb.Rotation == PictureRotation.Cw90 && gb.TurnedWidth == 144 && gb.TurnedHeight == 160, "a Game Boy picture turns too");
    }

    static void Layout()
    {
        Console.WriteLine("layout:");
        foreach (var aspect in Enum.GetValues<AspectMode>())
        {
            var flat = new DisplayOptions { Aspect = aspect, IntegerScaling = false };
            var side = flat.Clone(); side.Rotation = PictureRotation.Cw90;
            double a0 = DisplayGeometry.DisplayAspect(flat), a1 = DisplayGeometry.DisplayAspect(side);
            var r0 = DisplayGeometry.FitRect(flat, 1080, 1920);
            var r1 = DisplayGeometry.FitRect(side, 1920, 1080);
            Check(Math.Abs(a0 * a1 - 1) < 1e-12 && Math.Abs(r0.W - r1.H) <= 1 && Math.Abs(r0.H - r1.W) <= 1,
                  $"{aspect}: a quarter turn inverts the aspect ({a0:0.000} -> {a1:0.000}) and fits the turned view the same way");
            var u = side.Clone(); u.Rotation = PictureRotation.Cw180;
            Check(DisplayGeometry.FitRect(u, 1920, 1080) == DisplayGeometry.FitRect(flat, 1920, 1080), $"{aspect}: half a turn keeps the shape");
        }
        // integer scaling counts console lines across the screen when the picture is turned a quarter
        bool whole = true;
        foreach (var (w, h) in new[] { (1920, 1080), (1080, 2400), (1280, 720), (2560, 1440), (900, 1600) })
            foreach (var aspect in Enum.GetValues<AspectMode>())
            {
                var o = new DisplayOptions { Aspect = aspect, IntegerScaling = true, Rotation = PictureRotation.Cw270, CropTop = 8, CropBottom = 8 };
                var r = DisplayGeometry.FitRect(o, w, h);
                double ls = DisplayGeometry.LineScale(o, r);
                if (r.W % o.CroppedHeight != 0 || Math.Abs(ls - Math.Round(ls)) > 1e-9 || r.Right > w || r.Bottom > h) { whole = false; Console.WriteLine($"    {w}x{h} {aspect}: {r}"); }
            }
        Check(whole, "integer scaling: a whole number of screen pixels per console line, across the screen for a turned picture");
        var sz = DisplayGeometry.ScaledSize(new DisplayOptions { Aspect = AspectMode.Square, Rotation = PictureRotation.Cw90 }, 3);
        Check(sz == (720, 768), $"window size for 3x turned: {sz.W}x{sz.H}");
        Check(DisplayGeometry.ScreenRows(new DisplayOptions { Rotation = PictureRotation.Cw90, CropLeft = 8 }) == 248, "console pixels down a turned picture = its cropped width");

        // handheld frames are never turned: a rotated picture has none, and is placed as without a frame
        foreach (var style in Enum.GetValues<TvFrameStyle>().Where(TvFrame.IsHandheld))
            foreach (var turn in new[] { PictureRotation.Cw90, PictureRotation.Cw180, PictureRotation.Cw270 })
            {
                var o = new DisplayOptions { TvFrame = style, HandheldFrame = HandheldFrameChoice.SameAsTv, Rotation = turn }.ForSource(160, 144);
                Check(o.ActiveTvFrame == TvFrameStyle.None && !TvFrame.Layout(style, o, 1280, 720).Valid && DisplayGeometry.ComputeDestRect(o, 1280, 720) == DisplayGeometry.FitRect(o, 1280, 720),
                      $"{TvFrame.Name(style)} turned {turn}: no frame, picture placed plainly");
            }

        // TV frames: the opening takes the turned picture's shape (portrait for a quarter turn) in every style
        foreach (var style in Enum.GetValues<TvFrameStyle>().Where(s => s is not (TvFrameStyle.None or TvFrameStyle.PlatformFrame) && !TvFrame.IsHandheld(s))) // PlatformFrame: plugintest
            foreach (var (w, h) in new[] { (1280, 720), (1080, 2400), (1920, 1080) })
            {
                var o = new DisplayOptions { Filter = FilterMode.Crt, TvFrame = style, Aspect = AspectMode.Ntsc87, Rotation = PictureRotation.Cw90, Tube = TubeOrientation.Vertical };
                var l = TvFrame.Layout(style, o, w, h);
                double got = l.Picture.W / (double)Math.Max(1, l.Picture.H), want = DisplayGeometry.DisplayAspect(o);
                bool ok = l.Valid && l.Opening.H > l.Opening.W && Math.Abs(got / want - 1) < 0.01 && l.VerticalTube && l.Warp > 0
                          && DisplayGeometry.ComputeDestRect(o, w, h) == l.Picture && l.Opening.X >= 0 && l.Opening.Bottom <= h;
                Check(ok, $"{TvFrame.Name(style)} {w}x{h} turned 90: portrait opening {l.Opening.W}x{l.Opening.H}, picture aspect {got:0.000}, curve turned with the tube");
            }
        var flatTv = new DisplayOptions { Filter = FilterMode.Scanlines, TvFrame = TvFrameStyle.Arcade, Tube = TubeOrientation.Vertical };
        Check(!TvFrame.Layout(flatTv.TvFrame, flatTv, 1280, 720).VerticalTube, "a flat picture's opening ignores the mounting (no needless new frame image)");
        // the curved opening follows the turned warp: with the glass off, where the screen opening is clear and where the
        // rim starts along the picture's edges is where DisplayGeometry.CrtWarp (turned with the tube) leaves the picture
        var cV = new DisplayOptions { Filter = FilterMode.Crt, TvFrame = TvFrameStyle.BlackTv, IntegerScaling = false, TvGlass = false,
                                      Rotation = PictureRotation.Cw90, Tube = TubeOrientation.Vertical };
        const int VW = 2000, VH = 2600; // large: the two curves differ by a few pixels towards the corners
        var fv = new TvFrameCache(); fv.Update(cV, VW, VH);
        var pv = fv.Layout.Picture;
        int missTurned = 0, missStanding = 0, n = 0;
        void Sample(int x, int y)
        {
            double u = (x + 0.5 - pv.X) / pv.W, v = (y + 0.5 - pv.Y) / pv.H;
            var (tu, tv) = DisplayGeometry.CrtWarp(u, v, 1, verticalTube: true);
            var (su, sv) = DisplayGeometry.CrtWarp(u, v, 1, verticalTube: false);
            static double Margin(double a, double b) => Math.Min(Math.Min(a, 1 - a), Math.Min(b, 1 - b));
            double mt = Margin(tu, tv);
            if (Math.Abs(mt) * Math.Min(pv.W, pv.H) < 1.5) return; // the anti-aliased edge itself
            bool clear = fv.Pixels[y * VW + x] >> 24 == 0;
            n++;
            if (clear != mt > 0) missTurned++;
            if (clear != Margin(su, sv) > 0) missStanding++;
        }
        for (int x = pv.X + pv.W / 12; x < pv.Right - pv.W / 12; x++)
            for (int y = pv.Y - 2; y < pv.Y + 20; y++) { Sample(x, y); Sample(x, pv.Bottom - 1 - (y - pv.Y)); }
        for (int y = pv.Y + pv.H / 12; y < pv.Bottom - pv.H / 12; y++)
            for (int x = pv.X - 2; x < pv.X + 20; x++) { Sample(x, y); Sample(pv.Right - 1 - (x - pv.X), y); }
        Check(n > 1000 && missTurned <= n / 200 && missStanding > 4 * missTurned + 50,
              $"tube on its side: the opening's curve is the turned warp ({missTurned} of {n} edge samples off; the standing curve would miss {missStanding})");
    }

    static void Aiming()
    {
        Console.WriteLine("aiming:");
        // flat: the centre of every console pixel, turned onto the screen, aims back at that pixel (every rotation, crops)
        foreach (var r in Turns)
        {
            var o = new DisplayOptions { Aspect = AspectMode.Ntsc87, IntegerScaling = false, Rotation = r, CropTop = 8, CropBottom = 4, CropLeft = 2 };
            const int vw = 1366, vh = 900;
            var d = DisplayGeometry.ComputeDestRect(o, vw, vh);
            int bad = 0, n = 0;
            for (int ny = o.CropTop; ny < o.CropTop + o.CroppedHeight; ny += 3)
                for (int nx = o.CropLeft; nx < o.CropLeft + o.CroppedWidth; nx += 3)
                {
                    var (u, v) = DisplayGeometry.Turn(o.QuarterTurns, (nx - o.CropLeft + 0.5) / o.CroppedWidth, (ny - o.CropTop + 0.5) / o.CroppedHeight);
                    n++;
                    if (!DisplayGeometry.ViewToNes(o, vw, vh, d.X + u * d.W, d.Y + v * d.H, out int gx, out int gy) || gx != nx || gy != ny) bad++;
                }
            // the screen's top-left corner shows the corner the turn brings there
            DisplayGeometry.ViewToNes(o, vw, vh, d.X + 0.5, d.Y + 0.5, out int cx, out int cy);
            int wantX = r is PictureRotation.Cw180 or PictureRotation.Cw270 ? o.CropLeft + o.CroppedWidth - 1 : o.CropLeft;
            int wantY = r is PictureRotation.Cw90 or PictureRotation.Cw180 ? o.CropTop + o.CroppedHeight - 1 : o.CropTop;
            Check(bad == 0 && cx == wantX && cy == wantY, $"{r}: {n} console pixels aim back at themselves; screen top left = ({cx},{cy})");
        }
        // curved CRT: a turned picture on a tube on its side aims exactly as the unturned picture on a standing tube in the
        // turned view (the whole screen turned a quarter), warp included
        foreach (var crop in new[] { 0, 8 })
        {
            var h = new DisplayOptions { Aspect = AspectMode.Square, IntegerScaling = true, Filter = FilterMode.Crt, CropTop = crop, CropBottom = crop };
            var v = h.Clone(); v.Rotation = PictureRotation.Cw90; v.Tube = TubeOrientation.Vertical;
            const int W = 1000, H = 1280; // turned view W x H; the standing view is H x W
            int bad = 0, n = 0;
            for (int sy = 0; sy < H; sy += 7)
                for (int sx = 0; sx < W; sx += 7)
                {
                    double px = sx + 0.5, py = sy + 0.5;
                    bool a = DisplayGeometry.ViewToNes(v, W, H, px, py, out int ax, out int ay, crtWarp: true);
                    // the turned screen is the standing screen turned a quarter clockwise: its (px, py) is the standing (py, W - px)
                    bool b = DisplayGeometry.ViewToNes(h, H, W, py, W - px, out int bx, out int by, crtWarp: true);
                    if (a || b) n++;
                    if (a != b || ax != bx || ay != by) bad++;
                }
            Check(n > 1000 && bad <= n / 500, $"crop {crop}: tate on a tube on its side aims as a turned standing screen, warp included ({bad} of {n} points differ)");
        }
        var hv = new DisplayOptions { Aspect = AspectMode.Square, Filter = FilterMode.Crt, Tube = TubeOrientation.Vertical };
        var (wu, wv) = DisplayGeometry.CrtWarp(0.25, 0.25, 1, verticalTube: true);
        Check(Math.Abs(wu - 0.2474375) < 1e-9 && Math.Abs(wv - 0.2480625) < 1e-9, "tube on its side: the warp's two strengths trade places");
        Check(DisplayGeometry.ViewToNes(hv, 1280, 1000, 640, 500, out int mx, out int my, crtWarp: true) && mx == 128 && my == 120, "tube on its side: the centre still aims at the centre");
    }

    static void Mark()
    {
        Console.WriteLine("slowdown mark:");
        var want = new Dictionary<PictureRotation, (int, int)>
        {
            [PictureRotation.None] = (8, 8), [PictureRotation.Cw90] = (8, 240 - 8 - 3), [PictureRotation.Cw180] = (256 - 8 - 3, 240 - 8 - 3), [PictureRotation.Cw270] = (256 - 8 - 3, 8),
        };
        foreach (var r in Turns)
        {
            var o = new DisplayOptions { Rotation = r, CropTop = 8, CropBottom = 8, CropLeft = 8, CropRight = 8 };
            var m = SlowdownMark.Rect(256, 240, o, 0, 0, 1, 1);
            // and on screen: the turned frame's top-left console pixel is inside the mark
            var f = new FrameFilter();
            var px = new uint[Ppu.Width * Ppu.Height];
            SlowdownMark.Paint(px, 256, 240, o);
            bool onScreen = f.Apply(o, px, null, 0, 1) ? f.Output[0] == SlowdownMark.Argb : px[o.CropTop * Ppu.Width + o.CropLeft] == SlowdownMark.Argb;
            Check((m.X, m.Y) == want[r] && m.W == 3 && m.H == 3 && onScreen,
                  $"{r}: painted at ({m.X},{m.Y}) of the console picture, the turned picture's top left on screen");
        }
    }

    static void Shader()
    {
        Console.WriteLine("shader parameters:");
        var p = new float[ShaderSources.ParamCount];
        int wrong = 0;
        foreach (var r in Turns)
            foreach (var t in Enum.GetValues<TubeOrientation>())
                foreach (var f in new[] { FilterMode.Nearest, FilterMode.Crt })
                {
                    var o = new DisplayOptions { Rotation = r, Tube = t, Filter = f };
                    ShaderSources.FilterParams(p, o, 256, 240, 0, 0, 256, 240, 512, 480, false);
                    int tube = t == TubeOrientation.Vertical && f == FilterMode.Crt ? 1 : 0;
                    // the tube's quarter and the picture's quarters in the tube add up to the rotation
                    if (p[17] != tube || ((int)p[16] + tube) % 4 != (int)r) { wrong++; Console.WriteLine($"    {r} {t} {f}: orient ({p[16]}, {p[17]})"); }
                }
        Check(ParamCountMatchesPrelude(), $"{ShaderSources.ParamCount} floats = the five float4 of the shader preludes");
        Check(wrong == 0, "orientation: the tube's quarter (scanline filters only) plus the picture's quarters in the tube = the rotation");
    }

    static bool ParamCountMatchesPrelude()
    {
        string hlsl = ShaderSources.Hlsl((int)FilterMode.Crt), glsl = ShaderSources.GlslFragment((int)FilterMode.Crt);
        int h = hlsl.Split('\n').Count(l => l.TrimStart().StartsWith("float4 u", StringComparison.Ordinal) && l.TrimEnd().EndsWith(';'));
        int g = glsl.Split('\n').Count(l => l.StartsWith("uniform vec4 ", StringComparison.Ordinal));
        return h * 4 == ShaderSources.ParamCount && g * 4 == ShaderSources.ParamCount && hlsl.Contains("uOrient", StringComparison.Ordinal);
    }

    /// <summary>A picture with a different colour in every pixel (and in its 8x8 corner, a brighter mark).</summary>
    static uint[] Pattern()
    {
        var px = new uint[Ppu.Width * Ppu.Height];
        for (int y = 0; y < Ppu.Height; y++)
            for (int x = 0; x < Ppu.Width; x++) px[y * Ppu.Width + x] = (uint)((x << 16) | (y << 8) | ((x * 7 + y * 3) & 255));
        return px;
    }

    static void CpuFilters()
    {
        Console.WriteLine("CPU filters:");
        var src = Pattern();
        var plain = new DisplayOptions { Filter = FilterMode.Nearest, CropTop = 8, CropBottom = 8, CropLeft = 4 };
        foreach (var r in Turns)
        {
            var o = plain.Clone(); o.Rotation = r;
            var f = new FrameFilter { UseParallel = false };
            bool applied = f.Apply(o, src, null, 0, 1);
            bool ok = r == PictureRotation.None ? !applied : applied && f.OutW == o.TurnedWidth && f.OutH == o.TurnedHeight;
            if (applied)
                for (int y = 0; y < f.OutH && ok; y++)
                    for (int x = 0; x < f.OutW; x++)
                    {
                        var (u, v) = DisplayGeometry.Unturn(o.QuarterTurns, (x + 0.5) / f.OutW, (y + 0.5) / f.OutH);
                        int sx = o.CropLeft + (int)(u * o.CroppedWidth), sy = o.CropTop + (int)(v * o.CroppedHeight);
                        if (f.Output[y * f.OutW + x] != (src[sy * Ppu.Width + sx] | 0xFF000000u)) { ok = false; break; }
                    }
            Check(ok, $"nearest {r}: {(applied ? $"the console's picture turned, {f.OutW}x{f.OutH}" : "no CPU pass (drawn as is)")}");
        }

        // a grey picture through the scanline filter: which axis darkens shows where the scanlines run
        var grey = new uint[Ppu.Width * Ppu.Height];
        Array.Fill(grey, 0x808080u);
        (double rowSpread, double colSpread, int w, int h) Lines(DisplayOptions o, int k)
        {
            var f = new FrameFilter { UseParallel = false };
            f.Apply(o, grey, null, 0, k);
            var rows = new double[f.OutH]; var cols = new double[f.OutW];
            for (int y = 0; y < f.OutH; y++)
                for (int x = 0; x < f.OutW; x++) { double g = f.Output[y * f.OutW + x] & 0xFF; rows[y] += g / f.OutW; cols[x] += g / f.OutH; }
            return (rows.Max() - rows.Min(), cols.Max() - cols.Min(), f.OutW, f.OutH);
        }
        var sl = new DisplayOptions { Filter = FilterMode.Scanlines, ScanlineStrength = 60 };
        var std = Lines(sl, 3);
        var vt = sl.Clone(); vt.Tube = TubeOrientation.Vertical;
        var side = Lines(vt, 3);
        Check(std.rowSpread > 30 && std.colSpread < 1, $"standing tube: rows darken (row spread {std.rowSpread:0}, columns {std.colSpread:0}), {std.w}x{std.h}");
        Check(side.colSpread > 30 && side.rowSpread < 1 && side.w == 256 * 3 && side.h == 240 * 3,
              $"tube on its side: the scanline rows become columns (column spread {side.colSpread:0}, rows {side.rowSpread:0}), picture unturned {side.w}x{side.h}");
        var tate = vt.Clone(); tate.Rotation = PictureRotation.Cw90;
        var t90 = Lines(tate, 3);
        Check(t90.colSpread > 30 && t90.w == 240 * 3 && t90.h == 256 * 3, $"tate on a tube on its side: {t90.w / 3} scanlines = the 240 emulated lines, as columns of the upright picture");
        var yoko = sl.Clone(); yoko.Rotation = PictureRotation.Cw90;
        var y90 = Lines(yoko, 3);
        Check(y90.rowSpread > 30 && y90.colSpread < 1 && y90.h == 256 * 3, "turned picture on a standing tube: one scanline per row of the turned picture (256 rows)");

        // the whole-screen identity: a tate game turned upright on a tube on its side == the game on a standing tube, turned
        foreach (var filter in new[] { FilterMode.Scanlines, FilterMode.Crt })
            foreach (var mask in new[] { CrtMaskChoice.ApertureGrille, CrtMaskChoice.SlotMask, CrtMaskChoice.ShadowMask })
            {
                if (filter == FilterMode.Scanlines && mask != CrtMaskChoice.ApertureGrille) continue;
                var a = new DisplayOptions { Filter = filter, CrtMaskType = mask, CropTop = 8, CropBottom = 8 };
                var b = a.Clone(); b.Rotation = PictureRotation.Cw90; b.Tube = TubeOrientation.Vertical;
                var fa = new FrameFilter(); fa.Apply(a, src, null, 0, 4);
                var fb = new FrameFilter(); fb.Apply(b, src, null, 0, 4);
                var turned = FrameFilter.Turned(fa.Output.AsSpan(0, fa.OutW * fa.OutH).ToArray(), fa.OutW, fa.OutH, 1, out int tw, out int th);
                bool same = tw == fb.OutW && th == fb.OutH && turned.AsSpan().SequenceEqual(fb.Output.AsSpan(0, tw * th));
                Check(same, $"{filter}{(filter == FilterMode.Crt ? " " + mask : "")}: turned 90 on a tube on its side = standing picture and tube turned as a whole ({fb.OutW}x{fb.OutH})");
            }
        // the same for 270 (the other way round) and the 180 turn of a standing tube
        {
            var a = new DisplayOptions { Filter = FilterMode.Crt, Rotation = PictureRotation.Cw180 };
            var b = a.Clone(); b.Rotation = PictureRotation.Cw270; b.Tube = TubeOrientation.Vertical;
            var fa = new FrameFilter(); fa.Apply(a, src, null, 0, 3);
            var fb = new FrameFilter(); fb.Apply(b, src, null, 0, 3);
            var turned = FrameFilter.Turned(fa.Output.AsSpan(0, fa.OutW * fa.OutH).ToArray(), fa.OutW, fa.OutH, 1, out int tw, out int th);
            Check(tw == fb.OutW && th == fb.OutH && turned.AsSpan().SequenceEqual(fb.Output.AsSpan(0, tw * th)), "CRT 270 on a tube on its side = the 180 picture on a standing tube, turned");
        }
        // a GPU renderer gets the console's picture (turn: false), the NTSC decode too
        var gpu = new FrameFilter();
        var gpuOpt = new DisplayOptions { Filter = FilterMode.SharpBilinear, Rotation = PictureRotation.Cw90 };
        gpu.Apply(gpuOpt, src, null, 0, 1, turn: false);
        Check(gpu.OutW == 256 && gpu.OutH == 240, "turn: false leaves the picture as the console made it (GPU renderers turn it)");
    }

    static void Overlay()
    {
        Console.WriteLine("Android scanline overlay:");
        var h = FrameFilter.BuildOverlay(600, 480, 240, 50, true, CrtMask.SlotMask, 1);
        var v = FrameFilter.BuildOverlay(480, 600, 240, 50, true, CrtMask.SlotMask, 1, vertical: true);
        var hTurned = FrameFilter.Turned(h, 600, 480, 1, out int tw, out int th);
        Check(tw == 480 && th == 600 && hTurned.AsSpan().SequenceEqual(v), "tube on its side: the overlay is the standing one turned (scanlines down the screen, mask turned)");
        var o = new DisplayOptions { Filter = FilterMode.Crt, Rotation = PictureRotation.Cw90, Tube = TubeOrientation.Vertical, CropTop = 8, CropBottom = 8 };
        Check(DisplayGeometry.ScanLines(o) == 224, "tate on a tube on its side: one overlay scanline per emulated line (224 after the crop)");
        o.Tube = TubeOrientation.Horizontal;
        Check(DisplayGeometry.ScanLines(o) == 256, "turned picture on a standing tube: one per row of the turned picture (256)");
    }
}
