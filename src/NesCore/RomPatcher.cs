namespace NesCore;

/// <summary>IPS / UPS / BPS patch application on raw ROM file bytes (iNES header included).</summary>
public static class RomPatcher
{
    public static readonly string[] Extensions = { ".ips", ".ups", ".bps" };

    public static bool IsPatchName(string name)
        => Extensions.Contains(System.IO.Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);

    /// <summary>Largest result <see cref="Apply"/> makes by default (64 MB).</summary>
    public const int DefaultMaxOutput = 0x4000000;

    /// <summary>Detects the format by magic and applies the patch. Throws InvalidDataException on a malformed patch or CRC mismatch, and
    /// on a result larger than <paramref name="maxOutput"/> bytes, checked before the output is allocated (the size UPS and BPS
    /// declare, the furthest write of an IPS patch). Nothing else is thrown for any patch bytes.</summary>
    public static byte[] Apply(byte[] rom, byte[] patch, int maxOutput = DefaultMaxOutput)
    {
        ArgumentNullException.ThrowIfNull(rom);
        ArgumentNullException.ThrowIfNull(patch);
        maxOutput = Math.Clamp(maxOutput, 0, DefaultMaxOutput);
        if (patch.Length >= 5 && patch[0] == 'P' && patch[1] == 'A' && patch[2] == 'T' && patch[3] == 'C' && patch[4] == 'H') return ApplyIps(rom, patch, maxOutput);
        if (patch.Length >= 4 && patch[0] == 'U' && patch[1] == 'P' && patch[2] == 'S' && patch[3] == '1') return ApplyUps(rom, patch, maxOutput);
        if (patch.Length >= 4 && patch[0] == 'B' && patch[1] == 'P' && patch[2] == 'S' && patch[3] == '1') return ApplyBps(rom, patch, maxOutput);
        throw new InvalidDataException("Unknown patch format (expected IPS, UPS or BPS)");
    }

    /// <summary>The size of the result the patch declares (UPS, BPS), or the furthest byte an IPS patch writes (at least the ROM's
    /// size, ignoring a truncation); -1 when the patch is malformed. Cheap: nothing is applied.</summary>
    public static long DeclaredOutputSize(int romLength, byte[] patch)
    {
        ArgumentNullException.ThrowIfNull(patch);
        try
        {
            if (patch.Length >= 5 && patch[0] == 'P' && patch[1] == 'A' && patch[2] == 'T' && patch[3] == 'C' && patch[4] == 'H')
            {
                long size = romLength;
                int pos = 5;
                while (pos + 3 <= patch.Length)
                {
                    if (patch[pos] == 'E' && patch[pos + 1] == 'O' && patch[pos + 2] == 'F') return size;
                    int off = (patch[pos] << 16) | (patch[pos + 1] << 8) | patch[pos + 2];
                    if (pos + 5 > patch.Length) return -1;
                    int len = (patch[pos + 3] << 8) | patch[pos + 4];
                    pos += 5;
                    if (len == 0) { if (pos + 3 > patch.Length) return -1; len = (patch[pos] << 8) | patch[pos + 1]; pos += 3; }
                    else pos += len;
                    size = Math.Max(size, (long)off + len);
                }
                return -1;
            }
            if (patch.Length >= 16 && (patch[0] == 'U' || patch[0] == 'B') && patch[1] == 'P' && patch[2] == 'S' && patch[3] == '1')
            {
                int pos = 4, end = patch.Length - 12;
                ulong a = Varint(patch, ref pos, end), b = Varint(patch, ref pos, end);
                ulong o = patch[0] == 'U' && a != (ulong)romLength && b == (ulong)romLength ? a : b; // UPS applies both ways
                return o > long.MaxValue ? long.MaxValue : (long)o;
            }
        }
        catch (InvalidDataException) { }
        return -1;
    }

    /// <summary>Looks for game.ips/.ups/.bps next to each of <paramref name="romPaths"/> (rooted paths only). Returns the patch path or null.</summary>
    public static string? FindSibling(params string[] romPaths)
    {
        foreach (var rp in romPaths)
        {
            if (string.IsNullOrEmpty(rp) || !System.IO.Path.IsPathRooted(rp)) continue;
            foreach (var ext in Extensions)
            {
                string p = System.IO.Path.ChangeExtension(rp, ext);
                if (File.Exists(p)) return p;
            }
        }
        return null;
    }

