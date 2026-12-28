using NesCore;
using NesCore.Display;
using NesCore.Systems;

/// <summary>
///   NesTest signaltest [rom]
/// The signal stage (<see cref="DisplayOptions.Signal"/>: RGB, S-Video, composite, RF) and the screen stage that draws it
/// (<see cref="DisplayOptions.Filter"/>): settings and their migration from the old composite filter (settings.json Filter = 4,
/// Android f=4), flat colours through every signal (NTSC and PAL), the carrier phase of each console's timing (the Mega Drive's
/// still artifacts, the NES's and Super NES's third of a cycle per line, merged fields, RF noise per frame), every signal under
/// every screen at every picture size, the scanline phase over the wider decoded picture (one scanline per console line, a
/// turned picture's lines its columns), and the pictures that must not change: the old composite filter's (the NES's decode on
/// the plain screen) and RGB's scanlines and CRT, against FNV-1a hashes of the main build's filtershots of nestest.
/// </summary>
static class SignalTest
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        if (!ok) _fail++;
        Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what);
    }

    static readonly SignalMode[] Decoded = { SignalMode.SVideo, SignalMode.Composite, SignalMode.Rf };

    public static int Run(string[] a)
    {
        string rom = a.Length > 1 ? a[1] : "testroms/other/nestest.nes"; // run from the repository root
        Settings();
        FlatColours();
        Phase();
        Sizes();
        ScanlinePhase();
        Pictures(rom);
        Console.WriteLine(_fail == 0 ? "signaltest: all ok" : $"signaltest: {_fail} failure(s)");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ settings
    static void Settings()
    {
        Console.WriteLine("settings:");
        var d = new DisplayOptions();
        Check(d.Signal == SignalMode.Rgb && !d.SignalActive && d.SignalHue == 0 && d.SignalSaturation == 100 && d.SignalSharpness == 50,
              "defaults: RGB, the knobs at rest (sharpness 50 = the old composite look)");
        // the old composite filter in the desktop's settings.json (Filter = 4) and Android's preferences (f=4)
        var json = System.Text.Json.JsonSerializer.Deserialize<DisplayOptions>("{\"Filter\":4,\"ScanlineStrength\":60}")!.Normalize();
        Check(json.Signal == SignalMode.Composite && json.Filter == FilterMode.Nearest && json.ScanlineStrength == 60,
              $"settings.json Filter=4 reads as the composite signal on the plain screen ({json.Signal}, {json.Filter})");
        var android = DisplayOptions.Parse("a=1;f=4;m=0", new DisplayOptions());
        Check(android.Signal == SignalMode.Composite && android.Filter == FilterMode.Nearest && !android.NtscMergeFields,
              $"Android f=4 reads as the composite signal on the plain screen ({android.Signal}, {android.Filter})");
        bool trip = true;
        foreach (var s in Enum.GetValues<SignalMode>())
            foreach (var f in new[] { FilterMode.Nearest, FilterMode.Scanlines, FilterMode.Crt })
            {
                var o = DisplayOptions.Parse(new DisplayOptions { Signal = s, Filter = f, SignalHue = -20, SignalSaturation = 150, SignalSharpness = 80 }.Serialize(), new DisplayOptions());
                trip &= o.Signal == s && o.Filter == f && o.SignalHue == -20 && o.SignalSaturation == 150 && o.SignalSharpness == 80;
                var j = System.Text.Json.JsonSerializer.Deserialize<DisplayOptions>(System.Text.Json.JsonSerializer.Serialize(new DisplayOptions { Signal = s, Filter = f }))!.Normalize();
                trip &= j.Signal == s && j.Filter == f;
            }
        Check(trip, "every signal with every scanline screen survives Serialize/Parse and JSON (composite with scanlines)");
        var bad = new DisplayOptions { Signal = (SignalMode)9, SignalHue = 300, SignalSaturation = -5, SignalSharpness = 500 }.Normalize();
        Check(bad.Signal == SignalMode.Rgb && bad.SignalHue == 45 && bad.SignalSaturation == 0 && bad.SignalSharpness == 100, "unknown and out-of-range values normalize");
        var old = new DisplayOptions { Filter = FilterMode.Ntsc };
        var snes = old.ForSystem(ConsoleSystem.SuperNes, 256, 224);
        Check(snes.Signal == SignalMode.Composite && snes.Filter == FilterMode.Nearest && !snes.WantsNesIndices,
              "the old choice for the Super NES: the composite signal through the RGB encoder (no NES palette indices)");
        var nes = old.ForSystem(ConsoleSystem.Nes, 256, 240);
        Check(nes.Signal == SignalMode.Composite && nes.WantsNesIndices, "for the NES: decoded from its palette indices");
        Check(!new DisplayOptions { Signal = SignalMode.SVideo }.ForSystem(ConsoleSystem.Nes, 256, 240).WantsNesIndices,
              "the NES's S-Video goes through the RGB encoder (its chroma never shares the luma wire)");
        var gb = new DisplayOptions { Signal = SignalMode.Composite, Filter = FilterMode.Scanlines }.ForSystem(ConsoleSystem.GameBoy, 160, 144);
        Check(gb.Signal == SignalMode.Rgb && gb.Filter == FilterMode.Nearest, "under a handheld frame the LCD replaces the tube and its cable");
        var gbBare = new DisplayOptions { Signal = SignalMode.Composite, HandheldFrame = HandheldFrameChoice.None }.ForSystem(ConsoleSystem.GameBoy, 160, 144);
        Check(gbBare.Signal == SignalMode.Composite, "without the frame a Game Boy picture may go through the signal");
        Check(ShaderSources.ScreenProgram(new DisplayOptions { Signal = SignalMode.Composite }) == (int)FilterMode.SharpBilinear
              && ShaderSources.ScreenProgram(new DisplayOptions { Signal = SignalMode.Composite, Filter = FilterMode.Crt }) == (int)FilterMode.Crt
              && ShaderSources.ScreenProgram(new DisplayOptions { Filter = FilterMode.Ntsc }) == (int)FilterMode.SharpBilinear
              && ShaderSources.ScreenProgram(new DisplayOptions()) == (int)FilterMode.Nearest,
              "GPU screen program: a decoded picture on the plain screen sharp bilinear (as the composite filter was), scanline screens as chosen");
        Check(!ShaderSources.AllPrograms.Contains(6), "no GPU signal program: every renderer decodes on the CPU");
    }

    // ------------------------------------------------------------------ flat colours
    static uint[] Flat(int w, int h, uint c)
    {
        var px = new uint[w * h];
        Array.Fill(px, 0xFF000000u | c);
        return px;
    }

    static int Diff(uint a, uint b) => Math.Max(Math.Abs((int)((a >> 16) & 255) - (int)((b >> 16) & 255)),
        Math.Max(Math.Abs((int)((a >> 8) & 255) - (int)((b >> 8) & 255)), Math.Abs((int)(a & 255) - (int)(b & 255))));

    static void FlatColours()
    {
        Console.WriteLine("flat colours:");
        uint[] colours = { 0x000000, 0xFFFFFF, 0x808080, 0xC03020, 0x2060D0, 0x30B040, 0xE0D040, 0x8020A0 };
        var enc = new RgbSignal { UseParallel = false };
        foreach (var timing in new[] { SignalTiming.For(ConsoleSystem.SuperNes), SignalTiming.For(ConsoleSystem.MegaDrive, 50) })
            foreach (var mode in Decoded)
            {
                int worst = 0;
                double worstMean = 0;
                foreach (var c in colours)
                {
                    const int W = 64, H = 8;
                    double cpp = timing.ActiveCycles / 256;
                    int n = RgbSignal.OutputWidth(W, cpp);
                    var dst = new uint[n * H];
                    var set = new RgbSignal.Settings(mode, timing, 3, true, 0, 1, 0.5f);
                    enc.Render(Flat(W, H, c), W, 0, 0, W, H, H, cpp, set, dst);
                    // the middle (the edges see the line's ends)
                    double sr = 0, sg = 0, sb = 0; int cnt = 0;
                    for (int y = 0; y < H; y++)
                        for (int x = n / 4; x < n * 3 / 4; x++)
                        {
                            uint p = dst[y * n + x];
                            if (mode != SignalMode.Rf) worst = Math.Max(worst, Diff(p, c));
                            sr += (p >> 16) & 255; sg += (p >> 8) & 255; sb += p & 255; cnt++;
                        }
                    double m = Math.Max(Math.Abs(sr / cnt - ((c >> 16) & 255)), Math.Max(Math.Abs(sg / cnt - ((c >> 8) & 255)), Math.Abs(sb / cnt - (c & 255))));
                    worstMean = Math.Max(worstMean, m);
                }
                string std = timing.Pal ? "PAL" : "NTSC";
                // RF's noise is on every sample: the mean comes back (black and white clip it a little)
                if (mode == SignalMode.Rf) Check(worstMean <= 4, $"{std} {mode}: a flat colour's mean comes back (worst {worstMean:0.00})");
                else Check(worst <= 2, $"{std} {mode}: a flat colour comes back (worst channel off by {worst})");
            }
        // the knobs at their rest positions change nothing; the colour knob at 0 leaves grey
        var t = SignalTiming.For(ConsoleSystem.SuperNes);
        double cp = t.ActiveCycles / 256;
        int nw = RgbSignal.OutputWidth(64, cp);
        var grey = new uint[nw * 4];
        enc.Render(Flat(64, 4, 0xC03020), 64, 0, 0, 64, 4, 4, cp, new RgbSignal.Settings(SignalMode.Composite, t, 0, true, 0, 0, 0.5f), grey);
        uint g = grey[2 * nw + nw / 2];
        Check(Math.Abs((int)((g >> 16) & 255) - (int)(g & 255)) <= 1 && Math.Abs((int)((g >> 8) & 255) - (int)(g & 255)) <= 1, $"colour 0 %: grey ({g & 0xFFFFFF:X6})");
        var tint = new uint[nw * 4];
        enc.Render(Flat(64, 4, 0xC03020), 64, 0, 0, 64, 4, 4, cp, new RgbSignal.Settings(SignalMode.Composite, t, 0, true, 30, 1, 0.5f), tint);
        Check(Diff(tint[2 * nw + nw / 2], 0xC03020) > 10, "the tint knob turns the colour");
    }

    // ------------------------------------------------------------------ carrier phase
    static uint[] Stripes(int w, int h, int period)
    {
        var px = new uint[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) px[y * w + x] = (x / period & 1) != 0 ? 0xFFFFFFFFu : 0xFF000000u;
        return px;
    }

    static bool RowsEqual(uint[] p, int n, int r0, int r1)
    {
        for (int x = 0; x < n; x++) if (p[r0 * n + x] != p[r1 * n + x]) return false;
        return true;
    }

    static uint[] Encode(SignalTiming t, SignalMode mode, long frame, bool merge, uint[] src, int w, int h, out int n)
    {
        double cpp = t.ActiveCycles / 256;
        n = RgbSignal.OutputWidth(w, cpp);
        var dst = new uint[n * h];
        new RgbSignal { UseParallel = false }.Render(src, w, 0, 0, w, h, h, cpp, new RgbSignal.Settings(mode, t, frame, merge, 0, 1, 0.5f), dst);
        return dst;
    }

    static bool Same(uint[] a, uint[] b) => a.AsSpan().SequenceEqual(b);

    static void Phase()
    {
        Console.WriteLine("carrier phase:");
        var md = SignalTiming.For(ConsoleSystem.MegaDrive);
        var sn = SignalTiming.For(ConsoleSystem.SuperNes);
        var ne = SignalTiming.For(ConsoleSystem.Nes);
        Check(md.LinePhase == 0 && md.OddFramePhase == 0 && !md.Pal, "Mega Drive: 228 cycles a line, the artifacts stand still");
        Check(Math.Abs(sn.LinePhase - 1.0 / 3) < 1e-9 && Math.Abs(ne.OddFramePhase - 2.0 / 3) < 1e-9, "NES / Super NES: a third of a cycle a line, the short odd frame");
        Check(SignalTiming.For(ConsoleSystem.MegaDrive, 50).Pal && !SignalTiming.For(ConsoleSystem.MegaDrive, 59.92).Pal, "below 55 Hz: PAL");
        Check(Math.Abs(sn.PhaseAt(0, 3) - 0) < 1e-9 && Math.Abs(sn.PhaseAt(1, 1) - 0) < 1e-9 && Math.Abs(sn.PhaseAt(0, 1) - 1.0 / 3) < 1e-9, "PhaseAt: line 3 back in phase; odd frame's line 1 a cycle on");
        var src = Stripes(64, 6, 1); // one-pixel stripes: luma detail near the carrier, the composite's rainbow
        var a = Encode(md, SignalMode.Composite, 0, false, src, 64, 6, out int n);
        Check(RowsEqual(a, n, 0, 1) && RowsEqual(a, n, 0, 5), "Mega Drive composite: every line's artifacts the same");
        var b = Encode(sn, SignalMode.Composite, 0, false, src, 64, 6, out n);
        Check(!RowsEqual(b, n, 0, 1) && RowsEqual(b, n, 0, 3), "Super NES composite: the artifacts move a third of a cycle a line, back every third line");
        var f0 = Encode(sn, SignalMode.Composite, 0, false, src, 64, 6, out _);
        var f1 = Encode(sn, SignalMode.Composite, 1, false, src, 64, 6, out _);
        Check(!Same(f0, f1), "unmerged: consecutive frames differ (dot crawl)");
        var m0 = Encode(sn, SignalMode.Composite, 0, true, src, 64, 6, out _);
        var m1 = Encode(sn, SignalMode.Composite, 1, true, src, 64, 6, out _);
        Check(Same(m0, m1), "merged fields: the two frames' blend is the same every frame (no crawl)");
        var s0 = Encode(sn, SignalMode.SVideo, 0, false, src, 64, 6, out n);
        Check(RowsEqual(s0, n, 0, 1), "S-Video: luma never turns into colour, so the stripes do not crawl down the lines");
        var r0 = Encode(md, SignalMode.Rf, 0, true, Flat(64, 6, 0x808080), 64, 6, out _);
        var r1 = Encode(md, SignalMode.Rf, 1, true, Flat(64, 6, 0x808080), 64, 6, out _);
        Check(!Same(r0, r1), "RF: the noise changes every frame");
        Check(Same(r0, Encode(md, SignalMode.Rf, 0, true, Flat(64, 6, 0x808080), 64, 6, out _)), "RF: the same frame, the same noise (recordings and captures repeat)");
    }

    // ------------------------------------------------------------------ every signal x screen x size
    static void Sizes()
    {
        Console.WriteLine("every signal under every screen, every picture size:");
        var sizes = new (ConsoleSystem System, int W, int H)[]
        {
            (ConsoleSystem.Nes, 256, 240), (ConsoleSystem.SuperNes, 256, 224), (ConsoleSystem.MegaDrive, 320, 224),
            (ConsoleSystem.MasterSystem, 256, 192), (ConsoleSystem.GameBoy, 160, 144), (ConsoleSystem.GameBoyAdvance, 240, 160),
            (ConsoleSystem.VirtualBoy, 384, 224), (ConsoleSystem.Nes, 1, 1),
        };
        int runs = 0, bad = 0;
        var src = new uint[Ppu.Width * Ppu.Height];
        var rnd = new Random(7);
        for (int i = 0; i < src.Length; i++) src[i] = 0xFF000000u | (uint)rnd.Next(0x1000000);
        var idx = new ushort[Ppu.Width * Ppu.Height];
        for (int i = 0; i < idx.Length; i++) idx[i] = (ushort)rnd.Next(64);
        string? firstBad = null;
        foreach (var (sys, w, h) in sizes)
            foreach (var sig in Enum.GetValues<SignalMode>())
                foreach (var f in new[] { FilterMode.Nearest, FilterMode.Smooth, FilterMode.SharpBilinear, FilterMode.Scanlines, FilterMode.Crt })
                    foreach (var rot in new[] { PictureRotation.None, PictureRotation.Cw90 })
                    {
                        var o = new DisplayOptions { Signal = sig, Filter = f, Rotation = rot, HandheldFrame = HandheldFrameChoice.None, CropTop = 8, CropBottom = 8 }.ForSystem(sys, w, h);
                        var ff = new FrameFilter { UseParallel = false, Timing = SignalTiming.For(sys) };
                        bool did;
                        try { did = ff.Apply(o, src, sys == ConsoleSystem.Nes ? idx : null, 0, 3); }
                        catch (Exception ex) { did = false; bad++; firstBad ??= $"{sys} {w}x{h} {sig} {f} {rot}: {ex.GetType().Name} {ex.Message}"; runs++; continue; }
                        runs++;
                        int cw = o.CroppedWidth, ch = o.CroppedHeight;
                        bool sideways = o.QuarterTurns % 2 != 0;
                        bool ok;
                        if (!o.SignalActive) ok = true; // the RGB screens: rotationtest and filtershots
                        else if (o.ScanlineScreen)
                        {
                            int k = Math.Clamp(3, f == FilterMode.Crt ? 3 : 2, 6);
                            int lc = sideways ? ch : cw, ll = sideways ? cw : ch; // the tube's columns and lines
                            ok = did && ff.OutW == lc * k && ff.OutH == ll * k;
                        }
                        else
                        {
                            int wantH = sideways ? ff.SignalWidth : ch;
                            ok = did && ff.SignalHeight == ch && ff.SignalWidth >= cw && ff.OutH == wantH;
                        }
                        if (ok && did)
                        {
                            bool lit = false;
                            for (int i = 0; i < ff.OutW * ff.OutH && !lit; i++) lit = (ff.Output[i] & 0xFFFFFF) != 0;
                            ok = lit || cw * ch < 4;
                        }
                        if (!ok) { bad++; firstBad ??= $"{sys} {w}x{h} {sig} {f} {rot}: did={did} out {ff.OutW}x{ff.OutH} signal {ff.SignalWidth}x{ff.SignalHeight} cropped {cw}x{ch}"; }
                    }
        Check(bad == 0, $"{runs} pictures: sized as their screen says, not blank, no exception" + (firstBad != null ? $" (first: {firstBad})" : ""));
        // the console's own pixels (SetNative): a Mega Drive's 320 and an interlaced Super NES 512x448 (two rows a line, blended)
        foreach (var (sys, nw, rows, lines) in new[] { (ConsoleSystem.MegaDrive, 320, 1, 224), (ConsoleSystem.SuperNes, 512, 2, 224) })
        {
            var native = new uint[nw * lines * rows];
            for (int i = 0; i < native.Length; i++) native[i] = 0xFF000000u | (uint)rnd.Next(0x1000000);
            var o = new DisplayOptions { Signal = SignalMode.Composite, Filter = FilterMode.Scanlines }.ForSystem(sys, 256, lines);
            var ff = new FrameFilter { UseParallel = false, Timing = SignalTiming.For(sys) };
            ff.SetNative(native, nw, rows);
            bool did = ff.Apply(o, src, null, 0, 3);
            var plain = new FrameFilter { UseParallel = false, Timing = SignalTiming.For(sys) };
            plain.RenderSignal(o, src, null, 0);
            Check(did && ff.SignalHeight == lines && ff.SignalWidth == plain.SignalWidth && ff.OutW == o.CroppedWidth * 3 && ff.OutH == lines * 3,
                  $"{sys} native {nw}x{lines * rows}: the same TV line ({ff.SignalWidth} samples), one scanline per line ({ff.OutW}x{ff.OutH})");
        }
    }

    // ------------------------------------------------------------------ scanline phase
    static void ScanlinePhase()
    {
        Console.WriteLine("scanline phase over the decoded picture:");
        // a flat picture under composite + scanlines: k rows per console line, the same profile every line
        var src = Flat(Ppu.Width, Ppu.Height, 0xA0A0A0);
        foreach (int k in new[] { 2, 3, 4, 5 })
        {
            var o = new DisplayOptions { Signal = SignalMode.Composite, Filter = FilterMode.Scanlines, ScanlineStrength = 80 }.ForSystem(ConsoleSystem.SuperNes, 256, 224);
            var ff = new FrameFilter { UseParallel = false, Timing = SignalTiming.For(ConsoleSystem.SuperNes) };
            ff.Apply(o, src, null, 0, k);
            int x = ff.OutW / 2;
            bool periodic = true, dark = false;
            for (int r = 0; r + k < ff.OutH; r++) periodic &= ff.Output[r * ff.OutW + x] == ff.Output[(r + k) * ff.OutW + x];
            for (int r = 1; r < k; r++) dark |= (ff.Output[r * ff.OutW + x] & 255) != (ff.Output[x] & 255); // a darker row in the block
            Check(ff.OutH == 224 * k && periodic && dark, $"k={k}: {ff.OutW}x{ff.OutH}, the scanline profile repeats every {k} rows (one per console line)");
        }
        // a one-line feature lands on its own scanline block: line 100 white on black
        var line = Flat(Ppu.Width, Ppu.Height, 0);
        for (int x = 0; x < Ppu.Width; x++) line[100 * Ppu.Width + x] = 0xFFFFFFFFu;
        {
            var o = new DisplayOptions { Signal = SignalMode.Composite, Filter = FilterMode.Crt, CrtMaskType = CrtMaskChoice.None }.ForSystem(ConsoleSystem.SuperNes, 256, 224);
            var ff = new FrameFilter { UseParallel = false, Timing = SignalTiming.For(ConsoleSystem.SuperNes) };
            ff.Apply(o, line, null, 0, 3);
            int lit = -1, last = -1;
            for (int r = 0; r < ff.OutH; r++) if ((ff.Output[r * ff.OutW + ff.OutW / 2] & 255) > 40) { if (lit < 0) lit = r; last = r; }
            Check(lit >= 300 && last < 303, $"CRT: console line 100 is output rows {lit}..{last} (300..302)");
        }
        // turned in the tube: the lines are the console's columns (256), not the decoded picture's ~683
        {
            var o = new DisplayOptions { Signal = SignalMode.Composite, Filter = FilterMode.Scanlines, Rotation = PictureRotation.Cw90 }.ForSystem(ConsoleSystem.SuperNes, 256, 224);
            var ff = new FrameFilter { UseParallel = false, Timing = SignalTiming.For(ConsoleSystem.SuperNes) };
            ff.Apply(o, src, null, 0, 3);
            int x = ff.OutW / 2;
            bool periodic = true;
            for (int r = 0; r + 3 < ff.OutH; r++) periodic &= ff.Output[r * ff.OutW + x] == ff.Output[(r + 3) * ff.OutW + x];
            Check(ff.OutW == 224 * 3 && ff.OutH == 256 * 3 && periodic, $"turned 90\u00b0: {ff.OutW}x{ff.OutH}, a scanline per console column");
        }
        // a tube on its side: the scanlines run down the screen
        {
            var o = new DisplayOptions { Signal = SignalMode.Composite, Filter = FilterMode.Scanlines, Tube = TubeOrientation.Vertical }.ForSystem(ConsoleSystem.SuperNes, 256, 224);
            var ff = new FrameFilter { UseParallel = false, Timing = SignalTiming.For(ConsoleSystem.SuperNes) };
            ff.Apply(o, src, null, 0, 3);
            int y = ff.OutH / 2;
            bool periodic = true;
            for (int c = 0; c + 3 < ff.OutW; c++) periodic &= ff.Output[y * ff.OutW + c] == ff.Output[y * ff.OutW + c + 3];
            Check(periodic, $"tube on its side: {ff.OutW}x{ff.OutH}, the scanline profile repeats every 3 columns");
        }
    }

    // ------------------------------------------------------------------ pictures that must not change
    static uint Fnv(uint[] px, int n)
    {
        uint h = 2166136261;
        for (int i = 0; i < n; i++) { h ^= px[i] & 0xFFFFFF; h *= 16777619; }
        return h;
    }

    /// <summary>
    /// FNV-1a (of each pixel's RGB as a uint) of the main build's (a678bc4) filtershots of nestest after 60 frames, no crop:
    /// the old NTSC filter's picture, and RGB under scanlines and CRT at 3x.
    /// </summary>
    static readonly (string Name, SignalMode Signal, FilterMode Filter, uint Hash)[] MainPictures =
    {
        ("composite on the plain screen (the old NTSC filter)", SignalMode.Composite, FilterMode.Nearest, 0xF347BC91u),
        ("RGB scanlines", SignalMode.Rgb, FilterMode.Scanlines, 0x07239A56u),
        ("RGB CRT", SignalMode.Rgb, FilterMode.Crt, 0x6EF4C209u),
    };

    static void Pictures(string rom)
    {
        Console.WriteLine("pictures that must not change (" + Path.GetFileName(rom) + "):");
        if (!File.Exists(rom)) { Check(false, rom + " not found"); return; }
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, rom));
        nes.Ppu.CaptureIndices = true;
        for (int i = 0; i < 60; i++) nes.RunFrame();
        var src = nes.Ppu.FrameBuffer; var idx = nes.Ppu.IndexBuffer;
        foreach (var (name, sig, f, want) in MainPictures)
        {
            var o = new DisplayOptions { Signal = sig, Filter = f };
            var ff = new FrameFilter();
            ff.Apply(o, src, idx, nes.Ppu.ColorPhase, 3);
            uint h = Fnv(ff.Output, ff.OutW * ff.OutH);
            Check(h == want, $"{name}: {ff.OutW}x{ff.OutH} FNV {h:X8} (main {want:X8})");
        }
        // the old choice read through WithSignalStage: the same picture
        var legacy = new FrameFilter();
        legacy.Apply(new DisplayOptions { Filter = FilterMode.Ntsc }, src, idx, nes.Ppu.ColorPhase, 3);
        var now = new FrameFilter();
        now.Apply(new DisplayOptions { Signal = SignalMode.Composite }, src, idx, nes.Ppu.ColorPhase, 3);
        Check(legacy.OutW == now.OutW && legacy.Output.AsSpan(0, legacy.OutW * legacy.OutH).SequenceEqual(now.Output.AsSpan(0, now.OutW * now.OutH)),
              "options still saying Filter = Ntsc draw the composite signal's picture");
        // the composite under the scanline screens: the decoded picture's scanlines (not the RGB picture's)
        var cs = new FrameFilter();
        cs.Apply(new DisplayOptions { Signal = SignalMode.Composite, Filter = FilterMode.Scanlines }, src, idx, nes.Ppu.ColorPhase, 3);
        var rs = new FrameFilter();
        rs.Apply(new DisplayOptions { Filter = FilterMode.Scanlines }, src, idx, nes.Ppu.ColorPhase, 3);
        Check(cs.OutW == rs.OutW && cs.OutH == rs.OutH && !cs.Output.AsSpan(0, cs.OutW * cs.OutH).SequenceEqual(rs.Output.AsSpan(0, rs.OutW * rs.OutH)),
              $"composite + scanlines: {cs.OutW}x{cs.OutH}, the RGB scanlines' size, a different (decoded) picture");
    }
}
