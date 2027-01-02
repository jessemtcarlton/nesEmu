using System.Buffers.Binary;
using System.IO.Compression;
using NesCore.Media;
using NesCore.Systems;

/// <summary>
/// archivetest (also run by mediatest): the 7z reader (NesCore.Media.SevenZipArchive, LzmaStream) on the archives in
/// tools/NesTest/fixtures/archives, made by scripts/make-archive-fixtures.py from generated files with the 7-Zip command line:
/// every coder read (LZMA2 solid with a 64 KiB dictionary that the data wraps, LZMA one folder per file, Copy, Deflate,
/// Delta + LZMA2, a plain header), each file checked against the CRC 7-Zip stored and against the Copy archive; a game in a 7z
/// through the loaders (RomFiles.Detect, RomImage, the zip form); a disc (.cue + two .bin, solid and one folder per file)
/// through CdImage.Open, sector for sector the same as the loose files, its unpacked files gone once it is closed; the refusals
/// (AES with a plain and an encrypted header, PPMd, BZip2, BCJ) with their messages; and a fuzzer: mutated archives (bytes of
/// the header changed with its CRCs made right again, so the parser sees them; packed bytes changed; cut short) whose only
/// outcomes are read or refused with InvalidDataException, each opening within an allocation budget.
///   NesTest archivetest [--fuzz N]
/// </summary>
static class ArchiveTest
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    static readonly string Dir = Path.Combine("tools", "NesTest", "fixtures", "archives");
    static string Fx(string name) => Path.Combine(Dir, name);

    /// <summary>Bytes one fuzzed opening and read may allocate (the decoder's window grows with its output, the files are small).</summary>
    const long AllocBudget = 48 << 20;

    public static int Run(string[] args)
    {
        if (args.Length > 2 && args[1] == "--list")
        {
            // the names, sizes and blocks of a 7z's files (never their bytes), for looking at a user's archive
            using var arc = SevenZipArchive.Open(args[2]);
            foreach (var e in arc.Entries) Console.WriteLine($"{(e.IsDirectory ? "dir " : "file")}  {e.Size,12}  {e.Name}");
            return 0;
        }
        int fuzz = 1500;
        for (int i = 1; i < args.Length; i++) if (args[i] == "--fuzz" && i + 1 < args.Length) fuzz = int.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
        return RunAll(fuzz);
    }

    public static int RunAll(int fuzz = 1500)
    {
        _fail = 0;
        if (!File.Exists(Fx("files-copy.7z")))
        {
            Console.WriteLine("FAIL  archivetest: run from the repository root (tools/NesTest/fixtures/archives)");
            return 1;
        }
        // a section whose own reference archive is refused (a broken decoder) fails, and the others still run
        foreach (var (name, part) in new (string, Action)[] { ("coders", Coders), ("games", Games), ("discs", Discs), ("refusals", Refusals), ("fuzz", () => Fuzz(fuzz)) })
        {
            try { part(); }
            catch (InvalidDataException e) { Check(false, $"{name}: a test archive was refused: {e.Message}"); }
        }
        Console.WriteLine(_fail == 0 ? "archivetest: all passed" : $"archivetest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static Dictionary<string, byte[]> ReadAll(string file)
    {
        using var a = SevenZipArchive.Open(Fx(file));
        var d = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var e in a.Entries) d[e.Name + (e.IsDirectory ? "/" : "")] = e.IsDirectory ? [] : a.ReadEntry(e, 64 << 20);
        return d;
    }

    static void Coders()
    {
        var copy = ReadAll("files-copy.7z");
        string[] want = ["big.bin", "empty.txt", "emptydir/", "noise.rnd", "text/", "text/readme.txt", "tiny.nes"];
        Check(copy.Keys.Order(StringComparer.Ordinal).SequenceEqual(want), "7z Copy: the file list (folders, an empty file, a file in a folder): " + string.Join(", ", copy.Keys.Order(StringComparer.Ordinal)));
        Check(copy["big.bin"].Length == 192 << 10 && copy["noise.rnd"].Length == 40_000 && copy["empty.txt"].Length == 0, "7z Copy: the sizes");
        foreach (var f in new[] { "files-lzma2-solid.7z", "files-lzma.7z", "files-deflate.7z", "files-delta.7z", "files-plainheader.7z" })
        {
            try
            {
                var got = ReadAll(f);
                bool same = got.Count == copy.Count && copy.All(kv => got.TryGetValue(kv.Key, out var v) && v.AsSpan().SequenceEqual(kv.Value));
                Check(same, $"7z {f}: every file read, its CRC right, the same bytes as the Copy archive");
            }
            catch (InvalidDataException e) { Check(false, $"7z {f}: {e.Message}"); }
        }
        using (var a = SevenZipArchive.Open(Fx("files-lzma2-solid.7z")))
        {
            var big = a.Entries.First(e => e.Name == "big.bin");
            var head = a.ReadHead(big, 1000);
            Check(head.AsSpan().SequenceEqual(copy["big.bin"].AsSpan(0, 1000)), "7z: the head of a file in a solid block, decoded no further");
            Check(a.Entries.Count(e => e.Crc != null) == 4 && a.Entries.Where(e => e.Crc != null).All(e => e.Crc == SevenZipArchive.Crc32(copy[e.Name])), "7z: the CRCs 7-Zip stored for the four files with data, each that of the file");
        }
        var zip = SevenZipArchive.ToZip(File.ReadAllBytes(Fx("files-lzma2-solid.7z")), 64 << 20);
        using (var za = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
        {
            bool same = za.Entries.Count == 5 && za.Entries.All(e =>
            {
                using var s = e.Open();
                var ms = new MemoryStream();
                s.CopyTo(ms);
                return copy.TryGetValue(e.FullName, out var v) && ms.ToArray().AsSpan().SequenceEqual(v);
            });
            Check(same, "7z as a zip (the loaders' form): the five files, stored, the same bytes");
        }
        Check(Refused(() => SevenZipArchive.ToZip(File.ReadAllBytes(Fx("files-copy.7z")), 100_000))?.Contains("too large") == true, "7z as a zip: over the cap is refused");
    }

    static void Games()
    {
        var bytes = File.ReadAllBytes(Fx("nes-lzma.7z"));
        var loose = ReadAll("files-copy.7z")["tiny.nes"];
        Check(RomFiles.IsArchive(bytes) && !RomFiles.IsZip(bytes), "game: a 7z is an archive, not a zip");
        Check(RomFiles.Detect(bytes, "tiny.7z") == ConsoleSystem.Nes, "game: the system of a 7z in memory by its file (NES)");
        Check(RomFiles.Detect(Fx("nes-lzma.7z")) == ConsoleSystem.Nes, "game: the system of a 7z on disk by its file (NES)");
        var img = RomImage.Read(bytes, "tiny.7z", RomFiles.NesExtensions);
        Check(img.Image.AsSpan().SequenceEqual(loose), "game: RomImage takes the .nes out of the 7z");
        var (data, name, _, _) = RomFiles.ExtractRom(bytes, "tiny.7z", RomFiles.NesExtensions);
        Check(data.AsSpan().SequenceEqual(loose) && name == "tiny.nes", "game: ExtractRom reads a 7z as a zip");
        var nes = new NesCore.Nes();
        var cart = NesCore.Cartridge.Load(nes, bytes, "tiny.7z");
        Check(cart != null, "game: the NES loads a cartridge from a 7z");
        Check(NesCore.Systems.RomProbe.OfFile(Fx("nes-lzma.7z")).System == ConsoleSystem.Nes, "game: the library's probe of a 7z on disk (NES)");
        int looseMapper = NesCore.Systems.RomProbe.OfStream(new MemoryStream(loose), "tiny.nes").Mapper;
        int mapper7z = NesCore.Systems.RomProbe.OfFile(Fx("nes-lzma.7z")).Mapper;
        Check(looseMapper >= 0 && mapper7z == looseMapper, $"game: the library's probe reads the mapper inside a 7z ({mapper7z}, loose {looseMapper})");
        Check(NesCore.Library.RomIndex.IsRom("x.7z") && NesCore.Library.RomIndex.IsRom("EBOOT.PBP"), "library: .7z and .pbp files are listed");
    }

    static void Discs()
    {
        // the loose disc: the files of the separate archive, unpacked by hand
        string loose = Path.Combine(Path.GetTempPath(), "BeamRacer-archivetest-" + Environment.ProcessId);
        Directory.CreateDirectory(loose);
        try
        {
            using (var a = SevenZipArchive.Open(Fx("disc-separate.7z")))
                foreach (var e in a.Entries) File.WriteAllBytes(Path.Combine(loose, e.FileName), a.ReadEntry(e, 64 << 20));
            using var reference = CdImage.Open(Path.Combine(loose, "Test Disc.cue"));
            foreach (var f in new[] { "disc-solid.7z", "disc-separate.7z" })
            {
                int before = UnpackedCount();
                CdImage cd;
                try { cd = CdImage.Open(Fx(f)); }
                catch (InvalidDataException e) { Check(false, $"disc {f}: {e.Message}"); continue; }
                using (cd)
                {
                    Check(cd.Tracks.Count == 2 && cd.Tracks[0].Type == CdTrackType.Mode1 && cd.Tracks[0].Length == 300 && cd.Tracks[1].Type == CdTrackType.Audio,
                        $"disc {f}: the cue sheet's two tracks (mode 1, 300 sectors; audio)");
                    var x = new byte[CdImage.RawSectorSize];
                    var y = new byte[CdImage.RawSectorSize];
                    int differ = 0;
                    for (int lba = -150; lba < reference.LeadOut + 10; lba++)
                    {
                        bool ok1 = reference.ReadRaw(lba, x), ok2 = cd.ReadRaw(lba, y);
                        if (ok1 != ok2 || !x.AsSpan().SequenceEqual(y)) differ++;
                    }
                    Check(differ == 0 && cd.LeadOut == reference.LeadOut && cd.Id == reference.Id, $"disc {f}: every sector, the lead-out and the identity as the loose files ({differ} differ)");
                    Check(RomFiles.DetectCd(cd) == ConsoleSystem.PlayStation, $"disc {f}: the disc says PlayStation");
                    Check(UnpackedCount() == before + 2, $"disc {f}: its two track files are unpacked while it is open");
                }
                Check(UnpackedCount() == before, $"disc {f}: its unpacked files are gone once it is closed");
                Check(RomFiles.Detect(Fx(f)) == ConsoleSystem.PlayStation, $"disc {f}: RomFiles.Detect finds the PlayStation from the first sectors");
                using var head = CdImage.SevenZipDiscHead(Fx(f));
                Check(head != null && RomFiles.DetectCd(head) == ConsoleSystem.PlayStation, $"disc {f}: the disc's head, without unpacking it");
            }
            var (discs, _, _) = NesEmu.EmulatorHost.OpenDiscSet(Fx("disc-solid.7z"));
            Check(discs.Count == 1 && discs[0].Tracks.Count == 2, "disc: the hosts' disc set opens a 7z");
            foreach (var d in discs) d.Dispose();
            // a one-track sheet naming an older name of its track file (RenamedTrack): in a 7z and loose
            var track1 = new byte[CdImage.RawSectorSize];
            var got = new byte[CdImage.RawSectorSize];
            reference.ReadRaw(16, track1);
            try
            {
                using var renamed = CdImage.Open(Fx("disc-renamed.7z"));
                Check(renamed.Tracks.Count == 1 && renamed.Tracks[0].Length == 300 && renamed.ReadRaw(16, got) && got.AsSpan().SequenceEqual(track1),
                    "disc disc-renamed.7z: a sheet naming OLDRIP.BIN opens the one .bin beside it");
            }
            catch (InvalidDataException e) { Check(false, $"disc disc-renamed.7z: {e.Message}"); }
            string ren = Path.Combine(loose, "renamed");
            Directory.CreateDirectory(ren);
            using (var a = SevenZipArchive.Open(Fx("disc-renamed.7z")))
                foreach (var e in a.Entries) File.WriteAllBytes(Path.Combine(ren, e.FileName), a.ReadEntry(e, 64 << 20));
            File.WriteAllBytes(Path.Combine(ren, "Other Game.bin"), new byte[CdImage.RawSectorSize * 4]); // another game's file beside it
            try
            {
                using var renamed = CdImage.Open(Path.Combine(ren, "Renamed Disc.cue"));
                Check(renamed.Tracks[0].Length == 300 && renamed.ReadRaw(16, got) && got.AsSpan().SequenceEqual(track1),
                    "disc: a loose sheet naming OLDRIP.BIN opens the .bin named after the sheet (another game's .bin beside it)");
            }
            catch (InvalidDataException e) { Check(false, $"disc: a loose renamed sheet: {e.Message}"); }
            File.Delete(Path.Combine(ren, "Renamed Disc.bin"));
            string? gone = Refused(() => CdImage.Open(Path.Combine(ren, "Renamed Disc.cue")).Dispose());
            Check(gone != null && gone.Contains("OLDRIP.BIN", StringComparison.Ordinal), $"disc: without a file named after the sheet and more than one .bin, the missing file is named: {gone}");
            // a track file kept ECM-packed beside its sheet: refused, saying so
            File.WriteAllText(Path.Combine(ren, "Ecm Disc.cue"), "FILE \"Ecm Disc.img\" BINARY\r\n  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\n");
            File.WriteAllBytes(Path.Combine(ren, "Ecm Disc.img.ecm"), new byte[64]);
            string? ecm = Refused(() => CdImage.Open(Path.Combine(ren, "Ecm Disc.cue")).Dispose());
            Check(ecm != null && ecm.Contains("ECM", StringComparison.Ordinal), $"disc: an ECM-packed track file is named as such: {ecm}");
            // a damaged sheet: track 3's INDEX 00 mistyped to before track 2's INDEX 01 (as a rip's sheet at hand has it)
            string dmg = Path.Combine(loose, "damaged");
            Directory.CreateDirectory(dmg);
            var one = File.ReadAllBytes(Path.Combine(loose, "Test Disc (Track 1).bin"));
            File.WriteAllBytes(Path.Combine(dmg, "Damaged.bin"), [.. one, .. new byte[CdImage.RawSectorSize * 100]]);
            File.WriteAllText(Path.Combine(dmg, "Damaged.cue"), "FILE \"Damaged.bin\" BINARY\r\n  TRACK 01 MODE1/2352\r\n    INDEX 01 00:00:00\r\n" +
                "  TRACK 02 AUDIO\r\n    INDEX 01 00:04:00\r\n  TRACK 03 AUDIO\r\n    INDEX 00 00:03:00\r\n    INDEX 01 00:05:00\r\n");
            try
            {
                using var d = CdImage.Open(Path.Combine(dmg, "Damaged.cue"));
                Check(d.Tracks.Count == 3 && d.Tracks[1].Start == 300 && d.Tracks[1].Length == 75 && d.Tracks[2].Start == 375 && d.Tracks[2].Pregap == 0 && d.LeadOut == 400,
                    "sheet: an INDEX 00 before the previous track's INDEX 01 is ignored (tracks at 0, 300, 375; lead-out 400)");
            }
            catch (InvalidDataException e) { Check(false, $"sheet: a damaged INDEX 00: {e.Message}"); }
        }
        finally { Directory.Delete(loose, true); }
    }

    static int UnpackedCount() => Directory.Exists(CdImage.UnpackFolder) ? Directory.GetFiles(CdImage.UnpackFolder).Length : 0;

    static string? Refused(Action a)
    {
        try { a(); return null; }
        catch (InvalidDataException e) { return e.Message; }
        catch (Exception e) { return "OTHER " + e.GetType().Name + ": " + e.Message; }
    }

    static void ReadEverything(string path)
    {
        using var a = SevenZipArchive.Open(path);
        foreach (var e in a.Entries) if (!e.IsDirectory) a.ReadEntry(e, 64 << 20);
    }

    static void Refusals()
    {
        foreach (var (f, word) in new[] { ("refuse-aes.7z", "encrypted"), ("refuse-aes-header.7z", "encrypted"), ("refuse-ppmd.7z", "PPMd"),
            ("refuse-bzip2.7z", "BZip2"), ("refuse-bcj.7z", "BCJ") })
        {
            string? why = Refused(() => ReadEverything(Fx(f)));
            Check(why != null && why.Contains(word, StringComparison.Ordinal) && !why.StartsWith("OTHER", StringComparison.Ordinal), $"refused {f}: {why}");
        }
        using (var a = SevenZipArchive.Open(Fx("refuse-aes.7z")))
            Check(a.Entries.Any(e => e.Name == "text/readme.txt"), "refused: an archive with encrypted files and a plain header still lists them");
        Check(Refused(() => SevenZipArchive.Open(new MemoryStream(new byte[64])))?.Contains("not a 7z") == true, "refused: not a 7z");
        var cut = File.ReadAllBytes(Fx("files-lzma.7z"))[..5000];
        Check(Refused(() => SevenZipArchive.Open(new MemoryStream(cut))) is { } c && !c.StartsWith("OTHER", StringComparison.Ordinal), "refused: an archive cut short");
        Check(Refused(() => RomFiles.ExtractRom(File.ReadAllBytes(Fx("refuse-ppmd.7z")), "x.7z", RomFiles.NesExtensions))?.Contains("PPMd") == true, "refused: a loader tells the user why");
        // one byte of a stored file changed: only its CRC can tell (the Copy archive keeps big.bin, then noise.rnd, as they are)
        var flipped = File.ReadAllBytes(Fx("files-copy.7z"));
        flipped[32 + (192 << 10) + 100] ^= 0x01;
        string? crcWhy = Refused(() =>
        {
            using var fa = SevenZipArchive.Open(new MemoryStream(flipped));
            fa.ReadEntry(fa.Entries.First(e => e.Name == "noise.rnd"), 1 << 20);
        });
        Check(crcWhy != null && crcWhy.Contains("CRC", StringComparison.Ordinal), $"refused: a changed byte in a stored file fails its CRC: {crcWhy}");
        var discEnc = Refused(() => CdImage.Open(Fx("refuse-aes.7z")));
        Check(discEnc != null && !discEnc.StartsWith("OTHER", StringComparison.Ordinal), $"refused: a 7z without a disc opened as a disc: {discEnc}");
    }

    /// <summary>Recomputes the start header's CRCs after the next header's bytes changed.</summary>
    static void FixCrcs(byte[] a)
    {
        long off = (long)BinaryPrimitives.ReadUInt64LittleEndian(a.AsSpan(12)), size = (long)BinaryPrimitives.ReadUInt64LittleEndian(a.AsSpan(20));
        if (off < 0 || size < 0 || 32 + off + size > a.Length) return;
        BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(28), SevenZipArchive.Crc32(a.AsSpan((int)(32 + off), (int)size)));
        BinaryPrimitives.WriteUInt32LittleEndian(a.AsSpan(8), SevenZipArchive.Crc32(a.AsSpan(12, 20)));
    }

    static void Fuzz(int rounds)
    {
        var rng = new Random(7);
        string[] seeds = ["disc-solid.7z", "disc-separate.7z", "nes-lzma.7z", "refuse-ppmd.7z", "files-plainheader.7z", "refuse-aes-header.7z"];
        int read = 0, refused = 0, other = 0, overBudget = 0;
        long worst = 0;
        string? firstOther = null;
        for (int r = 0; r < rounds; r++)
        {
            var src = File.ReadAllBytes(Fx(seeds[r % seeds.Length]));
            var a = (byte[])src.Clone();
            long hdr = 32 + (long)BinaryPrimitives.ReadUInt64LittleEndian(a.AsSpan(12));
            int kind = rng.Next(4);
            int flips = 1 + rng.Next(6);
            if (kind == 0 && hdr < a.Length)
            {
                // the header: changed, with its CRCs made right, so the parser reads the change
                for (int k = 0; k < flips; k++) a[hdr + rng.Next((int)(a.Length - hdr))] = (byte)rng.Next(256);
                FixCrcs(a);
            }
            else if (kind == 1)
            {
                for (int k = 0; k < flips; k++) a[32 + rng.Next(Math.Max(1, (int)Math.Min(hdr, a.Length) - 32))] ^= (byte)(1 << rng.Next(8));
            }
            else if (kind == 2) a = a[..rng.Next(a.Length)];
            else
            {
                // a number in the header made huge (sizes, counts), CRCs right
                if (hdr < a.Length) { int p = (int)hdr + rng.Next((int)(a.Length - hdr)); a[p] = 0xFF; if (p + 1 < a.Length) a[p + 1] = (byte)rng.Next(256); FixCrcs(a); }
            }
            long before = GC.GetAllocatedBytesForCurrentThread();
            string? why = Refused(() =>
            {
                using var arc = SevenZipArchive.Open(new MemoryStream(a, false));
                foreach (var e in arc.Entries) if (!e.IsDirectory) arc.ReadEntry(e, 8 << 20);
            });
            long used = GC.GetAllocatedBytesForCurrentThread() - before;
            worst = Math.Max(worst, used);
            if (used > AllocBudget) overBudget++;
            if (why == null) read++;
            else if (why.StartsWith("OTHER", StringComparison.Ordinal)) { other++; firstOther ??= $"round {r}: {why}"; }
            else refused++;
        }
        Check(other == 0, $"fuzz: {rounds} mutated archives: {read} read, {refused} refused, {other} other{(firstOther != null ? " (" + firstOther + ")" : "")}");
        Check(overBudget == 0, $"fuzz: every opening within {AllocBudget >> 20} MiB allocated (worst {worst >> 10} KiB)");
        // the disc path on mutated archives: opened or refused, and nothing left unpacked
        int discOther = 0, before2 = UnpackedCount();
        string tmp = Path.Combine(Path.GetTempPath(), "BeamRacer-archivefuzz-" + Environment.ProcessId + ".7z");
        try
        {
            for (int r = 0; r < Math.Max(20, rounds / 20); r++)
            {
                var a = File.ReadAllBytes(Fx(r % 2 == 0 ? "disc-solid.7z" : "disc-separate.7z"));
                for (int k = 0; k < 1 + rng.Next(4); k++) a[32 + rng.Next(a.Length - 32)] ^= (byte)(1 << rng.Next(8));
                if (r % 3 == 0) FixCrcs(a);
                File.WriteAllBytes(tmp, a);
                var why = Refused(() => { using var cd = CdImage.Open(tmp); });
                if (why != null && why.StartsWith("OTHER", StringComparison.Ordinal)) { discOther++; Console.WriteLine("      " + why); }
            }
        }
        finally { File.Delete(tmp); }
        Check(discOther == 0 && UnpackedCount() == before2, $"fuzz: mutated disc archives opened as discs: opened or refused ({discOther} other), none left unpacked");
    }
}
