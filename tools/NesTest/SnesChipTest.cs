using SnesCore;

// sneschips [--verbose]
//   Super NES enhancement chips: unit checks of the DSP-1 replacement (SnesDsp1) through its data / status registers, against
//   the equations of the SNES Development Manual book II section 3 and the geometry of its figures (docs/cleanroom/SNESCHIPS.md).
//   Exit code 1 on a failure.
// sneschips sweep <dir> <outdir> [--seconds S] [--jobs N]
//   boots every game in a folder of zips that asks for an enhancement chip (header chipset byte), with Start / A presses, for S
//   seconds (default 60); prints which load and writes a picture at the end of each (<outdir>/<name>.png).
// sneschips trace <rom> <frame> [--span frames] [--count N] [--png out.png] [--pngs every] [--idle] [--hold <buttons hex> <from>]
//                 [--script frame:buttons,...] [--m7] [--raw]
//   runs a chip game with the sweep's input (or the script: buttons in hex, B=1 Y=2 Select=4 Start=8 Up=10 Down=20 Left=40
//   Right=80 A=100 X=200 L=400 R=800, held from each frame on) to <frame>, then prints the next N (default 200) DSP-1 commands
//   with their parameters and results (with --m7 the mode 7 registers per line, with --raw every DR / SR access); --pngs writes
//   a picture every n frames.
static class SnesChipTest
{
    public static int Run(string[] a)
    {
        if (a.Length > 3 && a[1] == "sweep") return Sweep(a);
        if (a.Length > 3 && a[1] == "trace") return Trace(a);
        bool verbose = a.Contains("--verbose");
        int failed = 0, total = 0;
        void Check(string name, bool ok, string detail)
        {
            total++;
            if (!ok) failed++;
            if (!ok || verbose) Console.WriteLine($"{(ok ? "pass" : "FAIL")} {name}  {detail}");
        }
        void Eq(string name, int[] got, params int[] want) =>
            Check(name, got.SequenceEqual(want), $"got {string.Join(' ', got.Select(v => ((short)v).ToString()))} want {string.Join(' ', want.Select(v => ((short)v).ToString()))}");
        void Near(string name, int[] got, int tolerance, params int[] want) =>
            Check(name, got.Length == want.Length && got.Zip(want).All(p => Math.Abs((short)p.First - (short)p.Second) <= tolerance),
                $"got {string.Join(' ', got.Select(v => ((short)v).ToString()))} want {string.Join(' ', want.Select(v => ((short)v).ToString()))} (±{tolerance})");

        var d = new SnesDsp1();
        int[] Cmd(int code, int outputs, params int[] inputs)
        {
            d.Write(0, (byte)code);
            foreach (int v in inputs) { d.Write(0, (byte)v); d.Write(0, (byte)(v >> 8)); }
            var r = new int[outputs];
            for (int i = 0; i < outputs; i++)
            {
                if ((d.Read(SnesDsp1.StatusRegister, 0) & 0x80) == 0) Check("RQM set while results are read", false, "");
                int lo = d.Read(0, 0), hi = d.Read(0, 0);
                r[i] = (short)(lo | hi << 8);
            }
            return r;
        }

        // the register protocol (manual chapter 4, fullsnes): ready, DR = 80h after a command, 8-bit mode between commands
        Check("SR: RQM set at reset", (d.Read(SnesDsp1.StatusRegister, 0) & 0x80) != 0, $"{d.Read(SnesDsp1.StatusRegister, 0):X2}");
        Eq("multiply 0.5 * 0.5", Cmd(0x00, 1, 0x4000, 0x4000), 0x2000);
        Check("DR = 80h after the results", d.Read(0, 0) == 0x80, $"{d.Read(0, 0):X2}");
        Check("SR: 8-bit mode between commands", (d.Read(SnesDsp1.StatusRegister, 0) & 0x04) != 0, $"{d.Read(SnesDsp1.StatusRegister, 0):X2}");
        for (int i = 0; i < 4; i++) d.Write(0, 0x80);
        Check("80h is not a command (games write it to resynchronise)", (d.Read(SnesDsp1.StatusRegister, 0) & 0x04) != 0 && d.Read(0, 0) == 0x80, $"{d.Read(SnesDsp1.StatusRegister, 0):X2}");
        Eq("a command after 80h", Cmd(0x00, 1, 0x4000, 0x2000), 0x1000);
        Eq("multiply integers -> H2", Cmd(0x00, 1, 300, 200), 300 * 200 >> 15);
        Eq("multiply -0.5 * 0.5", Cmd(0x00, 1, -0x4000, 0x4000), -0x2000);
        Eq("multiply mirror 20h", Cmd(0x20, 1, 0x4000, 0x4000), 0x2000);
        Eq("ROM version (DSP-1B)", Cmd(0x2F, 1, 0), 0x0101);
        Eq("memory test", Cmd(0x0F, 1, 0), 0);

        // Inverse: 1 / (a * 2^b) = A * 2^B, |A| in [0.5, 1)
        Eq("inverse of 0.5", Cmd(0x10, 2, 0x4000, 0), 0x4000, 2);
        Eq("inverse of 0.5 * 2^3", Cmd(0x10, 2, 0x4000, 3), 0x4000, -1);
        Eq("inverse of -0.5", Cmd(0x10, 2, -0x4000, 0), -0x4000, 2);
        var inv = Cmd(0x10, 2, 0x6000, 0); // 1 / 0.75 = 1.3333 = 0.6667 * 2
        Near("inverse of 0.75", inv, 1, 0x5555, 1);
        Eq("inverse of 0.25 (not normalised)", Cmd(0x10, 2, 0x2000, 0), 0x4000, 3);

        // Triangle: r sin, r cos
        Eq("triangle 90°", Cmd(0x04, 2, 0x4000, 100), 100, 0);
        Eq("triangle 180°", Cmd(0x04, 2, -0x8000, 100), 0, -100);
        Near("triangle 30°", Cmd(0x04, 2, 0x1555, 0x7FFF), 2, 0x4000, 0x6EDA);

        // vectors
        Eq("radius (3,4,12) -> 2 * 169 (D2)", Cmd(0x08, 2, 3, 4, 12), 338, 0);
        Eq("radius 3 * 300^2 spans the high word", Cmd(0x08, 2, 300, 300, 300), (270000 << 1) & 0xFFFF, (270000 << 1) >> 16);
        Eq("range: inside the sphere", Cmd(0x18, 1, 0x1000, 0x1000, 0x1000, 0x4000), (3 * 0x1000 * 0x1000 - 0x4000 * 0x4000) >> 15);
        Eq("distance (2,3,6) = 7", Cmd(0x28, 1, 2, 3, 6), 7);
        Eq("distance (100,100,100)", Cmd(0x28, 1, 100, 100, 100), 173);

        // Rotate: counterclockwise (manual figure 3-5-5)
        Eq("rotate (10,0) by 90°", Cmd(0x0C, 2, 0x4000, 10, 0), 0, 10);
        Eq("rotate (0,10) by 90°", Cmd(0x0C, 2, 0x4000, 0, 10), -10, 0);

        // Polar: positive Z turns Y towards X, X turns Z towards Y, Y turns X towards Z (manual 5.3.2)
        Eq("polar about Z: Y -> X", Cmd(0x1C, 3, 0x4000, 0, 0, 0, 100, 0), 100, 0, 0);
        Eq("polar about X: Z -> Y", Cmd(0x1C, 3, 0, 0x4000, 0, 0, 0, 100), 0, 100, 0);
        Eq("polar about Y: X -> Z", Cmd(0x1C, 3, 0, 0, 0x4000, 100, 0, 0), 0, 0, 100);
        Eq("polar, no turn", Cmd(0x1C, 3, 0, 0, 0, 12, -34, 56), 12, -34, 56);

        // attitude matrices and the three products
        Eq("attitude A identity", Cmd(0x01, 0, 0x7FFF, 0, 0, 0));
        Eq("subjective A identity: (F,L,U) 2I -> XYZ", Cmd(0x03, 3, 50, -20, 10), 100 - 1, -40, 20 - 1);
        Eq("objective A identity: XYZ -> 2I", Cmd(0x0D, 3, 100, -40, 20), 49, -20, 9);
        Eq("scalar A identity", Cmd(0x0B, 1, 100, 50, 25), 99);
        Cmd(0x11, 0, 0x7FFF, 0x4000, 0, 0); // matrix B: 90° about Z
        var fwd = Cmd(0x13, 3, 100, 0, 0);    // forward unit vector in global coordinates
        Near("subjective B 90° about Z: forward turns", fwd, 1, 0, 200, 0);
        var back = Cmd(0x1D, 3, fwd[0], fwd[1], fwd[2]);
        Near("objective B inverts subjective B", back, 1, 100, 0, 0);
        Cmd(0x21, 0, 0x4000, 0, 0, 0);       // matrix C: m = 0.5
        Eq("scalar C uses m", Cmd(0x2B, 1, 1000, 0, 0), 500);
        Eq("scalar A unchanged by B, C", Cmd(0x0B, 1, 100, 50, 25), 99);

        // Gyrate: no displacement keeps the angles; a U turn with level wings adds to θ
        Eq("gyrate, no change", Cmd(0x14, 3, 0x1000, 0x0800, 0x0400, 0, 0, 0), 0x1000, 0x0800, 0x0400);
        Eq("gyrate, level, dθ", Cmd(0x14, 3, 0x1000, 0, 0, 0x0100, 0, 0), 0x1100, 0, 0);
        Eq("gyrate, level, dφ", Cmd(0x14, 3, 0x1000, 0, 0, 0, 0, 0x0100), 0x1000, 0, 0x0100);

        // projection (game coordinates: X right, Y down the map, Z up; Aas 0 looks up the map (-Y) and 90° towards +X, as Super
        // Mario Kart shows): a viewpoint 100 up looking towards +X and 45° down (zenith angle 45°); with Lfe = 0 the viewpoint is
        // the base point itself
        int az45 = 0x2000, east = 0x4000;
        Eq("parameter, Aas 0: the centre ray meets the ground 100 up the map (-Y)", Cmd(0x02, 4, 0, 0, 100, 0, 256, 0, az45), 0, -256, 0, -100);
        Eq("parameter, Aas 180°: down the map (+Y)", Cmd(0x02, 4, 0, 0, 100, 0, 256, -0x8000, az45), 0, -256, 0, 100);
        Eq("parameter, Lfe: the viewpoint is Lfe from the base point, the centre ray meets it", Cmd(0x02, 4, 100, 0, 0, 141, 256, east, az45), 0, -256, 100, 0);
        var par = Cmd(0x02, 4, 0, 0, 100, 0, 256, east, az45);
        Eq("parameter: centre ray meets the ground 100 east, horizon 256 above the centre", par, 0, -256, 100, 0);
        var tgt = Cmd(0x0E, 2, 0, 0);
        Eq("target at the centre = (Cx, Cy)", tgt, 100, 0);
        var tgt2 = Cmd(0x0E, 2, 40, 60);
        Check("target: right of the screen is +Y when looking towards +X", tgt2[1] > 0, $"{tgt2[0]} {tgt2[1]}");
        var prj = Cmd(0x06, 3, tgt2[0], tgt2[1], 0);
        Near("project inverts target (H, V)", prj[..2], 1, 40, 60);
        var prjc = Cmd(0x06, 3, 100, 0, 0);
        Near("project the centre point: (0, 0), M = Les / depth", prjc, 1, 0, 0, (int)Math.Round(256 * 256 / (100 * Math.Sqrt(2))));
        // Raster: per raster, (Cx, Cy) + [A B; C D] (h, v - Vof) is the ground point seen at (h, v)
        d.Write(0, 0x0A); d.Write(0, 30); d.Write(0, 0);
        bool rasterOk = true;
        string rasterDetail = "";
        for (int v = 30; v < 34; v++)
        {
            int Read16() { int lo = d.Read(0, 0), hi = d.Read(0, 0); return (short)(lo | hi << 8); }
            int ra = Read16(), rb = Read16(), rc = Read16(), rd = Read16();
            var gt = Cmd2(d, v);
            double gx = 100 + (ra * 50 + rb * (v - 0)) / 256.0, gy = 0 + (rc * 50 + rd * (v - 0)) / 256.0;
            var g50 = Cmd2(d, v, 50);
            if (Math.Abs(gx - g50[0]) > 1.5 || Math.Abs(gy - g50[1]) > 1.5) { rasterOk = false; rasterDetail = $"raster {v}: matrix gives ({gx:F1},{gy:F1}), target ({g50[0]},{g50[1]})"; }
            _ = gt;
        }
        Check("raster matrices agree with target", rasterOk, rasterDetail);
        // a word written in place of A, B or C is taken as read; 8000h in place of D ends the command (manual 5.4.2). Super
        // Mario Kart writes 8000h four times after a full line, so that one of them is D.
        d.Write(0, 0x00); d.Write(0, 0x80);
        Check("raster: 8000h in place of A does not end it", (d.Read(SnesDsp1.StatusRegister, 0) & 0x04) == 0, $"{d.Read(SnesDsp1.StatusRegister, 0):X2}");
        for (int i = 0; i < 3; i++) { d.Write(0, 0x00); d.Write(0, 0x80); }
        Check("raster ended by 8000h in place of D", d.Read(0, 0) == 0x80 && (d.Read(SnesDsp1.StatusRegister, 0) & 0x04) != 0, "");
        Eq("a command right after the raster", Cmd(0x00, 1, 0x4000, 0x4000), 0x2000);

        Console.WriteLine($"sneschips: {total} checks, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>Target (h, v) on a second chip with the same view (the first is in the middle of a Raster command).</summary>
    static int[] Cmd2(SnesDsp1 _, int v, int h = 0)
    {
        var e = new SnesDsp1();
        void W(int x) { e.Write(0, (byte)x); e.Write(0, (byte)(x >> 8)); }
        e.Write(0, 0x02); foreach (int x in new[] { 0, 0, 100, 0, 256, 0x4000, 0x2000 }) W(x);
        for (int i = 0; i < 8; i++) e.Read(0, 0);
        e.Write(0, 0x0E); W(h); W(v);
        int R() { int lo = e.Read(0, 0), hi = e.Read(0, 0); return (short)(lo | hi << 8); }
        return [R(), R()];
    }

    static int Trace(string[] a)
    {
        int frame = int.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture), count = 200, span = 1;
        (int Buttons, int From) hold = (0, int.MaxValue);
        string? png = null;
        (int Frame, int Buttons)[]? script = null;
        int pngEvery = 0;
        for (int i = 4; i < a.Length; i++)
        {
            if (a[i] == "--count") count = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--png") png = a[++i];
            else if (a[i] == "--hold") hold = (Convert.ToInt32(a[++i], 16), int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture));
            else if (a[i] == "--span") span = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--script") script = ParseScript(a[++i]);
            else if (a[i] == "--pngs") pngEvery = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
        }
        bool idle = a.Contains("--idle");
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(SnesTest.LoadRomFile(a[2]));
        var dsp = s.Coprocessor as SnesDsp1;
        int f = 0;
        void Frame()
        {
            f++;
            int ph = f % 120;
            int pad = idle ? 0 : f > 180 && ph < 6 ? 0x0008 : f > 180 && ph is >= 60 and < 66 ? 0x0100 : 0;
            if (script != null)
            {
                pad = 0;
                foreach (var (from, buttons) in script) if (f >= from) pad = buttons;
            }
            s.SetButtons(0, (ushort)(f >= hold.From ? hold.Buttons : pad));
            s.RunFrame();
            if (pngEvery > 0 && png != null && f % pngEvery == 0)
                PaletteTest.WritePng(s.FrameBuffer, s.FrameWidth, s.FrameHeight, png.Replace(".png", $"_{f:D5}.png", StringComparison.Ordinal));
        }
        while (f < frame) Frame();
        int left = count;
        int rawLeft = a.Contains("--raw") ? count * 20 : 0;
        if (dsp != null && rawLeft > 0)
            dsp.PortLog = (reg, v, w) => { if (rawLeft-- > 0) Console.Write($"{(w ? 'W' : 'R')}{(reg < SnesDsp1.StatusRegister ? "" : "s")}{v:X2} "); };
        if (dsp != null) dsp.Log = (c, p, r) =>
        {
            if (left-- <= 0) return;
            Console.WriteLine($"f{f} {c:X2}  in {string.Join(' ', p.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)))}  out {string.Join(' ', r.Select(v => v.ToString(System.Globalization.CultureInfo.InvariantCulture)))}");
        };
        var lines = new SortedDictionary<int, string>();
        if (a.Contains("--m7"))
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            var ppuType = s.Ppu.GetType();
            var vField = typeof(Snes).GetField("_v", flags)!;
            string[] names = ["M7A", "M7B", "M7C", "M7D", "M7X", "M7Y", "M7Hofs", "M7Vofs"];
            var fields = names.Select(n => ppuType.GetField(n, flags)!).ToArray();
            s.StepHook = () =>
            {
                int line = (int)vField.GetValue(s)!;
                if (!lines.ContainsKey(line))
                    lines[line] = string.Join(' ', fields.Select((fi, k) => $"{names[k]}={Convert.ToInt32(fi.GetValue(s.Ppu), System.Globalization.CultureInfo.InvariantCulture)}"));
            };
        }
        for (int i = 0; i < span; i++) Frame();
        s.StepHook = null;
        if (dsp != null) { dsp.Log = null; dsp.PortLog = null; }
        foreach (var kv in lines) Console.WriteLine($"line {kv.Key}: {kv.Value}");
        if (png != null) PaletteTest.WritePng(s.FrameBuffer, s.FrameWidth, s.FrameHeight, png);
        return 0;
    }

    /// <summary>"frame:buttons,frame:buttons,..." (buttons in hex, held from that frame until the next entry).</summary>
    static (int Frame, int Buttons)[] ParseScript(string text) =>
        [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(e =>
        {
            var parts = e.Split(':');
            return (int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), Convert.ToInt32(parts[1], 16));
        })];

    // ---------------------------------------------------------------- library sweep

    static int Sweep(string[] a)
    {
        string dir = a[2], outDir = a[3];
        int seconds = 60, jobs = 1;
        for (int i = 4; i < a.Length; i++)
        {
            if (a[i] == "--seconds") seconds = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--jobs") jobs = Math.Min(Limits.MaxThreads, int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture));
        }
        Directory.CreateDirectory(outDir);
        var games = new List<(string Path, string Chip)>();
        foreach (var f in Directory.GetFiles(dir, "*.zip").Order(StringComparer.OrdinalIgnoreCase))
        {
            byte[] rom;
            try { rom = SnesTest.LoadRomFile(f); }
            catch (InvalidDataException) { continue; }
            if ((rom.Length & 0x3FF) == 0x200) rom = rom[0x200..];
            string? chip = ChipByte(rom);
            if (chip != null) games.Add((f, chip));
        }
        var results = new string[games.Count];
        Limits.ForEach(Enumerable.Range(0, games.Count), jobs, i =>
        {
            var (path, chip) = games[i];
            string name = Path.GetFileNameWithoutExtension(path);
            var s = new Snes();
            s.Apu.DiscardOutput = true;
            try { s.Load(SnesTest.LoadRomFile(path)); }
            catch (SnesUnsupportedChipException e) { results[i] = $"refused\t{chip}\t{name}\t{e.Message}"; return; }
            catch (InvalidDataException e) { results[i] = $"not loaded\t{chip}\t{name}\t{e.Message}"; return; }
            for (int f = 1; f <= seconds * 60; f++)
            {
                int ph = f % 120;
                s.SetButtons(0, (ushort)(f > 180 && ph < 6 ? 0x0008 : f > 180 && ph is >= 60 and < 66 ? 0x0100 : 0));
                s.RunFrame();
            }
            string png = Path.Combine(outDir, string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".png");
            PaletteTest.WritePng(s.FrameBuffer, s.FrameWidth, s.FrameHeight, png);
            results[i] = $"runs\t{chip}\t{name}\t{png}";
        });
        foreach (var r in results) Console.WriteLine(r);
        Console.WriteLine($"sneschips sweep: {results.Count(r => r.StartsWith("runs", StringComparison.Ordinal))} run, {results.Count(r => r.StartsWith("refused", StringComparison.Ordinal))} refused of {results.Length}");
        return 0;
    }

    /// <summary>The enhancement chip a ROM's header asks for (the chipset byte), or null for none.</summary>
    static string? ChipByte(byte[] rom)
    {
        foreach (int h in new[] { 0x7FC0, 0xFFC0, 0x40FFC0 })
        {
            if (h + 0x40 > rom.Length) continue;
            int sum = rom[h + 0x1E] | rom[h + 0x1F] << 8, comp = rom[h + 0x1C] | rom[h + 0x1D] << 8;
            if ((sum ^ comp) != 0xFFFF) continue;
            var c = SnesCartridge.DetectChip(rom, h);
            return c == SnesChip.None ? null : c.ToString();
        }
        return null;
    }
}
