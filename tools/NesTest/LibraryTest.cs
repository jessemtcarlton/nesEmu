using System.Diagnostics;
using System.IO.Compression;
using NesCore.Library;
using NesCore.Systems;

/// <summary>
/// "libtest [folder]": NesCore.Library.RomIndex - CSV parsing (quoting), titles / sort keys / regions, search, filters, sort,
/// favourites keyed by CRC, and the fallback folder scan (temp folder with dummy files). With the real Definitive set present
/// (default X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)\Definitive) also checks its per-category counts and a few lookups. Zipped games of
/// every system are probed from synthetic zips (stored, deflated, with a data descriptor, read as a stream that cannot seek, a zip
/// of zips). "libtest [folder] --sets &lt;root&gt;" also scans the No-Intro folders under root (default X:\Emulators\Roms, when
/// present): Game Boy, Game Boy Color and the headered NES set, checking each file's system, regions, duplicates, time and memory.
/// "libtest --whole &lt;folder&gt;" only measures a library scan of a whole folder (e.g. every No-Intro set): the first scan with
/// an empty cache, the list from the saved cache (what a second open shows at once), and the rescan that checks for changes.
/// "libtest --groups &lt;folder&gt; [words]" lists a folder's games with their versions (names only).
/// </summary>
static partial class LibraryTest
{
    static int _fail, _pass;
    static void Check(string what, bool ok, string detail = "")
    {
        if (ok) { _pass++; return; }
        _fail++; Console.WriteLine($"FAIL  {what}{(detail.Length > 0 ? ": " + detail : "")}");
    }
    static void Eq<T>(string what, T got, T exp) => Check(what, EqualityComparer<T>.Default.Equals(got, exp), $"expected {exp}, got {got}");

