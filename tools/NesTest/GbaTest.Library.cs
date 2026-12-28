using System.IO.Compression;
using System.Xml;
using GbaCore;

/// <summary>
/// gbatest --part library: a smoke test over a folder of zipped GBA ROMs (read only), an even sample, each run for some
/// seconds of emulated time with Start / A pressed now and then, sorted into boots / blank (one flat colour) / black / crash
/// (an exception, or the CPU stuck at an exception vector) / static (a picture that never changed in the run: often a hang) /
/// unsupported (the core refuses the cartridge). Titles come from a No-Intro DAT when given. Screenshots of the last frame go
/// to --out; with --film N also the picture every N frames (in a folder per game, with a contact sheet). --jobs runs games in
/// parallel (capped by the NesTest limits).
/// A game whose last picture is black or one colour after it showed pictures (a fade or a load caught at the end) runs on with
/// the same buttons for up to a third of the time again: if a picture (more than one colour) comes up it boots, noted "black or
/// one colour at 30 s, a picture N frames later" (the picture saved is that one); a game still flat then stays black or blank.
/// </summary>
static partial class GbaTest
{
    static int RunLibrary(string dir, string? dat, int sample, int seconds, string? outDir, byte[]? bios, string? json, int jobs = 1, string? list = null, int film = 0)
    {
        var names = new Dictionary<uint, string>();
        if (dat != null && File.Exists(dat))
        {
            using var xr = XmlReader.Create(dat, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
            string? game = null;
            while (xr.Read())
            {
                if (xr.NodeType != XmlNodeType.Element) continue;
                if (xr.Name == "game") game = xr.GetAttribute("name");
                else if (xr.Name == "rom" && game != null && uint.TryParse(xr.GetAttribute("crc"), System.Globalization.NumberStyles.HexNumber, null, out uint crc))
                    names.TryAdd(crc, game);
            }
        }
        var zips = Directory.GetFiles(dir, "*.zip").Order(StringComparer.OrdinalIgnoreCase).ToArray();
        if (list != null)
        {
            var wanted = File.ReadAllLines(list).Select(l => l.Trim()).Where(l => l.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
            zips = [.. zips.Where(f => wanted.Contains(Path.GetFileName(f)))];
        }
        int step = Math.Max(1, zips.Length / Math.Max(1, sample));
        var picked = zips.Where((_, i) => i % step == 0).Take(sample).ToArray();
        if (outDir != null) Directory.CreateDirectory(outDir);
        var cats = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        var results = new (string Title, string Cat, string Note, LayerCheck? Layers)[picked.Length]; // --json: the documentation site's compat data
        int frames = (int)(seconds * Gba.FrameRateHz);
        var total = System.Diagnostics.Stopwatch.StartNew();
        long emulated = 0;
        Limits.ForEach(Enumerable.Range(0, picked.Length), jobs, k =>
        {
            string zip = picked[k];
            string title = Path.GetFileNameWithoutExtension(zip), cat, note = "";
            LayerCheck? layers = null;
            try
            {
                byte[]? rom = null;
                using (var za = ZipFile.OpenRead(zip))
                    foreach (var e in za.Entries)
                        if (e.FullName.EndsWith(".gba", StringComparison.OrdinalIgnoreCase) && e.Length <= GbaCartridge.MaxRomSize)
                        {
                            using var s = e.Open(); using var ms = new MemoryStream(); s.CopyTo(ms); rom = ms.ToArray(); break;
                        }
                if (rom == null) { results[k] = (title, "unsupported", "no .gba in the zip", null); return; }
                uint crc = NesCore.Cartridge.Crc32Of(rom);
                if (names.TryGetValue(crc, out var n)) title = n;
                var g = new Gba { RtcStartTime = 1700000000 };
                g.Apu.DiscardOutput = true;
                try { g.Load(rom, bios); }
                catch (Exception e) when (e is GbaUnsupportedCartException or InvalidDataException)
                {
                    results[k] = (title, "unsupported", e.Message, null);
                    return;
                }
                if (g.Cart!.Notice != null) note = $" [{g.Cart.Notice}]";
                bool vectorStuck = false;
                var distinct = new HashSet<uint>();
                layers = LayerCheck.For(g);
                if (layers != null) layers.Title = title;
                string? filmDir = film > 0 && outDir != null ? Path.Combine(outDir, Safe(title)) : null;
                if (filmDir != null) Directory.CreateDirectory(filmDir);
                for (int f = 0; f < frames; f++)
                {
                    g.Buttons = SweepButtons(f);
                    layers?.Before();
                    g.RunFrame();
                    layers?.After();
                    if (f % 30 == 0) distinct.Add(FrameHash(g.FrameBuffer));
                    if (filmDir != null && (f + 1) % film == 0) SavePng(Path.Combine(filmDir, $"{f + 1:D6}.png"), g.FrameBuffer);
                }
                Interlocked.Add(ref emulated, frames);
                static bool Black(uint[] px) => px.All(p => (p & 0xFFFFFF) < 0x101010);
                static bool Flat(uint[] px) => px.All(p => p == px[0]) || Black(px);
                // black or one colour at the end of a run that showed pictures: a fade or a load, or a game that went dark for good
                int later = 0;
                if (Flat(g.FrameBuffer) && distinct.Count >= 2)
                    for (int f = frames, end = frames + frames / 3; f < end; f++)
                    {
                        g.Buttons = SweepButtons(f);
                        g.RunFrame();
                        Interlocked.Increment(ref emulated);
                        if (!Flat(g.FrameBuffer)) { later = f + 1 - frames; break; }
                    }
                if (filmDir != null) PceTest.Sheet(filmDir, Path.Combine(outDir!, Safe(title) + "-sheet"));
                uint pc = g.Cpu.NextPc;
                // a game that crashed into an exception vector without a handler loops near 0x00-0x1C in the BIOS
                vectorStuck = pc < 0x20 && g.Cpu.Mode is Arm7.ModeUnd or Arm7.ModeAbt;
                var fb = g.FrameBuffer;
                bool flat = fb.All(p => p == fb[0]);
                bool black = Black(fb);
                cat = vectorStuck ? "crash" : black ? "black" : flat ? "blank" : distinct.Count < 2 ? "static" : "boots";
                if (cat != "boots") note += $" (pc {pc:X8}, {distinct.Count} different pictures)";
                else if (later > 0) note += $" (black or one colour at {seconds} s, a picture {later} frames later)";
                if (layers != null && layers.Flags() is { Count: > 0 } flags)
                {
                    if (cat == "boots") cat = LayerCheck.Kind(flags)!;
                    note += " " + string.Join("; ", flags);
                }
                if (outDir != null) SavePng(Path.Combine(outDir, Safe(title) + ".png"), fb);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or IndexOutOfRangeException or InvalidOperationException
                or ArgumentException or NullReferenceException or OverflowException)
            {
                cat = "crash";
                note = $" ({e.GetType().Name}: {e.Message})";
            }
            results[k] = (title, cat, note.Trim(), layers);
        });
        var rows = new List<CompatJson.Entry>();
        var modeGames = new List<LayerModes.Game>();
        foreach (var (title, cat, note, layers) in results)
        {
            Add(cats, cat, note.Length > 0 ? (cat == "unsupported" ? $"{title}: {note}" : $"{title} {note}") : title);
            rows.Add(new(title, cat, note, layers?.ToJson()));
            if (layers != null) modeGames.Add(new(title, cat, layers));
        }
        Console.WriteLine($"library: {picked.Length} of {zips.Length} games, {seconds} s each, {total.Elapsed.TotalSeconds:F0} s ({emulated / Math.Max(1, total.Elapsed.TotalSeconds):F0} frames/s)");
        if (json != null)
        {
            CompatJson.Write(json, "gba", "Game Boy Advance", $"NesTest gbatest --part library, {seconds} s per game, scripted input", "NesTest gbatest --json",
                picked.Length < zips.Length ? $"{picked.Length} of {zips.Length}" : null, rows);
            LayerModes.Write(LayerModes.DirFor(Path.GetDirectoryName(Path.GetFullPath(json))!), "gba", "Game Boy Advance", $"NesTest gbatest --part library, {seconds} s per game, scripted input", modeGames);
        }
        foreach (var (k, v) in cats)
        {
            Console.WriteLine($"  {k}: {v.Count}");
            if (k != "boots") foreach (var t in v) Console.WriteLine($"     {t}");
        }
        return 0;
    }

    /// <summary>The sweep's buttons: Start, then A, every two seconds after frame 90 (held for 6 frames).</summary>
    static ushort SweepButtons(int f) => (ushort)(f % 120 < 6 && f > 90 ? ((f / 120) % 2 == 0 ? 8 : 1) : 0);

    static void Add(SortedDictionary<string, List<string>> c, string k, string v)
    {
        if (!c.TryGetValue(k, out var l)) c[k] = l = [];
        l.Add(v);
    }

    static string Safe(string s) => string.Concat(s.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));

    /// <summary>A 24-bit PNG of a 240x160 frame.</summary>
    internal static void SavePng(string path, uint[] px, int w = 240, int h = 160)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Chunk(string type, byte[] data)
        {
            var len = new byte[4]; System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, data.Length); ms.Write(len);
            var td = new byte[4 + data.Length]; System.Text.Encoding.ASCII.GetBytes(type).CopyTo(td, 0); data.CopyTo(td, 4);
            ms.Write(td);
            var crc = new byte[4]; System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crc, NesCore.Cartridge.Crc32Of(td)); ms.Write(crc);
        }
        var ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr, w); System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), h);
        ihdr[8] = 8; ihdr[9] = 2;
        Chunk("IHDR", ihdr);
        var raw = new byte[h * (w * 3 + 1)];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                uint p = px[y * w + x]; int o = y * (w * 3 + 1) + 1 + x * 3;
                raw[o] = (byte)(p >> 16); raw[o + 1] = (byte)(p >> 8); raw[o + 2] = (byte)p;
            }
        using (var z = new MemoryStream())
        {
            using (var zs = new ZLibStream(z, CompressionLevel.Fastest, true)) zs.Write(raw);
            Chunk("IDAT", z.ToArray());
        }
        Chunk("IEND", []);
        File.WriteAllBytes(path, ms.ToArray());
    }
}
