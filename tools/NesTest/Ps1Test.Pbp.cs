using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using NesCore.Media;
using NesCore.Systems;

/// <summary>
/// ps1test's PSP eboot checks (CdImage.Pbp.cs) on eboots this test writes: a disc of 300 mode 2 sectors (the ISO 9660 volume
/// descriptor naming "PLAYSTATION" at 16) and an audio track, packed in 16-sector blocks, deflated and one stored; the same
/// sectors and table of contents back; PARAM.SFO's title; a two-disc eboot (PSTITLEIMG) with both discs through the hosts' disc
/// set; an encrypted-looking one and damaged ones refused with messages; and mutated eboots, opened or refused, nothing else.
/// </summary>
static partial class Ps1Test
{
    const int PbpSectors = 400, PbpAudioStart = 300;

    static byte[] PbpSector(int lba, int disc)
    {
        var s = new byte[CdImage.RawSectorSize];
        if (lba >= PbpAudioStart)
        {
            for (int i = 0; i < s.Length; i++) s[i] = (byte)(i * 3 + lba + disc);
            return s;
        }
        CdImage.MakeHeader(s, lba, 2);
        for (int i = 24; i < 24 + 2048; i++) s[i] = (byte)(lba * 5 + i + disc * 17);
        if (lba == 16)
        {
            Array.Clear(s, 24, 2048);
            s[24] = 1; "CD001"u8.CopyTo(s.AsSpan(25)); s[30] = 1;
            "PLAYSTATION                     "u8.CopyTo(s.AsSpan(24 + 8));
        }
        return s;
    }

    static byte Bcd(int v) => (byte)(v / 10 << 4 | v % 10);

    static void TocEntry(byte[] h, int i, int control, int point, int m, int s, int f)
    {
        int e = 0x800 + i * 10;
        h[e] = (byte)(control << 4 | 1); h[e + 2] = (byte)point; h[e + 7] = (byte)m; h[e + 8] = (byte)s; h[e + 9] = (byte)f;
    }

    static void TocMsf(byte[] h, int i, int control, int point, int lba)
    {
        int a = lba + 150;
        TocEntry(h, i, control, point, Bcd(a / 4500), Bcd(a / 75 % 60), Bcd(a % 75));
    }

    /// <summary>One disc's PSISOIMG0000: the header (ID, TOC, block index) then the blocks from 100000h.</summary>
    static byte[] PbpDisc(int disc, bool plain = true)
    {
        var head = new byte[0x100000];
        "PSISOIMG0000"u8.CopyTo(head);
        "_SLUS_99999"u8.CopyTo(head.AsSpan(0x400));
        TocEntry(head, 0, 4, 0xA0, 0x01, 0x20, 0);
        TocEntry(head, 1, 0, 0xA1, 0x02, 0, 0);
        TocMsf(head, 2, 0, 0xA2, PbpSectors);
        TocMsf(head, 3, 4, 0x01, 0);
        TocMsf(head, 4, 0, 0x02, PbpAudioStart);
        if (!plain) for (int i = 0x800; i < 0x900; i++) head[i] = (byte)(i * 37 + 11); // an encrypted header looks like noise
        var data = new MemoryStream();
        for (int b = 0; b < PbpSectors / 16; b++)
        {
            var raw = new byte[16 * CdImage.RawSectorSize];
            for (int k = 0; k < 16; k++) PbpSector(b * 16 + k, disc).CopyTo(raw, k * CdImage.RawSectorSize);
            byte[] packed;
            if (b == 3) packed = raw; // stored: its length says so
            else
            {
                var ms = new MemoryStream();
                using (var z = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(raw);
                packed = ms.ToArray();
            }
            int e = 0x4000 + b * 32;
            BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(e), (uint)data.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(e + 4), (ushort)packed.Length);
            data.Write(packed);
        }
        return [.. head, .. data.ToArray()];
    }

