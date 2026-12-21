using System.Diagnostics;
using System.Text.Json;
using NesCore;
using NesCore.Display;
using NesCore.Systems;

/// <summary>
/// tvframetest, the handheld frames (grey brick, pocket colour, wide): the per-system frame choice and its settings (old
/// strings and JSON keep loading), the layout at phone and desktop sizes both ways (picture exactly in the opening, integer
/// scaling, the close-up when the case does not fit, window sizing), parts clear of each other, the LCD layer (opaque case,
/// grid only over the picture, glass off = untouched pixels), determinism and the background baker. With --out: previews over
/// real pictures when --gbrom / --gbcrom / --gbarom (or the read-only sets) are there, else synthetic ones.
/// </summary>
static partial class TvFrameTest
{
    static readonly TvFrameStyle[] Handhelds = [TvFrameStyle.HandheldBrick, TvFrameStyle.HandheldPocket, TvFrameStyle.HandheldWide, TvFrameStyle.HandheldTiny];

    /// <summary>View sizes: desktop, fullscreen, phones both ways, the Android portrait game area above the touch controls.</summary>
    static readonly (int W, int H)[] HandSizes = [(1280, 720), (1920, 1080), (2560, 1440), (800, 600), (3440, 1440), (1080, 2400), (2400, 1080),
                                                  (1080, 1362), (720, 1600), (1080, 1920), (900, 1200), (640, 480), (420, 320), (360, 640)];

    static DisplayOptions Gb(ConsoleSystem s = ConsoleSystem.GameBoy, Action<DisplayOptions>? set = null)
    {
        var o = new DisplayOptions { Filter = FilterMode.Nearest, IntegerScaling = true };
        set?.Invoke(o);
        var (w, h) = PictureSize(s);
        return o.ForSource(w, h, s);
    }

    static (int W, int H) PictureSize(ConsoleSystem s) => s switch
    {
        ConsoleSystem.GameBoyAdvance => (240, 160),
        ConsoleSystem.Nes => (256, 240),
        ConsoleSystem.PokemonMini => (96, 64),
        _ => (160, 144),
    };