    // ------------------------------------------------------------------ IPS
    static byte[] ApplyIps(byte[] rom, byte[] p, int maxOutput)
    {
        var records = new List<(int off, int len, int rle, byte val, int src)>();
        int pos = 5, size = rom.Length;
        int truncate = -1;
        bool eof = false;
        while (pos + 3 <= p.Length)
        {
            if (p[pos] == 'E' && p[pos + 1] == 'O' && p[pos + 2] == 'F')
            {
                pos += 3; eof = true;
                if (pos + 3 <= p.Length) truncate = (p[pos] << 16) | (p[pos + 1] << 8) | p[pos + 2];
                break;
            }
            int off = (p[pos] << 16) | (p[pos + 1] << 8) | p[pos + 2];
            pos += 3;
            if (pos + 2 > p.Length) throw new InvalidDataException("IPS patch is truncated");
            int len = (p[pos] << 8) | p[pos + 1];
            pos += 2;
            if (len == 0)
            {
                if (pos + 3 > p.Length) throw new InvalidDataException("IPS patch is truncated");
                int run = (p[pos] << 8) | p[pos + 1];
                byte v = p[pos + 2];
                pos += 3;
                records.Add((off, run, 1, v, 0));
                size = Math.Max(size, off + run);
                if (size > Math.Max(maxOutput, rom.Length)) throw new InvalidDataException($"IPS patch writes past {maxOutput} bytes");
            }
            else
            {
                if (pos + len > p.Length) throw new InvalidDataException("IPS patch is truncated");
                records.Add((off, len, 0, 0, pos));
                pos += len;
                size = Math.Max(size, off + len);
                if (size > Math.Max(maxOutput, rom.Length)) throw new InvalidDataException($"IPS patch writes past {maxOutput} bytes");
            }
        }
        if (!eof) throw new InvalidDataException("IPS patch has no EOF marker");
        var o = new byte[size];
        Array.Copy(rom, o, rom.Length);
        foreach (var (off, len, rle, val, src) in records)
        {
            if (rle != 0) Array.Fill(o, val, off, len);
            else Array.Copy(p, src, o, off, len);
        }
        if (truncate >= 0 && truncate < o.Length) Array.Resize(ref o, truncate);
        return o;
    }

    // ------------------------------------------------------------------ UPS / BPS helpers
    static ulong Varint(byte[] p, ref int pos, int end)
    {
        ulong data = 0, shift = 1;
        while (true)
        {
            if (pos >= end) throw new InvalidDataException("Patch is truncated");
            byte x = p[pos++];
            if (shift > 1UL << 56) throw new InvalidDataException("Patch number is too large"); // more than 9 digits: past any size
            data += (x & 0x7Ful) * shift;
            if ((x & 0x80) != 0) break;
            shift <<= 7;
            data += shift;
        }
        return data;
    }

    static uint ReadU32(byte[] p, int at) => (uint)(p[at] | (p[at + 1] << 8) | (p[at + 2] << 16) | (p[at + 3] << 24));

