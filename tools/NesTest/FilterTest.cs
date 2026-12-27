using System.Diagnostics;
using NesCore;
using NesCore.Display;

/// <summary>
///   NesTest filterbench [rom] [frames]          times every filter and signal on a real frame (3x dest scale); the composite
///                                                 signal under scanlines / CRT must stay within a 60 Hz frame's budget
///   NesTest filtershots &lt;rom&gt; &lt;frames&gt; &lt;outdir&gt; [--crop t,b,l,r]   writes one PNG per filter (Ntsc: the composite
///                                                 signal on the plain screen) and per signal under scanlines / CRT
///   NesTest ntsccal                                prints the palette-vs-composite-decode fit
/// </summary>
static class FilterTest
{
    static Nes Run(string rom, int frames)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, rom));
        nes.Ppu.CaptureIndices = true;
        for (int i = 0; i < frames; i++) nes.RunFrame();
        return nes;
    }

    public static int Bench(string[] a)
    {
        string rom = a.Length > 1 ? a[1] : "testroms/other/BLOCKS.NES";
        int frames = a.Length > 2 ? int.Parse(a[2]) : 120;
        var nes = Run(rom, frames);
        var src = nes.Ppu.FrameBuffer; var idx = nes.Ppu.IndexBuffer;
        Console.WriteLine($"cores={Environment.ProcessorCount}");
        // (signal, screen, palette indices): the NES's composite from its indices, the RGB encoder (every other console) without them
        var runs = new (SignalMode Signal, FilterMode Filter, bool Idx)[]
        {
            (SignalMode.Rgb, FilterMode.Scanlines, false), (SignalMode.Rgb, FilterMode.Crt, false),
            (SignalMode.Composite, FilterMode.Nearest, true), (SignalMode.Composite, FilterMode.Scanlines, true), (SignalMode.Composite, FilterMode.Crt, true),
            (SignalMode.Rf, FilterMode.Crt, true),
            (SignalMode.SVideo, FilterMode.Crt, false), (SignalMode.Composite, FilterMode.Scanlines, false), (SignalMode.Composite, FilterMode.Crt, false),
            (SignalMode.Rf, FilterMode.Crt, false),
        };
        double worst = 0;
        foreach (bool par in new[] { true, false })
            foreach (var (sig, f, useIdx) in runs)
            {
                var o = new DisplayOptions { Filter = f, Signal = sig };
                var ff = new FrameFilter { UseParallel = par };
                var ix = useIdx ? idx : null;
                for (int i = 0; i < 20; i++) ff.Apply(o, src, ix, 0, 3);
                var sw = Stopwatch.StartNew();
                int n = 300;
                for (int i = 0; i < n; i++) { ff.Frame = i; ff.Apply(o, src, ix, (i & 1) * 8, 3); }
                double ms = sw.Elapsed.TotalMilliseconds / n;
                string name = sig == SignalMode.Rgb ? f.ToString() : $"{sig}{(useIdx ? "(idx)" : "(rgb)")}+{f}";
                Console.WriteLine($"{name,-26} parallel={par,-5} {ms,7:0.000} ms/frame  ({ff.OutW}x{ff.OutH})");
                if (par && sig != SignalMode.Rgb && f != FilterMode.Nearest) worst = Math.Max(worst, ms);
            }
        // a 60 Hz frame is 16.7 ms; the signal and the screen together may take half of it, the rest is the console's
        const double Budget = 8.3;
        bool ok = worst <= Budget;
        Console.WriteLine($"signal + scanline screen, worst (parallel): {worst:0.000} ms of a {Budget} ms budget: {(ok ? "OK" : "OVER BUDGET")}");
        return ok ? 0 : 1;
    }

    public static int Shots(string[] a)
    {
        string rom = a[1]; int frames = int.Parse(a[2]); string dir = a[3];
        Directory.CreateDirectory(dir);
        var nes = Run(rom, frames);
        var src = nes.Ppu.FrameBuffer; var idx = nes.Ppu.IndexBuffer;
        var o = new DisplayOptions();
        int ci = Array.IndexOf(a, "--crop");
        if (ci > 0) { var c = a[ci + 1].Split(','); o.CropTop = int.Parse(c[0]); o.CropBottom = int.Parse(c[1]); o.CropLeft = int.Parse(c[2]); o.CropRight = int.Parse(c[3]); }
        string name = Path.GetFileNameWithoutExtension(rom);
        var ff = new FrameFilter();
        // --sharp <0..1> / --nomerge tune the NTSC decoder
        int si = Array.IndexOf(a, "--sharp");
        if (si > 0) ff.Ntsc.Sharpness = float.Parse(a[si + 1], System.Globalization.CultureInfo.InvariantCulture);
        if (a.Contains("--nomerge")) ff.Ntsc.MergeFields = false;
        // every screen over RGB (Ntsc: the composite signal on the plain screen, the old NTSC filter's picture), then the signals
        // under the scanline screens
        var shots = new List<(string Tag, SignalMode Signal, FilterMode Filter)>();
        foreach (FilterMode f in Enum.GetValues<FilterMode>())
            shots.Add((f.ToString(), f == FilterMode.Ntsc ? SignalMode.Composite : SignalMode.Rgb, f == FilterMode.Ntsc ? FilterMode.Nearest : f));
        foreach (var sig in new[] { SignalMode.SVideo, SignalMode.Composite, SignalMode.Rf })
            foreach (var f in new[] { FilterMode.Scanlines, FilterMode.Crt })
                shots.Add(($"{sig}+{f}", sig, f));
        foreach (var (tag, sig, f) in shots)
        {
            o.Filter = f; o.Signal = sig;
            string path = Path.Combine(dir, $"{name}_{tag}.png");
            if (ff.Apply(o, src, idx, nes.Ppu.ColorPhase, 3)) PngWriter.Save(path, ff.Output, ff.OutW, ff.OutH);
            else
            {
                // Nearest / Smooth: cropped raw
                int cw = o.CroppedWidth, chh = o.CroppedHeight;
                var raw = new uint[cw * chh];
                for (int y = 0; y < chh; y++) Array.Copy(src, (o.CropTop + y) * Ppu.Width + o.CropLeft, raw, y * cw, cw);
                PngWriter.Save(path, raw, cw, chh);
            }
            Console.WriteLine(path);
        }
        return 0;
    }

    /// <summary>Fits rotation/saturation/gamma of the decoder to the RGB palette, and prints per-color error.</summary>
    public static int Calibrate()
    {
        var pal = new int[64];
        // Same table as PpuPalette (SystemPalette is public static in Ppu).
        for (int i = 0; i < 64; i++) pal[i] = (int)(Ppu.SystemPalette[i] & 0xFFFFFF);
        var tgt = new (double y, double i, double q)[64];
        for (int c = 0; c < 64; c++)
        {
            double r = ((pal[c] >> 16) & 255) / 255.0, g = ((pal[c] >> 8) & 255) / 255.0, b = (pal[c] & 255) / 255.0;
            tgt[c] = (0.299 * r + 0.587 * g + 0.114 * b, 0.596 * r - 0.274 * g - 0.322 * b, 0.211 * r - 0.523 * g + 0.312 * b);
        }
        var raw = new (float y, float i, float q)[64];
        for (int c = 0; c < 64; c++) raw[c] = NtscFilter.FlatDecode(c);
        // valid colors only: skip the black-ish / xD-xF columns for the chroma fit
        bool Valid(int c) => (c & 15) is >= 1 and <= 12;
        double bestErr = 1e9, bestRot = 0, bestSat = 1; bool bestMir = false;
        foreach (bool mir in new[] { false, true })
            for (double deg = 0; deg < 360; deg += 0.5)
            {
                double a = deg * Math.PI / 180, ca = Math.Cos(a), sa = Math.Sin(a), q = mir ? -1 : 1;
                double num = 0, den = 0;
                var pr = new (double i, double q)[64];
                for (int c = 0; c < 64; c++)
                {
                    double i0 = raw[c].i, q0 = raw[c].q * q;
                    pr[c] = (ca * i0 - sa * q0, sa * i0 + ca * q0);
                    if (!Valid(c)) continue;
                    num += pr[c].i * tgt[c].i + pr[c].q * tgt[c].q; den += pr[c].i * pr[c].i + pr[c].q * pr[c].q;
                }
                double s = num / den, err = 0;
                for (int c = 0; c < 64; c++) if (Valid(c)) err += Math.Pow(s * pr[c].i - tgt[c].i, 2) + Math.Pow(s * pr[c].q - tgt[c].q, 2);
                if (err < bestErr) { bestErr = err; bestRot = deg; bestSat = s; bestMir = mir; }
            }
        Console.WriteLine($"chroma fit: rot={bestRot} deg  sat={bestSat:0.000}  mirror={bestMir}  rms={Math.Sqrt(bestErr / 48):0.0000}");
        // luma: fit gamma so that Y^g ~ target Y for non-chroma colors ($x0, $x1-$xC)
        double bestG = 1, ge = 1e9;
        for (double g = 0.6; g < 1.6; g += 0.01)
        {
            double e = 0; int n = 0;
            for (int c = 0; c < 64; c++) if (Valid(c) || (c & 15) == 0) { e += Math.Pow(Math.Pow(Math.Clamp(raw[c].y, 0, 1), g) - tgt[c].y, 2); n++; }
            if (e < ge) { ge = e; bestG = g; }
        }
        Console.WriteLine($"luma fit: gamma={bestG:0.00} rms={Math.Sqrt(ge / 49):0.0000}");
        NtscFilter.SetCalibration((float)bestRot, (float)bestSat, bestMir, (float)bestG);
        var o = new DisplayOptions { Filter = FilterMode.Ntsc };
        // flat full-frame decode of every palette color, report worst
        var idx = new ushort[Ppu.Width * Ppu.Height];
        var nf = new NtscFilter { UseParallel = false, Sharpness = 0 };
        double worst = 0; int worstC = 0;
        var outp = new uint[NtscFilter.OutputWidth(256) * 240];
        for (int c = 0; c < 64; c++)
        {
            Array.Fill(idx, (ushort)c);
            nf.Render(idx, 0, o, outp);
            uint px = outp[100 * NtscFilter.OutputWidth(256) + 300];
            int dr = (int)((px >> 16) & 255) - ((pal[c] >> 16) & 255), dg = (int)((px >> 8) & 255) - ((pal[c] >> 8) & 255), db = (int)(px & 255) - (pal[c] & 255);
            double e = Math.Sqrt(dr * dr + dg * dg + db * db);
            if (e > worst) { worst = e; worstC = c; }
            if (c % 16 == 0 || e > 40) Console.WriteLine($"  ${c:X2}: got {px & 0xFFFFFF:X6} want {pal[c]:X6} err {e:0}");
        }
        Console.WriteLine($"worst error {worst:0} at ${worstC:X2}");
        return 0;
    }
}
