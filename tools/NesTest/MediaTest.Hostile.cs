using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using NesCore;
using NesCore.Media;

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
        Playlists(work);
        BayState();
        Overlays(work);
        ReceivedGame(work);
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

        var many = ZipOfZeros(40, 1024, "Disk {0}.d64");
        var small = new MediaSet();
        MediaSet.AddBytes(small, many, "many.zip", [".d64"]);
        Check(small.Count == ZipLimits.MaxZipImages, $"zip: at most {ZipLimits.MaxZipImages} images of a zip ({small.Count} of 40)");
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
}