    static void RunHandhelds(string[] a, string? outDir)
    {
        Console.WriteLine("handheld frames: settings");
        var d = new DisplayOptions();
        Check(d.HandheldFrame == HandheldFrameChoice.Auto && d.HandheldShell == HandheldShell.Indigo && !d.HandheldBacklight, "defaults: Auto, indigo, unlit");
        var old = DisplayOptions.Parse("a=1;f=3;v=2;g=1;cb=50;gp=1;ro=0;tu=0", new DisplayOptions());
        Check(old.TvFrame == TvFrameStyle.SilverPortable && old.HandheldFrame == HandheldFrameChoice.Auto && old.HandheldShell == HandheldShell.Indigo && !old.HandheldBacklight,
              "a settings string from before the handhelds loads (TV frame kept, handheld settings default)");
        var rt = new DisplayOptions { HandheldFrame = HandheldFrameChoice.Wide, HandheldShell = HandheldShell.ClearSmoke, HandheldBacklight = true, TvFrame = TvFrameStyle.HandheldPocket };
        var back = DisplayOptions.Parse(rt.Serialize(), new DisplayOptions());
        Check(back.HandheldFrame == HandheldFrameChoice.Wide && back.HandheldShell == HandheldShell.ClearSmoke && back.HandheldBacklight && back.TvFrame == TvFrameStyle.HandheldPocket,
              "handheld settings survive Serialize/Parse (hf, hs, hl; a handheld as the TV frame)");
        var bad = DisplayOptions.Parse("hf=99;hs=-3;v=42", new DisplayOptions());
        Check(bad.HandheldFrame == HandheldFrameChoice.Auto && bad.HandheldShell == HandheldShell.Indigo && bad.TvFrame == TvFrameStyle.None, "unknown values normalize");
        var json = JsonSerializer.Deserialize<DisplayOptions>(JsonSerializer.Serialize(rt))!.Normalize();
        Check(json.HandheldFrame == HandheldFrameChoice.Wide && json.HandheldShell == HandheldShell.ClearSmoke && json.HandheldBacklight, "JSON round trip (desktop settings.json)");
        var oldJson = JsonSerializer.Deserialize<DisplayOptions>("{\"Aspect\":1,\"Filter\":3,\"TvFrame\":3,\"TvGlass\":true}")!.Normalize();
        Check(oldJson.TvFrame == TvFrameStyle.BlackTv && oldJson.HandheldFrame == HandheldFrameChoice.Auto, "JSON from before the handhelds loads");
        Check(!JsonSerializer.Serialize(rt).Contains("\"System\"", StringComparison.Ordinal), "the running system is not saved");

        Console.WriteLine("handheld frames: which frame for which system");
        var tv = new DisplayOptions { TvFrame = TvFrameStyle.BlackTv };
        Check(SystemFrames.For(tv, ConsoleSystem.Nes) == TvFrameStyle.BlackTv && SystemFrames.For(tv, ConsoleSystem.SuperNes) == TvFrameStyle.BlackTv,
              "home consoles: the TV frame setting");
        Check(SystemFrames.For(tv, ConsoleSystem.GameBoy) == TvFrameStyle.HandheldBrick && SystemFrames.For(tv, ConsoleSystem.GameBoyColor) == TvFrameStyle.HandheldPocket
              && SystemFrames.For(tv, ConsoleSystem.GameBoyAdvance) == TvFrameStyle.HandheldWide && SystemFrames.For(tv, ConsoleSystem.PokemonMini) == TvFrameStyle.HandheldTiny
              && SystemFrames.For(new DisplayOptions { HandheldFrame = HandheldFrameChoice.Tiny }, ConsoleSystem.GameBoy) == TvFrameStyle.HandheldTiny
              && SystemFrames.ChoiceNames.Length == Enum.GetValues<HandheldFrameChoice>().Length && TvFrame.Names.Length == Enum.GetValues<TvFrameStyle>().Length,
              "Auto: Game Boy brick, Color pocket, Advance wide, Pokémon Mini tiny (a name for each)");
        Check(SystemFrames.For(new DisplayOptions { TvFrame = TvFrameStyle.Arcade, HandheldFrame = HandheldFrameChoice.SameAsTv }, ConsoleSystem.GameBoy) == TvFrameStyle.Arcade
              && SystemFrames.For(new DisplayOptions { TvFrame = TvFrameStyle.Arcade, HandheldFrame = HandheldFrameChoice.None }, ConsoleSystem.GameBoyAdvance) == TvFrameStyle.None
              && SystemFrames.For(new DisplayOptions { HandheldFrame = HandheldFrameChoice.Wide }, ConsoleSystem.GameBoy) == TvFrameStyle.HandheldWide,
              "SameAsTv / None / a chosen handheld");
        Check(SystemFrames.For(new DisplayOptions { Rotation = PictureRotation.Cw90 }, ConsoleSystem.GameBoy) == TvFrameStyle.None
              && SystemFrames.For(new DisplayOptions { Rotation = PictureRotation.Cw180, TvFrame = TvFrameStyle.HandheldBrick }, ConsoleSystem.Nes) == TvFrameStyle.None
              && SystemFrames.For(new DisplayOptions { Rotation = PictureRotation.Cw90, TvFrame = TvFrameStyle.Arcade }, ConsoleSystem.Nes) == TvFrameStyle.Arcade,
              "a rotated picture: no handheld frame (TV frames turn as before)");
        var gbCrt = Gb(ConsoleSystem.GameBoy, o => { o.Filter = FilterMode.Crt; o.TvFrame = TvFrameStyle.BlackTv; });
        Check(gbCrt.ActiveTvFrame == TvFrameStyle.HandheldBrick && gbCrt.Filter == FilterMode.Nearest, "Game Boy, CRT filter: the brick's LCD replaces the tube (drawn Nearest)");
        var gbTv = Gb(ConsoleSystem.GameBoy, o => { o.Filter = FilterMode.Crt; o.TvFrame = TvFrameStyle.BlackTv; o.HandheldFrame = HandheldFrameChoice.SameAsTv; });
        Check(gbTv.ActiveTvFrame == TvFrameStyle.BlackTv && gbTv.Filter == FilterMode.Crt, "Game Boy in a TV (SameAsTv): the CRT filter stays");
        var nesTv = new DisplayOptions { Filter = FilterMode.Crt, TvFrame = TvFrameStyle.BlackTv };
        Check(ReferenceEquals(nesTv.ForSource(256, 240, ConsoleSystem.Nes), nesTv) && ReferenceEquals(nesTv.ForSource(256, 240), nesTv), "the NES's own options are returned as they are");
        var nesBrick = new DisplayOptions { Filter = FilterMode.Crt, TvFrame = TvFrameStyle.HandheldBrick }.ForSource(256, 240);
        Check(nesBrick.ActiveTvFrame == TvFrameStyle.HandheldBrick && nesBrick.Filter == FilterMode.Nearest, "a handheld chosen for the NES: LCD, no tube");
        Check(new DisplayOptions().ForSource(160, 144).System == ConsoleSystem.GameBoy && new DisplayOptions().ForSource(240, 160).System == ConsoleSystem.GameBoyAdvance
              && Gb(ConsoleSystem.GameBoyColor).ForSource(160, 144).System == ConsoleSystem.GameBoyColor, "size-only ForSource: system guessed, kept when the size is the same");
        Check(Gb().WithoutFrame().ActiveTvFrame == TvFrameStyle.None, "WithoutFrame: no TV frame and no handheld");

        foreach (var style in Handhelds) HandheldGeometry(style);
        foreach (var style in Handhelds) HandheldPixels(style);
        if (outDir != null) HandheldPreviews(a, outDir);
    }

