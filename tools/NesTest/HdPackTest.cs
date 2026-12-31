using System.Diagnostics;
using System.IO.Compression;
using NesCore;
using NesCore.Display;
using NesCore.HdPacks;
using NesCore.Systems;

/// <summary>
/// HD pack tests.
///   hdpacktest [--testroms dir] [--fixture dir]    run everything (needs testroms/spritecans-2011, 240pee, other/Streemerz_bundle)
///   hdpacktest gen &lt;spritecans.nes&gt; [dir]         (re)generate the synthetic fixture pack (default tools/NesTest/fixtures/HdPacks/spritecans)
///   hdpacktest probe &lt;rom&gt; &lt;frames&gt;              list the most drawn background / sprite tiles of a frame
/// The fixture is a small scale-2 pack for spritecans (CHR ROM, 8x16 background-priority sprites) whose PNGs encode their
/// own pixel coordinates, so every output pixel can be predicted exactly:
/// (tiles of the copyright line "(c)2000-2011 DAMIAN YERRICK"):
///   '0': [near0] (next tile is '0', tileNearby) / plain; 'D': default tile (palette never matches); 'E': brightness 0.5;
///   'Y': memoryCheckConstant on $07F0 (negated twin); 'R': frameRange odd/even; 'K': [odd&amp;ramIs5];
///   '1': &lt;fallback&gt; to '0'; &lt;addition&gt; of '0' 8 pixels above every 'Y'; can top tile $88: [hmirror] / plain, with
///   transparent columns; a background (tileAtPosition condition, legacy "Y" priority = behind the sprites, offset 4,6);
///   disableSpriteLimit; &lt;bgm&gt;/&lt;sfx&gt; WAV tracks; &lt;patch&gt; (IPS by ROM SHA-1).
/// </summary>
static class HdPackTest
{
    const ushort RamAddr = 0x07F0;
    static int _fail, _checks;

    static void Check(bool ok, string what)
    {
        _checks++;
        if (!ok) { _fail++; Console.WriteLine("  FAIL: " + what); }
    }

