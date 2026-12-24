using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using NesCore;
using NesCore.Media;
using NesCore.NetplayContent;
using NesCore.Systems;
using NesEmu;

/// <summary>
/// mediatest's hostile-input part: a CHD whose header claims 2^24 hunks in a few hundred bytes (plain and compressed), a
/// compressed map of structured random kinds with a valid CRC, a compressed hunk claiming a length past its hunk, a disc of 100
/// tracks, a cue sheet mutator, a zip of many images past its byte budget, playlist lines that name files outside the list or
/// the wrong kind, a bay state with a bad image index or cut short, a damaged overlay that is kept as <c>.bad</c>, and a
/// received game that must not take a same-named file from the working folder. Every refusal is an InvalidDataException with a
/// message, and the CHD openings are measured: none may allocate more than <see cref="AllocBudget"/>.
/// </summary>
static class MediaHostileTest
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    /// <summary>Bytes one refused or fuzzed CHD opening may allocate: the reader's buffers, not a hunk count's arrays.</summary>
    const long AllocBudget = 16 << 20;
    const int FuzzFrames = 256;

    /// <summary>The refusal's message, or null when it opened; any other exception is named (it is a failure).</summary>
    static string? Refuse(Action a)
    {
        try { a(); return null; }
        catch (InvalidDataException e) { return e.Message; }
        catch (Exception e) { return "OTHER " + e.GetType().Name + ": " + e.Message; }
    }

    /// <summary>The refusal and the bytes allocated while it was made.</summary>
    static (string? Why, long Bytes) Measure(Action a)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        string? why = Refuse(a);
        return (why, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    public static int Run(string dir)
    {
        _fail = 0;
        string work = Path.Combine(dir, "hostile");
        Directory.CreateDirectory(work);
        var frames = new byte[FuzzFrames * ChdFile.CdFrameBytes];
        new Random(3).NextBytes(frames);
        string[] lines = [$"TRACK:1 TYPE:MODE1_RAW SUBTYPE:NONE FRAMES:{FuzzFrames} PREGAP:0 PGTYPE:MODE1 PGSUB:NONE POSTGAP:0"];
        var good = ChdWriter.Write(frames, lines, _ => ChdWriter.Store.CdZlib);
        var plain = ChdWriter.Write(frames, lines, _ => ChdWriter.Store.None, uncompressed: true);
        HeaderClaims(good, plain);
        ParentAndLength(good);
        MapFuzz(good);
        Tracks();
        CueMutator(work);
        ZipBudgetTest(work);
        ZipCounts();
        MsxZipEntries();
        ZipDamage();
        Playlists(work);
        PlaylistBudget(work);
        DiscPlaylists(work);
        Junctions(work);
        BayState();
        Overlays(work);
        OverlayRenameRefused(work);
        OverlayHeldWhenUnreadable(work);
        ReceivedGame(work);
        ReceivedNetplayGames(work);
        return _fail;
    }

    /// <summary>A CHD file with <paramref name="map"/> written at its end and the header pointing at it (the hunks stay where they
    /// were, so the map's offsets are the test's to choose).</summary>
    static byte[] Splice(byte[] chd, byte[] map)
    {
        var f = new byte[chd.Length + map.Length];
        chd.CopyTo(f, 0);
        map.CopyTo(f, chd.Length);
        BinaryPrimitives.WriteInt64BigEndian(f.AsSpan(40), chd.Length);
        return f;
    }

    static int HunkCountOf(byte[] chd)
    {
        using var c = ChdFile.Open(new MemoryStream(chd, false));
        return c.HunkCount;
    }

    /// <summary>A header claiming 2^24 hunks (the most the reader takes) in a file of a few hundred bytes: the plain map is refused
    /// by its size before anything is allocated, and a disc is refused by its size before its map is read.</summary>
    static void HeaderClaims(byte[] good, byte[] plain)
    {
        int hunkBytes = BinaryPrimitives.ReadInt32BigEndian(plain.AsSpan(56));
        var big = (byte[])plain.Clone();
        BinaryPrimitives.WriteInt64BigEndian(big.AsSpan(32), (1L << 24) * hunkBytes);
        var (why, bytes) = Measure(() => ChdFile.Open(new MemoryStream(big, false)).Dispose());
        Check(why != null && why.Contains("damaged", StringComparison.Ordinal) && bytes < AllocBudget,
            $"CHD: a plain map of 2^24 hunks in a {big.Length}-byte file is refused before allocation ({why}, {bytes >> 10} KB)");

        var bigGood = (byte[])good.Clone();
        int goodHunk = BinaryPrimitives.ReadInt32BigEndian(good.AsSpan(56));
        BinaryPrimitives.WriteInt64BigEndian(bigGood.AsSpan(32), (1L << 24) * goodHunk);
        var (disc, discBytes) = Measure(() => CdImage.FromChd("big.chd", new MemoryStream(bigGood, false)).Dispose());
        Check(disc != null && disc.Contains("more than the disc", StringComparison.Ordinal) && discBytes < AllocBudget,
            $"CHD: a disc of 2^24 hunks is refused by its size before its map ({disc}, {discBytes >> 10} KB)");

        // the same claim on the compressed map: the disc's size refuses it first
        var (compressed, compBytes) = Measure(() => ChdFile.Open(new MemoryStream(bigGood, false), (long)(CdImage.MaxSectors + 4 * CdImage.MaxTracks) * ChdFile.CdFrameBytes).Dispose());
        Check(compressed != null && compBytes < AllocBudget, $"CHD: a compressed map of 2^24 hunks is refused before allocation ({compressed}, {compBytes >> 10} KB)");

        // without a size cap (a caller with no disc size) the map's own bound refuses it: n hunks need at least n / 736 bytes of map
        var (noCap, noCapBytes) = Measure(() => ChdFile.Open(new MemoryStream(bigGood, false)).Dispose());
        Check(noCap != null && noCap.Contains("more hunks than its map can hold", StringComparison.Ordinal) && noCapBytes < AllocBudget,
            $"CHD: a compressed map of 2^24 hunks with no size cap is refused by its bound before allocation ({noCap}, {noCapBytes >> 10} KB)");
    }

    /// <summary>A parent hunk in the map is refused (parents are not read), and a compressed hunk whose length is more than a hunk
    /// is refused before the codec's buffer is made from it.</summary>
    static void ParentAndLength(byte[] good)
    {
        int n = HunkCountOf(good);
        int hunkBytes = BinaryPrimitives.ReadInt32BigEndian(good.AsSpan(56));
        var kind = new int[n]; var length = new int[n]; var offset = new long[n]; var crc = new ushort[n];
        for (int h = 0; h < n; h++) { kind[h] = 4; offset[h] = 64; }
        kind[0] = 6;
        var parent = Splice(good, ChdWriter.Map(kind, length, offset, crc, 64));
        string? why = Refuse(() => ChdFile.Open(new MemoryStream(parent, false)).Dispose());
        Check(why != null && why.Contains("parent", StringComparison.Ordinal), $"CHD: a map of parent hunks is refused ({why})");

        kind[0] = 0; length[0] = hunkBytes + 5000;
        var (long1, bytes) = Measure(() => ChdFile.Open(new MemoryStream(Splice(good, ChdWriter.Map(kind, length, offset, crc, 64)), false)).Dispose());
        // the refusal must be the first hunk's: a later hunk's own check would refuse the map without this one
        Check(long1 != null && long1.Contains("(hunk 0)", StringComparison.Ordinal) && bytes < AllocBudget,
            $"CHD: a compressed hunk longer than a hunk is refused before its buffer is made ({long1}, {bytes >> 10} KB)");
    }

    /// <summary>Compressed maps of random structure, with the CRC the reader checks: kinds in runs, codec hunks of random lengths,
    /// self references to earlier hunks, stored hunks, and the odd parent. Each opening refuses with an InvalidDataException or
    /// reads, never throws anything else, and stays within the allocation budget.</summary>
    static void MapFuzz(byte[] good)
    {
        int n = HunkCountOf(good);
        int hunkBytes = BinaryPrimitives.ReadInt32BigEndian(good.AsSpan(56));
        var rng = new Random(0x51DE);
        int refused = 0, opened = 0, other = 0, over = 0;
        for (int k = 0; k < 300; k++)
        {
            var kind = new int[n]; var length = new int[n]; var offset = new long[n]; var crc = new ushort[n];
            // codec hunks lie one after another in the file's data (as a writer lays them), so most maps get past the checks
            // that are about the file, and reach the decoders; a parent is rare (one in 200), so most maps are not refused for it
            long at = 64;
            for (int h = 0; h < n; h++)
            {
                int r = rng.Next(200);
                kind[h] = h > 0 && r < 70 ? kind[h - 1] : r < 140 ? rng.Next(4) : r < 170 ? 4 : r < 199 ? 5 : 6;
                crc[h] = (ushort)rng.Next();
                switch (kind[h])
                {
                    case <= 3:
                        length[h] = rng.Next(1, hunkBytes + 64);
                        offset[h] = at;
                        at += length[h];
                        break;
                    case 4:
                        length[h] = hunkBytes; // a stored hunk is a hunk long: the map's CRC counts it so
                        offset[h] = at;
                        at += hunkBytes;
                        break;
                    case 5:
                        offset[h] = h == 0 ? 0 : rng.Next(h);
                        break;
                }
                if (at + hunkBytes + 64 > good.Length) at = 64;
            }
            var file = Splice(good, ChdWriter.Map(kind, length, offset, crc, 64));
            long before = GC.GetAllocatedBytesForCurrentThread();
            try
            {
                using var c = ChdFile.Open(new MemoryStream(file, false));
                for (int h = 0; h < c.HunkCount; h++)
                {
                    try { c.Hunk(h); }
                    catch (InvalidDataException) { refused++; break; }
                }
                opened++;
            }
            catch (InvalidDataException) { refused++; }
            catch (Exception e) { other++; Console.WriteLine($"      map {k}: {e.GetType().Name}: {e.Message}"); }
            if (GC.GetAllocatedBytesForCurrentThread() - before > AllocBudget) over++;
        }
        Check(other == 0, $"CHD map fuzz: 300 structured maps (valid CRC, runs, self references, parents): only InvalidDataException ({refused} refused, {opened} opened)");
        Check(over == 0, "CHD map fuzz: every opening within the allocation budget");
    }

    /// <summary>A disc of 100 tracks cannot be named (the identity writes the count in a byte): refused with a message; 99 open.</summary>
    static void Tracks()
    {
        string Line(int i) => $"TRACK:{i} TYPE:MODE1_RAW SUBTYPE:NONE FRAMES:4 PREGAP:0 PGTYPE:MODE1 PGSUB:NONE POSTGAP:0";
        var ninetyNine = ChdWriter.Write(new byte[396 * ChdFile.CdFrameBytes], [.. Enumerable.Range(1, 99).Select(Line)], _ => ChdWriter.Store.CdZlib);
        Check(Refuse(() => CdImage.FromChd("99.chd", new MemoryStream(ninetyNine, false)).Dispose()) == null, "CHD: a disc of 99 tracks opens");
        var many = ChdWriter.Write(new byte[400 * ChdFile.CdFrameBytes], [.. Enumerable.Range(1, 100).Select(Line)], _ => ChdWriter.Store.CdZlib);
        string? why = Refuse(() => CdImage.FromChd("100.chd", new MemoryStream(many, false)).Dispose());
        Check(why != null && why.Contains("99", StringComparison.Ordinal), $"CHD: a disc of 100 tracks is refused with the limit ({why})");
    }

    /// <summary>A cue sheet with its .bin, mutated at random (characters, numbers, lines dropped, lines repeated): opening it
    /// refuses with a message or reads, nothing else, within the allocation budget.</summary>
    static void CueMutator(string work)
    {
        const string cue = "FILE \"hostile.bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n";
        string dir = Path.Combine(work, "cue");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "hostile.bin"), new byte[300 * 2352]);
        string path = Path.Combine(dir, "hostile.cue");
        var rng = new Random(0xC0E);
        int refused = 0, opened = 0, other = 0, over = 0;
        for (int k = 0; k < 200; k++)
        {
            string text;
            var lines = cue.Split('\n').ToList();
            switch (rng.Next(4))
            {
                case 0:
                {
                    var chars = cue.ToCharArray();
                    for (int j = rng.Next(1, 4); j > 0; j--) chars[rng.Next(chars.Length)] = (char)rng.Next(32, 127);
                    text = new string(chars);
                    break;
                }
                case 1:
                    lines.RemoveAt(rng.Next(lines.Count));
                    text = string.Join("\n", lines);
                    break;
                case 2:
                    lines.Insert(rng.Next(lines.Count), $"  TRACK {rng.Next(0, 120):00} {(rng.Next(2) == 0 ? "AUDIO" : "MODE1/2352")}");
                    text = string.Join("\n", lines);
                    break;
                default:
                    lines.Insert(rng.Next(lines.Count), $"    INDEX {rng.Next(0, 3):00} {rng.Next(0, 99):00}:{rng.Next(0, 99):00}:{rng.Next(0, 99):00}");
                    text = string.Join("\n", lines);
                    break;
            }
            File.WriteAllText(path, text);
            var (why, bytes) = Measure(() => CdImage.Open(path).Dispose());
            if (why == null) opened++;
            else if (why.StartsWith("OTHER", StringComparison.Ordinal)) { other++; Console.WriteLine($"      cue {k}: {why}"); }
            else refused++;
            if (bytes > AllocBudget) over++;
        }
        Check(other == 0, $"cue mutator: 200 damaged sheets give a message or a disc, nothing else ({refused} refused, {opened} opened)");
        Check(over == 0, "cue mutator: every opening within the allocation budget");
    }

    static byte[] ZipOfZeros(int entries, int bytes, string nameFormat)
    {
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            var zeros = new byte[1 << 20];
            for (int i = 1; i <= entries; i++)
            {
                using var s = z.CreateEntry(string.Format(nameFormat, i), CompressionLevel.Fastest).Open();
                for (int w = 0; w < bytes; w += zeros.Length) s.Write(zeros, 0, Math.Min(zeros.Length, bytes - w));
            }
        }
        return ms.ToArray();
    }

    /// <summary>A zip whose images together are more than the zip budget takes the images that fit and stops; a zip of many
    /// small images takes at most <see cref="ZipLimits.MaxZipImages"/>.</summary>
    static void ZipBudgetTest(string work)
    {
        _ = work;
        // fourteen images of 20 MB: twelve fit in the 256 MB budget (240 MB), the thirteenth would be 260 MB
        var big = ZipOfZeros(14, 20 << 20, "Game (Disk {0} of 14).d64");
        var set = new MediaSet();
        MediaSet.AddBytes(set, big, "game.zip", [".d64"]);
        long total = set.Images.Sum(i => (long)i.Length);
        Check(set.Count == 12 && total <= ZipLimits.MaxZipBytes, $"zip: the byte budget stops the images ({set.Count} of 14, {total >> 20} MB held)");
        Check(set.Problems.Count == 1 && set.Problems[0].Contains("Only the first 12 of the 14", StringComparison.Ordinal),
            $"zip: a set cut by the budget says how many it has ({(set.Problems.Count > 0 ? set.Problems[0] : "none")})");

        var many = ZipOfZeros(40, 1024, "Disk {0}.d64");
        var small = new MediaSet();
        MediaSet.AddBytes(small, many, "many.zip", [".d64"]);
        Check(small.Count == ZipLimits.MaxZipImages, $"zip: at most {ZipLimits.MaxZipImages} images of a zip ({small.Count} of 40)");
    }

    /// <summary>A playlist shares one byte budget and the set's count: 70 lines naming one small disk give 64 images and a problem;
    /// five lines naming a 64 MB disk give four (256 MB together) and a problem.</summary>
    static void PlaylistBudget(string work)
    {
        string dir = Path.Combine(work, "budget");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "Small.d64"), new byte[300]);
        File.WriteAllLines(Path.Combine(dir, "many.m3u"), Enumerable.Repeat("Small.d64", 70));
        var many = MediaSet.Open(Path.Combine(dir, "many.m3u"), [".d64"]);
        Check(many.Count == MediaSet.MaxImages && many.Problems.Count == 1,
            $"playlist: 70 lines naming one disk give {MediaSet.MaxImages} images and one problem ({many.Count} images, {many.Problems.Count} problem)");

        using (var f = File.Create(Path.Combine(dir, "Big.d64"))) f.SetLength(64 << 20);
        File.WriteAllLines(Path.Combine(dir, "five.m3u"), Enumerable.Repeat("Big.d64", 5));
        var big = MediaSet.Open(Path.Combine(dir, "five.m3u"), [".d64"]);
        long held = big.Images.Sum(i => (long)i.Length);
        Check(big.Count == 4 && big.Problems.Count == 1 && held <= ZipLimits.MaxZipBytes,
            $"playlist: five lines naming a 64 MB disk give 4 images and one problem ({big.Count} images, {held >> 20} MB held, {big.Problems.Count} problem)");
    }

    /// <summary>Playlist lines: only bare names and relative paths in the list's folder, of the slot's formats (or a zip), plain
    /// files. Each refused line is refused alone; a good line is taken.</summary>
    static void Playlists(string work)
    {
        string dir = Path.Combine(work, "lists");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "Disk 1.d64"), new byte[300]);
        File.WriteAllBytes(Path.Combine(work, "outside.d64"), new byte[300]);
        File.WriteAllText(Path.Combine(dir, "note.txt"), "x");
        Directory.CreateDirectory(Path.Combine(dir, "folder.d64"));
        string list = Path.Combine(dir, "list.m3u");
        string[] refused =
        [
            "/etc/passwd", "C:\\x\\Disk 1.d64", "\\\\server\\share\\Disk 1.d64", "..\\outside.d64", "../outside.d64",
            "sub/../Disk 1.d64", "note.txt", "folder.d64", "missing.d64", "Disk 1.d64\\",
        ];
        int refusedCount = 0;
        foreach (var line in refused)
        {
            File.WriteAllText(list, line + "\n");
            string? why = Refuse(() => MediaSet.Open(list, [".d64"]));
            if (why != null && !why.StartsWith("OTHER", StringComparison.Ordinal)) refusedCount++;
            else Console.WriteLine($"      playlist line {line}: {why}");
        }
        Check(refusedCount == refused.Length, $"playlist: {refused.Length} unsafe or wrong lines are refused ({refusedCount})");

        File.WriteAllText(list, "# the disks\nDisk 1.d64\n");
        int taken = 0;
        string? good = Refuse(() => taken = MediaSet.Open(list, [".d64"]).Count);
        Check(good == null && taken == 1, "playlist: a bare name in the folder is taken");

        string? kind = Refuse(() => MediaSet.Open(Path.Combine(dir, "note.txt"), [".d64"]));
        Check(kind != null && kind.Contains("not a", StringComparison.Ordinal), $"image: a file of another kind is refused when opened ({kind})");
    }

    static void BayState()
    {
        var set = new MediaSet([new MediaImage("Disk 1", "Disk 1.d64", new byte[1000])]);
        MediaBay Make()
        {
            var bay = new MediaBay([new MediaSlot("drive8", "Drive 8", MediaKind.Floppy, [".d64"]) { Writable = true }]);
            bay.Load(set);
            return bay;
        }
        var source = Make();
        source.Insert(0, 0);
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, true)) source.WriteState(w);
        byte[] state = ms.ToArray();

        var minusTwo = (byte[])state.Clone();
        minusTwo[6] = 0xFE; // the slot's image index: -2 (-1 is empty; anything below would index the set)
        var target = Make();
        string? why = Refuse(() => target.ReadState(new BinaryReader(new MemoryStream(minusTwo))));
        Check(why != null && !why.StartsWith("OTHER", StringComparison.Ordinal) && target.Mounted(0) == -1,
            $"bay state: an image index below -1 is refused and nothing changes ({why})");

        string? cut = Refuse(() => Make().ReadState(new BinaryReader(new MemoryStream(state[..^5]))));
        Check(cut != null && cut.Contains("cut short", StringComparison.Ordinal), $"bay state: a state cut short is refused as damaged ({cut})");
    }

    /// <summary>A damaged overlay is renamed to <c>.bad</c> (then <c>.2.bad</c>) before the game goes on, so the next save does not
    /// overwrite the user's earlier changes; the problem names the kept file.</summary>
    static void Overlays(string work)
    {
        string dir = Path.Combine(work, "ovl");
        Directory.CreateDirectory(dir);
        string saveBase = Path.Combine(dir, "Game");
        var img = new MediaImage("Disk", "Disk.d64", new byte[1000]);
        var set = new MediaSet([img]);
        img.Write(300, 7);
        MediaOverlay.SaveModified(saveBase, set);
        string ovl = MediaOverlay.PathFor(saveBase, img);
        Check(File.Exists(ovl), "overlay: the user's changes are saved");
        File.WriteAllBytes(ovl, File.ReadAllBytes(ovl)[..^10]);

        var again = new MediaSet([new MediaImage("Disk", "Disk.d64", new byte[1000])]);
        var problems = MediaOverlay.LoadAll(saveBase, again);
        Check(problems.Count == 1 && !File.Exists(ovl) && File.Exists(ovl + ".bad") && problems[0].Contains("Game.", StringComparison.Ordinal) && problems[0].Contains(".ovl.bad", StringComparison.Ordinal),
            $"overlay: a damaged file is kept as .bad, not overwritten ({(problems.Count > 0 ? problems[0] : "none")})");
        MediaOverlay.SaveModified(saveBase, again);
        Check(!File.Exists(ovl) && File.Exists(ovl + ".bad"), "overlay: a game with no changes left leaves the kept file alone");

        File.WriteAllBytes(ovl, [1, 2, 3]);
        var third = new MediaSet([new MediaImage("Disk", "Disk.d64", new byte[1000])]);
        MediaOverlay.LoadAll(saveBase, third);
        Check(File.Exists(ovl + ".2.bad") && File.Exists(ovl + ".bad"), "overlay: a second damaged file gets a number, the first is kept");
    }

    /// <summary>A game received over netplay has no file here: its name must not open a same-named file of the working folder
    /// (with its siblings). The Atari and MSX openers take <c>siblings: false</c> for it.</summary>
    static void ReceivedGame(string work)
    {
        string dir = Path.Combine(work, "received");
        Directory.CreateDirectory(dir);
        string saved = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = dir;
            File.WriteAllBytes("Game (Disk 1 of 2).atr", new byte[720 * 128]);
            File.WriteAllBytes("Game (Disk 2 of 2).atr", new byte[720 * 128]);
            var sent = Enumerable.Repeat((byte)0x55, 720 * 128).ToArray();
            var a = AtariCore.Atari8Content.Open(sent, "Game (Disk 1 of 2).atr", null, siblings: false);
            Check(a.Media is { Count: 1 } && a.Media[0].Data.AsSpan().SequenceEqual(sent),
                "received game: the Atari content is the sent disk, the folder's same-named disk and sibling are not read");
            var m = AtariCore.Atari8Content.Open(sent, "Game (Disk 1 of 2).atr", null);
            Check(m.Media is { Count: 2 }, "received game: a game opened from its folder still takes its siblings");
            var msx = MsxCore.MsxContent.Open(sent, "Game (Disk 1 of 2).dsk", null, siblings: false);
            Check(msx.Media == null, "received game: the MSX content has no sibling set");
        }
        finally { Environment.CurrentDirectory = saved; }
    }

    /// <summary>A CD is read in place, so a playlist's CD is not refused for its size: a CHD of 300 MB (a sparse file here, its bytes
    /// never read) is named by the list, and an .m3u of two CHDs opens as two discs.</summary>
    static void DiscPlaylists(string work)
    {
        string dir = Path.Combine(work, "discs");
        Directory.CreateDirectory(dir);
        string big = Path.Combine(dir, "Big Disc.chd");
        try
        {
            using (var fs = File.Create(big)) fs.SetLength(300L << 20);
            string? why = Refuse(() =>
            {
                string p = MediaSet.PlaylistFile(dir, "Big Disc.chd", RomFiles.CdExtensions);
                if (!string.Equals(p, Path.GetFullPath(big), StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"named {p}");
            });
            Check(why == null, $"playlist: a 300 MB CHD in a list is named, not refused for its size ({why})");
        }
        finally { File.Delete(big); }

        var frames = new byte[16 * ChdFile.CdFrameBytes];
        new Random(5).NextBytes(frames);
        string[] lines = [$"TRACK:1 TYPE:MODE1_RAW SUBTYPE:NONE FRAMES:16 PREGAP:0 PGTYPE:MODE1 PGSUB:NONE POSTGAP:0"];
        File.WriteAllBytes(Path.Combine(dir, "Disc A.chd"), ChdWriter.Write(frames, lines, _ => ChdWriter.Store.CdZlib));
        File.WriteAllBytes(Path.Combine(dir, "Disc B.chd"), ChdWriter.Write(frames, lines, _ => ChdWriter.Store.CdZlib));
        string list = Path.Combine(dir, "two.m3u");
        File.WriteAllText(list, "Disc A.chd\nDisc B.chd\n");
        int discs = -1;
        string? why2 = Refuse(() =>
        {
            var (opened, _, _) = EmulatorHost.OpenDiscSet(list);
            discs = opened.Count;
            foreach (var d in opened) d.Dispose();
        });
        Check(why2 == null && discs == 2, $"playlist: an .m3u of two CHD discs opens as two discs ({why2}, {discs})");
    }

    /// <summary>A playlist line through a directory junction is refused: the name would open a file in another folder, and only the
    /// last part of the path (the file itself) was checked before.</summary>
    static void Junctions(string work)
    {
        string root = Path.Combine(work, "junction");
        string target = Path.Combine(root, "elsewhere");
        string lists = Path.Combine(root, "lists");
        string link = Path.Combine(lists, "linked");
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(lists);
        File.WriteAllBytes(Path.Combine(target, "Disk 1.d64"), new byte[300]);
        try
        {
            using (var mk = Process.Start(new ProcessStartInfo("cmd", $"/c mklink /J \"{link}\" \"{target}\"") { UseShellExecute = false, CreateNoWindow = true }))
                mk?.WaitForExit();
            if (!Directory.Exists(link)) { Check(false, "playlist: a junction could not be made for the test (mklink /J)"); return; }
            string list = Path.Combine(lists, "list.m3u");
            File.WriteAllText(list, "linked/Disk 1.d64\n");
            string? why = Refuse(() => MediaSet.Open(list, [".d64"]));
            Check(why != null && why.Contains("link", StringComparison.Ordinal), $"playlist: a line through a directory junction is refused ({why})");
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link); // the junction only: what it points to stays
            Directory.Delete(root, true);
        }
    }

    /// <summary>A zip of two random 64 KB entries whose first entry's deflate data is broken: its first block gets the reserved type.</summary>
    static byte[] DamagedZip(string first, string second)
    {
        var data = new byte[64 << 10];
        new Random(7).NextBytes(data);
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            using (var s = z.CreateEntry(first, CompressionLevel.Optimal).Open()) s.Write(data);
            using (var s = z.CreateEntry(second, CompressionLevel.Optimal).Open()) s.Write(data);
        }
        byte[] zip = ms.ToArray();
        // the first entry's local header: 30 bytes, then its name and extra field, then its deflate data
        int at = 30 + BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(26)) + BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(28));
        zip[at] = 0x07; // BFINAL 1, BTYPE 3 (reserved)
        return zip;
    }

    /// <summary>A damaged entry is an InvalidDataException through every reader of the zip, not a full budget that drops the entry
    /// and the rest of the zip without a word (the disk, the C64 starting with no disk, the MSX's "no cartridge, tape or disk").</summary>
    static void ZipDamage()
    {
        var disks = DamagedZip("Game (Disk 1 of 2).d64", "Game (Disk 2 of 2).d64");
        string? a = Refuse(() => MediaSet.AddBytes(new MediaSet(), disks, "game.zip", [".d64"]));
        Check(a != null && !a.StartsWith("OTHER", StringComparison.Ordinal), $"zip: a damaged entry throws InvalidDataException through MediaSet.AddBytes ({a})");
        string? c = Refuse(() => CommodoreCore.CbmContent.Open(disks, "game.zip"));
        Check(c != null && !c.StartsWith("OTHER", StringComparison.Ordinal), $"zip: a damaged disk throws InvalidDataException through CbmContent.Open ({c})");
        var msx = DamagedZip("Game (Disk 1 of 2).dsk", "Game (Disk 2 of 2).dsk");
        string? m = Refuse(() => MsxCore.MsxContent.Open(msx, "game.zip"));
        // the MSX's own "holds no disk" refusal is an InvalidDataException too: the damage must be the one named, not that
        Check(m != null && !m.StartsWith("OTHER", StringComparison.Ordinal) && !m.Contains("holds no MSX", StringComparison.Ordinal),
            $"zip: a damaged disk throws its own InvalidDataException through MsxContent.Open, not the zip-holds-no-disk one ({m})");

        // the data reads fine, the CRC in the central directory does not match it
        var crc = CrcFlipZip("Game (Disk 1 of 2).d64");
        string? f = Refuse(() => MediaSet.AddBytes(new MediaSet(), crc, "game.zip", [".d64"]));
        Check(f != null && !f.StartsWith("OTHER", StringComparison.Ordinal), $"zip: an entry whose CRC does not match is refused as InvalidDataException ({f})");
    }

    /// <summary>A zip with one stored-then-deflated entry of 64 KiB whose CRC (in the central directory) is flipped.</summary>
    static byte[] CrcFlipZip(string name)
    {
        var data = new byte[64 << 10];
        new Random(7).NextBytes(data);
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
        using (var s = z.CreateEntry(name, CompressionLevel.Optimal).Open()) s.Write(data);
        byte[] zip = ms.ToArray();
        // the central directory entry: its signature, then the CRC-32 at offset 16
        int cd = zip.AsSpan().IndexOf(new byte[] { 0x50, 0x4B, 0x01, 0x02 });
        zip[cd + 16] ^= 0x01;
        return zip;
    }

    /// <summary>The MSX zip's cartridges and tapes are not disks: 17 disks sorted before a .rom do not hide the cartridge, and a
    /// tape past the zip's byte budget is left out and the problem says so.</summary>
    static void MsxZipEntries()
    {
        var disks = new MemoryStream();
        using (var z = new ZipArchive(disks, ZipArchiveMode.Create, true))
        {
            for (int i = 1; i <= 17; i++) using (var s = z.CreateEntry($"Disk {i:D2}.dsk").Open()) s.Write(new byte[1024]);
            using (var s = z.CreateEntry("Game.rom").Open()) s.Write(new byte[32 << 10]);
        }
        var found = MsxCore.MsxContent.Open(disks.ToArray(), "mixed.zip");
        // a cartridge is the zip's content: the disks it comes with are ignored, so they are not reported either
        Check(found.FileName == "Game.rom" && found.Data.Length == 32 << 10 && found.Media == null && found.Problems.Count == 0,
            $"MSX zip: 17 disks sorted before a .rom do not hide the cartridge, and are not reported ({found.FileName}, {found.Problems.Count} problems)");

        // only the zip's first cartridge is read: the others are neither read nor reported
        var tapes = new MemoryStream();
        using (var z = new ZipArchive(tapes, ZipArchiveMode.Create, true))
        {
            for (int i = 1; i <= 3; i++) using (var s = z.CreateEntry($"A{i}.rom").Open()) s.Write(new byte[1024]);
            using (var s = z.CreateEntry("Z Tape.cas").Open()) s.Write(new byte[1024]);
        }
        var tape = MsxCore.MsxContent.Open(tapes.ToArray(), "tapes.zip");
        Check(tape.FileName == "A1.rom" && tape.Problems.Count == 0,
            $"MSX zip: only the first cartridge of a zip is read ({tape.FileName}, {tape.Problems.Count} problems)");

        // a cartridge past the largest image is refused by the entry, and the message names it and its size
        var big = new MemoryStream();
        using (var z = new ZipArchive(big, ZipArchiveMode.Create, true))
        {
            var zeros = new byte[1 << 20];
            using var s = z.CreateEntry("Huge.rom", CompressionLevel.Fastest).Open();
            for (int w = 0; w < (256 << 20) + 1; w += zeros.Length) s.Write(zeros);
        }
        string refusal = "not refused";
        try { MsxCore.MsxContent.Open(big.ToArray(), "huge.zip"); }
        catch (InvalidDataException e) { refusal = e.Message; }
        Check(refusal.Contains("Huge.rom", StringComparison.Ordinal) && refusal.Contains("too large", StringComparison.Ordinal), $"MSX zip: a cartridge past the largest image is refused, and the message names it ({refusal})");
    }

    /// <summary>The counts and the byte budget of the cores' zips: an MSX zip of 40 disks gives its first 16 and says so; disks past the
    /// budget give those that fit and say so; Commodore cartridge files past the budget stop there and say so.</summary>
    static void ZipCounts()
    {
        var many = ZipOfZeros(40, 1024, "Disk {0}.dsk");
        var msx = MsxCore.MsxContent.Open(many, "many.zip");
        Check(msx.Media is { Count: ZipLimits.MaxZipImages } && msx.Problems.Count == 1,
            $"MSX zip: 40 disks give the first {ZipLimits.MaxZipImages}, and the problem says so ({msx.Media?.Count ?? 0} disks, {msx.Problems.Count} problem)");

        var big = ZipOfZeros(14, 20 << 20, "Game (Disk {0} of 14).dsk");
        var msxBig = MsxCore.MsxContent.Open(big, "big.zip");
        long held = msxBig.Media?.Images.Sum(i => (long)i.Length) ?? 0;
        Check(msxBig.Media is { Count: 12 } && held <= ZipLimits.MaxZipBytes && msxBig.Problems.Count == 1,
            $"MSX zip: the byte budget holds for disks ({msxBig.Media?.Count ?? 0} of 14, {held >> 20} MB held, {msxBig.Problems.Count} problem)");

        var carts = ZipOfZeros(7, 50 << 20, "Cart {0}.crt");
        var cbm = CommodoreCore.CbmContent.Open(carts, "carts.zip");
        Check(cbm.Others.Count == 5 && cbm.Problems.Count == 1,
            $"Commodore zip: cartridge files past the budget are not read, and the problem says so ({cbm.Others.Count} of 6 extra, {cbm.Problems.Count} problem)");
    }

    /// <summary>A damaged overlay whose kept name is taken (a folder is in the way, so the rename is refused) is reported, not thrown: the
    /// game still opens and the file stays where it is.</summary>
    static void OverlayRenameRefused(string work)
    {
        string dir = Path.Combine(work, "ovl-refused");
        Directory.CreateDirectory(dir);
        string saveBase = Path.Combine(dir, "Game");
        var img = new MediaImage("Disk", "Disk.d64", new byte[1000]);
        string ovl = MediaOverlay.PathFor(saveBase, img);
        File.WriteAllBytes(ovl, [1, 2, 3]);
        Directory.CreateDirectory(ovl + ".bad");
        List<string>? problems = null;
        string? why = Refuse(() => problems = MediaOverlay.LoadAll(saveBase, new MediaSet([img])));
        Check(why == null && problems is { Count: 1 } && problems[0].Contains("could not be used", StringComparison.Ordinal) && File.Exists(ovl),
            $"overlay: a damaged file that cannot be renamed is reported and left in place ({why ?? string.Join(" | ", problems ?? [])})");

        // a rename refused for a permission (UnauthorizedAccessException, which File.Move raises in a few cases a test cannot make
        // on its own) is reported the same way, and nothing is thrown out of the load
        var second = new MediaImage("Disk", "Disk.d64", new byte[1000]);
        string saveBase2 = Path.Combine(dir, "Other");
        string ovl2 = MediaOverlay.PathFor(saveBase2, second);
        File.WriteAllBytes(ovl2, [1, 2, 3]);
        List<string>? refused = null;
        string? why2 = Refuse(() => refused = MediaOverlay.LoadAll(saveBase2, new MediaSet([second]), (_, _) => throw new UnauthorizedAccessException("access denied (test)")));
        Check(why2 == null && refused is { Count: 1 } && refused[0].Contains("could not be used", StringComparison.Ordinal) && !refused[0].Contains("kept as", StringComparison.Ordinal) && File.Exists(ovl2),
            $"overlay: a rename refused for a permission is reported and the file stays ({why2 ?? string.Join(" | ", refused ?? [])})");
    }

    /// <summary>An overlay that cannot be read (a file locked by another program) is not damage: it is left as it is, and this session writes
    /// no overlay for that image, so the original's blocks never replace the saved changes. (The read is a test seam that throws the
    /// IOException a sharing violation gives.)</summary>
    static void OverlayHeldWhenUnreadable(string work)
    {
        string dir = Path.Combine(work, "ovl-held");
        Directory.CreateDirectory(dir);
        string saveBase = Path.Combine(dir, "Game");
        var img = new MediaImage("Disk", "Disk.d64", new byte[1000]);
        string ovl = MediaOverlay.PathFor(saveBase, img);
        byte[] saved = [1, 2, 3, 4];
        File.WriteAllBytes(ovl, saved);
        var set = new MediaSet([img]);
        var problems = MediaOverlay.LoadAll(saveBase, set, read: _ => throw new IOException("the file is locked by another program (test)"));
        Check(problems.Count == 1 && problems[0].Contains("could not be read", StringComparison.Ordinal) && img.OverlayHeld && !img.Modified,
            $"overlay: a read that fails is reported and holds the image's overlay ({(problems.Count > 0 ? problems[0] : "none")})");
        Check(File.Exists(ovl) && File.ReadAllBytes(ovl).AsSpan().SequenceEqual(saved) && !File.Exists(ovl + ".bad"),
            "overlay: a locked overlay is left as it is, not set aside as damaged");
        img.Write(300, 7);
        MediaOverlay.SaveModified(saveBase, set);
        var writes = MediaOverlay.TakeModified(saveBase, set);
        Check(writes.Count == 0 && File.ReadAllBytes(ovl).AsSpan().SequenceEqual(saved),
            $"overlay: a held image writes nothing, so the locked file is not replaced by the original ({writes.Count} writes)");

        // a read refused for a permission (UnauthorizedAccessException) is not damage either: held the same way, the file stays
        var refused = new MediaImage("Disk", "Disk.d64", new byte[1000]);
        List<string>? refusedProblems = null;
        string? why = Refuse(() => refusedProblems = MediaOverlay.LoadAll(saveBase, new MediaSet([refused]), read: _ => throw new UnauthorizedAccessException("access denied (test)")));
        Check(why == null && refusedProblems is { Count: 1 } && refusedProblems[0].Contains("could not be read", StringComparison.Ordinal) && refused.OverlayHeld
            && !File.Exists(ovl + ".bad") && File.ReadAllBytes(ovl).AsSpan().SequenceEqual(saved),
            $"overlay: a read refused for a permission is held too, not set aside ({why ?? string.Join(" | ", refusedProblems ?? [])})");
    }

    /// <summary>A game received over netplay (no file here) is loaded as the sent image alone: its set has one image holding the sent
    /// bytes, the folder's same-named files and their "(Disk 2 of 2)" siblings are not read, and the game loads. For the Atari, the
    /// Commodore and the MSX. A zip of 40 disks received says what was left out (the host's notice).</summary>
    static void ReceivedNetplayGames(string work)
    {
        string dir = Path.Combine(work, "netplay");
        Directory.CreateDirectory(dir);
        string saved = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = dir;
            // the folder's own files: zeros under the names the sent images carry (the sent bytes are 0x55)
            var folderFiles = new (string Name, int Size)[]
            {
                ("Game (Disk 1 of 2).atr", 720 * 128), ("Game (Disk 2 of 2).atr", 720 * 128),
                ("Game (Disk 1 of 2).d64", 174848), ("Game (Disk 2 of 2).d64", 174848),
                ("Game (Disk 1 of 2).dsk", 737280), ("Game (Disk 2 of 2).dsk", 737280),
            };
            foreach (var (name, size) in folderFiles) File.WriteAllBytes(name, new byte[size]);
            var host = new EmulatorHost(new HeadlessPlatform());
            var cases = new (ConsoleSystem System, string Name, int Size, Func<MediaBay?> Bay)[]
            {
                (ConsoleSystem.Atari8Bit, "Game (Disk 1 of 2).atr", 720 * 128, () => host.A8?.Media),
                (ConsoleSystem.Commodore64, "Game (Disk 1 of 2).d64", 174848, () => host.Cbm?.Media),
                (ConsoleSystem.Msx, "Game (Disk 1 of 2).dsk", 737280, () => host.Msx?.Media),
            };
            foreach (var (system, name, size, bay) in cases)
            {
                var sent = Enumerable.Repeat((byte)0x55, size).ToArray();
                var load = new NetplayGameLoad { Offer = new NetplayGameOffer { System = system, FileName = name }, Image = sent, Received = true };
                string? why = Refuse(() => host.LoadNetplayGame(load, null));
                var set = bay()?.Set;
                bool one = set is { Count: 1 } && set[0].Data.AsSpan().SequenceEqual(sent);
                Check(why == null && one && host.IsLoaded,
                    $"netplay: a received {system} disk is one image holding the sent bytes, and the game loads ({why}, {set?.Count ?? 0} images)");
            }

            var notes = new List<string>();
            host.Notice += notes.Add;
            var many = ZipOfZeros(40, 1024, "Disk {0}.atr");
            var zipLoad = new NetplayGameLoad { Offer = new NetplayGameOffer { System = ConsoleSystem.Atari8Bit, FileName = "Many.zip" }, Image = many, Received = true };
            string? zipWhy = Refuse(() => host.LoadNetplayGame(zipLoad, null));
            // the host's other notes (the game it replaced saving its state, say) are not counted
            int cutNotes = notes.Count(n => n.Contains("Only the first 16", StringComparison.Ordinal));
            Check(zipWhy == null && cutNotes == 1,
                $"netplay: a received zip cut by its disk count says so through the host's notice ({zipWhy}, {cutNotes} such notice of {notes.Count})");
        }
        finally { Environment.CurrentDirectory = saved; }
    }

    /// <summary>A host platform with no keys, pads, sound, camera or window: what the netplay loader reads from the host, and nothing
    /// more.</summary>
    internal sealed class HeadlessPlatform : IHostPlatform
    {
        public KeyReader Keys { get; } = new NoKeys();
        public bool AppActive() => false;
        public bool CursorPosition(out int x, out int y) { x = 0; y = 0; return false; }
        public IPadBackend Pads { get; } = new NoPads();
        public IPositionalKeys PositionalKeys { get; } = new NoPositionalKeys();
        public IHostAudio OpenAudio(int preferredRate) => throw new NotSupportedException("no sound device in this test");
        public IHostCamera CreateCamera(int width, int height) => new NoCamera();
        public NesCore.Video.IVideoSink CreateVideoWriter(string path) => throw new NotSupportedException("no video writer in this test");
        public bool CompositorRefresh(out double hz) { hz = 0; return false; }

        sealed class NoKeys : KeyReader { public override bool Down(int vk) => false; }
        sealed class NoPads : IPadBackend
        {
            public PadDevice[] Connected => [];
            public int Version => 0;
            public string Status => "";
            public void Poll() { }
            public void ShowPlayers(PadDevice[] devs, int[][] assign, bool on) { }
            public bool Rumble(PadDevice d, float strong, float weak) => false;
            public bool AllowOutput => false;
        }
        sealed class NoPositionalKeys : IPositionalKeys
        {
            public int[] Ids => [];
            public bool Down(int id) => false;
            public int VirtualKey(int id) => 0;
        }
        sealed class NoCamera : IHostCamera
        {
            public bool TryCapture(Span<byte> luminance, int width, int height) => false;
            public string? DeviceId { get; set; }
            public bool Mirror { get; set; }
            public bool Running => false;
            public void Stop() { }
            public void Dispose() { }
        }
    }
}