    static DisplayOptions SourceFor(TvFrameStyle style, bool integer, bool nes = false)
    {
        var sys = nes ? ConsoleSystem.Nes : style switch
        {
            TvFrameStyle.HandheldWide => ConsoleSystem.GameBoyAdvance,
            TvFrameStyle.HandheldPocket => ConsoleSystem.GameBoyColor,
            TvFrameStyle.HandheldTiny => ConsoleSystem.PokemonMini,
            _ => ConsoleSystem.GameBoy,
        };
        return Gb(sys, o => { o.IntegerScaling = integer; o.HandheldFrame = HandheldFrameChoice.Auto; if (nes) { o.TvFrame = style; o.Aspect = AspectMode.Ntsc87; } });
    }

    static void HandheldGeometry(TvFrameStyle style)
    {
        Console.WriteLine($"{TvFrame.Name(style)}: layout");
        int bad = 0, n = 0, closeUps = 0;
        foreach (bool integer in new[] { true, false })
            foreach (bool nes in new[] { false, true })
                foreach (var (w, h) in HandSizes)
                {
                    var o = SourceFor(style, integer, nes);
                    if (o.ActiveTvFrame != style) { bad++; Console.WriteLine($"    {w}x{h}: active frame {o.ActiveTvFrame}"); continue; }
                    var l = TvFrame.Layout(style, o, w, h);
                    if (!l.Valid) { if (Math.Min(w, h) >= 400) { bad++; Console.WriteLine($"    {w}x{h}: no layout"); } continue; }
                    n++;
                    if (l.CloseUp) closeUps++;
                    var op = l.Opening; var p = l.Picture;
                    string? err = null;
                    int tl = p.X - op.X, tt = p.Y - op.Y, tr = op.Right - p.Right, tb = op.Bottom - p.Bottom;
                    double want = DisplayGeometry.DisplayAspect(o), got = p.W / (double)p.H;
                    if (op.X < 0 || op.Y < 0 || op.Right > w || op.Bottom > h) err = $"opening {op} leaves the view";
                    else if (p.X < op.X || p.Y < op.Y || p.Right > op.Right || p.Bottom > op.Bottom) err = $"picture {p} outside the opening {op}";
                    else if (Math.Abs(tl - tt) > 1 || Math.Abs(tr - tb) > 1 || Math.Abs(tl - tr) > 1 || tl <= 0) err = $"uneven LCD margin {tl}/{tt}/{tr}/{tb}";
                    else if (Math.Abs(got / want - 1) > (integer ? 0.01 : 0.012)) err = $"aspect {got:0.000} want {want:0.000}";
                    else if (integer && p.H >= o.CroppedHeight && (p.H % o.CroppedHeight != 0 || p.W % o.CroppedWidth != 0 && !nes)) err = $"not a whole multiple: {p.W}x{p.H}";
                    else if (DisplayGeometry.ComputeDestRect(o, w, h) != p) err = "ComputeDestRect differs";
                    else if (!l.CloseUp && (l.BodyX < -0.5f || l.BodyY < -0.5f || l.BodyX + l.BodyW > w + 0.5f || l.BodyY + l.BodyH > h + 0.5f)) err = "the whole case is shown but leaves the view";
                    else if (l.CloseUp && l.BodyX + l.BodyW <= w && l.BodyY + l.BodyH <= h && l.BodyX >= 0 && l.BodyY >= 0) err = "close-up though the case fits";
                    else if (!DisplayGeometry.ViewToNes(o, w, h, p.X + p.W / 2.0, p.Y + p.H / 2.0, out int nx, out int ny)
                             || Math.Abs(nx - o.CroppedWidth / 2) > 1 || Math.Abs(ny - o.CroppedHeight / 2) > 1) err = "aiming at the picture's centre";
                    if (err != null) { bad++; Console.WriteLine($"    {w}x{h}{(integer ? " integer" : "")}{(nes ? " NES" : "")}: {err}"); }
                }
        Check(bad == 0 && n > 40, $"picture exactly in the opening, margins even, scaling kept, case in view or a close-up ({n} layouts, {closeUps} close-ups)");

        // where the case should be whole and where a close-up: a portrait case whole on a phone held upright, a wide one on a
        // phone held sideways; a portrait one in a 16:9 window as a close-up, which keeps the picture large
        var portrait = TvFrame.Layout(style, SourceFor(style, true), 1080, 1362);
        var land = TvFrame.Layout(style, SourceFor(style, true), 2400, 1080);
        var desk = TvFrame.Layout(style, SourceFor(style, true), 1920, 1080);
        bool tiny = style == TvFrameStyle.HandheldTiny, wide = style == TvFrameStyle.HandheldWide || tiny;
        Console.WriteLine($"    phone portrait area 1080x1362: picture {portrait.Picture.W}x{portrait.Picture.H}{(portrait.CloseUp ? " close-up" : "")}; " +
                          $"landscape 2400x1080: {land.Picture.W}x{land.Picture.H}{(land.CloseUp ? " close-up" : "")}; 1920x1080: {desk.Picture.W}x{desk.Picture.H}{(desk.CloseUp ? " close-up" : "")}");
        Check(wide ? !land.CloseUp && land.Picture.H >= (tiny ? 6 * 64 : 480) : desk.CloseUp && desk.Picture.H >= 432 && portrait.Picture.H >= 432,
              tiny ? "tiny: whole on a landscape phone at 6x or more" : wide ? "wide: whole on a landscape phone at 3x or more" : "portrait: 3x or more in a 16:9 fullscreen (close-up) and on a phone held upright");
        if (!wide)
        {
            // without integer scaling (the phone's default) a phone held upright shows the whole portrait case, the picture
            // still at 2.5x or more
            var free = TvFrame.Layout(style, SourceFor(style, false), 1080, 1362);
            Check(!free.CloseUp && free.Picture.H >= 360, $"portrait: whole case on a phone held upright without integer scaling (picture {free.Picture.W}x{free.Picture.H})");
        }

        // window sizing: a view made for "Nx" shows the picture at exactly N times
        bool exact = true;
        for (int k = 1; k <= 5; k++)
        {
            var o = SourceFor(style, true);
            var (pw, ph) = DisplayGeometry.ScaledSize(o, k);
            var (vw, vh) = TvFrame.ViewSizeFor(style, pw, ph);
            var l = TvFrame.Layout(style, o, vw, vh);
            if (k >= 2 && (!l.Valid || l.Picture.W != pw || l.Picture.H != ph)) { exact = false; Console.WriteLine($"    {k}x: view {vw}x{vh} gives {l.Picture.W}x{l.Picture.H}, want {pw}x{ph}"); }
        }
        Check(exact, "ViewSizeFor(N x picture) lays the picture out at exactly N x");
        var rot = SourceFor(style, true); rot.Rotation = PictureRotation.Cw90;
        Check(!TvFrame.Layout(style, rot, 1280, 720).Valid && DisplayGeometry.ComputeDestRect(rot, 1280, 720) == DisplayGeometry.FitRect(rot, 1280, 720),
              "rotated: no handheld, the picture placed as without a frame");

        // parts inside their parents and clear of each other (a close-up's case may leave the view, nothing else)
        int layouts = 0, problems = 0;
        var seen = new HashSet<string>();
        foreach (bool integer in new[] { true, false })
            foreach (bool nes in new[] { false, true })
                foreach (var (w, h) in HandSizes.Concat([(5120, 1440), (1600, 600), (600, 1600)]))
                {
                    var o = SourceFor(style, integer, nes);
                    var l = TvFrame.Layout(style, o, w, h);
                    if (!l.Valid) continue;
                    layouts++;
                    var parts = TvFrame.PartsOf(style, l, w, h);
                    var byName = parts.ToDictionary(q => q.Name);
                    foreach (var q in parts)
                    {
                        string? err = null;
                        if (q.X1 <= q.X0 || q.Y1 <= q.Y0) err = $"{q.Name} is empty";
                        else if (q.Parent == "view") { if (!l.CloseUp && (q.X0 < -0.5f || q.Y0 < -0.5f || q.X1 > w + 0.5f || q.Y1 > h + 0.5f)) err = $"{q.Name} leaves the view"; }
                        else if (!byName.TryGetValue(q.Parent, out var par)) err = $"{q.Name}: no part \"{q.Parent}\"";
                        else if (q.X0 < par.X0 - 0.5f || q.Y0 < par.Y0 - 0.5f || q.X1 > par.X1 + 0.5f || q.Y1 > par.Y1 + 0.5f) err = $"{q.Name} sticks out of {q.Parent}";
                        if (err != null) { problems++; if (seen.Add(err)) Console.WriteLine($"    {w}x{h}: {err}"); }
                    }
                    for (int i = 0; i < parts.Count; i++)
                        for (int j = i + 1; j < parts.Count; j++)
                        {
                            var (pa, pb) = (parts[i], parts[j]);
                            if (pa.Parent != pb.Parent) continue;
                            float ox = Math.Min(pa.X1, pb.X1) - Math.Max(pa.X0, pb.X0), oy = Math.Min(pa.Y1, pb.Y1) - Math.Max(pa.Y0, pb.Y0);
                            if (ox > 0.5f && oy > 0.5f)
                            {
                                problems++;
                                string err = $"{pa.Name} overlaps {pb.Name}";
                                if (seen.Add(err)) Console.WriteLine($"    {w}x{h}: {err} ({ox:0.#} x {oy:0.#} px)");
                            }
                        }
                    // the bezel holds the opening
                    if (byName.TryGetValue("bezel", out var bz) && (l.Opening.X < bz.X0 || l.Opening.Y < bz.Y0 || l.Opening.Right > bz.X1 || l.Opening.Bottom > bz.Y1))
                    { problems++; if (seen.Add("opening outside bezel")) Console.WriteLine($"    {w}x{h}: the opening leaves the bezel"); }
                }
        Check(layouts > 40 && problems == 0, $"parts: inside their parents and clear of each other in {layouts} layouts ({problems} problems)");
    }