    static Nes Boot(string rom)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, rom));
        return nes;
    }

    // ------------------------------------------------------------------ fixture images (pixel values are formulas)
    static uint TilesPx(int x, int y) => 0xFF000000u | (uint)x << 16 | (uint)(y * 8 + 8) << 8 | 0x80;
    static uint SpritesPx(int x, int y) => (x % 4 == 3 ? 0u : 0xFF000000u) | (uint)(0x20 + x * 4) << 16 | (uint)(0x10 + y * 8) << 8 | 0xC0;
    static uint BgPx(int x, int y) => 0xFF000000u | (uint)(x & 0xFF) << 16 | (uint)(y & 0xFF) << 8 | (uint)(0x30 + (x >> 8) * 0x40 + (y >> 8) * 0x80);
    const int BgW = 300, BgH = 260, BgLeft = 4, BgTop = 6;

    static uint[] Image(int w, int h, Func<int, int, uint> f)
    {
        var px = new uint[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) px[y * w + x] = f(x, y);
        return px;
    }

    static byte[] Wav(int rate, double hz, double seconds)
    {
        int n = (int)(rate * seconds);
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(n * 2);
        for (int i = 0; i < n; i++) w.Write((short)(Math.Sin(2 * Math.PI * hz * i / rate) * 12000));
        w.Flush();
        return ms.ToArray();
    }

    public static string DefaultFixture => Path.Combine("tools", "NesTest", "fixtures", "HdPacks", "spritecans");

    /// <summary>Writes the fixture pack for spritecans into <paramref name="dir"/>.</summary>
    public static int Gen(string rom, string dir)
    {
        Directory.CreateDirectory(dir);
        void Png(string name, int w, int h, Func<int, int, uint> f)
        {
            using var fs = File.Create(Path.Combine(dir, name));
            PngWriter.WriteRgba(fs, Image(w, h, f), w, h);
        }
        Png("tiles.png", 160, 16, TilesPx);
        Png("sprites.png", 32, 16, SpritesPx);
        Png("bg.png", BgW, BgH, BgPx);
        File.WriteAllBytes(Path.Combine(dir, "bgm.wav"), Wav(22050, 441, 0.5));
        File.WriteAllBytes(Path.Combine(dir, "sfx.wav"), Wav(11025, 882.0, 0.1));
        // IPS: one byte at file offset $10 (first PRG byte) set to $EA
        File.WriteAllBytes(Path.Combine(dir, "test.ips"), [.. "PATCH"u8, 0, 0, 0x10, 0, 1, 0xEA, .. "EOF"u8]);

        var nes = Boot(rom);
        string sha = HdPackLocator.PrgChrSha1(nes.Cart!);
        // tileAtPosition target: the first drawn tile of the copyright line (bottom half) at frame 600
        var cap = new HdFrameInfo();
        nes.Ppu.HdCapture = cap;
        for (int f = 0; f < 600; f++) nes.RunFrame();
        int cx = -1, cy = -1; HdTileKey ck = default; uint cp = 0;
        for (int y = 120; y < 240 && cx < 0; y++)
            for (int x = 0; x < 256; x++)
            {
                int t = cap.BgTile[y * 256 + x];
                if (t >= 0 && cap.Tiles[t].Key != HdTileKey.Index(0)) { cx = cap.Tiles[t].X; cy = cap.Tiles[t].Y; ck = cap.Tiles[t].Key; cp = cap.Tiles[t].Palette; break; }
            }
        var txt = $"""
            <ver>106
            <scale>2
            <supportedRom>{sha}
            <patch>test.ips,{sha}
            <options>disableSpriteLimit
            <img>tiles.png
            <img>sprites.png
            <condition>near0,tileNearby,8,0,30,0F001030
            <condition>ramIs5,memoryCheckConstant,{RamAddr:X},==,5
            <condition>odd,frameRange,2,1
            <condition>copyAt,tileAtPosition,{cx},{cy},{ck},{cp:X8}
            [near0]<tile>0,30,0F001030,16,0,1,N
            <tile>0,30,0F001030,0,0,1,N
            <tile>0,44,01020304,32,0,1,Y
            <tile>0,45,0F001030,48,0,0.5,N
            [ramIs5]<tile>0,59,0F001030,64,0,1,N
            [!ramIs5]<tile>0,59,0F001030,80,0,1,N
            [odd]<tile>0,52,0F001030,96,0,1,N
            <tile>0,52,0F001030,112,0,1,N
            [odd&ramIs5]<tile>0,4B,0F001030,128,0,1,N
            [hmirror]<tile>1,88,FF121A30,16,0,1,N
            <tile>1,88,FF121A30,0,0,1,N
            <fallback>31,30
            <addition>59,0F001030,30,0F001030,0,-8
            [copyAt]<background>bg.png,1.0,0,0,Y,{BgLeft},{BgTop}
            <bgm>0,0,bgm.wav
            <sfx>0,1,sfx.wav

            """.Replace("\r", "");
        File.WriteAllText(Path.Combine(dir, "hires.txt"), txt);
        Console.WriteLine($"fixture written to {dir} (copyright tile {ck} at {cx},{cy})");
        return 0;
    }

    /// <summary>hdpacktest probe &lt;rom&gt; &lt;frames&gt;: lists the most used background / sprite tiles of the last frame.</summary>
    public static int Probe(string[] args)
    {
        var nes = Boot(args[2]);
        int frames = int.Parse(args[3]);
        var cap = new HdFrameInfo();
        nes.Ppu.HdCapture = cap;
        for (int f = 0; f < frames; f++) nes.RunFrame();
        var bg = new Dictionary<(HdTileKey, uint), int>();
        var spr = new Dictionary<(HdTileKey, uint, byte), (int n, int x, int y)>();
        for (int px = 0; px < 256 * 240; px++)
        {
            int t = cap.BgTile[px];
            if (t >= 0) { var k = (cap.Tiles[t].Key, cap.Tiles[t].Palette); bg[k] = bg.GetValueOrDefault(k) + 1; }
            for (int i = 0; i < cap.SprCount[px]; i++)
            {
                ref var s = ref cap.Tiles[cap.SprTile[px * 4 + i]];
                var k = (s.Key, s.Palette, s.Attr);
                var v = spr.GetValueOrDefault(k);
                spr[k] = (v.n + 1, s.X, s.Y);
            }
        }
        Console.WriteLine($"frame {cap.Frame} tiles {cap.TileCount} scroll {cap.ScrollX},{cap.ScrollY}");
        for (int y = 0; y < 240; y += 8)
        {
            var row = new System.Text.StringBuilder();
            for (int x = 0; x < 256; x += 8) { int t = cap.BgTile[(y + 4) * 256 + x + 4]; row.Append(t < 0 ? "-- " : $"{cap.Tiles[t].Key,2} "); }
            if (row.ToString().Replace("0 ", "").Trim().Length > 0) Console.WriteLine($"y{y,3}: {row}");
        }
        foreach (var kv in bg.OrderByDescending(k => k.Value).Take(15)) Console.WriteLine($"bg {kv.Key.Item1} {kv.Key.Item2:X8} px {kv.Value}");
        foreach (var kv in spr.OrderByDescending(k => k.Value.n).Take(15)) Console.WriteLine($"spr {kv.Key.Item1} {kv.Key.Item2:X8} attr {kv.Key.Item3:X2} px {kv.Value.n} at {kv.Value.x},{kv.Value.y}");
        return 0;
    }

    public static int Run(string[] args)
    {
        if (args.Length > 1 && args[1] == "probe") return Probe(args);
        if (args.Length > 2 && args[1] == "gen") return Gen(args[2], args.Length > 3 ? args[3] : DefaultFixture);
        string roms = "testroms", fixture = DefaultFixture;
        for (int i = 1; i < args.Length - 1; i++)
        {
            if (args[i] == "--testroms") roms = args[++i];
            else if (args[i] == "--fixture") fixture = args[++i];
        }
        string cans = Path.Combine(roms, "spritecans-2011", "spritecans.nes");
        if (!File.Exists(cans)) { Console.WriteLine("missing " + cans + " (use --testroms <dir>)"); return 2; }
        if (!File.Exists(Path.Combine(fixture, "hires.txt"))) { Console.WriteLine("missing fixture " + fixture + " (hdpacktest gen <spritecans.nes>)"); return 2; }

        var sw = Stopwatch.StartNew();
        Console.WriteLine("[source info] reconstruct the PPU picture from the per-pixel records");
        SourceInfo(cans, 700, chrRom: true);
        foreach (var (rom, frames) in new[] { ("240pee/240pee.nes", 400), ("other/Streemerz_bundle.nes", 600), ("other/SimpleParallaxDemo.nes", 400),
                     ("scrolltest/scroll.nes", 300), ("mmc3_test_2/rom_singles/4-scanline_timing.nes", 200), ("other/SPRITE.NES", 200) })
        {
            var p = Path.Combine(roms, rom);
            if (File.Exists(p)) SourceInfo(p, frames, chrRom: false);
            else Console.WriteLine("  (skipped, not found: " + rom + ")");
        }
        Console.WriteLine("[parser] versions, conditions, options");
        Parser();
        Console.WriteLine("[fixture] tile replacement, conditions, default/fallback/addition, brightness, background, flips");
        Fixture(cans, fixture);
        Console.WriteLine("[chr ram] tile-data keyed rules (240pee)");
        var pee = Path.Combine(roms, "240pee", "240pee.nes");
        if (File.Exists(pee)) ChrRam(pee); else Console.WriteLine("  (skipped)");
        Console.WriteLine("[loading] zip, locator, supportedRom, patch");
        Loading(cans, fixture);
        Console.WriteLine("[audio] register interface, mixing");
        Audio(cans, fixture);
        Console.WriteLine("[state] save states / run-ahead unaffected by recording");
        StateUnaffected(cans, fixture);
        Console.WriteLine("[md / pce] a recorded pack loaded (from a zip) and a recording leave save states and pictures unchanged");
        TileStates(roms);
        Console.WriteLine("[timing]");
        Timing(cans, fixture);
        Console.WriteLine($"hdpacktest: {_checks - _fail}/{_checks} checks passed ({sw.Elapsed.TotalSeconds:0.0} s)");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ per-pixel source info

    /// <summary>
    /// Rebuilds every pixel from the records alone (background tile pixel + palette, sprites in priority order with their
    /// pixel values and priority bit, backdrop) and compares with the PPU's frame buffer; also checks CHR ROM tile
    /// indices against the cartridge's CHR data.
    /// </summary>
    static void SourceInfo(string rom, int frames, bool chrRom)
    {
        var nes = Boot(rom);
        var cap = new HdFrameInfo();
        nes.Ppu.HdCapture = cap;
        int bad = 0, checkedPx = 0, frm = 0, badIdx = 0, sprPx = 0;
        var colors = nes.Ppu.ColorTable512;
        for (int f = 0; f < frames; f++)
        {
            nes.RunFrame();
            if (f % 50 != 49) continue;
            frm++;
            var fb = nes.Ppu.FrameBuffer;
            for (int y = 0; y < 240; y++)
            {
                int emph = cap.LineEmph[y], grey = cap.LineGrey[y];
                for (int x = 0; x < 256; x++)
                {
                    int px = y * 256 + x, bt = cap.BgTile[px], n = cap.SprCount[px];
                    if (bt < 0 && n == 0 && (nes.Ppu.Mask & 0x18) == 0) continue; // forced blank: nothing recorded
                    int raw = cap.LineBackdrop[y];
                    int bgv = 0;
                    if (bt >= 0)
                    {
                        ref var t = ref cap.Tiles[bt];
                        bgv = t.PixelAt(cap.BgOfs[px] & 7, cap.BgOfs[px] >> 3);
                        if (bgv != 0) raw = (int)(t.Palette >> (8 * (3 - bgv))) & 0x3F;
                    }
                    for (int i = 0; i < n; i++)
                    {
                        ref var s = ref cap.Tiles[cap.SprTile[px * 4 + i]];
                        byte o = cap.SprOfs[px * 4 + i];
                        int v = s.PixelAt(o & 7, o >> 3);
                        if (v == 0) continue;
                        sprPx++;
                        if (bgv == 0 || (s.Attr & 0x20) == 0) raw = (int)(s.Palette >> (8 * (3 - v))) & 0x3F;
                        break;
                    }
                    checkedPx++;
                    if (colors[emph | (raw & grey)] != fb[px])
                    {
                        if (bad < 3) Console.WriteLine($"    {Path.GetFileName(rom)} frame {cap.Frame} pixel {x},{y}: rebuilt {colors[emph | (raw & grey)]:X8} ppu {fb[px]:X8}");
                        bad++;
                    }
                }
            }
            if (!nes.Cart!.ChrIsRam)
                for (int i = 0; i < cap.TileCount; i++)
                {
                    ref var t = ref cap.Tiles[i];
                    if (t.Key.IsData) continue;
                    int o = (int)t.Key.Lo * 16;
                    ulong lo = 0, hi = 0;
                    for (int k = 0; k < 8; k++) { lo = lo << 8 | nes.Cart.Chr[o + k]; hi = hi << 8 | nes.Cart.Chr[o + 8 + k]; }
                    if (lo != t.Lo || hi != t.Hi) badIdx++;
                }
        }
        Console.WriteLine($"  {Path.GetFileName(rom)}: {frm} frames, {checkedPx} pixels ({sprPx} sprite), {bad} mismatches, {badIdx} bad CHR indices, CHR {(nes.Cart!.ChrIsRam ? "RAM" : "ROM")}");
        // a few pixels can differ where more than 4 sprites overlap with the first 4 transparent there (records keep 4)
        Check(bad <= checkedPx / 20000, $"{Path.GetFileName(rom)}: rebuilt picture differs at {bad} pixels");
        Check(badIdx == 0, $"{Path.GetFileName(rom)}: CHR ROM tile index does not match the drawn data ({badIdx})");
        if (chrRom) Check(sprPx > 1000, "spritecans: sprites recorded");
    }

    // ------------------------------------------------------------------ parser

    static void Parser()
    {
        (uint[], int, int)? Img(string _) => (new uint[16 * 16], 16, 16);
        var p = HdPack.Parse("""
            <ver>102
            <img>a.png
            <condition>m,memoryCheck,10,>,11,0F
            <condition>c,memoryCheckConstant,FF,<=,20
            <condition>n,tileNearby,-8,0,10,0F001030
            <tile>0,10,0F001030,0,0,1.5,N
            <tile>0,0E0E079C1E3EA7076101586121010000,0F100017,8,8,1,Y
            [m&!c&hmirror]<tile>0,11,FF16360F,0,0,1,N
            <bogus>1
            [missing]<tile>0,12,0F001030,0,0
            """, Img);
        Check(p.Version == 102, "ver");
        Check(p.TilesByKey.ContainsKey(HdTileKey.Index(10)), "ver 102: tile index decimal");
        Check(p.Tiles[0].Brightness == 1f, "ver < 105: brightness clamped to 1");
        Check(p.Tiles[1].Key.IsData && p.Tiles[1].Key.Lo == 0x0E0E079C1E3EA707 && p.Tiles[1].Default, "CHR RAM tile data + default");
        Check(p.Conditions["m"].Addr1 == 0x10 && p.Conditions["m"].Mask == 0x0F && p.Conditions["m"].Op == 2, "memoryCheck hex + mask");
        Check(p.Conditions["n"].Tile == HdTileKey.Index(10) && p.Conditions["n"].X == -8, "ver < 104: condition tile decimal, negative offset");
        Check(p.Tiles[2].Conds.Length == 3 && !p.Tiles[2].Conds[0].Negate && p.Tiles[2].Conds[1].Negate && p.Tiles[2].Conds[2].Cond.Type == HdCondType.HMirror, "combined [a&!b&hmirror]");
        Check(p.Warnings.Count == 2, "unknown tag / condition reported (" + string.Join("; ", p.Warnings) + ")");
        var q = HdPack.Parse("<ver>105\n<scale>4\n<img>a.png\n<tile>0,10,0F001030,0,0,1.5,N\n<condition>n,spriteNearby,0,8,10,FF001030\n<options>disableOriginalTiles,disableContours\n<background>b.png,0.5,0.25,1,30,10,20\n<overscan>8,0,8,0", Img);
        Check(q.Scale == 4 && q.Tiles[0].Key == HdTileKey.Index(16) && q.Tiles[0].Brightness == 1.5f, "ver 105: hex index, brightness > 1");
        Check(q.Conditions["n"].Tile == HdTileKey.Index(16), "ver 105: condition tile hex");
        Check((q.Options & HdPackOptions.DisableOriginalTiles) != 0 && (q.Options & HdPackOptions.DisableContours) != 0, "options");
        var b = q.Backgrounds[0];
        Check(b.Brightness == 0.5f && b.HScroll == 0.25f && b.VScroll == 1f && b.Priority == 30 && b.Left == 10 && b.Top == 20, "background fields + priority level");
        Check(q.Overscan == (8, 0, 8, 0), "overscan");
    }

    // ------------------------------------------------------------------ fixture

    static void Fixture(string rom, string fixture)
    {
        var nes = Boot(rom);
        var pack = HdPack.Load(fixture);
        Check(pack.Warnings.Count == 0, "fixture parses cleanly: " + string.Join("; ", pack.Warnings));
        using var session = new HdPackSession(nes, pack);
        Check(nes.Ppu.RemoveSpriteLimit, "disableSpriteLimit applied");
        var outBuf = new uint[session.OutW * session.OutH];
        for (int f = 0; f < 599; f++) nes.RunFrame();
        foreach (byte ramValue in new byte[] { 5, 6 })
        {
            nes.Ram[RamAddr] = ramValue;
            nes.RunFrame();
            Check(session.Capture.Watched.Length == 1 && session.Capture.Watched[0] == ramValue, $"memory snapshot ${RamAddr:X4} = {ramValue}");
            session.Render(outBuf);
            VerifyFixtureFrame(session, nes, outBuf, ramValue, $"frame {session.Capture.Frame} ram {ramValue}");
        }
        // flipped sprites: flip every can-top instance horizontally and re-render (hmirror rule + mirrored sampling)
        var cap = session.Capture;
        int flipped = 0;
        for (int i = 0; i < cap.TileCount; i++)
            if (cap.Tiles[i].Sprite && cap.Tiles[i].Key == HdTileKey.Index(0x88))
            {
                cap.Tiles[i].Attr |= 0x40; flipped++;
            }
        // the recorded column is in CHR space: mirror it for the flipped instances
        for (int px = 0; px < 256 * 240; px++)
            for (int k = 0; k < cap.SprCount[px]; k++)
                if (cap.Tiles[cap.SprTile[px * 4 + k]].Key == HdTileKey.Index(0x88)) cap.SprOfs[px * 4 + k] ^= 7;
        session.Render(outBuf);
        Check(flipped > 0, "can sprites present");
        VerifyFixtureFrame(session, nes, outBuf, 6, "h-flipped sprites");
        // threads must not change the result
        var one = new uint[outBuf.Length];
        session.Renderer.Threads = 1;
        session.Render(one);
        Check(one.AsSpan().SequenceEqual(outBuf), "single-threaded composition identical");
        session.Renderer.Threads = 2;
    }

    /// <summary>Independent prediction of every output pixel of the fixture scene.</summary>
    static void VerifyFixtureFrame(HdPackSession s, Nes nes, uint[] outBuf, byte ram, string label)
    {
        var cap = s.Capture;
        const int S = 2, W = 512;
        bool odd = cap.Frame % 2 >= 1;
        var colors = nes.Ppu.ColorTable512;
        int bad = 0, n0 = 0;
        var hits = new Dictionary<string, int>();
        void Hit(string k) => hits[k] = hits.GetValueOrDefault(k) + 1;
        // addition areas (drawn last, on top): 8x8 '0' tiles 8 pixels above each 'Y'
        var addArea = new bool[256 * 240];
        var addOrigin = new Dictionary<int, (int X, int Y)>();
        for (int i = 0; i < cap.TileCount; i++)
        {
            ref var t = ref cap.Tiles[i];
            if (t.Sprite || t.Key != HdTileKey.Index(0x59) || t.Palette != 0x0F001030) continue;
            for (int yy = 0; yy < 8; yy++) for (int xx = 0; xx < 8; xx++)
            {
                int ax = t.X + xx, ay = t.Y - 8 + yy;
                if ((uint)ax < 256 && (uint)ay < 240) { addArea[ay * 256 + ax] = true; addOrigin[ay * 256 + ax] = (t.X, t.Y - 8); }
            }
        }
        bool bgActive = cap.BgTile.Length > 0; // copyAt is checked below
        {
            var c = s.Pack.Conditions["copyAt"];
            int ti = cap.BgTile[c.Y * 256 + c.X];
            bgActive = ti >= 0 && cap.Tiles[ti].Key == c.Tile && cap.Tiles[ti].Palette == c.Palette;
            Check(bgActive, label + ": background condition (tileAtPosition) true");
        }
        for (int y = 0; y < 240; y++)
            for (int x = 0; x < 256; x++)
            {
                int px = y * 256 + x;
                int emph = cap.LineEmph[y], grey = cap.LineGrey[y];
                uint backdrop = colors[emph | (cap.LineBackdrop[y] & grey)];
                for (int sy = 0; sy < S; sy++)
                    for (int sx = 0; sx < S; sx++)
                    {
                        uint exp;
                        if (addArea[px])
                        {
                            var (ox, oy) = addOrigin[px];
                            int col = x - ox, row = y - oy;
                            exp = TilesPx(col * S + sx, row * S + sy); // the plain '0' image (nothing at +8 is '0')
                            Hit("addition");
                        }
                        else exp = Predict(cap, px, x, y, sx, sy, ram, odd, bgActive, colors, emph, grey, backdrop, Hit);
                        uint got = outBuf[(y * S + sy) * W + x * S + sx];
                        n0++;
                        if (got != exp)
                        {
                            if (bad < 5) Console.WriteLine($"    {label}: pixel {x},{y} sub {sx},{sy}: got {got:X8} expected {exp:X8}");
                            bad++;
                        }
                    }
            }
        Console.WriteLine($"  {label}: {n0} output pixels, {bad} wrong; " + string.Join(", ", hits.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}")));
        Check(bad == 0, label + ": composed picture");
        foreach (var k in new[] { "0+0", "0", "D default", "E dim", "1 fallback", "addition", "spr can", "background" }) Check(hits.ContainsKey(k), $"{label}: case '{k}' exercised");
        Check(hits.ContainsKey(ram == 5 ? "Y ram5" : "Y !ram5"), label + ": memory condition branch");
        Check(hits.ContainsKey(odd ? "R odd" : "R even"), label + ": frameRange branch");
        Check(hits.ContainsKey(odd && ram == 5 ? "K odd&ram5" : "K original"), label + ": combined condition");
    }

    static uint Predict(HdFrameInfo cap, int px, int x, int y, int sx, int sy, byte ram, bool odd, bool bgActive, uint[] colors, int emph, int grey, uint backdrop, Action<string> hit)
    {
        const int S = 2;
        int bt = cap.BgTile[px];
        if (bt >= 0)
        {
            ref var t = ref cap.Tiles[bt];
            int col = cap.BgOfs[px] & 7, row = cap.BgOfs[px] >> 3;
            int rx = -1; float bright = 1; string k = "";
            if (t.Palette == 0x0F001030)
            {
                int key = t.Key.IsData ? -1 : (int)t.Key.Lo;
                bool next0 = false;
                if (t.X + 8 < 256) { int nt = cap.BgTile[t.Y * 256 + t.X + 8]; next0 = nt >= 0 && cap.Tiles[nt].Key == HdTileKey.Index(0x30) && cap.Tiles[nt].Palette == 0x0F001030; }
                switch (key)
                {
                    case 0x30: rx = next0 ? 16 : 0; k = next0 ? "0+0" : "0"; break;
                    case 0x31: rx = next0 ? 16 : 0; k = "1 fallback"; break;
                    case 0x44: rx = 32; k = "D default"; break;
                    case 0x45: rx = 48; bright = 0.5f; k = "E dim"; break;
                    case 0x59: rx = ram == 5 ? 64 : 80; k = ram == 5 ? "Y ram5" : "Y !ram5"; break;
                    case 0x52: rx = odd ? 96 : 112; k = odd ? "R odd" : "R even"; break;
                    case 0x4B: if (odd && ram == 5) { rx = 128; k = "K odd&ram5"; } else k = "K original"; break;
                }
            }
            else if (t.Key == HdTileKey.Index(0x44)) { rx = 32; k = "D default"; }
            if (k.Length > 0) hit(k);
            if (rx >= 0)
            {
                uint p = TilesPx(rx + col * S + sx, row * S + sy);
                if (bright != 1)
                {
                    uint r = Math.Min(255u, ((p >> 16) & 0xFF) * 128 >> 8), g = Math.Min(255u, ((p >> 8) & 0xFF) * 128 >> 8), b = Math.Min(255u, (p & 0xFF) * 128 >> 8);
                    p = 0xFF000000u | r << 16 | g << 8 | b;
                }
                return p;
            }
            int v = t.PixelAt(col, row);
            if (v != 0) return colors[emph | ((int)(t.Palette >> (8 * (3 - v))) & 0x3F & grey)] | 0xFF000000u;
        }
        // background tile transparent here: sprites (all background-priority here) over the background image / backdrop
        int n = cap.SprCount[px];
        for (int i = 0; i < n; i++)
        {
            ref var s = ref cap.Tiles[cap.SprTile[px * 4 + i]];
            byte o = cap.SprOfs[px * 4 + i];
            int col = o & 7, row = o >> 3;
            bool hf = (s.Attr & 0x40) != 0, vf = (s.Attr & 0x80) != 0;
            if (s.Key == HdTileKey.Index(0x88) && s.Palette == 0xFF121A30)
            {
                int rx = hf ? 16 : 0;
                int ix = rx + col * S + (hf ? S - 1 - sx : sx), iy = row * S + (vf ? S - 1 - sy : sy);
                uint p = SpritesPx(ix, iy);
                hit("spr can");
                if ((p >> 24) == 0xFF) return p;
                continue; // transparent HD pixel: whatever is below
            }
            int v = s.PixelAt(col, row);
            if (v != 0) return colors[emph | ((int)(s.Palette >> (8 * (3 - v))) & 0x3F & grey)] | 0xFF000000u;
        }
        if (bgActive)
        {
            int ix = BgLeft + x * S + sx, iy = BgTop + y * S + sy;
            if (ix < BgW && iy < BgH) { hit("background"); return BgPx(ix, iy); }
        }
        return backdrop | 0xFF000000u;
    }

    // ------------------------------------------------------------------ CHR RAM

    static void ChrRam(string rom)
    {
        var nes = Boot(rom);
        var cap = new HdFrameInfo();
        nes.Ppu.HdCapture = cap;
        for (int f = 0; f < 240; f++) nes.RunFrame();
        // most drawn non-blank background tile
        var count = new Dictionary<(HdTileKey, uint), int>();
        for (int px = 0; px < 256 * 240; px++)
        {
            int t = cap.BgTile[px];
            if (t < 0 || (cap.Tiles[t].Lo | cap.Tiles[t].Hi) == 0) continue;
            var k = (cap.Tiles[t].Key, cap.Tiles[t].Palette);
            count[k] = count.GetValueOrDefault(k) + 1;
        }
        var (key, pal) = count.OrderByDescending(k => k.Value).First().Key;
        Check(key.IsData, "CHR RAM tiles keyed by data");
        var pack = HdPack.Parse($"<ver>106\n<scale>3\n<img>t.png\n<tile>0,{key},{pal:X8},0,0,1,N\n", _ => (Image(24, 24, (x, y) => 0xFF000000u | (uint)(x * 10) << 16 | (uint)(y * 10)), 24, 24));
        Check(pack.Tiles.Count == 1 && pack.Tiles[0].Key == key, "32-hex tile data parsed");
        var r = new HdRenderer(pack) { Threads = 2 };
        var outBuf = new uint[r.OutW * r.OutH];
        r.Render(cap, nes.Ppu.ColorTable512, nes.Ppu.FrameBuffer, outBuf);
        int hitPx = 0, bad = 0;
        for (int px = 0; px < 256 * 240; px++)
        {
            int t = cap.BgTile[px];
            if (t < 0 || cap.Tiles[t].Key != key || cap.Tiles[t].Palette != pal || cap.SprCount[px] != 0) continue;
            hitPx++;
            int col = cap.BgOfs[px] & 7, row = cap.BgOfs[px] >> 3, x = px % 256, y = px / 256;
            for (int sy = 0; sy < 3; sy++) for (int sx = 0; sx < 3; sx++)
                    if (outBuf[(y * 3 + sy) * r.OutW + x * 3 + sx] != (0xFF000000u | (uint)((col * 3 + sx) * 10) << 16 | (uint)((row * 3 + sy) * 10))) bad++;
        }
        Console.WriteLine($"  240pee: tile {key} palette {pal:X8} replaced at {hitPx} pixels, {bad} wrong sub-pixels");
        Check(hitPx > 0 && bad == 0, "CHR RAM replacement");
    }

    // ------------------------------------------------------------------ loading

    static void Loading(string rom, string fixture)
    {
        string baseDir = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(fixture)))!;
        Check(HdPackLocator.Find([baseDir], "spritecans") is { } found && Path.GetFullPath(found) == Path.GetFullPath(fixture), "locator finds HdPacks/spritecans");
        Check(HdPackLocator.Find([baseDir], "nosuchgame") == null, "locator: no pack");
        var tmp = Path.Combine(Path.GetTempPath(), "nes-hdpacktest-" + Environment.ProcessId);
        Directory.CreateDirectory(tmp);
        try
        {
            // zip with the pack inside a subfolder (as packs are usually distributed)
            var zipPath = Path.Combine(tmp, "spritecans.zip");
            using (var z = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                foreach (var f in Directory.GetFiles(fixture)) z.CreateEntryFromFile(f, "Sprite Cans HD/" + Path.GetFileName(f));
            using var a = HdPack.Load(fixture);
            using var b = HdPack.Load(zipPath);
            Check(a.Tiles.Count == b.Tiles.Count && a.Images.Count == b.Images.Count && b.Images.All(i => !i.Missing)
                  && a.Images[0].Px.AsSpan().SequenceEqual(b.Images[0].Px), "zip pack identical to folder pack");
            Directory.CreateDirectory(Path.Combine(tmp, "HdPacks"));
            File.Copy(zipPath, Path.Combine(tmp, "HdPacks", "spritecans.zip"));
            Check(HdPackLocator.Find([tmp], "spritecans")?.EndsWith(".zip") == true, "locator finds HdPacks/spritecans.zip");

            var nes = Boot(rom);
            string sha = HdPackLocator.PrgChrSha1(nes.Cart!);
            Check(!a.RejectsRom(sha), "supportedRom matches");
            Check(a.RejectsRom("0000000000000000000000000000000000000000"), "supportedRom rejects other ROM");
            var patch = b.FindPatch(sha);
            Check(patch != null && patch.Value.Name == "test.ips", "patch found by SHA-1 (from zip)");
            if (patch != null)
            {
                var romBytes = File.ReadAllBytes(rom);
                var patched = RomPatcher.Apply(romBytes, patch.Value.Data);
                Check(patched[0x10] == 0xEA && patched.Length == romBytes.Length, "patch applies");
            }
            Check(a.FindPatch("deadbeef") == null, "no patch for other ROM");
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    // ------------------------------------------------------------------ audio

    static void Audio(string rom, string fixture)
    {
        var nes = Boot(rom);
        using var s = new HdPackSession(nes, HdPack.Load(fixture));
        var au = s.Audio!;
        Check(au != null && nes.HdAudio == au && nes.Apu.HdMix == au, "audio device attached");
        Check(au!.Read(0x4102) == 'N' && au.Read(0x4103) == 'E' && au.Read(0x4104) == 'A' && au.Read(0x4101) == HdAudio.Revision, "signature / revision");
        // through the CPU bus
        nes.CpuWrite(0x4104, 0);
        nes.CpuWrite(0x4100, 1);   // loop
        nes.CpuWrite(0x4105, 0);   // play BGM 0
        Check(nes.CpuRead(0x4100) == 1, "status: BGM playing");
        var buf = new float[44100];
        au.MixInto(buf, buf.Length, 44100);
        // 441 Hz: zero crossings over 1 s (it loops, so the whole second has sound)
        int zc = 0;
        for (int i = 1; i < buf.Length; i++) if ((buf[i - 1] < 0) != (buf[i] < 0)) zc++;
        double rms = Math.Sqrt(buf.Sum(v => v * v) / buf.Length);
        Console.WriteLine($"  bgm: {zc / 2} Hz, rms {rms:0.000}");
        Check(Math.Abs(zc / 2 - 441) <= 3 && rms > 0.05, "BGM pitch and level (looping)");
        nes.CpuWrite(0x4102, 0); // BGM volume 0
        Array.Clear(buf);
        au.MixInto(buf, 1000, 44100);
        Check(buf.Take(1000).All(v => v == 0), "BGM volume 0 silences");
        nes.CpuWrite(0x4101, 2); // stop BGM
        Check((nes.CpuRead(0x4100) & 1) == 0, "BGM stopped");
        nes.CpuWrite(0x4106, 1); // SFX 1 (0.1 s)
        Check((au.Read(0x4100) & 2) != 0, "SFX playing");
        Array.Clear(buf);
        au.MixInto(buf, 44100 / 5, 44100);
        Check((au.Read(0x4100) & 2) == 0 && buf.Take(1000).Any(v => v != 0), "SFX plays once and ends");
        nes.CpuWrite(0x4105, 9); // no such track
        Check((au.Read(0x4100) & 4) != 0, "error flag for an unknown track");
        // APU path: the replacement audio is added to ReadSamples
        nes.CpuWrite(0x4102, 255);
        nes.CpuWrite(0x4105, 0);
        for (int f = 0; f < 10; f++) nes.RunFrame();
        int n = nes.Apu.ReadSamples(buf);
        Check(n > 0 && buf.Take(n).Any(v => Math.Abs(v) > 0.05), "mixed into the APU output");
        s.Dispose();
        Check(nes.HdAudio == null && nes.Apu.HdMix == null && nes.Ppu.HdCapture == null, "detach restores the console");
    }

    // ------------------------------------------------------------------ state

    static void StateUnaffected(string rom, string fixture)
    {
        var a = Boot(rom);
        var b = Boot(rom);
        using var s = new HdPackSession(b, HdPack.Load(fixture));
        b.Ppu.RemoveSpriteLimit = false; // compare emulation only
        for (int f = 0; f < 300; f++) { a.RunFrame(); b.RunFrame(); }
        var sa = a.SaveState(); var sb = b.SaveState();
        Check(sa.AsSpan().SequenceEqual(sb), "save state identical with recording on");
        Check(a.Ppu.FrameBuffer.AsSpan().SequenceEqual(b.Ppu.FrameBuffer), "PPU picture identical with recording on");
        // run-ahead: the recording is of the presented (speculative) frame, like the frame buffer
        b.RunFrameAhead(2);
        a.RunFrameAhead(2);
        Check(a.Ppu.FrameBuffer.AsSpan().SequenceEqual(b.Ppu.FrameBuffer) && s.Capture.Valid && s.Capture.Frame == b.Ppu.FrameCount + 1, "run-ahead: records the speculative frame");
    }

    // ------------------------------------------------------------------ Mega Drive and PC Engine: picture only

    /// <summary>
    /// The Mega Drive's and PC Engine's packs change the picture only: per scene (the hdtiletest pictures, shadow / highlight and
    /// double-resolution interlace, both SuperGrafx priorities; the 240p suite and, when the ROM sets are there, Sonic and Bonk)
    /// a pack is recorded, zipped and loaded, then the game runs with that pack composing every frame and a recording on beside a
    /// console with none: the save states and the console's pictures are the same byte for byte.
    /// </summary>
    static void TileStates(string roms)
    {
        string tmp = Path.Combine(Path.GetTempPath(), "beamracer-hdpacktest-tiles-" + Environment.ProcessId);
        var scenes = new List<(string Name, int Frames, Func<IConsoleCore> Make)>
        {
            ("Mega Drive shadow / highlight scene", 30, () => HdTileTest.MdScene(shadow: true)),
            ("Mega Drive double-resolution interlace scene", 30, () => HdTileTest.MdScene(shadow: true, interlace: true)),
            ("PC Engine scene", 30, () => HdTileTest.PceScene(false)),
            ("SuperGrafx scene, VDC 1's sprites behind VDC 2", 30, () => HdTileTest.PceScene(true, 0xBB)),
        };
        foreach (var (name, path, system, frames) in new[]
                 {
                     ("Mega Drive 240p suite", Path.Combine(roms, "md", "240p", "240pSuite-1.21.bin"), ConsoleSystem.MegaDrive, 300),
                     ("Mega Drive Sonic", Path.Combine(HdTileTest.RomSets, "Sega - Mega Drive - Genesis", "Sonic The Hedgehog (Japan, Europe, Korea) (En).zip"), ConsoleSystem.MegaDrive, 900),
                     ("PC Engine Bonk", Path.Combine(HdTileTest.RomSets, "NEC - PC Engine - TurboGrafx-16", "Bonk's Adventure (USA).zip"), ConsoleSystem.PcEngine, 900),
                 })
        {
            if (!File.Exists(path)) { Console.WriteLine($"  (skipped, not found: {path})"); continue; }
            var data = File.ReadAllBytes(path);
            scenes.Add((name, frames, () => HdTileTest.LoadRom(data, Path.GetFileName(path), system)));
        }
        try
        {
            foreach (var (name, frames, make) in scenes)
            {
                string dir = Path.Combine(tmp, string.Concat(name.Where(char.IsLetterOrDigit)));
                var rec = make();
                using (var session = new HdTileSession((IHdTileCore)rec, null))
                {
                    session.StartRecording(2);
                    HdTileTest.Run(rec, frames, session);
                    session.StopRecording()!.Save(dir);
                }
                string zip = dir + ".zip";
                ZipFile.CreateFromDirectory(dir, zip);
                var plain = make();
                HdTileTest.Run(plain, frames, null);
                var core = make();
                int composed = 0;
                using (var session = new HdTileSession((IHdTileCore)core, HdPack.Load(zip)))
                {
                    session.StartRecording(2);
                    var output = new uint[512 * 2 * 480 * 2];
                    for (int f = 0; f < frames; f++)
                    {
                        core.RunFrame();
                        session.AfterFrame(core.FrameBuffer, core.FrameWidth);
                        if (session.Render(core.FrameBuffer, core.FrameWidth, core.FrameHeight, output, Math.Max(256, core.FrameWidth) * 2)) composed++;
                    }
                    Check(session.HasGraphics && composed > frames / 2, $"{name}: the zipped pack composed {composed} of {frames} frames");
                }
                var sa = plain.SaveState();
                var sb = core.SaveState();
                Check(sa.AsSpan().SequenceEqual(sb), $"{name}: the save state is the same with a pack ({sa.Length} bytes, hash {Hash(sa):X16} / {Hash(sb):X16})");
                int n = plain.FrameWidth * plain.FrameHeight;
                Check(plain.FrameWidth == core.FrameWidth && plain.FrameHeight == core.FrameHeight && plain.FrameBuffer.AsSpan(0, n).SequenceEqual(core.FrameBuffer.AsSpan(0, n)),
                    $"{name}: the console's picture is the same with a pack");
                Console.WriteLine($"  {name}: {frames} frames, {composed} composed, state {Hash(sb):X16}");
            }
        }
        finally
        {
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        }
    }

    /// <summary>64-bit FNV-1a of a save state (for the report).</summary>
    static ulong Hash(byte[] d)
    {
        ulong h = 0xCBF29CE484222325;
        foreach (byte b in d) h = (h ^ b) * 0x100000001B3;
        return h;
    }

    // ------------------------------------------------------------------ timing

    static void Timing(string rom, string fixture)
    {
        const int Frames = 1200;
        double Run(bool capture)
        {
            var nes = Boot(rom);
            if (capture) nes.Ppu.HdCapture = new HdFrameInfo();
            for (int f = 0; f < 60; f++) nes.RunFrame();
            var sw = Stopwatch.StartNew();
            for (int f = 0; f < Frames; f++) nes.RunFrame();
            return sw.Elapsed.TotalMilliseconds / Frames;
        }
        double off = double.MaxValue, on = double.MaxValue;
        for (int i = 0; i < 3; i++) { off = Math.Min(off, Run(false)); on = Math.Min(on, Run(true)); }
        Console.WriteLine($"  emulation: {off:0.000} ms/frame without a pack, {on:0.000} ms/frame recording (+{(on / off - 1) * 100:0}%)");

        // composition at scale 2 (fixture) and scale 4 (every background tile + the can tiles replaced)
        var nes2 = Boot(rom);
        using var s2 = new HdPackSession(nes2, HdPack.Load(fixture));
        for (int f = 0; f < 600; f++) nes2.RunFrame();
        var text = new System.Text.StringBuilder("<ver>106\n<scale>4\n<img>t.png\n<img>s.png\n");
        for (int t = 0; t < 256; t++) text.Append($"<tile>0,{t:X},0F001030,{t % 16 * 32},{t / 16 * 32},1,N\n");
        for (int t = 0x80; t < 0xA0; t++) text.Append($"<tile>1,{t:X},FF121A30,{(t & 15) * 32},{(t >> 4 & 1) * 32},1,N\n");
        var p4 = HdPack.Parse(text.ToString(), n => n == "t.png" ? (Image(512, 512, (x, y) => 0xFF000000u | (uint)x << 8 | (uint)y), 512, 512)
                                                    : (Image(512, 64, (x, y) => (x % 3 == 0 ? 0u : 0xFF000000u) | (uint)x << 16), 512, 64));
        foreach (var (pack, label) in new[] { (s2.Pack, "scale 2 fixture"), (p4, "scale 4, all tiles") })
        {
            var r = new HdRenderer(pack);
            var o = new uint[r.OutW * r.OutH];
            foreach (int th in new[] { 1, 2 })
            {
                r.Threads = th;
                r.Render(s2.Capture, nes2.Ppu.ColorTable512, nes2.Ppu.FrameBuffer, o);
                var sw = Stopwatch.StartNew();
                int n = 0;
                while (sw.ElapsedMilliseconds < 1500 || n < 10) { r.Render(s2.Capture, nes2.Ppu.ColorTable512, nes2.Ppu.FrameBuffer, o); n++; }
                Console.WriteLine($"  compose {label} ({r.OutW}x{r.OutH}), {th} thread(s): {sw.Elapsed.TotalMilliseconds / n:0.00} ms/frame");
            }
        }
    }
}
