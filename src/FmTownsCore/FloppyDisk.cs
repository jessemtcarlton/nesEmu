using System.Buffers.Binary;

namespace FmTownsCore;

/// <summary>One sector of a floppy as the controller sees it: its ID field (C, H, R, N), where its data lives in the image
/// bytes, and the status a .d88 file records for it.</summary>
public readonly record struct FloppySector(byte C, byte H, byte R, byte N, int Offset, int Size, bool Deleted, byte Status);

/// <summary>
/// A floppy disk image laid out as tracks of sectors, over the image's own bytes (so writes go through the media layer's
/// overlay at the sector's offset). Formats: .d88 / .d77 (the common PC-98 / FM-series track image: a 2B0h-byte header with
/// write-protect flag, media type and 164 track offsets, then per sector a 16-byte header C H R N, sector count, density,
/// deleted mark, status and data size), and raw sector images (.hdm and .img / .xdf by size: 1 232 KB 2HD 77 x 2 x 8 x 1024,
/// 1 440 KB 80 x 2 x 18 x 512, 1 200 KB 80 x 2 x 15 x 512, 720 KB 80 x 2 x 9 x 512, 640 KB 80 x 2 x 8 x 512).
/// </summary>
public sealed class FloppyDisk
{
    /// <summary>Tracks by cylinder x 2 + head.</summary>
    public readonly FloppySector[][] Tracks;
    /// <summary>The disk is a high-density (2HD) disk.</summary>
    public bool HighDensity { get; }
    /// <summary>The image says the disk is write-protected.</summary>
    public bool WriteProtected { get; }
    /// <summary>Cylinders on the disk.</summary>
    public int Cylinders { get; }

    FloppyDisk(FloppySector[][] tracks, bool hd, bool wp, int cylinders)
    {
        Tracks = tracks;
        HighDensity = hd;
        WriteProtected = wp;
        Cylinders = cylinders;
    }

    /// <summary>The sectors of cylinder <paramref name="cyl"/>, head <paramref name="head"/> (empty when there is no such track).</summary>
    public FloppySector[] Track(int cyl, int head)
    {
        int i = cyl * 2 + head;
        return (uint)i < (uint)Tracks.Length ? Tracks[i] : [];
    }

    /// <summary>Reads an image; <see cref="InvalidDataException"/> when the bytes are not a floppy image this core knows.</summary>
    public static FloppyDisk Parse(byte[] data, string fileName)
    {
        ArgumentNullException.ThrowIfNull(data);
        string ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        if (ext is ".d88" or ".d77" or ".88d" || LooksLikeD88(data)) return ParseD88(data);
        return ParseRaw(data);
    }

    static bool LooksLikeD88(byte[] d)
    {
        if (d.Length < 0x2B0) return false;
        long size = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(0x1C));
        uint first = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(0x20));
        return size <= d.Length && size >= 0x2B0 && first is >= 0x20 and <= 0x2B0 && (first == 0x2B0 || first == 0x2A0 || first == 0x290);
    }

    static FloppyDisk ParseD88(byte[] d)
    {
        if (d.Length < 0x2B0) throw new InvalidDataException("Floppy image too short for a .d88 header");
        bool wp = (d[0x1A] & 0x10) != 0;
        bool hd = d[0x1B] == 0x20;
        long size = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(0x1C));
        if (size > d.Length || size < 0x20) size = d.Length;
        var tracks = new FloppySector[164][];
        int maxCyl = 0;
        for (int t = 0; t < 164; t++)
        {
            long off = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(0x20 + 4 * t));
            if (off == 0 || off >= size) { tracks[t] = []; continue; }
            var list = new List<FloppySector>();
            int count = -1;
            while (off + 16 <= size && (count < 0 || list.Count < count))
            {
                int c = d[off], h = d[off + 1], r = d[off + 2], n = d[off + 3];
                int nsec = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan((int)off + 4));
                bool deleted = d[off + 7] != 0;
                byte status = d[off + 8];
                int dsize = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan((int)off + 14));
                if (count < 0) count = Math.Clamp(nsec, 1, 64);
                if (off + 16 + dsize > size) break;
                list.Add(new FloppySector((byte)c, (byte)h, (byte)r, (byte)n, (int)off + 16, dsize, deleted, status));
                off += 16 + dsize;
            }
            tracks[t] = [.. list];
            if (list.Count > 0) maxCyl = Math.Max(maxCyl, t / 2 + 1);
        }
        return new FloppyDisk(tracks, hd, wp, maxCyl);
    }

    static FloppyDisk ParseRaw(byte[] d)
    {
        (int cyls, int secs, int bytes, bool hd) = d.Length switch
        {
            1261568 => (77, 8, 1024, true),
            1474560 => (80, 18, 512, true),
            1228800 => (80, 15, 512, true),
            737280 => (80, 9, 512, false),
            655360 => (80, 8, 512, false),
            _ => throw new InvalidDataException($"Unknown floppy image size ({d.Length} bytes): expected a .d88 or a 1.2 MB / 1.44 MB / 720 KB / 640 KB sector image"),
        };
        int n = bytes switch { 128 => 0, 256 => 1, 512 => 2, _ => 3 };
        var tracks = new FloppySector[cyls * 2][];
        int off = 0;
        for (int c = 0; c < cyls; c++)
        {
            for (int h = 0; h < 2; h++)
            {
                var t = new FloppySector[secs];
                for (int s = 0; s < secs; s++)
                {
                    t[s] = new FloppySector((byte)c, (byte)h, (byte)(s + 1), (byte)n, off, bytes, false, 0);
                    off += bytes;
                }
                tracks[c * 2 + h] = t;
            }
        }
        return new FloppyDisk(tracks, hd, false, cyls);
    }
}