    static void HandheldPixels(TvFrameStyle style)
    {
        Console.WriteLine($"{TvFrame.Name(style)}: pixels");
        var opt = SourceFor(style, true);
        foreach (var (w, h) in new[] { (1280, 720), (1080, 1362), (2400, 1080) })
        {
            var cache = new TvFrameCache();
            var sw = Stopwatch.StartNew();
            bool shown = cache.Update(opt, w, h);
            double ms = sw.Elapsed.TotalMilliseconds;
            Check(shown && cache.Width == w && cache.Height == h && ms < 3000, $"{w}x{h}: generated in {ms:0.0} ms");
            int v = cache.Version;
            Check(cache.Update(opt, w, h) && cache.Version == v, $"{w}x{h}: unchanged view reuses the image");
            CheckRegions(cache, w, h);
            var px = cache.Pixels; var op = cache.Layout.Opening; var p = cache.Layout.Picture;
            long outside = 0, opaque = 0, margin = 0, marginOpaque = 0;
            int maxA = 0; long sum = 0, nPic = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    uint al = px[y * w + x] >> 24;
                    bool inOpen = x >= op.X && x < op.Right && y >= op.Y && y < op.Bottom;
                    bool inPic = x >= p.X && x < p.Right && y >= p.Y && y < p.Bottom;
                    if (!inOpen && !(x >= op.X - 1 && x <= op.Right && y >= op.Y - 1 && y <= op.Bottom)) { outside++; if (al == 255) opaque++; }
                    else if (inOpen && !inPic && x > op.X + 1 && x < op.Right - 2 && y > op.Y + 1 && y < op.Bottom - 2) { margin++; if (al == 255) marginOpaque++; }
                    if (inPic) { maxA = Math.Max(maxA, (int)al); sum += al; nPic++; }
                }
            Check(opaque == outside && marginOpaque == margin && margin > 0, $"{w}x{h}: case opaque ({outside - opaque} px not), LCD margin opaque ({margin - marginOpaque} of {margin} not)");
            double mean = sum / (double)Math.Max(1, nPic);
            Check(maxA <= 230 && mean <= 70, $"{w}x{h}: the picture shows through the LCD layer (alpha max {maxA}, mean {mean:0.0})");
            bool premul = true;
            for (int i = 0; i < w * h && premul; i += 97) { uint q = px[i], al = q >> 24; premul = ((q >> 16) & 255) <= al && ((q >> 8) & 255) <= al && (q & 255) <= al; }
            Check(premul, $"{w}x{h}: premultiplied");
            // determinism: the same image again, from the cache and from the background baker
            var again = new uint[w * h];
            TvFrame.Render(style, cache.Layout, again, w, h);
            var baker = new TvFrameBaker();
            var img = Await(baker, opt, w, h);
            Check(again.AsSpan().SequenceEqual(px.AsSpan(0, w * h)) && img != null && img.Pixels.AsSpan().SequenceEqual(px.AsSpan(0, w * h)) && img.Layout == cache.Layout,
                  $"{w}x{h}: painting is deterministic (repaint and background baker identical)");
        }
        // glass off: pure pixels, the margin stays
        var off = opt.Clone(); off.TvGlass = false;
        var c = new TvFrameCache(); c.Update(off, 1280, 720);
        var pp = c.Layout.Picture; long touched = 0;
        for (int y = pp.Y; y < pp.Bottom; y++) for (int x = pp.X; x < pp.Right; x++) if (c.Pixels[y * 1280 + x] >> 24 != 0) touched++;
        Check(touched == 0 && c.Pixels[(c.Layout.Opening.Y + 2) * 1280 + c.Layout.Opening.X + 2] >> 24 == 255, $"glass off: picture untouched ({touched} px), LCD margin kept");
        // settings that change the image: shell, backlight, palette (monochrome LCD's gap shade)
        var on = new TvFrameCache(); on.Update(opt, 1280, 720);
        var shell = opt.Clone(); shell.HandheldShell = HandheldShell.ClearPurple;
        var lit = opt.Clone(); lit.HandheldBacklight = true;
        var green = opt.Clone(); green.GameBoyPalette = GameBoyPalette.ClassicGreen;
        int Ver(DisplayOptions o) { var k = new TvFrameCache(); k.Update(o, 1280, 720); return k.Pixels.AsSpan(0, 1280 * 720).SequenceEqual(on.Pixels.AsSpan(0, 1280 * 720)) ? 0 : 1; }
        bool brick = style == TvFrameStyle.HandheldBrick, tiny = style == TvFrameStyle.HandheldTiny;
        Check(Ver(shell) == (brick ? 0 : 1) && Ver(lit) == (brick || tiny ? 0 : 1) && Ver(green) == (brick ? 1 : 0),
              brick ? "brick: grey whatever the shell, always unlit; the palette sets the LCD's shade"
              : tiny ? "tiny: the shell changes the image; never lit, its own LCD shade whatever the Game Boy palette"
              : "shell and backlight change the image; the Game Boy palette does not (colour LCD)");
    }

    /// <summary>Previews: each handheld over a real (or synthetic) picture, at desktop, fullscreen and phone sizes, its variants.</summary>
    static void HandheldPreviews(string[] a, string outDir)
    {
        string? Arg(string k) { int i = Array.IndexOf(a, k); return i > 0 && i + 1 < a.Length ? a[i + 1] : null; }
        var gb = GamePicture(Arg("--gbrom") ?? @"X:\Emulators\Roms\Nintendo - Game Boy\Super Mario Land 2 - 6 Golden Coins (USA, Europe) (Rev 2).zip", ConsoleSystem.GameBoy, 900);
        var gbc = GamePicture(Arg("--gbcrom") ?? @"X:\Emulators\Roms\Nintendo - Game Boy Color\Super Mario Bros. Deluxe (USA, Europe) (Rev 1).zip", ConsoleSystem.GameBoyColor, 1500);
        var gba = GamePicture(Arg("--gbarom") ?? @"X:\Emulators\Roms\Nintendo - Game Boy Advance\Advance Wars (USA) (Rev 1).zip", ConsoleSystem.GameBoyAdvance, 1500);
        var pm = GamePicture(Arg("--pmrom") ?? @"X:\Emulators\Roms\Nintendo - Pokemon Mini\Pokemon Puzzle Collection (USA, Europe).zip", ConsoleSystem.PokemonMini, 900);
        void Shot(string name, TvFrameStyle style, uint[] pic, int pw, int ph, ConsoleSystem sys, int w, int h, Action<DisplayOptions>? set = null)
        {
            var o = Gb(sys, o => { o.IntegerScaling = true; set?.Invoke(o); });
            var cache = new TvFrameCache();
            if (!cache.Update(o, w, h)) { Console.WriteLine($"    {name}: no frame"); return; }
            var dst = new uint[w * h];
            Array.Fill(dst, 0xFF000000u);
            var r = cache.Layout.Picture;
            for (int y = 0; y < r.H; y++)
                for (int x = 0; x < r.W; x++)
                    dst[(r.Y + y) * w + r.X + x] = 0xFF000000u | pic[y * ph / r.H * pw + x * pw / r.W];
            var f = cache.Pixels;
            for (int i = 0; i < w * h; i++)
            {
                uint fp = f[i], al = fp >> 24;
                if (al == 0) continue;
                uint g = dst[i], inv = 255 - al, res = 0xFF000000u;
                for (int s8 = 0; s8 < 24; s8 += 8) res |= Math.Min(255u, ((fp >> s8) & 255) + (((g >> s8) & 255) * inv + 127) / 255) << s8;
                dst[i] = res;
            }
            PngWriter.Save(Path.Combine(outDir, name + ".png"), dst, w, h);
        }
        foreach (var (w, h) in new[] { (1280, 720), (1920, 1080), (1080, 1362), (1080, 2400), (2400, 1080) })
        {
            Shot($"hh-brick-{w}x{h}", TvFrameStyle.HandheldBrick, gb.Px, 160, 144, ConsoleSystem.GameBoy, w, h);
            Shot($"hh-pocket-{w}x{h}", TvFrameStyle.HandheldPocket, gbc.Px, 160, 144, ConsoleSystem.GameBoyColor, w, h);
            Shot($"hh-wide-{w}x{h}", TvFrameStyle.HandheldWide, gba.Px, 240, 160, ConsoleSystem.GameBoyAdvance, w, h);
            Shot($"hh-tiny-{w}x{h}", TvFrameStyle.HandheldTiny, pm.Px, 96, 64, ConsoleSystem.PokemonMini, w, h);
        }
        Shot("hh-brick-green-1080x1362", TvFrameStyle.HandheldBrick, GreenPicture(gb.Px), 160, 144, ConsoleSystem.GameBoy, 1080, 1362, o => o.GameBoyPalette = GameBoyPalette.ClassicGreen);
        Shot("hh-brick-noglass-1920x1080", TvFrameStyle.HandheldBrick, gb.Px, 160, 144, ConsoleSystem.GameBoy, 1920, 1080, o => o.TvGlass = false);
        foreach (var shell in Enum.GetValues<HandheldShell>())
        {
            Shot($"hh-pocket-{shell.ToString().ToLowerInvariant()}-1080x1362", TvFrameStyle.HandheldPocket, gbc.Px, 160, 144, ConsoleSystem.GameBoyColor, 1080, 1362, o => o.HandheldShell = shell);
            Shot($"hh-wide-{shell.ToString().ToLowerInvariant()}-1920x1080", TvFrameStyle.HandheldWide, gba.Px, 240, 160, ConsoleSystem.GameBoyAdvance, 1920, 1080, o => o.HandheldShell = shell);
            Shot($"hh-tiny-{shell.ToString().ToLowerInvariant()}-1920x1080", TvFrameStyle.HandheldTiny, pm.Px, 96, 64, ConsoleSystem.PokemonMini, 1920, 1080, o => o.HandheldShell = shell);
        }
        Shot("hh-wide-backlit-1920x1080", TvFrameStyle.HandheldWide, gba.Px, 240, 160, ConsoleSystem.GameBoyAdvance, 1920, 1080, o => o.HandheldBacklight = true);
        Console.WriteLine($"handheld previews ({gb.Source}; {gbc.Source}; {gba.Source}; {pm.Source}): " + Path.GetFullPath(outDir));
    }

    /// <summary>The shades a greyscale picture would have with the classic green palette (for the preview only).</summary>
    static uint[] GreenPicture(uint[] px)
    {
        uint[] grey = [0xFFFFFF, 0xAAAAAA, 0x555555, 0x000000], green = [0x9BBC0F, 0x8BAC0F, 0x306230, 0x0F380F];
        return [.. px.Select(c => { int i = Array.IndexOf(grey, c & 0xFFFFFF); return i >= 0 ? green[i] : c; })];
    }

    /// <summary>A frame of a real game (read-only set, zipped) run on its core, or a synthetic picture of the system's size.</summary>
    static (uint[] Px, string Source) GamePicture(string path, ConsoleSystem sys, int frames)
    {
        var (w, h) = PictureSize(sys);
        try
        {
            if (File.Exists(path))
            {
                byte[] data = File.ReadAllBytes(path);
                if (RomFiles.IsZip(data))
                    data = RomFiles.ExtractRom(data, Path.GetFileName(path), RomFiles.Extensions(sys)).Data;
                uint[] fb;
                if (sys == ConsoleSystem.PokemonMini)
                {
                    var g = new PmCore.Pm(); // the built-in BIOS
                    g.Load(data);
                    for (int i = 0; i < frames; i++) { if (i % 90 > 80) g.ApplyInput(Pad(0x01)); else g.ApplyInput(Pad(0)); g.RunFrame(); }
                    fb = g.FrameBuffer;
                }
                else if (sys == ConsoleSystem.GameBoyAdvance)
                {
                    var g = new GbaCore.Gba();
                    g.Load(data);
                    for (int i = 0; i < frames; i++) { if (i % 60 > 50) g.ApplyInput(Pad(0x08)); else g.ApplyInput(Pad(0)); g.RunFrame(); }
                    fb = g.FrameBuffer;
                }
                else
                {
                    var g = new GbCore.GameBoy { RequestedModel = sys == ConsoleSystem.GameBoyColor ? GbCore.GbModel.Cgb : GbCore.GbModel.Dmg };
                    g.Load(data, null);
                    for (int i = 0; i < frames; i++) { if (i % 90 > 80) g.ApplyInput(Pad(0x08)); else g.ApplyInput(Pad(0)); g.RunFrame(); }
                    fb = g.FrameBuffer;
                }
                return ([.. fb.Take(w * h).Select(c => c & 0xFFFFFF)], Path.GetFileNameWithoutExtension(path));
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or ArgumentException)
        {
            Console.WriteLine($"    {path}: {ex.Message}");
        }
        var px = new uint[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool check = ((x / 8) + (y / 8)) % 2 == 0;
                uint r = (uint)(x * 255 / w), gg = (uint)(y * 255 / h), b = check ? 200u : 60u;
                px[y * w + x] = r << 16 | gg << 8 | b;
            }
        return (px, "synthetic " + w + "x" + h);
    }

    /// <summary>One frame of input with these pad bits (Start = 0x08, as the cores' layouts read the first port's low byte).</summary>
    static InputFrame Pad(int bits)
    {
        var p = new PortInput { Pad1 = (byte)bits };
        return p.ToFrame();
    }
}