    public static int Run(string[] args)
    {
        int wi = Array.IndexOf(args, "--whole");
        if (wi > 0 && wi + 1 < args.Length) return Whole(args[wi + 1]);
        int gi = Array.IndexOf(args, "--groups");
        if (gi > 0 && gi + 1 < args.Length) return ListGroups(args[gi + 1], string.Join(" ", args.Skip(gi + 2))); // LibraryTest.Groups.cs
        int si = Array.IndexOf(args, "--sets");
        string sets = si > 0 && si + 1 < args.Length ? args[si + 1] : @"X:\Emulators\Roms";
        string real = args.Length > 1 && si != 1 ? args[1] : @"X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)\Definitive";
        Unit();
        Synthetic();
        FallbackScan();
        ZipProbe();
        Firmware(); // LibraryTest.Firmware.cs
        MusicListing(); // LibraryTest.Music.cs
        CloseGameUnits();
        Shelf(); // LibraryTest.Shelf.cs
        Groups(); // LibraryTest.Groups.cs
        if (File.Exists(Path.Combine(real, RomIndex.IndexFileName))) Real(real);
        else Console.WriteLine($"libtest: {real}\\index.csv not found, real-set checks skipped");
        if (Directory.Exists(sets)) RealSets(sets);
        else Console.WriteLine($"libtest: {sets} not found, ROM-set scan checks skipped");
        Console.WriteLine($"libtest: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    static void Unit()
    {
        Eq("split zelda", RomIndex.SplitTitle("Legend of Zelda, The (U) (PRG1).nes"), ("Legend of Zelda, The", "(U) (PRG1)"));
        Eq("split translation", RomIndex.SplitTitle("Akira (J) [T+Eng0.995b_DankTrans].nes"), ("Akira", "(J) [T+Eng0.995b_DankTrans]"));
        Eq("split mid tags kept", RomIndex.SplitTitle("San Guo (Orochi) (NJ099) (Ch).nes").title, "San Guo");
        Eq("split no tags", RomIndex.SplitTitle("Tetris.nes"), ("Tetris", ""));
        Eq("split all tags", RomIndex.SplitTitle("(Demo).nes").title, "(Demo)");
        Eq("sort The", RomIndex.SortKey("The Legend of Zelda"), "legend of zelda, the");
        Eq("sort The with subtitle", RomIndex.SortKey("The Addams Family - Pugsley"), "addams family, the - pugsley");
        Eq("sort A", RomIndex.SortKey("A Boy and His Blob"), "boy and his blob, a");
        Eq("sort keeps 'A Ressha'?", RomIndex.SortKey("Abadox"), "abadox");
        Eq("sort punctuation", RomIndex.SortKey("'89 Dennou"), "89 dennou");
        Eq("fold", RomIndex.Fold("Pokémon ÉLAN"), "pokemon elan");
        Eq("region JU", RomIndex.ParseRegion("JU"), RegionGroup.Japan | RegionGroup.Usa);
        Eq("region R,PD", RomIndex.ParseRegion("R,PD"), RegionGroup.Other);
        Eq("region PD,PAL", RomIndex.ParseRegion("PD,PAL"), RegionGroup.Europe);
        Eq("region empty", RomIndex.ParseRegion(""), RegionGroup.Other);
        Eq("region W", RomIndex.ParseRegion("W"), RegionGroup.World);
        Eq("region from name", RomIndex.RegionFromFileName("Super Mario Bros. (JU) (PRG0) [!].nes"), "JU");
        Eq("region from name 2", RomIndex.RegionFromFileName("Zounds by Roni (2009-02-27) (R) (PD).nes"), "R,PD");
        Eq("region from name none", RomIndex.RegionFromFileName("Tetris.nes"), "");
        // No-Intro names: region names in one parenthesis, languages and revisions are not regions
        Eq("no-intro region", RomIndex.RegionFromFileName("Tetris (World) (Rev 1).gb"), "World");
        Eq("no-intro two regions", RomIndex.RegionFromFileName("Pokemon - Gold Version (USA, Europe) (SGB Enhanced) (GB Compatible).gbc"), "USA,Europe");
        Eq("no-intro languages skipped", RomIndex.RegionFromFileName("Asterix (Europe) (En,Fr,De,Es,It).gb"), "Europe");
        Eq("no-intro country", RomIndex.RegionFromFileName("Mario (Germany).nes"), "Germany");
        Eq("no-intro groups", RomIndex.ParseRegion("USA,Europe"), RegionGroup.Usa | RegionGroup.Europe);
        Eq("no-intro japan usa", RomIndex.ParseRegion("Japan,USA"), RegionGroup.Japan | RegionGroup.Usa);
        Eq("no-intro country is europe", RomIndex.ParseRegion("Germany"), RegionGroup.Europe);
        Eq("no-intro australia is europe", RomIndex.ParseRegion("Australia"), RegionGroup.Europe);
        Eq("no-intro korea is other", RomIndex.ParseRegion("Korea"), RegionGroup.Other);
        Eq("no-intro hong kong", RomIndex.RegionFromFileName("Foo (Hong Kong).nes"), "Hong Kong");
        Eq("no-intro split", RomIndex.SplitTitle("Tetris (World) (Rev 1).zip"), ("Tetris", "(World) (Rev 1)"));
        var rows = RomIndex.ReadCsv(new StringReader("a,b,c\r\n\"x, y\",\"he said \"\"hi\"\"\",\"multi\nline\"\r\n1,,3\n"));
        Eq("csv rows", rows.Count, 3);
        Eq("csv quoted comma", rows[1][0], "x, y");
        Eq("csv doubled quote", rows[1][1], "he said \"hi\"");
        Eq("csv newline in quotes", rows[1][2], "multi\nline");
        Eq("csv empty field", rows[2][1], "");
        var ines = new byte[16 + 32]; "NES\x1A"u8.CopyTo(ines); ines[16] = 0xAB;
        var body = ines.AsSpan(16).ToArray();
        Eq("body crc skips header", RomIndex.BodyCrc(ines), NesCore.RomPatcher.Crc32(body));
    }

    static void Synthetic()
    {
        const string csv =
            "category,game,file,source,region,verified,note,mapper,crc32,crc32_no_header,size\n" +
            "Games,\"Legend of Zelda, The\",\"Legend of Zelda, The (U) (PRG1).nes\",src,U,yes,,1,11111111,AAAA0001,131088\n" +
            "Games,Zelda II,Zelda II - The Adventure of Link (U).nes,src,U,yes,,1,22222222,AAAA0002,262160\n" +
            "Games,Pokemon,Pokémon Fake (J).nes,src,J,,,4,33333333,AAAA0003,1000\n" +
            "Games,Duck,Duck Maze (HES).nes,src,HES,yes,,0,44444444,AAAA0004,1000\n" +
            "_Homebrew,Public Domain,_Homebrew/The Zelda Demo by X (PD).nes,src,PD,,,0,55555555,AAAA0005,1000\n" +
            "_Translations,Akira,_Translations/Akira (J) [T+Eng0.995b_DankTrans].nes,src,J,,,4,66666666,AAAA0006,1000\n" +
            "Games,Mega Man,Mega Man (U).nes,src,U,yes,\"best available, no clean dump\",2,77777777,AAAA0007,1000\n";
        var idx = RomIndex.Parse(new StringReader(csv), "/lib");
        Eq("syn count", idx.Entries.Count, 7);
        Eq("syn categories", string.Join("|", idx.Categories), "Games|_Translations|_Homebrew");
        var mm = idx.Entries.Single(e => e.Title == "Mega Man");
        Eq("syn quoted note", mm.Note, "best available, no clean dump");
        Eq("syn key crc", mm.Key, "crc:AAAA0007");
        Eq("syn mapper", mm.Mapper, 2);
        var q = new LibraryQuery { Text = "zelda" };
        Eq("search games", string.Join("|", idx.Query(q).Select(e => e.Title)), "Legend of Zelda, The|Zelda II - The Adventure of Link");
        q.Category = null;
        Eq("search all", idx.Query(q).Count, 3);
        Eq("search ranks games first", idx.Query(q)[2].Category, "_Homebrew");
        Eq("search AND", idx.Query(new LibraryQuery { Category = null, Text = "zelda link" }).Count, 1);
        Eq("search case/diacritics", idx.Query(new LibraryQuery { Category = null, Text = "POKEMON" }).Count, 1);
        Eq("search squashed", idx.Query(new LibraryQuery { Category = null, Text = "megaman" }).Count, 1);
        Eq("search no hit", idx.Query(new LibraryQuery { Category = null, Text = "zelda metroid" }).Count, 0);
        Eq("filter region J", idx.Query(new LibraryQuery { Category = null, Regions = RegionGroup.Japan }).Count, 2);
        Eq("filter region Other", idx.Query(new LibraryQuery { Category = null, Regions = RegionGroup.Other }).Count, 2);
        Eq("filter mapper 1", idx.Query(new LibraryQuery { Category = null, Mapper = 1 }).Count, 2);
        Eq("filter category", idx.Query(new LibraryQuery { Category = "_Homebrew" }).Single().Title, "The Zelda Demo by X");
        var allT = idx.Query(new LibraryQuery { Category = null }).Select(e => e.Title).ToList();
        Check("sort title article", allT.IndexOf("Legend of Zelda, The") < allT.IndexOf("The Zelda Demo by X") && allT.IndexOf("The Zelda Demo by X") < allT.IndexOf("Zelda II - The Adventure of Link"), string.Join("|", allT));
        var st = new LibraryState();
        var zelda = idx.Entries[0];
        st.ToggleFavourite(zelda);
        st.MarkPlayed(1000, 100, mm.Key);
        st.MarkPlayed(2000, 100, "crc:AAAA0004");
        Eq("fav only", idx.Query(new LibraryQuery { Category = null, FavouritesOnly = true }, st).Single().Title, "Legend of Zelda, The");
        var recent = idx.Query(new LibraryQuery { Category = null, PlayedOnly = true, Sort = LibrarySort.LastPlayed }, st);
        Eq("recent order", string.Join("|", recent.Select(e => e.Title)), "Duck Maze|Mega Man");
        Eq("sort region first is U", idx.Query(new LibraryQuery { Category = "Games", Sort = LibrarySort.Region }).First().Regions, RegionGroup.Usa);
        // a re-parse (e.g. the file was renamed and the index regenerated) keeps the favourite: keyed by CRC
        var renamed = RomIndex.Parse(new StringReader(csv.Replace("Legend of Zelda, The (U) (PRG1).nes", "Zelda 1 (U).nes")), "/elsewhere");
        Check("favourite survives rename", st.IsFavourite(renamed.Entries.First(e => e.Crc32NoHeader == 0xAAAA0001)));
        st.MarkPlayed(3000, 2, "a", "b");
        Eq("history cap", st.Played.Count, 2);
    }

    static void FallbackScan()
    {
        string dir = Path.Combine(Path.GetTempPath(), "nes-libtest-" + Environment.ProcessId);
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(Path.Combine(dir, "_Homebrew", "deep"));
            Directory.CreateDirectory(Path.Combine(dir, "Hacks"));
            byte[] Ines(int mapper) { var b = new byte[16 + 16384 + 8192]; "NES\x1A"u8.CopyTo(b); b[4] = 1; b[5] = 1; b[6] = (byte)(mapper << 4); b[7] = (byte)(mapper & 0xF0); b[20] = (byte)mapper; return b; }
            File.WriteAllBytes(Path.Combine(dir, "Super Mario Bros. (JU) (PRG0) [!].nes"), Ines(0));
            File.WriteAllBytes(Path.Combine(dir, "The Guardian Legend (U).nes"), Ines(2));
            File.WriteAllBytes(Path.Combine(dir, "Kirby (E).nes"), Ines(4));
            File.WriteAllBytes(Path.Combine(dir, "_Homebrew", "deep", "Demo by Someone (PD).nes"), Ines(0));
            File.WriteAllBytes(Path.Combine(dir, "Hacks", "Thing (Hack).zip"), new byte[] { (byte)'P', (byte)'K', 3, 4 });
            File.WriteAllBytes(Path.Combine(dir, "Hacks", "readme.txt"), new byte[1]);
            File.WriteAllBytes(Path.Combine(dir, "Disk Game (J).fds"), new byte[16]);
            var idx = RomIndex.Load(dir);
            Eq("scan not index", idx.FromIndex, false);
            Eq("scan count (a damaged zip is not listed)", idx.Entries.Count, 5);
            Eq("scan categories", string.Join("|", idx.Categories), "Games|_Homebrew");
            var smb = idx.Entries.Single(e => e.Title == "Super Mario Bros.");
            Eq("scan region", smb.Region, "JU");
            Eq("scan verified", smb.Verified, true);
            Eq("scan mapper", idx.Entries.Single(e => e.Title == "Kirby").Mapper, 4);
            Eq("scan mapper fds", idx.Entries.Single(e => e.Title == "Disk Game").Mapper, -1);
            Eq("scan deep category", idx.Entries.Single(e => e.Title == "Demo by Someone").Category, "_Homebrew");
            Check("scan full path", File.Exists(smb.FullPath));
            Check("scan key is path", smb.Key.StartsWith("path:"));
            Eq("scan sort article", string.Join("|", idx.Query(new LibraryQuery()).Select(e => e.Title)), "Disk Game|The Guardian Legend|Kirby|Super Mario Bros.");
            Eq("scan region filter", idx.Query(new LibraryQuery { Regions = RegionGroup.Europe }).Single().Title, "Kirby");
            Eq("scan key for file", RomIndex.KeyForFile(smb.FullPath!), RomIndex.CrcKey(NesCore.RomPatcher.Crc32(Ines(0).AsSpan(16))));
            var st = new LibraryState();
            st.MarkPlayed(5, 10, RomIndex.KeyForFile(smb.FullPath!), RomIndex.PathKey(smb.FullPath!));
            Eq("scan history via path key", st.LastPlayed(smb), 5L);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>A fake Game Boy image: the logo's first bytes at 0x0104 and the CGB flag at 0x0143 (all the probe reads).</summary>
    static byte[] FakeGb(byte cgbFlag)
    {
        var b = new byte[0x8000];
        b[0x104] = 0xCE; b[0x105] = 0xED; b[0x106] = 0x66; b[0x107] = 0x66; b[0x143] = cgbFlag;
        return b;
    }

    static byte[] FakeNes(int mapper)
    {
        var b = new byte[16 + 16384 + 8192]; "NES\x1A"u8.CopyTo(b); b[4] = 1; b[5] = 1; b[6] = (byte)(mapper << 4); b[7] = (byte)(mapper & 0xF0);
        return b;
    }

    /// <summary>A fake Game &amp; Watch dump of <paramref name="size"/> bytes: 64-byte pages ending in the filler 80h, program bytes in
    /// the used pages (an SM510's pages B-F of each field left empty).</summary>
    static byte[] FakeGw(int size)
    {
        var d = new byte[size];
        for (int p = 0; p < size / 64; p++)
        {
            if (size == GwCore.Gw.Sm510RomSize && (p & 15) >= 11) { d[p * 64 + 63] = 0x80; continue; }
            for (int i = 0; i < 63; i++) d[p * 64 + i] = (byte)(p * 7 + i * 13 + 1);
            d[p * 64 + 63] = 0x80;
        }
        return d;
    }

    /// <summary>A zip of (name, data) entries; <paramref name="descriptor"/> writes it through a stream that cannot seek, so every
    /// entry gets a data descriptor (sizes after the data, zero in the local header).</summary>
    static byte[] Zip(bool deflate, bool descriptor, params (string name, byte[] data)[] entries)
    {
        var ms = new MemoryStream();
        Stream target = descriptor ? new ForwardOnly(ms) : ms;
        using (var za = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, data) in entries)
            {
                var e = za.CreateEntry(name, deflate ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
                using var s = e.Open();
                s.Write(data);
            }
        return ms.ToArray();
    }

    /// <summary>A stream that cannot seek (Android content streams; a zip written through it uses data descriptors).</summary>
    sealed class ForwardOnly(Stream inner) : Stream
    {
        long _pos;
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) { int n = inner.Read(buffer, offset, count); _pos += n; return n; }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) { inner.Write(buffer, offset, count); _pos += count; }
    }

    static void ZipProbe()
    {
        RomProbe P(byte[] file, string name) => RomProbe.OfStream(new ForwardOnly(new MemoryStream(file)), name);
        foreach (bool deflate in new[] { false, true })
            foreach (bool desc in new[] { false, true })
            {
                string k = $"{(deflate ? "deflate" : "stored")}{(desc ? "+descriptor" : "")}";
                Eq("zip gb " + k, P(Zip(deflate, desc, ("Tetris (World) (Rev 1).gb", FakeGb(0))), "Tetris (World) (Rev 1).zip"), new RomProbe(ConsoleSystem.GameBoy, -1));
                Eq("zip gbc " + k, P(Zip(deflate, desc, ("Wario Land 3 (World) (En,Ja).gbc", FakeGb(0xC0))), "w.zip"), new RomProbe(ConsoleSystem.GameBoyColor, -1));
                Eq("zip nes mapper " + k, P(Zip(deflate, desc, ("Kirby (USA).nes", FakeNes(4))), "k.zip"), new RomProbe(ConsoleSystem.Nes, 4));
                Eq("zip of zips " + k, P(Zip(deflate, desc, ("Inner (USA).zip", Zip(true, false, ("Inner (USA).gb", FakeGb(0))))), "set.zip"), RomProbe.NotAGame);
            }
        // the header decides between Game Boy and Color whatever the extension says; a name the probe does not know is read by content
        Eq("zip .gb with CGB flag", P(Zip(true, false, ("Dual (USA).gb", FakeGb(0x80))), "d.zip").System, ConsoleSystem.GameBoyColor);
        Eq("zip .gbc DMG-only", P(Zip(true, false, ("Mono (Japan).gbc", FakeGb(0))), "m.zip").System, ConsoleSystem.GameBoy);
        Eq("zip unknown name by content", P(Zip(true, false, ("game.bin", FakeGb(0))), "g.zip").System, ConsoleSystem.GameBoy);
        Eq("zip readme first", P(Zip(true, false, ("readme.txt", new byte[300]), ("Game (Europe).gbc", FakeGb(0x80))), "r.zip").System, ConsoleSystem.GameBoyColor);
        Eq("zip patch skipped", P(Zip(true, false, ("fix.ips", "PATCH"u8.ToArray()), ("Game (USA).nes", FakeNes(2))), "p.zip"), new RomProbe(ConsoleSystem.Nes, 2));
        // never NES by default: a zip with nothing of ours in it is another system's game (or damaged) and is not listed
        Eq("zip nothing known is not a game", P(Zip(true, false, ("data.bin", new byte[400])), "x.zip"), RomProbe.NotAGame);
        Eq("zip of a Mega Drive game", P(Zip(true, false, ("Sonic (USA, Europe).md", new byte[0x400])), "s.zip").System, ConsoleSystem.MegaDrive);
        Eq("zip of a GBA game", P(Zip(true, false, ("Golden Sun (USA, Europe).gba", new byte[0x400])), "gs.zip").System, ConsoleSystem.GameBoyAdvance);
        Eq("zip empty", P(Zip(true, false), "e.zip"), RomProbe.NotAGame);
        Eq("zip truncated", P(Zip(true, false, ("Tetris (World).gb", FakeGb(0)))[..40], "t.zip").System, (ConsoleSystem?)null);
        Eq("zip garbage after signature", P([(byte)'P', (byte)'K', 3, 4, 0xFF, 0xFF], "g.zip").System, (ConsoleSystem?)null);
        Eq("zip that is not a zip", P(new byte[400], "n.zip").System, (ConsoleSystem?)null);
        Eq("loose headerless nes", P(new byte[400], "odd.nes"), new RomProbe(ConsoleSystem.Nes, -1));
        Eq("loose gb", P(FakeGb(0), "Tetris.gb").System, ConsoleSystem.GameBoy);
        Eq("loose gb with CGB flag", P(FakeGb(0x80), "Dual.gb").System, ConsoleSystem.GameBoyColor);
        Eq("loose nes mapper", P(FakeNes(66), "Smb Duck Hunt.nes"), new RomProbe(ConsoleSystem.Nes, 66));
        Eq("loose short", P(new byte[3], "x.gbc").System, ConsoleSystem.GameBoyColor);

        // Game & Watch program dumps (.bin, no header): by their size and page layout, in a zip or loose (the size from the zip's
        // header or the stream); any other .bin is not listed; in the set's folder by the folder
        var gw5a = FakeGw(GwCore.Gw.Sm5aRomSize); var gw510 = FakeGw(GwCore.Gw.Sm510RomSize);
        Check("gw layout: fake dumps", GwCore.Gw.LooksLikeProgram(gw5a) && GwCore.Gw.LooksLikeProgram(gw510)
            && !GwCore.Gw.LooksLikeProgram(new byte[1856]) && !GwCore.Gw.LooksLikeProgram(gw510.AsSpan(0, 4000)));
        var badPage = (byte[])gw510.Clone(); badPage[12 * 64 + 5] = 1; // an SM510 dump's pages B-F are empty
        var badFiller = (byte[])gw5a.Clone(); badFiller[3 * 64 + 63] ^= 0xFF;
        Check("gw layout: a filled SM510 page B or another filler refused", !GwCore.Gw.LooksLikeProgram(badPage) && !GwCore.Gw.LooksLikeProgram(badFiller));
        foreach (bool deflate in new[] { false, true })
        {
            Eq("zip gw sm-5a " + deflate, P(Zip(deflate, false, ("Chef (World).bin", gw5a)), "Chef (World).zip"), new RomProbe(ConsoleSystem.GameAndWatch, -1));
            Eq("zip gw sm510 " + deflate, P(Zip(deflate, false, ("Oil Panic (World).bin", gw510)), "Oil Panic (World).zip"), new RomProbe(ConsoleSystem.GameAndWatch, -1));
        }
        Eq("loose gw .bin (size given)", RomProbe.OfStream(new ForwardOnly(new MemoryStream(gw5a)), "Octopus.bin", gw5a.Length).System, ConsoleSystem.GameAndWatch);
        Eq("loose gw .bin (seekable)", RomProbe.OfStream(new MemoryStream(gw510), "Squish.bin").System, ConsoleSystem.GameAndWatch);
        Eq("loose other .bin is not a game", RomProbe.OfStream(new MemoryStream(new byte[4096]), "bios.bin"), RomProbe.NotAGame);
        Eq("zip of an empty 4 KB .bin is not a game", P(Zip(true, false, ("blank.bin", new byte[4096])), "b.zip"), RomProbe.NotAGame);
        Eq("in the gw folder: by the folder", RomIndex.WithFolder("Nintendo - Game & Watch/Odd (World).zip", RomProbe.NotAGame), new RomProbe(ConsoleSystem.GameAndWatch, -1));
        Eq("elsewhere: not", RomIndex.WithFolder("Games/Odd (World).zip", RomProbe.NotAGame), RomProbe.NotAGame);
        Eq("gw content detect", RomFiles.Detect(gw510, "x.bin"), ConsoleSystem.GameAndWatch);
        Eq("other .bin content detect stays NES", RomFiles.Detect(new byte[4096], "x.bin"), ConsoleSystem.Nes);
        Eq("hint game & watch", RomIndex.FolderHint("Nintendo - Game & Watch"), new RomIndex.FolderInfo(false, ConsoleSystem.GameAndWatch));
        Check(".bin is not a system by its name", RomFiles.SystemOfName("Chef (World).bin") == null && RomIndex.IsRom("Chef (World).bin"));
        // the folder scans (desktop and Android) list every extension a built-in system opens, not only the ones inside a zip
        var unlisted = Platforms.BuiltIn.SelectMany(p => p.Extensions).Where(e => !RomIndex.IsRom("Game" + e)).Distinct().ToList();
        Check("the scan lists every built-in system's extensions" + (unlisted.Count > 0 ? ": missing " + string.Join(" ", unlisted) : ""), unlisted.Count == 0);
        Check("loose N64, PlayStation, C64, Atari and FM Towns files are scanned",
            RomIndex.IsRom("Mario (USA).z64") && RomIndex.IsRom("a.V64") && RomIndex.IsRom("a.psx") && RomIndex.IsRom("a.d64") && RomIndex.IsRom("a.atr")
            && RomIndex.IsRom("a.d88") && RomIndex.IsRom("a.ccd") && RomIndex.IsRom("a.qd") && !RomIndex.IsRom("a.txt") && !RomIndex.IsRom("a.sav"));

        // the folder scan: zipped Game Boy games are Game Boy / Color, regions and titles from No-Intro names, a zip of zips left out
        string dir = Path.Combine(Path.GetTempPath(), "nes-libtest-zip-" + Environment.ProcessId);
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(Path.Combine(dir, "Nintendo - Game Boy Color"));
            File.WriteAllBytes(Path.Combine(dir, "Tetris (World) (Rev 1).zip"), Zip(true, false, ("Tetris (World) (Rev 1).gb", FakeGb(0))));
            File.WriteAllBytes(Path.Combine(dir, "Nintendo - Game Boy Color", "Pokemon - Gold Version (USA, Europe) (SGB Enhanced) (GB Compatible).zip"),
                Zip(true, false, ("Pokemon - Gold Version (USA, Europe) (SGB Enhanced) (GB Compatible).gbc", FakeGb(0x80))));
            File.WriteAllBytes(Path.Combine(dir, "Super Mario Bros. 3 (USA) (Rev 1).zip"), Zip(true, false, ("Super Mario Bros. 3 (USA) (Rev 1).nes", FakeNes(4))));
            File.WriteAllBytes(Path.Combine(dir, "Nintendo - Game Boy.zip"), Zip(true, false, ("Tetris (World).zip", Zip(true, false, ("Tetris (World).gb", FakeGb(0))))));
            var idx = RomIndex.Load(dir);
            Eq("zscan count (zip of zips left out)", idx.Entries.Count, 3);
            var t = idx.Entries.Single(e => e.Title == "Tetris");
            Eq("zscan gb system", t.System, ConsoleSystem.GameBoy);
            Eq("zscan gb tags", t.Tags, "(World) (Rev 1)");
            Eq("zscan gb region", t.Regions, RegionGroup.World);
            var g = idx.Entries.Single(e => e.Title == "Pokemon - Gold Version");
            Eq("zscan gbc system", g.System, ConsoleSystem.GameBoyColor);
            Eq("zscan gbc region", g.Region, "USA,Europe");
            Eq("zscan gbc category", g.Category, "Nintendo - Game Boy Color");
            var m = idx.Entries.Single(e => e.Title == "Super Mario Bros. 3");
            Eq("zscan nes mapper from zip", m.Mapper, 4);
            Eq("zscan nes system", m.System, ConsoleSystem.Nes);
            Eq("zscan query system", idx.Query(new LibraryQuery { Category = null, System = ConsoleSystem.GameBoyColor }).Single().Title, "Pokemon - Gold Version");
            Eq("zscan query region", idx.Query(new LibraryQuery { Category = null, Regions = RegionGroup.Usa }).Count, 2);
            // the same entry built without file access (the Android scan's path)
            var a = RomIndex.ScannedEntry("Nintendo - Game Boy Color/" + Path.GetFileName(g.File), RomProbe.OfFile(g.FullPath!));
            RomIndex.Complete(a, "content://tree");
            Eq("android entry title", a.Title, g.Title);
            Eq("android entry system", a.System, ConsoleSystem.GameBoyColor);
            Eq("android entry category", a.Category, g.Category);
            Eq("android entry without probe is NES", RomIndex.ScannedEntry("x.zip", null).System, ConsoleSystem.Nes);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        CachedScan();
    }

    /// <summary>The scan cache, progress, cancel and the folder-name hints, on a synthetic folder.</summary>
    static void CachedScan()
    {
        Eq("hint mega drive", RomIndex.FolderHint("Sega - Mega Drive - Genesis"), new RomIndex.FolderInfo(false, ConsoleSystem.MegaDrive));
        Eq("hint 32x", RomIndex.FolderHint("Sega - 32X"), new RomIndex.FolderInfo(false, ConsoleSystem.Sega32X));
        Eq("hint c64 (other name)", RomIndex.FolderHint("Commodore - Commodore 64"), new RomIndex.FolderInfo(false, ConsoleSystem.Commodore64));
        Eq("hint c64 tapes (other name)", RomIndex.FolderHint("Commodore - Commodore 64 (Tapes)"), new RomIndex.FolderInfo(false, ConsoleSystem.Commodore64));
        Eq("hint playstation (lower-case s)", RomIndex.FolderHint("Sony - Playstation"), new RomIndex.FolderInfo(false, ConsoleSystem.PlayStation));
        {
            // a raw cartridge image says nothing of its machine: the folder decides, under either C64 folder name
            string cbmDir = Path.Combine(Path.GetTempPath(), "nes-libtest-" + Guid.NewGuid().ToString("N"), "Commodore - Commodore 64");
            Directory.CreateDirectory(cbmDir);
            try
            {
                string cart = Path.Combine(cbmDir, "cart.zip"); // the set's layout: a raw .bin in a zip
                using (var zip = System.IO.Compression.ZipFile.Open(cart, System.IO.Compression.ZipArchiveMode.Create))
                using (var e = zip.CreateEntry("cart.bin").Open()) e.Write(new byte[16384]);
                Eq("c64 zipped raw cartridge in \"Commodore - Commodore 64\"", RomFiles.Detect(cart), ConsoleSystem.Commodore64);
            }
            finally { Directory.Delete(Path.GetDirectoryName(cbmDir)!, true); }
        }
        Eq("hint pc engine", RomIndex.FolderHint("NEC - PC Engine - TurboGrafx-16"), new RomIndex.FolderInfo(false, ConsoleSystem.PcEngine));
        Eq("hint supergrafx", RomIndex.FolderHint("NEC - PC Engine SuperGrafx"), new RomIndex.FolderInfo(false, ConsoleSystem.SuperGrafx));
        Eq("hint skip pc engine cd", RomIndex.FolderHint("NEC - PC Engine CD - TurboGrafx-CD").Skip, true);
        Eq("hint n64", RomIndex.FolderHint("Nintendo - Nintendo 64"), new RomIndex.FolderInfo(false, ConsoleSystem.Nintendo64));
        Eq("hint n64 big-endian", RomIndex.FolderHint("Nintendo - Nintendo 64 (BigEndian)").System, ConsoleSystem.Nintendo64);
        Eq("hint n64 byte-swapped", RomIndex.FolderHint("Nintendo - Nintendo 64 (ByteSwapped)").System, ConsoleSystem.Nintendo64);
        Eq("hint skip 64dd", RomIndex.FolderHint("Nintendo - Nintendo 64DD").Skip, true);
        Eq("hint gba", RomIndex.FolderHint("Nintendo - Game Boy Advance"), new RomIndex.FolderInfo(false, ConsoleSystem.GameBoyAdvance));
        Eq("hint snes", RomIndex.FolderHint("Nintendo - Super Nintendo Entertainment System"), new RomIndex.FolderInfo(false, ConsoleSystem.SuperNes));
        Eq("hint virtual boy", RomIndex.FolderHint("Nintendo - Virtual Boy"), new RomIndex.FolderInfo(false, ConsoleSystem.VirtualBoy));
        Eq("hint pokemon mini", RomIndex.FolderHint("Nintendo - Pokemon Mini"), new RomIndex.FolderInfo(false, ConsoleSystem.PokemonMini));
        Eq("hint skip atari", RomIndex.FolderHint("Atari - 2600").Skip, true);
        Eq("hint gb", RomIndex.FolderHint("Nintendo - Game Boy"), new RomIndex.FolderInfo(false, ConsoleSystem.GameBoy));
        Eq("hint gbc", RomIndex.FolderHint("Nintendo - Game Boy Color").System, ConsoleSystem.GameBoyColor);
        Eq("hint nes headered", RomIndex.FolderHint("Nintendo - Nintendo Entertainment System (Headered)").System, ConsoleSystem.Nes);
        Eq("hint fds", RomIndex.FolderHint("Nintendo - Family Computer Disk System (QD)").System, ConsoleSystem.Nes);
        Eq("hint game gear", RomIndex.FolderHint("Sega - Game Gear"), new RomIndex.FolderInfo(false, ConsoleSystem.GameGear));
        Eq("hint mark iii", RomIndex.FolderHint("Sega - Master System - Mark III").System, ConsoleSystem.MasterSystem);
        Eq("hint sg-1000", RomIndex.FolderHint("Sega - SG-1000").System, ConsoleSystem.Sg1000);
        Eq("hint user folder", RomIndex.FolderHint("Nintendo - Hacks"), default(RomIndex.FolderInfo));
        Eq("hint plain folder", RomIndex.FolderHint("My Games"), default(RomIndex.FolderInfo));

        string dir = Path.Combine(Path.GetTempPath(), "nes-libtest-cache-" + Environment.ProcessId);
        string cacheFile = Path.Combine(Path.GetTempPath(), "nes-libtest-cache-" + Environment.ProcessId + ".tsv");
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(Path.Combine(dir, "Nintendo - Nintendo 64DD"));
            Directory.CreateDirectory(Path.Combine(dir, "Nintendo - Game Boy"));
            for (int i = 0; i < 40; i++)
                File.WriteAllBytes(Path.Combine(dir, "Nintendo - Game Boy", $"Game {i:00} (USA).zip"), Zip(true, false, ($"Game {i:00} (USA).gb", FakeGb(0))));
            File.WriteAllBytes(Path.Combine(dir, "Nintendo - Nintendo 64DD", "Mario (World).zip"), Zip(true, false, ("Mario (World).z64", new byte[0x400])));
            File.WriteAllBytes(Path.Combine(dir, "Sonic 2 (World).zip"), Zip(true, false, ("Sonic 2 (World).md", new byte[0x400])));
            File.WriteAllBytes(Path.Combine(dir, "Kirby (USA).zip"), Zip(true, false, ("Kirby (USA).nes", FakeNes(4))));

            var reports = new List<RomIndex.ScanProgress>();
            var added = new List<RomEntry>();
            int prevInterval = RomIndex.ProgressIntervalMs;
            RomIndex.ProgressIntervalMs = 0; // report at every step
            RomIndex.ProbeDelayMs = 3; // 42 files on 2 threads: ~60 ms, past the scanner's first 10 ms progress check
            var cache = ScanCache.Load(cacheFile, dir);
            var idx = RomIndex.Scan(dir, cache, p => { added.AddRange(p.Added); reports.Add(new RomIndex.ScanProgress { Scanned = p.Scanned, Total = p.Total, Games = p.Games, Opened = p.Opened, Done = p.Done }); },
                CancellationToken.None);
            Eq("cache scan count (64DD folder skipped, the Mega Drive zip listed)", idx.Entries.Count, 42);
            Check("cache scan: the Mega Drive game by its .md name, no NES default", idx.Entries.Where(e => e.Title.StartsWith("Sonic", StringComparison.Ordinal)).Select(e => e.System).SequenceEqual([ConsoleSystem.MegaDrive]));
            Eq("cache scan opened every file once", reports[^1].Opened, 42);
            Eq("cache scan total", reports[^1].Total, 42);
            Check("cache scan progress reported before the end", reports.Count > 2 && reports.Take(reports.Count - 1).Any(r => r.Games > 0),
                string.Join(' ', reports.Select(r => $"{r.Scanned}/{r.Total}:{r.Games}{(r.Done ? "!" : "")}")));
            Eq("cache scan last report done", reports[^1].Done, true);
            Eq("cache scan batches add up", added.Count, 42);
            Eq("cache scan batches distinct", added.Distinct().Count(), 42);
            cache.Save(cacheFile);

            // a second open: the list straight from the cache, then a rescan that opens nothing
            var cache2 = ScanCache.Load(cacheFile, dir);
            Eq("cache reload items (games and non-games)", cache2.Count, 42);
            var quick = RomIndex.FromCache(dir, cache2);
            Eq("from cache count", quick.Entries.Count, 42);
            Eq("from cache mapper", quick.Entries.Single(e => e.Title == "Kirby").Mapper, 4);
            Eq("from cache system", quick.Entries.First(e => e.Title.StartsWith("Game", StringComparison.Ordinal)).System, ConsoleSystem.GameBoy);
            RomIndex.ScanProgress? last = null;
            var again = RomIndex.Scan(dir, cache2, p => last = p, CancellationToken.None);
            Eq("rescan opens nothing", last!.Opened, 0);
            Eq("rescan same list", string.Join("|", again.Entries.Select(e => e.File)), string.Join("|", idx.Entries.Select(e => e.File)));

            // a changed file is opened again, a removed one drops out, a new one is added
            File.WriteAllBytes(Path.Combine(dir, "Kirby (USA).zip"), Zip(true, false, ("Kirby (USA).nes", FakeNes(1)), ("readme.txt", new byte[10])));
            File.Delete(Path.Combine(dir, "Nintendo - Game Boy", "Game 00 (USA).zip"));
            File.WriteAllBytes(Path.Combine(dir, "Wario (USA).zip"), Zip(true, false, ("Wario (USA).gbc", FakeGb(0xC0))));
            again = RomIndex.Scan(dir, cache2, p => last = p, CancellationToken.None);
            Eq("rescan opens the changed and the new file", last!.Opened, 2);
            Eq("rescan changed mapper", again.Entries.Single(e => e.Title == "Kirby").Mapper, 1);
            Eq("rescan removed dropped", again.Entries.Any(e => e.Title == "Game 00"), false);
            Eq("rescan new added", again.Entries.Single(e => e.Title == "Wario").System, ConsoleSystem.GameBoyColor);
            Eq("rescan cache follows", cache2.Count, 42);

            // cancel: stops early with what it has, and does not drop the cache's other files
            using var cts = new CancellationTokenSource();
            var cache3 = new ScanCache(dir);
            var part = RomIndex.Scan(dir, cache3, p => { if (p.Total >= 0) cts.Cancel(); }, cts.Token, threads: 1); // cancel once the files are listed
            Check("cancelled scan stops early", part.Entries.Count < 41 && cache3.Count < 42, $"{part.Entries.Count} entries, {cache3.Count} probed");
            RomIndex.ProgressIntervalMs = prevInterval; RomIndex.ProbeDelayMs = 0;

            // a cache for another folder, or a damaged one, is empty
            Eq("cache of another folder", ScanCache.Load(cacheFile, dir + "x").Count, 0);
            File.WriteAllText(cacheFile, "garbage");
            Eq("damaged cache", ScanCache.Load(cacheFile, dir).Count, 0);
            Check("cache file names differ per folder", ScanCache.FileNameFor(@"C:\a") != ScanCache.FileNameFor(@"C:\b") && ScanCache.FileNameFor(@"C:\A\") == ScanCache.FileNameFor("c:/a"));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
            try { File.Delete(cacheFile); } catch (IOException) { }
        }
    }

    /// <summary>Times a library scan of a whole folder: cold (empty cache), the list from the saved cache, and the rescan.</summary>
    static int Whole(string folder)
    {
        string cacheFile = Path.Combine(Path.GetTempPath(), "nes-libtest-whole-" + Environment.ProcessId + ".tsv");
        try
        {
            using var proc = Process.GetCurrentProcess();
            var sw = Stopwatch.StartNew();
            int reports = 0;
            double firstGames = -1;
            var cache = new ScanCache(folder);
            var idx = RomIndex.Scan(folder, cache, p =>
            {
                reports++;
                if (firstGames < 0 && p.Games > 0) firstGames = sw.Elapsed.TotalMilliseconds;
            }, CancellationToken.None);
            double first = sw.Elapsed.TotalMilliseconds;
            Console.WriteLine($"libtest: first scan of {folder}: {idx.Entries.Count} games in {first / 1000:0.0} s ({reports} progress reports, first games after {firstGames:0} ms)");
            foreach (var g in idx.Entries.GroupBy(e => (e.System, e.Category)).OrderBy(g => g.Key.Category, StringComparer.Ordinal))
                Console.WriteLine($"libtest:   {g.Key.Category}: {g.Count()} {g.Key.System}");
            Console.WriteLine($"libtest:   duplicates: {idx.Entries.Count - idx.Entries.Select(e => e.FullPath).Distinct(StringComparer.OrdinalIgnoreCase).Count()}");
            cache.Save(cacheFile);
            long bytes = new FileInfo(cacheFile).Length;
            proc.Refresh();
            long ws0 = proc.WorkingSet64;
            sw.Restart();
            var loaded = ScanCache.Load(cacheFile, folder);
            var quick = RomIndex.FromCache(folder, loaded);
            double open = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            int opened = -1;
            var again = RomIndex.Scan(folder, loaded, p => opened = p.Opened, CancellationToken.None);
            double rescan = sw.Elapsed.TotalMilliseconds;
            proc.Refresh();
            Console.WriteLine($"libtest: second open: cache {bytes / 1024} KB ({loaded.Count} files), list of {quick.Entries.Count} games shown after {open:0} ms; " +
                              $"rescan {rescan:0} ms, {opened} files opened, {again.Entries.Count} games");
            Console.WriteLine($"libtest: memory: working set {ws0 / 1048576} MB, peak {proc.PeakWorkingSet64 / 1048576} MB, managed heap {GC.GetTotalMemory(false) / 1048576} MB");
            return quick.Entries.Count == again.Entries.Count && opened == 0 ? 0 : 1;
        }
        finally { try { File.Delete(cacheFile); } catch (IOException) { } }
    }

    /// <summary>Scans the No-Intro GB, GBC and headered NES folders: every file's system as the folder says, titles and regions
    /// parsed, no duplicate entries, and the scan's time and allocations.</summary>
    static void RealSets(string root)
    {
        // the Game & Watch set: every zip listed as a Game & Watch program, by its content and by the folder
        string gwDir = Path.Combine(root, "Nintendo - Game & Watch");
        if (Directory.Exists(gwDir))
        {
            var gidx = RomIndex.Scan(gwDir);
            var gnames = RomIndex.Scan(gwDir, readHeaders: false);
            int gfiles = Directory.EnumerateFiles(gwDir).Count(RomIndex.IsRom);
            Check("Game & Watch set: every file listed as Game & Watch", gfiles > 0 && gidx.Entries.Count == gfiles && gidx.Entries.All(e => e.System == ConsoleSystem.GameAndWatch)
                && gnames.Entries.Count == gfiles && gnames.Entries.All(e => e.System == ConsoleSystem.GameAndWatch), $"{gidx.Entries.Count} / {gnames.Entries.Count} of {gfiles}");
            var byContent = Directory.EnumerateFiles(gwDir, "*.zip").Where(f => RomFiles.Detect(File.ReadAllBytes(f), Path.GetFileName(f)) != ConsoleSystem.GameAndWatch).ToList();
            Check("Game & Watch set: every zip a Game & Watch program by its content", byContent.Count == 0, string.Join(" | ", byContent));
            Console.WriteLine($"libtest: Nintendo - Game & Watch: {gidx.Entries.Count} entries");
        }
        foreach (var (folder, sys) in new[] { ("Nintendo - Game Boy", ConsoleSystem.GameBoy), ("Nintendo - Game Boy Color", ConsoleSystem.GameBoyColor),
                                              ("Nintendo - Nintendo Entertainment System (Headered)", ConsoleSystem.Nes) })
        {
            string dir = Path.Combine(root, folder);
            if (!Directory.Exists(dir)) { Console.WriteLine($"libtest: {dir} not found, skipped"); continue; }
            long alloc0 = GC.GetTotalAllocatedBytes(true);
            var sw = Stopwatch.StartNew();
            var idx = RomIndex.Scan(dir);
            double ms = sw.Elapsed.TotalMilliseconds;
            long alloc = GC.GetTotalAllocatedBytes(true) - alloc0;
            int files = Directory.EnumerateFiles(dir).Count(f => RomIndex.IsRom(f) && RomProbe.OfFile(f).System != null); // the games in the folder itself (the No-Intro set; a zip of another system's .bin is no game); subfolders may hold other sets
            sw.Restart();
            var names = RomIndex.Scan(dir, readHeaders: false);
            double namesMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            foreach (var e in names.Entries) RomProbe.OfFile(e.FullPath!);
            Console.WriteLine($"libtest: {folder}: names only {namesMs:0} ms, probing every file {sw.Elapsed.TotalMilliseconds:0} ms (the first read of the files: slow when they are not in the disk cache)");
            var bySys = idx.Entries.GroupBy(e => e.System).ToDictionary(g => g.Key, g => g.Count());
            Console.WriteLine($"libtest: {folder}: {idx.Entries.Count} entries of {files} files in {ms:0} ms, {alloc >> 20} MB allocated; " +
                              string.Join(", ", bySys.Select(kv => $"{ConsoleSystems.Name(kv.Key)} {kv.Value}")) +
                              $"; regions USA {idx.Entries.Count(e => (e.Regions & RegionGroup.Usa) != 0)}, Europe {idx.Entries.Count(e => (e.Regions & RegionGroup.Europe) != 0)}, " +
                              $"Japan {idx.Entries.Count(e => (e.Regions & RegionGroup.Japan) != 0)}, World {idx.Entries.Count(e => (e.Regions & RegionGroup.World) != 0)}, Other {idx.Entries.Count(e => e.Regions == RegionGroup.Other)}");
            string full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar);
            bool InFolder(RomEntry e) => e.FullPath != null && string.Equals(Path.GetDirectoryName(Path.GetFullPath(e.FullPath)), full, StringComparison.OrdinalIgnoreCase);
            Eq(folder + ": every file in the folder itself listed", idx.Entries.Count(InFolder), files);
            var wrong = idx.Entries.Where(e => sys == ConsoleSystem.Nes ? e.System != ConsoleSystem.Nes : !RomFiles.IsGameBoy(e.System)).Select(e => e.FileName).ToList();
            Check(folder + ": system", wrong.Count == 0, string.Join(" | ", wrong.Take(10)));
            if (sys != ConsoleSystem.Nes)
            {
                // the GB folder may hold a few Color-capable games and the GBC folder a few DMG-only ones (header flags): list them
                var other = idx.Entries.Where(e => e.System != sys).Select(e => e.Title).ToList();
                if (other.Count > 0) Console.WriteLine($"libtest:   {other.Count} by header {(sys == ConsoleSystem.GameBoy ? "Color" : "DMG-only")}: {string.Join(" | ", other.Take(12))}{(other.Count > 12 ? " ..." : "")}");
            }
            else Check(folder + ": mapper read from the zip", idx.Entries.Count(e => e.Mapper >= 0) >= idx.Entries.Count * 99 / 100, $"{idx.Entries.Count(e => e.Mapper < 0)} without a mapper");
            Eq(folder + ": no duplicate files", idx.Entries.Select(e => e.File).Distinct(StringComparer.OrdinalIgnoreCase).Count(), idx.Entries.Count);
            Eq(folder + ": no duplicate keys", idx.Entries.Select(e => e.Key).Distinct().Count(), idx.Entries.Count);
            // the region is judged on the No-Intro style names in the folder itself (a bracketed tag): plain names and subfolders' GoodTools sets have none
            var top = idx.Entries.Where(e => InFolder(e) && e.FileName.Contains('(')).ToList();
            var noRegion = top.Where(e => e.Region.Length == 0).Select(e => e.FileName).ToList();
            Check(folder + ": region parsed", noRegion.Count <= top.Count / 100, $"{noRegion.Count} without: {string.Join(" | ", noRegion.Take(8))}");
            Check(folder + ": titles", idx.Entries.All(e => e.Title.Length > 0 && !e.Title.EndsWith(')')), "");
            GroupsReal(folder, idx, ms); // LibraryTest.Groups.cs
        }
        GroupsOtherSets(root, new HashSet<string>(["Nintendo - Game Boy", "Nintendo - Game Boy Color", "Nintendo - Nintendo Entertainment System (Headered)"], StringComparer.OrdinalIgnoreCase));
    }

    static void Real(string folder)
    {
        var sw = Stopwatch.StartNew();
        var idx = RomIndex.Load(folder);
        double first = sw.Elapsed.TotalMilliseconds;
        // warm timing (JIT done): median of 5 loads
        var times = new List<double>();
        for (int i = 0; i < 5; i++) { sw.Restart(); RomIndex.Load(folder); times.Add(sw.Elapsed.TotalMilliseconds); }
        times.Sort();
        Console.WriteLine($"libtest: {folder}: {idx.Entries.Count} entries, load {first:0.0} ms cold (incl. JIT), {times[2]:0.0} ms warm");
        Eq("real from index", idx.FromIndex, true);
        Eq("real total", idx.Entries.Count, 3156);
        var counts = idx.Entries.GroupBy(e => e.Category).ToDictionary(g => g.Key, g => g.Count());
        Console.WriteLine("libtest: categories: " + string.Join(", ", idx.Categories.Select(c => $"{c} {counts[c]}")));
        foreach (var (cat, n) in new[] { ("Games", 1719), ("_Translations", 210), ("_Homebrew", 912), ("_Asia Unlicensed", 216), ("_Arcade", 73), ("_Prototypes", 26) })
            Eq("real count " + cat, counts.GetValueOrDefault(cat), n);
        sw.Restart();
        var zelda = idx.Query(new LibraryQuery { Text = "zelda" });
        double qms = sw.Elapsed.TotalMilliseconds;
        Console.WriteLine($"libtest: \"zelda\" in Games ({qms:0.00} ms): " + string.Join(" | ", zelda.Select(e => e.FileName)));
        Check("real zelda found", zelda.Any(e => e.FileName == "Legend of Zelda, The (U) (PRG1).nes"));
        Eq("real zelda first", zelda.FirstOrDefault()?.FileName, "Legend of Zelda, The (U) (PRG1).nes");
        var zAll = idx.Query(new LibraryQuery { Category = null, Text = "zelda" });
        Console.WriteLine("libtest: \"zelda\" in All (ranked): " + string.Join(" | ", zAll.Take(4).Select(e => e.FileName)) + " ...");
        Eq("real zelda All top hit", zAll.FirstOrDefault()?.FileName, "Legend of Zelda, The (U) (PRG1).nes");
        Check("real zelda all cats > games", idx.Query(new LibraryQuery { Category = null, Text = "ZELDA" }).Count > zelda.Count);
        Check("real files exist", idx.Entries.Take(50).All(e => File.Exists(e.FullPath)));
        Check("real all crc keys", idx.Entries.All(e => e.Key.StartsWith("crc:")));
        var usa = idx.Query(new LibraryQuery { Regions = RegionGroup.Usa });
        var jp = idx.Query(new LibraryQuery { Regions = RegionGroup.Japan });
        Console.WriteLine($"libtest: Games by region: USA {usa.Count}, Japan {jp.Count}, Europe {idx.Query(new LibraryQuery { Regions = RegionGroup.Europe }).Count}, World {idx.Query(new LibraryQuery { Regions = RegionGroup.World }).Count}, Other {idx.Query(new LibraryQuery { Regions = RegionGroup.Other }).Count}");
        Check("real region U", usa.Count > 500 && usa.All(e => e.Region.Contains('U')));
        Check("real region J", jp.Count > 500);
        var m4 = idx.Query(new LibraryQuery { Category = null, Mapper = 4 });
        Check("real mapper 4", m4.Count > 500 && m4.All(e => e.Mapper == 4), m4.Count.ToString());
        Eq("real translations", idx.Query(new LibraryQuery { Category = "_Translations" }).Count, 210);
        // key of a real file matches the index CRC (so history recorded from File > Open lines up with library entries)
        var smb = idx.Entries.First(e => e.Category == "Games" && e.Mapper == 0 && e.Verified);
        Eq("real key for file", RomIndex.KeyForFile(smb.FullPath!), smb.Key);
        sw.Restart();
        for (int i = 0; i < 100; i++) idx.Query(new LibraryQuery { Category = null, Text = "super mario" });
        Console.WriteLine($"libtest: query over all {idx.Entries.Count}: {sw.Elapsed.TotalMilliseconds / 100:0.00} ms");
        var sorted = idx.Query(new LibraryQuery { Category = "Games" });
        Console.WriteLine("libtest: first Games by title: " + string.Join(" | ", sorted.Take(5).Select(e => e.Title)));
    }
}
