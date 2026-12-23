using NesCore.Media;

/// <summary>mediatest's CD part: cue sheets of every track type the reader takes (one file and one file per track, INDEX 00 and
/// PREGAP gaps, POSTGAP, MOTOROLA samples, names in another case), .iso in both sector sizes, the sectors and subchannel Q they
/// give, the identity, CloneCD control files (.ccd + .img), and the cue sheets it refuses.</summary>
static class MediaCdTest
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    /// <summary>A sector's bytes: its LBA and position, so every read can be told from every other.</summary>
    static byte Pattern(int lba, int i) => (byte)(lba * 31 + i * 7 + (i >> 9));

    static byte[] Sectors(int first, int count, int size, int dataOffset, bool header)
    {
        var d = new byte[count * size];
        for (int s = 0; s < count; s++)
        {
            int lba = first + s;
            if (header) CdImage.MakeHeader(d.AsSpan(s * size, 16), lba, dataOffset == 24 ? 2 : 1);
            for (int i = 0; i < Math.Min(2048, size - dataOffset); i++) d[s * size + dataOffset + i] = Pattern(lba, i);
        }
        return d;
    }

    public static int Run()
    {
        _fail = 0;
        string dir = Path.Combine(Path.GetTempPath(), "brcd-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            OneFile(dir);
            PerTrack(dir);
            Isos(dir);
            MixedSizes(dir);
            CloneCd(dir);
            Refusals(dir);
            Helpers();
            _fail += MediaChdTest.Run(dir);
            _fail += MediaHostileTest.Run(dir);
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        return _fail;
    }

    /// <summary>One .bin: a MODE1/2352 data track of 100 sectors, an audio track with a 2-second INDEX 00 pregap in the file, an
    /// audio track with a PREGAP (not in the file) and a POSTGAP.</summary>
    static void OneFile(string dir)
    {
        var data = Sectors(0, 100, 2352, 16, true);
        var audio = new byte[(150 + 75 + 50) * 2352];
        for (int i = 0; i < audio.Length; i++) audio[i] = (byte)(i * 3);
        File.WriteAllBytes(Path.Combine(dir, "Game.bin"), [.. data, .. audio]);
        File.WriteAllText(Path.Combine(dir, "game.cue"),
            "CATALOG 0000000000000\nFILE \"game.BIN\" BINARY\n  TRACK 01 MODE1/2352\n    TITLE \"x\"\n    INDEX 01 00:00:00\n"
            + "  TRACK 02 AUDIO\n    FLAGS DCP PRE\n    INDEX 00 00:01:25\n    INDEX 01 00:03:25\n"
            + "  TRACK 03 AUDIO\n    PREGAP 00:01:00\n    INDEX 01 00:04:25\n    POSTGAP 00:00:10\n");
        using var cd = CdImage.Open(Path.Combine(dir, "game.cue"));
        var t = cd.Tracks;
        Check(t.Count == 3 && t[0].Type == CdTrackType.Mode1 && t[1].Type == CdTrackType.Audio, "cue: three tracks of the right types");
        Check(t[0].Start == 0 && t[0].Length == 100, $"cue: track 1 at LBA 0, 100 sectors ({t[0].Start}, {t[0].Length})");
        Check(t[1].Pregap == 150 && t[1].Start == 250, $"cue: track 2's INDEX 00 pregap is 150 sectors, INDEX 01 at 250 ({t[1].Pregap}, {t[1].Start})");
        Check(t[1].Length == 75, $"cue: track 2 runs to track 3's INDEX 01 in the file ({t[1].Length})");
        Check(t[2].Pregap == 75 && t[2].Start == 250 + 75 + 75, $"cue: track 3's PREGAP adds 75 sectors not in the file ({t[2].Pregap}, {t[2].Start})");
        Check(t[2].Length == 50 + 10 && cd.LeadOut == t[2].End, $"cue: track 3 holds its 50 sectors and the 10 of its POSTGAP ({t[2].Length})");
        Check(t[1].Control == 3 && t[0].Control == 4, $"cue: FLAGS and the data bit go into the control nibble ({t[1].Control}, {t[0].Control})");
        var buf = new byte[2352];
        Check(cd.ReadUser(37, buf) && buf[0] == Pattern(37, 0) && buf[2047] == Pattern(37, 2047), "cue: a data sector's user data");
        Check(cd.ReadRaw(37, buf) && buf[12] == 0x00 && buf[13] == 0x02 && buf[14] == 0x37 && buf[15] == 1, "cue: a raw sector with its header (BCD 00:02:37)");
        Check(!cd.ReadUser(260, buf), "cue: an audio sector has no user data");
        Check(cd.ReadRaw(250, buf) && buf[0] == unchecked((byte)(150 * 2352 * 3)), "cue: track 2's first sample comes after its pregap in the file");
        Check(cd.ReadRaw(330, buf) && !buf.AsSpan().ContainsAnyExcept((byte)0), "cue: a PREGAP sector is silence");
        Check(cd.ReadRaw(400, buf) && buf[0] == unchecked((byte)(225 * 2352 * 3)), "cue: track 3 starts with the file's next sector");
        Check(cd.TrackAt(200)?.Number == 2 && cd.TrackAt(249)?.Number == 2 && cd.TrackAt(99)?.Number == 1 && cd.TrackAt(cd.LeadOut) == null, "cue: TrackAt (pregaps belong to their track)");
        var q = new byte[12];
        cd.SubQ(200, q);
        Check(q[0] == 0x31 && q[1] == 0x02 && q[2] == 0 && q[5] == 0x50, $"subchannel Q in a pregap: index 0, counting down ({q[0]:X2} {q[1]:X2} {q[2]:X2} {q[5]:X2})");
        cd.SubQ(251, q);
        Check(q[2] == 1 && q[5] == 0x01 && q[7] == 0x00 && q[8] == 0x05 && q[9] == 0x26, "subchannel Q: relative 00:00:01, absolute 00:05:26");
        ushort crc = (ushort)(q[10] << 8 | q[11]);
        Check(crc == (ushort)~CdImage.Crc16(q.AsSpan(0, 10)), "subchannel Q: CRC");
        cd.SubQ(cd.LeadOut + 3, q);
        Check(q[1] == 0xAA, "subchannel Q: the lead-out is track AAh");
        var id = cd.Identity();
        Check(CdImage.IsIdentity(id) && CdImage.BootSector(id)[0] == Pattern(0, 0) && id.Length < 64 * 1024, $"identity: {id.Length} bytes, holds the first data sector");
        uint before = cd.Id;
        using var again = CdImage.Open(Path.Combine(dir, "game.cue"));
        Check(again.Id == before, "identity: the same disc gives the same id");
    }

    /// <summary>One file per track: MODE1/2048, MODE2/2352, MOTOROLA audio.</summary>
    static void PerTrack(string dir)
    {
        File.WriteAllBytes(Path.Combine(dir, "t1.iso"), Sectors(0, 40, 2048, 0, false));
        var m2 = Sectors(40, 20, 2352, 24, true);
        File.WriteAllBytes(Path.Combine(dir, "t2.bin"), m2);
        var au = new byte[30 * 2352];
        for (int i = 0; i < au.Length; i += 2) { au[i] = 0x12; au[i + 1] = 0x34; }
        File.WriteAllBytes(Path.Combine(dir, "t3.bin"), au);
        File.WriteAllText(Path.Combine(dir, "multi.cue"),
            "FILE \"t1.iso\" BINARY\r\n TRACK 01 MODE1/2048\r\n  INDEX 01 00:00:00\r\nFILE \"T2.BIN\" BINARY\r\n TRACK 02 MODE2/2352\r\n  INDEX 01 00:00:00\r\n"
            + "FILE \"t3.bin\" MOTOROLA\r\n TRACK 03 AUDIO\r\n  INDEX 00 00:00:00\r\n  INDEX 01 00:00:10\r\n");
        using var cd = CdImage.Open(Path.Combine(dir, "multi.cue"));
        Check(cd.Tracks.Count == 3 && cd.Tracks[1].Start == 40 && cd.Tracks[2].Start == 70 && cd.Tracks[2].Pregap == 10, "multi-file cue: tracks follow file after file");
        var buf = new byte[2352];
        Check(cd.ReadRaw(5, buf) && buf[15] == 1 && buf[16] == Pattern(5, 0) && buf[1] == 0xFF, "MODE1/2048: the raw sector gets a sync and header made up");
        Check(cd.ReadUser(45, buf) && buf[0] == Pattern(45, 0), "MODE2/2352: user data after the subheader");
        Check(cd.ReadRaw(75, buf) && buf[0] == 0x34 && buf[1] == 0x12, "MOTOROLA: samples are swapped to little-endian");
        Check(cd.FirstDataTrack?.Number == 1, "the first data track");
    }

    /// <summary>One file with a MODE1/2048 track and audio tracks (as chdman's extractcd writes a disc whose data track is
    /// cooked): times count sectors of each track's own size.</summary>
    static void MixedSizes(string dir)
    {
        var data = Sectors(0, 40, 2048, 0, false);
        var audio = new byte[(30 + 20) * 2352];
        for (int i = 0; i < audio.Length; i++) audio[i] = (byte)(i / 2352 + 1);
        File.WriteAllBytes(Path.Combine(dir, "mixed.bin"), [.. data, .. audio]);
        File.WriteAllText(Path.Combine(dir, "mixed.cue"), "FILE \"mixed.bin\" BINARY\n  TRACK 01 MODE1/2048\n    INDEX 01 00:00:00\n"
            + "  TRACK 02 AUDIO\n    INDEX 01 00:00:40\n  TRACK 03 AUDIO\n    INDEX 00 00:00:65\n    INDEX 01 00:00:70\n");
        using var cd = CdImage.Open(Path.Combine(dir, "mixed.cue"));
        var buf = new byte[2352];
        Check(cd.Tracks[1].Start == 40 && cd.Tracks[1].Length == 25 && cd.Tracks[2].Start == 70 && cd.Tracks[2].Length == 20 && cd.LeadOut == 90,
            $"mixed sector sizes in one file: the tracks' lengths ({cd.Tracks[1].Length}, {cd.Tracks[2].Length}, lead-out {cd.LeadOut})");
        Check(cd.ReadUser(39, buf) && buf[0] == Pattern(39, 0), "mixed sector sizes: the last 2048-byte sector");
        Check(cd.ReadRaw(40, buf) && buf[0] == 1 && cd.ReadRaw(72, buf) && buf[0] == 33, "mixed sector sizes: audio sectors after the 2048-byte ones");
    }

    static void Isos(string dir)
    {
        File.WriteAllBytes(Path.Combine(dir, "a.iso"), Sectors(0, 30, 2048, 0, false));
        File.WriteAllBytes(Path.Combine(dir, "raw.iso"), Sectors(0, 30, 2352, 16, true));
        using var a = CdImage.Open(Path.Combine(dir, "a.iso"));
        using var r = CdImage.Open(Path.Combine(dir, "raw.iso"));
        var b1 = new byte[2048];
        var b2 = new byte[2048];
        Check(a.Tracks.Count == 1 && a.LeadOut == 30 && r.LeadOut == 30, ".iso: one data track of 2048- or 2352-byte sectors");
        Check(a.ReadUser(17, b1) && r.ReadUser(17, b2) && b1.AsSpan().SequenceEqual(b2) && b1[0] == Pattern(17, 0), ".iso: both read the same user data");
        Check(a.Id == r.Id, ".iso: the identity does not depend on the sector size");
    }

    /// <summary>A CloneCD image: a mode 1 track, an audio track with an INDEX 0 gap in the image, a mode 2 track whose start is
    /// only in its [Entry] (hex point and PLBA); the .sub file beside it is not needed. Read like the same disc as a cue sheet.</summary>
    static void CloneCd(string dir)
    {
        var audio = new byte[(10 + 40) * 2352];
        for (int i = 0; i < audio.Length; i++) audio[i] = (byte)(i * 5);
        File.WriteAllBytes(Path.Combine(dir, "Clone (Japan).img"), [.. Sectors(0, 60, 2352, 16, true), .. audio, .. Sectors(110, 20, 2352, 24, true)]);
        File.WriteAllBytes(Path.Combine(dir, "Clone (Japan).sub"), new byte[130 * 96]);
        File.WriteAllText(Path.Combine(dir, "Clone (Japan).ccd"),
            "[CloneCD]\r\nVersion=3\r\n[Disc]\r\nTocEntries=6\r\nSessions=1\r\n[Entry 0]\r\nSession=1\r\nPoint=0xa0\r\nControl=0x04\r\nPLBA=4350\r\n"
            + "[Entry 3]\r\nSession=1\r\nPoint=0x01\r\nControl=0x04\r\nPLBA=0\r\n[Entry 4]\r\nSession=1\r\nPoint=0x02\r\nControl=0x02\r\nPLBA=70\r\n"
            + "[Entry 5]\r\nSession=1\r\nPoint=0x03\r\nControl=0x04\r\nPLBA=110\r\n"
            + "[TRACK 1]\r\nMODE=1\r\nINDEX 1=0\r\n[TRACK 2]\r\nMODE=0\r\nINDEX 0=60\r\nINDEX 1=70\r\n[TRACK 3]\r\nMODE=2\r\n");
        Check(CdImage.IsCdName("Clone (Japan).ccd"), ".ccd: a CD image name");
        using var cd = CdImage.Open(Path.Combine(dir, "Clone (Japan).ccd"));
        var t = cd.Tracks;
        Check(t.Count == 3 && t[0].Type == CdTrackType.Mode1 && t[1].Type == CdTrackType.Audio && t[2].Type == CdTrackType.Mode2,
            ".ccd: three tracks, MODE 1 / 0 / 2");
        Check(t[0].Start == 0 && t[1].Start == 70 && t[1].Pregap == 10 && t[2].Start == 110 && cd.LeadOut == 130,
            $".ccd: INDEX 0 / INDEX 1 and an [Entry]'s PLBA place the tracks ({t[1].Start}, pregap {t[1].Pregap}, {t[2].Start}, lead-out {cd.LeadOut})");
        Check(t[1].Control == 2, $".ccd: the [Entry]'s Control gives the copy flag ({t[1].Control})");
        var buf = new byte[2352];
        Check(cd.ReadUser(17, buf) && buf[0] == Pattern(17, 0) && cd.ReadUser(115, buf) && buf[0] == Pattern(115, 0), ".ccd: mode 1 and mode 2 user data");
        Check(cd.ReadRaw(70, buf) && buf[0] == unchecked((byte)(10 * 2352 * 5)) && buf[1] == unchecked((byte)((10 * 2352 + 1) * 5)), ".ccd: CD-DA samples in place");
        try { CloneCdSheet.Parse("[CloneCD]\nVersion=3\n", "x.img"); Check(false, ".ccd: one without tracks is refused"); }
        catch (InvalidDataException) { Check(true, ".ccd: one without tracks is refused"); }
    }

    static void Refusals(string dir)
    {
        bool Refused(string cue)
        {
            File.WriteAllText(Path.Combine(dir, "bad.cue"), cue);
            try { using var _ = CdImage.Open(Path.Combine(dir, "bad.cue")); return false; }
            catch (InvalidDataException) { return true; }
        }
        Check(Refused("REM nothing\n"), "cue refused: no tracks");
        Check(Refused("FILE \"missing.bin\" BINARY\n TRACK 01 MODE1/2352\n  INDEX 01 00:00:00\n"), "cue refused: a missing track file");
        Check(Refused("FILE \"game.bin\" BINARY\n TRACK 01 CDG\n  INDEX 01 00:00:00\n"), "cue refused: an unknown track type");
        Check(Refused("FILE \"x.wav\" WAVE\n TRACK 01 AUDIO\n  INDEX 01 00:00:00\n"), "cue refused: WAVE files");
        Check(Refused("FILE \"game.bin\" BINARY\n TRACK 01 MODE1/2352\n  INDEX 01 00:00:99\n"), "cue refused: a bad time");
        Check(Refused("FILE \"game.bin\" BINARY\n TRACK 01 MODE1/2352\n"), "cue refused: no INDEX 01");
        Check(Refused("FILE \"game.bin\" BINARY\n TRACK 01 MODE1/2352\n  INDEX 01 99:00:00\n"), "cue refused: a track past its file");
    }

    static void Helpers()
    {
        Check(NesCore.Media.ChdFile.Crc16("123456789"u8) == 0x29B1, "CRC-16 of the CHD map and hunks (CCITT-FALSE check value 29B1h)");
        Check(Msf.ToLba(0, 2, 0) == 0 && Msf.FromLba(0) == (0, 2, 0) && Msf.FromLba(4500 - 150) == (1, 0, 0), "MSF: LBA 0 is 00:02:00");
        Check(Msf.ToBcd(59) == 0x59 && Msf.FromBcd(0x74) == 74, "MSF: BCD");
        Check(CdImage.Crc16("123456789"u8) == 0x31C3, "CRC-16/CCITT (XMODEM check value)");
    }
}
