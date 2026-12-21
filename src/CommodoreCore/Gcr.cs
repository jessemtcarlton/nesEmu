namespace CommodoreCore;

/// <summary>
/// The 1541's group code recording: every 4-bit nybble is written to the disk as a 5-bit code chosen so that the bit stream
/// never holds more than two zero bits in a row (the drive's clock recovery needs a flux change at least every third cell) and
/// never ten one bits in a row except in a sync mark. A sector is two blocks, each behind a sync mark of 40 one bits: the header
/// block (08h, checksum, sector, track, ID2, ID1, 0Fh, 0Fh: 8 bytes, 10 on disk) and the data block (07h, 256 bytes, checksum,
/// 00h, 00h: 260 bytes, 325 on disk), with gaps of 55h between them. The tracks are written at four bit rates ("speed zones"):
/// the outer tracks are longer, so they hold more sectors. Layout and tables from "Inside Commodore DOS" and the D64 / G64 format
/// descriptions (docs/cleanroom/COMMODORE-DRIVE.md).
/// </summary>
public static class Gcr
{
    /// <summary>The 5-bit code of each nybble.</summary>
    public static readonly byte[] Encode4To5 = [0x0A, 0x0B, 0x12, 0x13, 0x0E, 0x0F, 0x16, 0x17, 0x09, 0x19, 0x1A, 0x1B, 0x0D, 0x1D, 0x1E, 0x15];

    /// <summary>The nybble of each 5-bit code, or 0xFF for the 16 codes that are not GCR.</summary>
    public static readonly byte[] Decode5To4 = BuildDecode();

    static byte[] BuildDecode()
    {
        var t = new byte[32];
        Array.Fill(t, (byte)0xFF);
        for (int i = 0; i < 16; i++) t[Encode4To5[i]] = (byte)i;
        return t;
    }

    /// <summary>Bytes on one revolution of a track in each speed zone (0 = the inner tracks, 250 000 bits a second; 3 = the
    /// outer tracks, 307 692) at 300 rpm: the drive's 16 MHz clock divided by 16, 15, 14 or 13, then by 4, over 1/5 second.</summary>
    public static readonly int[] TrackCapacity = [6250, 6666, 7142, 7692];

    /// <summary>The largest track kept for one revolution (G64's usual maximum is 7928; NIB dumps can be a little longer).</summary>
    public const int MaxTrackBytes = 8192;

    /// <summary>The speed zone the 1541 formats a track in (tracks 1-17: 3, 18-24: 2, 25-30: 1, 31 and up: 0).</summary>
    public static int Zone(int track) => track <= 17 ? 3 : track <= 24 ? 2 : track <= 30 ? 1 : 0;

    /// <summary>Encodes 4 bytes into 5 GCR bytes.</summary>
    public static void EncodeGroup(ReadOnlySpan<byte> four, Span<byte> five)
    {
        ulong bits = 0;
        for (int i = 0; i < 4; i++) bits = bits << 10 | (uint)Encode4To5[four[i] >> 4] << 5 | Encode4To5[four[i] & 15];
        for (int i = 4; i >= 0; i--) { five[i] = (byte)bits; bits >>= 8; }
    }

    /// <summary>Decodes 5 GCR bytes into 4; false when a code is not GCR (the bytes are still filled, bad nybbles as 0).</summary>
    public static bool DecodeGroup(ReadOnlySpan<byte> five, Span<byte> four)
    {
        ulong bits = 0;
        for (int i = 0; i < 5; i++) bits = bits << 8 | five[i];
        bool ok = true;
        for (int i = 3; i >= 0; i--)
        {
            byte lo = Decode5To4[(int)(bits & 31)], hi = Decode5To4[(int)(bits >> 5 & 31)];
            bits >>= 10;
            if (lo == 0xFF || hi == 0xFF) ok = false;
            four[i] = (byte)((hi & 15) << 4 | (lo & 15));
        }
        return ok;
    }

    /// <summary>Encodes a whole block (its length a multiple of 4) into 5/4 as many GCR bytes.</summary>
    public static void Encode(ReadOnlySpan<byte> plain, Span<byte> gcr)
    {
        for (int i = 0, o = 0; i + 4 <= plain.Length; i += 4, o += 5) EncodeGroup(plain.Slice(i, 4), gcr.Slice(o, 5));
    }

    /// <summary>Decodes GCR bytes (a multiple of 5) into 4/5 as many; false when any code is not GCR.</summary>
    public static bool Decode(ReadOnlySpan<byte> gcr, Span<byte> plain)
    {
        bool ok = true;
        for (int i = 0, o = 0; i + 5 <= gcr.Length; i += 5, o += 4) ok &= DecodeGroup(gcr.Slice(i, 5), plain.Slice(o, 4));
        return ok;
    }

    /// <summary>Sync mark bytes the 1541 writes before each block (40 one bits).</summary>
    public const int SyncBytes = 5;
    /// <summary>The gap between a header block and its data block (bytes of 55h).</summary>
    public const int HeaderGap = 9;
    /// <summary>A header block on disk.</summary>
    public const int HeaderGcrBytes = 10;
    /// <summary>A data block on disk.</summary>
    public const int DataGcrBytes = 325;

    /// <summary>The 8 bytes of a sector's header block (before GCR): 08h, the checksum (XOR of sector, track and the two ID
    /// bytes), sector, track, ID2, ID1, 0Fh, 0Fh.</summary>
    public static void HeaderBlock(Span<byte> h, int track, int sector, byte id1, byte id2)
    {
        h[0] = 0x08;
        h[2] = (byte)sector; h[3] = (byte)track; h[4] = id2; h[5] = id1;
        h[1] = (byte)(h[2] ^ h[3] ^ h[4] ^ h[5]);
        h[6] = h[7] = 0x0F;
    }

    /// <summary>The 260 bytes of a data block (before GCR): 07h, the sector, the XOR of its bytes, 00h, 00h.</summary>
    public static void DataBlock(Span<byte> d, ReadOnlySpan<byte> sector)
    {
        d[0] = 0x07;
        byte sum = 0;
        for (int i = 0; i < 256; i++) { d[1 + i] = sector[i]; sum ^= sector[i]; }
        d[257] = sum; d[258] = d[259] = 0;
    }
}
