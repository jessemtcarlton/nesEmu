namespace NesCore;

/// <summary>
/// .fds / .qd parsing and conversion between the compact block format (65500 bytes per side: no gaps, no CRC)
/// and the raw byte stream the drive reads (gap, 0x80 start mark, block, CRC16 lo/hi, gap...).
/// </summary>
public static class FdsDisk
{
    public const int SideSize = 65500;
    public const int FirstGap = 3538;   // 28300 bits
    public const int BlockGap = 122;    // 976 bits
    public const int MinRawSize = 0x12000;

    /// <summary>True for an fwNES "FDS\x1A" header.</summary>
    public static bool HasHeader(byte[] d) => d.Length >= 16 && d[0] == 'F' && d[1] == 'D' && d[2] == 'S' && d[3] == 0x1A;

    static bool HvcAt(byte[] d, int o)
    {
        const string Sig = "*NINTENDO-HVC*";
        if (d.Length < o + 15 + 0x40 || d[o] != 1) return false;
        for (int i = 0; i < Sig.Length; i++) if (d[o + 1 + i] != Sig[i]) return false;
        return true;
    }
    /// <summary>A raw disk image (side starts with the 0x01 "*NINTENDO-HVC*" block) preceded by a 16-byte junk header (e.g. a ".nes"-named FDS conversion).</summary>
    static bool RawWithJunkHeader(byte[] d) => !HasHeader(d) && !(d.Length >= 4 && d[0] == 'N' && d[1] == 'E' && d[2] == 'S' && d[3] == 0x1A) && !HvcAt(d, 0) && HvcAt(d, 16);

    public static bool LooksLikeDisk(byte[] d, string? name)
    {
        if (HasHeader(d)) return true;
        if (d.Length >= 4 && d[0] == 'N' && d[1] == 'E' && d[2] == 'S' && d[3] == 0x1A) return false;
        if (HvcAt(d, 0) || RawWithJunkHeader(d)) return true;
        var ext = System.IO.Path.GetExtension(name ?? "").ToLowerInvariant();
        return ext == ".fds" || ext == ".qd";
    }

    /// <summary>Splits an .fds (optionally headered) or .qd (65536-byte sides) image into 65500-byte sides.</summary>
    public static byte[][] ParseSides(byte[] d)
    {
        int off = HasHeader(d) || RawWithJunkHeader(d) ? 16 : 0;
        int len = d.Length - off;
        int stride = SideSize;
        if (!HasHeader(d) && len % SideSize != 0 && len % 65536 == 0) stride = 65536;
        int n = HasHeader(d) && d[4] > 0 && d[4] * SideSize <= len + SideSize - 1 ? d[4] : Math.Max(1, (len + stride - 1) / stride);
        if (len <= 0) throw new InvalidDataException("Empty FDS image");
        var sides = new byte[n][];
        for (int i = 0; i < n; i++)
        {
            sides[i] = new byte[SideSize];
            int start = off + i * stride;
            if (stride == 65536 && QdHasCrcs(d, start)) QdToCompact(d, start, sides[i]);
            else if (start < d.Length) Array.Copy(d, start, sides[i], 0, Math.Min(SideSize, d.Length - start));
        }
        return sides;
    }

    /// <summary>A .qd side keeps each block's two CRC bytes: block 2 then starts at 58 instead of 56.</summary>
    static bool QdHasCrcs(byte[] d, int start) => HvcAt(d, start) && start + 58 < d.Length && d[start + 58] == 2 && d[start + 56] != 2;

    /// <summary>Copies a .qd side's blocks into the compact layout, dropping the CRC after each block.</summary>
    static void QdToCompact(byte[] d, int start, byte[] side)
    {
        int end = Math.Min(d.Length, start + 65536), p = start, o = 0;
        bool Copy(int len)
        {
            if (len <= 0 || p + len > end || o + len > side.Length) return false;
            Array.Copy(d, p, side, o, len);
            p += len + 2; o += len;
            return true;
        }
        if (!Copy(56) || p >= end || d[p] != 2 || !Copy(2)) return;
        while (p + 16 <= end && d[p] == 3)
        {
            int size = d[p + 13] | (d[p + 14] << 8);
            if (!Copy(16) || p >= end || d[p] != 4 || !Copy(1 + size)) return;
        }
    }