    static byte[] Sfo(string title)
    {
        var key = Encoding.ASCII.GetBytes("TITLE\0");
        var val = Encoding.UTF8.GetBytes(title + "\0");
        var d = new byte[20 + 16 + 8 + 128];
        "\0PSF"u8.CopyTo(d);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(8), 36);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(12), 44);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(16), 1);
        BinaryPrimitives.WriteInt16LittleEndian(d.AsSpan(20), 0);
        BinaryPrimitives.WriteInt16LittleEndian(d.AsSpan(22), 0x0204);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(24), val.Length);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(28), 128);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(32), 0);
        key.CopyTo(d, 36);
        val.CopyTo(d, 44);
        return d;
    }

    /// <summary>An eboot: the PBP header, PARAM.SFO, and DATA.PSAR with one disc or a PSTITLEIMG of several.</summary>
    internal static byte[] Pbp(int discs, bool plain = true)
    {
        var sfo = Sfo("BeamRacer Test Disc");
        const int psar = 0x1000;
        var h = new byte[psar];
        "\0PBP"u8.CopyTo(h);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(4), 0x10000);
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(8), 0x28);
        for (int i = 1; i < 7; i++) BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(8 + i * 4), (uint)(0x28 + sfo.Length));
        BinaryPrimitives.WriteUInt32LittleEndian(h.AsSpan(0x24), psar);
        sfo.CopyTo(h, 0x28);
        if (discs == 1) return [.. h, .. PbpDisc(0, plain)];
        var title = new byte[0x8000];
        "PSTITLEIMG000000"u8.CopyTo(title);
        var body = new MemoryStream();
        body.Write(title);
        for (int d = 0; d < discs; d++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(title.AsSpan(0x200 + d * 4), (uint)body.Length);
            body.Write(PbpDisc(d, plain));
        }
        var all = body.ToArray();
        title.AsSpan(0, 0x400).CopyTo(all);
        return [.. h, .. all];
    }

    static void PbpChecks()
    {
        string dir = Path.Combine(Path.GetTempPath(), "BeamRacer-ps1test-pbp-" + Environment.ProcessId);
        Directory.CreateDirectory(Path.Combine(dir, "SLUS99999"));
        try
        {
            string one = Path.Combine(dir, "SLUS99999", "EBOOT.PBP");
            File.WriteAllBytes(one, Pbp(1));
            using (var cd = CdImage.Open(one))
            {
                Check(cd.Tracks.Count == 2 && cd.Tracks[0].Type == CdTrackType.Mode2 && cd.Tracks[0].Length == PbpAudioStart && cd.Tracks[1].Type == CdTrackType.Audio
                    && cd.Tracks[1].Start == PbpAudioStart && cd.LeadOut == PbpSectors, "eboot: the table of contents (a mode 2 data track, an audio track, the lead-out)");
                var buf = new byte[CdImage.RawSectorSize];
                int differ = 0;
                for (int lba = 0; lba < PbpSectors; lba++)
                    if (!cd.ReadRaw(lba, buf) || !buf.AsSpan().SequenceEqual(PbpSector(lba, 0))) differ++;
                Check(differ == 0, $"eboot: every sector back from its blocks, deflated and stored ({differ} differ)");
                Check(RomFiles.DetectCd(cd) == ConsoleSystem.PlayStation, "eboot: the disc says PlayStation");
            }
            Check(RomFiles.Detect(one) == ConsoleSystem.PlayStation, "eboot: RomFiles.Detect gives the PlayStation");
            Check(CdImage.PbpTitle(one) == "BeamRacer Test Disc", "eboot: the title from PARAM.SFO");
            string two = Path.Combine(dir, "SLUS99999", "TWO.PBP");
            File.WriteAllBytes(two, Pbp(2));
            var (discs, names, _) = NesEmu.EmulatorHost.OpenDiscSet(two);
            var b2 = new byte[CdImage.RawSectorSize];
            bool second = discs.Count == 2 && discs[1].ReadRaw(20, b2) && b2.AsSpan().SequenceEqual(PbpSector(20, 1));
            Check(second && names[1].Name.EndsWith("(Disc 2)", StringComparison.Ordinal) && discs[0].Id != discs[1].Id, "eboot: both discs of a PSTITLEIMG, each its own");
            foreach (var d in discs) d.Dispose();
            string enc = Path.Combine(dir, "SLUS99999", "ENC.PBP");
            File.WriteAllBytes(enc, Pbp(1, plain: false));
            string? why = RefuseOpen(enc);
            Check(why != null && why.Contains("encrypted", StringComparison.Ordinal), $"eboot: an encrypted one refused: {why}");
            var bad = Pbp(1);
            BinaryPrimitives.WriteUInt32LittleEndian(bad.AsSpan(0x1000 + 0x4000 + 5 * 32), 0x7FFFFFF0);
            File.WriteAllBytes(enc, bad);
            why = RefuseOpen(enc);
            Check(why != null && why.Contains("damaged", StringComparison.Ordinal), $"eboot: a block outside the file refused: {why}");
            File.WriteAllBytes(enc, Pbp(1)[..0x20000]);
            why = RefuseOpen(enc);
            Check(why != null && why.Contains("cut short", StringComparison.Ordinal), $"eboot: one cut short refused with a message that says so: {why}");
            // mutated eboots: opened (and every sector read) or refused, nothing else
            var rng = new Random(3);
            var src = Pbp(1);
            int other = 0;
            for (int r = 0; r < 200; r++)
            {
                var a = (byte[])src.Clone();
                int region = rng.Next(3);
                for (int k = 0; k < 1 + rng.Next(8); k++)
                {
                    int at = region == 0 ? rng.Next(0x1100) : region == 1 ? 0x1000 + 0x800 + rng.Next(0x4000) : 0x1000 + 0x100000 + rng.Next(a.Length - 0x101000);
                    a[at] = (byte)rng.Next(256);
                }
                File.WriteAllBytes(enc, a);
                if (RefuseOpen(enc) is { } w && w.StartsWith("OTHER", StringComparison.Ordinal)) { other++; Console.WriteLine("      " + w); }
            }
            Check(other == 0, $"eboot: 200 mutated eboots opened or refused ({other} other)");
        }
        finally { Directory.Delete(dir, true); }
    }

    static string? RefuseOpen(string path)
    {
        try
        {
            using var cd = CdImage.Open(path);
            var buf = new byte[CdImage.RawSectorSize];
            for (int lba = 0; lba < cd.LeadOut; lba++) cd.ReadRaw(lba, buf);
            return null;
        }
        catch (InvalidDataException e) { return e.Message; }
        catch (IOException e) { return e.Message; }
        catch (Exception e) { return "OTHER " + e.GetType().Name + ": " + e.Message; }
    }
}
