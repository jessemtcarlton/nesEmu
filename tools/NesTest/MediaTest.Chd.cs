using System.Buffers.Binary;
using NesCore.Media;
using NesCore.Systems;

/// <summary>mediatest's CHD part: a synthetic disc written both as a cue sheet with its .bin and as CHDs by the test writer
/// (<see cref="ChdWriter"/>: each CD codec alone and mixed, raw hunks, copies, runs, the uncompressed form); every sector,
/// subchannel Q, the table of contents and the identity must be the cue sheet's; damaged and unsupported files are refused with
/// a message; the sector EDC / parity against values computed independently; the LZMA and FLAC decoders on garbage.</summary>
static class MediaChdTest
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    const int Frame = ChdFile.CdFrameBytes;

    public static int Run(string dir)
    {
        _fail = 0;
        Ecc();
        var (bin, cue, frames, lines) = Disc();
        File.WriteAllBytes(Path.Combine(dir, "chd.bin"), bin);
        File.WriteAllText(Path.Combine(dir, "chd.cue"), cue);
        using var reference = CdImage.Open(Path.Combine(dir, "chd.cue"));
        var stores = new (string Name, Func<int, ChdWriter.Store> Store, bool Plain)[]
        {
            ("mixed codecs", _ => ChdWriter.Store.Auto, false),
            ("cdlz", _ => ChdWriter.Store.CdLzma, false),
            ("cdzl", _ => ChdWriter.Store.CdZlib, false),
            ("cdfl", _ => ChdWriter.Store.CdFlac, false),
            ("raw hunks", _ => ChdWriter.Store.None, false),
            ("uncompressed", _ => ChdWriter.Store.None, true),
        };
        foreach (var (name, store, plain) in stores)
        {
            var file = ChdWriter.Write(frames, lines, store, plain);
            string path = Path.Combine(dir, $"chd-{name.Replace(' ', '-')}.chd");
            File.WriteAllBytes(path, file);
            using (var chd = ChdFile.Open(new MemoryStream(file, false)))
                Check(chd.Verify() == null && chd.Codecs.Count == (plain ? 0 : 3), $"CHD {name}: every hunk's CRC and both SHA-1s check");
            using var cd = CdImage.Open(path);
            Check(Same(cd, reference, out string why), $"CHD {name}: tracks, every sector, subchannel Q and the identity are the cue sheet's{why}");
        }
        Refusals(dir, frames, lines);
        Garbage();
        Check(RomFiles.IsCdName("Game.CHD") && CdImage.IsCdName("x.chd") && RomFiles.CdExtensions.Contains(".chd"), "CHD: .chd is a CD image name");
        return _fail;
    }

    /// <summary>EDC and parity of a mode 1 sector against values computed with a separate implementation of ECMA-130 (a Python
    /// script that reproduced the stored EDC / ECC of a real disc's sectors).</summary>
    static void Ecc()
    {
        var s = new byte[2352];
        CdImage.MakeHeader(s, 1234, 1);
        for (int i = 0; i < 2048; i++) s[16 + i] = (byte)(i * 7 + (i >> 8));
        uint edc = CdSectorEcc.Edc(s.AsSpan(0, 2064));
        BinaryPrimitives.WriteUInt32LittleEndian(s.AsSpan(2064), edc);
        CdSectorEcc.WriteParity(s);
        Check(edc == 0x1276A87D && NesCore.RomPatcher.Crc32(s) == 0x15B3A029 && s[2076] == 0xD2 && s[2351] == 0x9F,
            $"ECMA-130: EDC {edc:X8} and P / Q parity match the reference (sector CRC32 {NesCore.RomPatcher.Crc32(s):X8})");
        var copy = (byte[])s.Clone();
        copy.AsSpan(0, 12).Clear();
        copy.AsSpan(2076).Clear();
        CdSectorEcc.Regenerate(copy);
        Check(copy.AsSpan().SequenceEqual(s), "ECMA-130: sync and parity made again from header, data and EDC");
    }

    static byte[] Mode1(int lba, int seed, bool goodEcc)
    {
        var s = new byte[2352];
        CdImage.MakeHeader(s, lba, 1);
        for (int i = 0; i < 2048; i++) s[16 + i] = (byte)(seed * 31 + i * 7 + (i >> 9));
        BinaryPrimitives.WriteUInt32LittleEndian(s.AsSpan(2064), CdSectorEcc.Edc(s.AsSpan(0, 2064)));
        CdSectorEcc.WriteParity(s);
        if (!goodEcc) s[2100] ^= 0x55;
        return s;
    }

    static byte[] Audio(int n, double freq, bool silent)
    {
        var s = new byte[2352];
        if (silent) return s;
        for (int i = 0; i < 588; i++)
        {
            int t = n * 588 + i;
            short l = (short)(12000 * Math.Sin(t * freq)), r = (short)(7000 * Math.Sin(t * freq * 1.5 + 1));
            BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(i * 4), l);
            BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(i * 4 + 2), r);
        }
        return s;
    }

    /// <summary>
    /// Track 1: 30 mode 1 sectors (three with a broken parity byte, which a CHD must keep). Track 2: audio with a 5-sector
    /// INDEX 00 pregap in the file and 13 sectors. Track 3: audio with a 3-sector PREGAP (not in the file) and 60 sectors, 40
    /// of them silence (identical hunks: copies). Track 4: 6 mode 2 sectors. The CHD's frames: each track padded to 4 frames,
    /// audio big-endian, subcode zeros.
    /// </summary>
    static (byte[] Bin, string Cue, byte[] Frames, string[] Lines) Disc()
    {
        var sectors = new List<byte[]>();
        for (int i = 0; i < 30; i++) sectors.Add(Mode1(i, i, goodEcc: i is not (11 or 12 or 13)));
        for (int i = 0; i < 18; i++) sectors.Add(Audio(i, 0.01, false));
        for (int i = 0; i < 60; i++) sectors.Add(Audio(i, 0.03, i >= 20));
        for (int i = 0; i < 6; i++)
        {
            var s = new byte[2352];
            CdImage.MakeHeader(s, 30 + 18 + 3 + 60 + i, 2);
            for (int j = 16; j < 2352; j++) s[j] = (byte)((i + j) * 13);
            sectors.Add(s);
        }
        var bin = sectors.SelectMany(s => s).ToArray();
        string cue = "FILE \"chd.bin\" BINARY\n  TRACK 01 MODE1/2352\n    INDEX 01 00:00:00\n  TRACK 02 AUDIO\n    INDEX 00 00:00:30\n    INDEX 01 00:00:35\n"
            + "  TRACK 03 AUDIO\n    PREGAP 00:00:03\n    INDEX 01 00:00:48\n  TRACK 04 MODE2/2352\n    INDEX 01 00:01:33\n";
        var frames = new List<byte>();
        void Track(int first, int count, bool audio)
        {
            for (int i = 0; i < (count + 3) / 4 * 4; i++)
            {
                var f = new byte[Frame];
                if (i < count)
                {
                    sectors[first + i].CopyTo(f, 0);
                    if (audio) for (int j = 0; j < 2352; j += 2) (f[j], f[j + 1]) = (f[j + 1], f[j]);
                }
                frames.AddRange(f);
            }
        }
        Track(0, 30, false);
        Track(30, 18, true);
        Track(48, 60, true);
        Track(108, 6, false);
        string[] lines =
        [
            "TRACK:1 TYPE:MODE1_RAW SUBTYPE:NONE FRAMES:30 PREGAP:0 PGTYPE:MODE1 PGSUB:NONE POSTGAP:0",
            "TRACK:2 TYPE:AUDIO SUBTYPE:NONE FRAMES:18 PREGAP:5 PGTYPE:VAUDIO PGSUB:NONE POSTGAP:0",
            "TRACK:3 TYPE:AUDIO SUBTYPE:NONE FRAMES:60 PREGAP:3 PGTYPE:MODE1 PGSUB:NONE POSTGAP:0",
            "TRACK:4 TYPE:MODE2_RAW SUBTYPE:NONE FRAMES:6 PREGAP:0 PGTYPE:MODE1 PGSUB:NONE POSTGAP:0",
        ];
        return (bin, cue, [.. frames], lines);
    }

    static bool Same(CdImage a, CdImage b, out string why)
    {
        why = "";
        static string Toc(CdImage c) => string.Join(' ', c.Tracks.Select(t => $"{t.Number}:{t.Type}:{t.Control}@{t.Start}+{t.Length}/{t.Pregap}")) + " " + c.LeadOut;
        if (Toc(a) != Toc(b)) { why = $" (tracks {Toc(a)} vs {Toc(b)})"; return false; }
        var x = new byte[2352];
        var y = new byte[2352];
        var qx = new byte[12];
        var qy = new byte[12];
        for (int lba = -Msf.LeadInOffset; lba < b.LeadOut + 5; lba++)
        {
            bool rx = a.ReadRaw(lba, x), ry = b.ReadRaw(lba, y);
            a.SubQ(lba, qx); b.SubQ(lba, qy);
            if (rx != ry || !x.AsSpan().SequenceEqual(y) || !qx.AsSpan().SequenceEqual(qy)) { why = $" (sector {lba} differs)"; return false; }
        }
        if (a.Id != b.Id) { why = $" (identity {a.Id:X8} vs {b.Id:X8})"; return false; }
        return true;
    }

    static string? Refused(byte[] file)
    {
        try
        {
            using var cd = CdImage.FromChd("t.chd", new MemoryStream(file, false));
            return null;
        }
        catch (InvalidDataException e) { return e.Message; }
    }

    static void Refusals(string dir, byte[] frames, string[] lines)
    {
        var good = ChdWriter.Write(frames, lines, _ => ChdWriter.Store.CdZlib);
        using (var chd = ChdFile.Open(new MemoryStream(good, false)))
        {
            var broken = (byte[])good.Clone();
            long at = BinaryPrimitives.ReadInt64BigEndian(good.AsSpan(40)); // the map: the hunks lie before it
            broken[at / 2] ^= 0x40;
            using var bad = ChdFile.Open(new MemoryStream(broken, false));
            string? v = bad.Verify();
            Check(v != null && v.Contains("damaged", StringComparison.Ordinal), $"CHD: a changed byte in a hunk is found ({v})");
        }
        var damagedHunk = (byte[])good.Clone();
        damagedHunk[BinaryPrimitives.ReadInt64BigEndian(good.AsSpan(40)) / 2] ^= 0x40;
        File.WriteAllBytes(Path.Combine(dir, "damaged.chd"), damagedHunk);
        using (var cd = CdImage.Open(Path.Combine(dir, "damaged.chd")))
        {
            var buf = new byte[2352];
            int unreadable = 0;
            for (int lba = 0; lba < cd.LeadOut; lba++) if (!cd.ReadRaw(lba, buf)) unreadable++;
            Check(unreadable > 0 && unreadable < cd.LeadOut, $"CHD: the sectors of a damaged hunk read as errors, the rest read ({unreadable} of {cd.LeadOut})");
        }
        var map = (byte[])good.Clone();
        map[^3] ^= 0x10;
        Check(Refused(map)?.Contains("map", StringComparison.Ordinal) == true, $"CHD: a damaged map is refused ({Refused(map)})");
        Check(Refused(good[..^40]) != null, $"CHD: a file cut short is refused ({Refused(good[..^40])})");
        var v4 = (byte[])good.Clone();
        v4[15] = 4;
        Check(Refused(v4)?.Contains("chdman copy", StringComparison.Ordinal) == true, $"CHD: version 4 is refused with advice ({Refused(v4)})");
        var parent = (byte[])good.Clone();
        parent[110] = 1;
        Check(Refused(parent)?.Contains("parent", StringComparison.Ordinal) == true, $"CHD: a CHD with a parent is refused ({Refused(parent)})");
        var zstd = (byte[])good.Clone();
        "zstd"u8.CopyTo(zstd.AsSpan(16));
        Check(Refused(zstd)?.Contains("zstd", StringComparison.Ordinal) == true, $"CHD: an unsupported codec is named ({Refused(zstd)})");
        var unit = (byte[])good.Clone();
        BinaryPrimitives.WriteInt32BigEndian(unit.AsSpan(60), 512);
        Check(Refused(unit) != null, $"CHD: a CHD that is not a CD is refused ({Refused(unit)})");
        var notChd = (byte[])good.Clone();
        notChd[0] = (byte)'X';
        Check(Refused(notChd) == "Not a CHD file.", "CHD: a file without the tag is refused");
        var noTracks = ChdWriter.Write(frames, [], _ => ChdWriter.Store.CdZlib);
        Check(Refused(noTracks)?.Contains("track table", StringComparison.Ordinal) == true, $"CHD: a CHD without CD tracks is refused ({Refused(noTracks)})");
        var hugeTrack = ChdWriter.Write(frames, ["TRACK:1 TYPE:MODE1_RAW SUBTYPE:NONE FRAMES:99999 PREGAP:0 PGTYPE:MODE1 PGSUB:NONE POSTGAP:0"], _ => ChdWriter.Store.CdZlib);
        Check(Refused(hugeTrack) != null, $"CHD: a track longer than the CHD is refused ({Refused(hugeTrack)})");
        // seeded random damage: never anything but InvalidDataException, at open or on reading
        var rng = new Random(7);
        int other = 0;
        for (int n = 0; n < 300; n++)
        {
            var f = (byte[])good.Clone();
            for (int k = 0; k < 1 + n % 4; k++) f[rng.Next(f.Length)] ^= (byte)(1 << rng.Next(8));
            try
            {
                using var cd = CdImage.FromChd("f.chd", new MemoryStream(f, false));
                var buf = new byte[2352];
                for (int lba = -10; lba < cd.LeadOut + 2; lba++) cd.ReadRaw(lba, buf);
            }
            catch (InvalidDataException) { }
            catch (Exception e) { other++; Console.WriteLine($"      mutation {n}: {e.GetType().Name}: {e.Message}"); }
        }
        Check(other == 0, "CHD: 300 damaged files give a message or unreadable sectors, nothing else");
    }

    static void Garbage()
    {
        var rng = new Random(11);
        var lz = new LzmaDecoder();
        var flac = new FlacDecoder();
        var dest = new byte[19584];
        int bad = 0;
        for (int n = 0; n < 200; n++)
        {
            var src = new byte[rng.Next(5, 4000)];
            rng.NextBytes(src);
            if (n % 2 == 0) src[0] = 0;
            if (n % 3 == 0) { src[0] = 0xFF; src[1] = 0xF8; }
            try { lz.Decode(src, 0, src.Length, dest); flac.DecodeFrame(src, 0, src.Length, out _); }
            catch (Exception e) { bad++; Console.WriteLine($"      garbage {n}: {e.GetType().Name}: {e.Message}"); }
        }
        Check(bad == 0, "LZMA and FLAC decoders: 200 random inputs, no exception");
    }
}