    static uint[]? _crcTable;
    public static uint Crc32(ReadOnlySpan<byte> data)
    {
        var t = _crcTable;
        if (t == null)
        {
            t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? (c >> 1) ^ 0xEDB88320u : c >> 1;
                t[i] = c;
            }
            _crcTable = t;
        }
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data) crc = t[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }

    static void CheckPatchCrc(byte[] p)
    {
        if (p.Length < 12) throw new InvalidDataException("Patch is truncated");
        if (Crc32(p.AsSpan(0, p.Length - 4)) != ReadU32(p, p.Length - 4)) throw new InvalidDataException("Patch file is corrupt (patch CRC mismatch)");
    }

    // ------------------------------------------------------------------ UPS
    static byte[] ApplyUps(byte[] rom, byte[] p, int maxOutput)
    {
        CheckPatchCrc(p);
        int end = p.Length - 12, pos = 4;
        ulong inSize = Varint(p, ref pos, end), outSize = Varint(p, ref pos, end);
        uint inCrc = ReadU32(p, p.Length - 12), outCrc = ReadU32(p, p.Length - 8);
        uint romCrc = Crc32(rom);
        // UPS patches are symmetric (XOR): allow applying in reverse.
        if (romCrc != inCrc && romCrc == outCrc) { (inSize, outSize) = (outSize, inSize); (inCrc, outCrc) = (outCrc, inCrc); }
        if (romCrc != inCrc || (ulong)rom.Length != inSize) throw new InvalidDataException("This patch is not for this ROM (UPS input CRC/size mismatch)");
        if (outSize > (ulong)maxOutput) throw new InvalidDataException($"UPS output size {outSize} is past {maxOutput} bytes");
        var o = new byte[(int)outSize];
        Array.Copy(rom, o, Math.Min(rom.Length, o.Length));
        long op = 0, span = Math.Max(o.Length, rom.Length); // the XOR runs cover the larger of input and output
        while (pos < end)
        {
            ulong skip = Varint(p, ref pos, end);
            if (skip > (ulong)span) throw new InvalidDataException("UPS patch skips past the data");
            op += (long)skip;
            if (op > span) throw new InvalidDataException("UPS patch skips past the data");
            while (true)
            {
                if (pos >= end) throw new InvalidDataException("UPS patch is truncated");
                byte x = p[pos++];
                if (op < o.Length) o[op] ^= x;
                op++;
                if (x == 0) break;
            }
        }
        if (Crc32(o) != outCrc) throw new InvalidDataException("UPS output CRC mismatch (wrong ROM or bad patch)");
        return o;
    }

    // ------------------------------------------------------------------ BPS
    static byte[] ApplyBps(byte[] rom, byte[] p, int maxOutput)
    {
        CheckPatchCrc(p);
        int end = p.Length - 12, pos = 4;
        ulong srcSize = Varint(p, ref pos, end), dstSize = Varint(p, ref pos, end), metaSize = Varint(p, ref pos, end);
        if (metaSize > (ulong)(end - pos)) throw new InvalidDataException("BPS patch is truncated");
        pos += (int)metaSize;
        uint srcCrc = ReadU32(p, p.Length - 12), dstCrc = ReadU32(p, p.Length - 8);
        if ((ulong)rom.Length != srcSize || Crc32(rom) != srcCrc) throw new InvalidDataException("This patch is not for this ROM (BPS source CRC/size mismatch)");
        if (dstSize > (ulong)maxOutput) throw new InvalidDataException($"BPS output size {dstSize} is past {maxOutput} bytes");
        var o = new byte[(int)dstSize];
        int op = 0;
        long srcRel = 0, dstRel = 0;
        while (pos < end)
        {
            ulong data = Varint(p, ref pos, end);
            int cmd = (int)(data & 3);
            if ((data >> 2) >= (ulong)(o.Length - op)) throw new InvalidDataException("BPS patch writes past the output size");
            int len = (int)(data >> 2) + 1;
            switch (cmd)
            {
                case 0: // SourceRead
                    for (int i = 0; i < len; i++, op++) o[op] = op < rom.Length ? rom[op] : (byte)0;
                    break;
                case 1: // TargetRead
                    if (pos + len > end) throw new InvalidDataException("BPS patch is truncated");
                    Array.Copy(p, pos, o, op, len); pos += len; op += len;
                    break;
                case 2: // SourceCopy
                {
                    ulong d = Varint(p, ref pos, end);
                    if ((d >> 1) > (ulong)rom.Length + (ulong)o.Length) throw new InvalidDataException("BPS SourceCopy out of range");
                    srcRel += (d & 1) != 0 ? -(long)(d >> 1) : (long)(d >> 1);
                    for (int i = 0; i < len; i++, op++, srcRel++)
                    {
                        if (srcRel < 0 || srcRel >= rom.Length) throw new InvalidDataException("BPS SourceCopy out of range");
                        o[op] = rom[srcRel];
                    }
                    break;
                }
                default: // TargetCopy
                {
                    ulong d = Varint(p, ref pos, end);
                    if ((d >> 1) > (ulong)o.Length) throw new InvalidDataException("BPS TargetCopy out of range");
                    dstRel += (d & 1) != 0 ? -(long)(d >> 1) : (long)(d >> 1);
                    for (int i = 0; i < len; i++, op++, dstRel++)
                    {
                        if (dstRel < 0 || dstRel >= op) throw new InvalidDataException("BPS TargetCopy out of range");
                        o[op] = o[dstRel];
                    }
                    break;
                }
            }
        }
        if (op != o.Length) throw new InvalidDataException("BPS patch did not fill the output");
        if (Crc32(o) != dstCrc) throw new InvalidDataException("BPS output CRC mismatch (wrong ROM or bad patch)");
        return o;
    }
}
