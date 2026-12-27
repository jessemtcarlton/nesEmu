using System.IO.Compression;
using AtariCore;
using NesCore.Media;

// The Atari 400/800/XL/XE: a KryoFlux flux dump of the boot8 disk, written here (FM, the 810's complemented data, two turns
// a track with index marks), opened from a zip as the disk it holds.
static partial class CoreTest
{
    const int FluxHalfCell = 96; // sample clock ticks in half a bit cell (4 µs at the KryoFlux's 24 MHz)

    /// <summary>One track as FM half cells (1: a flux transition): gaps, the ID and data fields of 18 sectors in the 810's
    /// interleave, each data byte complemented as the drive writes it; <paramref name="badCrc"/> spoils one sector's data CRC.</summary>
    static List<byte> FluxTrackCells(byte[] atr, int track, int badCrc)
    {
        var cells = new List<byte>();
        void Byte(int data, int clock = 0xFF)
        {
            for (int i = 7; i >= 0; i--) { cells.Add((byte)(clock >> i & 1)); cells.Add((byte)(data >> i & 1)); }
        }
        int Crc(IEnumerable<byte> bytes)
        {
            int crc = 0xFFFF;
            foreach (byte b in bytes) { crc ^= b << 8; for (int k = 0; k < 8; k++) crc = (crc & 0x8000) != 0 ? (crc << 1 ^ 0x1021) & 0xFFFF : crc << 1 & 0xFFFF; }
            return crc;
        }
        for (int i = 0; i < 40; i++) Byte(0xFF);
        foreach (int s in (int[])[1, 3, 5, 7, 9, 11, 13, 15, 17, 2, 4, 6, 8, 10, 12, 14, 16, 18])
        {
            for (int i = 0; i < 6; i++) Byte(0);
            byte[] id = [0xFE, (byte)track, 0, (byte)s, 0];
            Byte(0xFE, 0xC7);
            foreach (byte b in id.AsSpan(1)) Byte(b);
            int c = Crc(id); Byte(c >> 8); Byte(c & 0xFF);
            for (int i = 0; i < 11; i++) Byte(0xFF);
            for (int i = 0; i < 6; i++) Byte(0);
            var data = new List<byte> { 0xFB };
            data.AddRange(atr.AsSpan(16 + (track * 18 + s - 1) * 128, 128).ToArray().Select(b => (byte)~b));
            Byte(0xFB, 0xC7);
            foreach (byte b in data.Skip(1)) Byte(b);
            int dc = Crc(data) ^ (track * 18 + s == badCrc ? 0x1234 : 0); Byte(dc >> 8); Byte(dc & 0xFF);
            for (int i = 0; i < 17; i++) Byte(0xFF);
        }
        while (cells.Count < 52000) Byte(0xFF);
        return cells;
    }

    /// <summary>The track as a KryoFlux stream: two turns of flux values, an index block at the start of each turn and after the
    /// last, the end-of-stream and end-of-file blocks.</summary>
    static byte[] FluxStream(List<byte> cells)
    {
        var s = new List<byte>();
        int pos = 0;
        void Index()
        {
            s.AddRange([0x0D, 0x02, 12, 0]);
            s.AddRange(BitConverter.GetBytes(pos)); s.AddRange(new byte[8]);
        }
        Index();
        for (int turn = 0; turn < 2; turn++)
        {
            int run = 0;
            foreach (byte c in cells)
            {
                run++;
                if (c == 0) continue;
                int v = run * FluxHalfCell;
                run = 0;
                if (v >= 0x0E && v <= 0xFF) { s.Add((byte)v); pos += 1; }
                else { s.Add((byte)(v >> 8)); s.Add((byte)v); pos += 2; }
            }
            Index();
        }
        s.AddRange([0x0D, 0x03, 8, 0]); s.AddRange(BitConverter.GetBytes(pos)); s.AddRange(new byte[4]);
        s.AddRange([0x0D, 0x0D, 0, 0]);
        return [.. s];
    }

    static byte[] FluxZip(byte[] atr, int badCrc)
    {
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            for (int t = 0; t < 40; t++)
            {
                using var e = z.CreateEntry($"{t:D2}.0.raw").Open();
                e.Write(FluxStream(FluxTrackCells(atr, t, badCrc)));
            }
        return ms.ToArray();
    }

    static void Atari8Flux()
    {
        const string sys = "Atari 8-bit";
        var atr = Boot8Atr();
        const int bad = 30; // a sector the boot does not read
        var zip = FluxZip(atr, bad);
        var content = Atari8Content.Open(zip, "boot8 flux.zip");
        var image = content.Media is { Count: > 0 } set ? set[0] : null;
        var disk = image == null ? null : AtariDisk.Open(image);
        bool same = disk != null, crcBad = false;
        var buf = new byte[128];
        for (int s = 1; disk != null && s <= 720; s++)
        {
            var r = disk.Read(s, buf, 0);
            if (s == bad) { crcBad = !r.Ok && (r.Fdc & 0x08) != 0; continue; }
            if (!r.Ok || !buf.AsSpan().SequenceEqual(atr.AsSpan(16 + (s - 1) * 128, 128))) same = false;
        }
        Check(same, $"{sys}: a KryoFlux dump (FM, complemented data) decodes to the disk's 720 sectors");
        Check(crcBad, $"{sys}: a flux dump's sector whose data CRC fails on every turn reads as a CRC error (08h)");
        var m = new Atari8(Atari8Model.Xl) { SampleRate = 48000 };
        content.LoadInto(m);
        Run8(m, 300);
        Check(m.Ram[0x681] == 1 && m.Ram[0x680] == 1, $"{sys}: the flux dump boots from its zip and reads sector 4 (status {m.Ram[0x680]}, runs {m.Ram[0x681]})");
    }
}