    /// <summary>Builds an .fds file (with the 16-byte header) from sides.</summary>
    public static byte[] Join(byte[][] sides, bool header = true)
    {
        int o = header ? 16 : 0;
        var r = new byte[o + sides.Length * SideSize];
        if (header) { r[0] = (byte)'F'; r[1] = (byte)'D'; r[2] = (byte)'S'; r[3] = 0x1A; r[4] = (byte)sides.Length; }
        for (int i = 0; i < sides.Length; i++) Array.Copy(sides[i], 0, r, o + i * SideSize, SideSize);
        return r;
    }

    /// <summary>CRC-16 as computed by the disk drive (poly 0x8408, bit-serial LSB first).</summary>
    public static ushort Crc(ushort crc, byte value)
    {
        crc ^= value;
        for (int i = 0; i < 8; i++) crc = (ushort)((crc & 1) != 0 ? (crc >> 1) ^ 0x8408 : crc >> 1);
        return crc;
    }

    /// <summary>Computes the raw size needed for the given compact sides.</summary>
    public static int RawSizeFor(byte[][] sides)
    {
        int max = MinRawSize;
        foreach (var s in sides) max = Math.Max(max, ToRaw(s, 0, null).Length);
        return max;
    }

    /// <summary>Converts a compact side into the raw drive stream (rawSize bytes; null = natural length + slack).</summary>
    public static byte[] ToRaw(byte[] side, int rawSize, byte[]? dest)
    {
        var o = new List<byte>(rawSize > 0 ? rawSize : 0x13000);
        for (int i = 0; i < FirstGap; i++) o.Add(0);
        int p = 0;
        void Block(int len)
        {
            if (p + len > side.Length) len = Math.Max(0, side.Length - p);
            o.Add(0x80);
            ushort crc = 0;
            for (int i = 0; i < len; i++) { byte b = side[p + i]; o.Add(b); crc = Crc(crc, b); }
            // append CRC so that running the check over data + crc yields 0
            o.Add((byte)crc); o.Add((byte)(crc >> 8));
            for (int i = 0; i < BlockGap; i++) o.Add(0);
            p += len;
        }
        if (side[0] == 1)
        {
            Block(56);
            if (side[p] == 2)
            {
                Block(2);
                // every file block pair, including "hidden" files past the count in block 2 (copy protection, custom loaders)
                while (p + 16 <= side.Length && side[p] == 3)
                {
                    int size = side[p + 13] | (side[p + 14] << 8);
                    Block(16);
                    if (p < side.Length && side[p] == 4) Block(1 + size); else break;
                }
            }
        }
        if (rawSize <= 0) { for (int i = 0; i < 4096; i++) o.Add(0); return o.ToArray(); }
        var raw = dest ?? new byte[rawSize];
        int n = Math.Min(o.Count, rawSize);
        o.CopyTo(0, raw, 0, n);
        return raw;
    }

    /// <summary>Converts a raw stream back to a compact 65500-byte side (stops at the first malformed block).</summary>
    public static byte[] FromRaw(byte[] raw, int start, int rawSize)
    {
        var side = new byte[SideSize];
        int o = 0, p = start, end = start + rawSize;
        bool Block(int expectType, out int len)
        {
            len = 0;
            while (p < end && raw[p] == 0) p++;
            if (p + 1 >= end || raw[p] != 0x80) return false;
            int type = raw[p + 1];
            if (expectType == 4 ? type != 4 : type != expectType) return false;
            len = type switch { 1 => 56, 2 => 2, 3 => 16, _ => -1 };
            if (len < 0) len = _pendingFile + 1;
            if (p + 1 + len > end || o + len > SideSize) return false;
            Array.Copy(raw, p + 1, side, o, len);
            o += len;
            p += 1 + len + 2;
            return true;
        }
        _pendingFile = 0;
        if (!Block(1, out _)) return side;
        if (!Block(2, out _)) return side;
        // hidden files past the count in block 2 are kept too
        while (true)
        {
            if (!Block(3, out _)) break;
            _pendingFile = side[o - 3] | (side[o - 2] << 8);
            if (!Block(4, out _)) break;
        }
        return side;
    }
    [ThreadStatic] static int _pendingFile;
}
