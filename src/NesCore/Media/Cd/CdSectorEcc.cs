namespace NesCore.Media;

/// <summary>
/// The error detection and correction fields of a CD-ROM sector as ECMA-130 (2nd edition, 1996) defines them: the EDC, a 32-bit
/// CRC with the polynomial (x^16 + x^15 + x^2 + 1)(x^16 + x^2 + x + 1) over the sync, header and user data, stored least
/// significant byte first; and the P and Q parity of the Reed-Solomon product code (annex A), over GF(2^8) with the field
/// polynomial x^8 + x^4 + x^3 + x^2 + 1. The 2340 bytes from the header on are 1170 words, each word two independent byte
/// planes; P covers 43 columns of 24 words (26 with its two parity words), Q 26 diagonals of 43 words (45 with parity). A CHD
/// leaves out the sync and the parity of sectors whose parity it can make again; this puts them back.
/// </summary>
public static class CdSectorEcc
{
    static readonly byte[] Exp = new byte[512], Log = new byte[256];
    static readonly uint[] EdcTable = new uint[256];

    static CdSectorEcc()
    {
        int x = 1;
        for (int i = 0; i < 255; i++)
        {
            Exp[i] = (byte)x; Log[x] = (byte)i;
            x <<= 1;
            if ((x & 0x100) != 0) x ^= 0x11D;
        }
        for (int i = 255; i < 512; i++) Exp[i] = Exp[i - 255];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? c >> 1 ^ 0xD8018001 : c >> 1; // the polynomial, bit-reversed
            EdcTable[i] = c;
        }
    }

    /// <summary>The EDC over <paramref name="data"/> (mode 1: bytes 0-2063, stored at 2064).</summary>
    public static uint Edc(ReadOnlySpan<byte> data)
    {
        uint c = 0;
        foreach (byte b in data) c = c >> 8 ^ EdcTable[(c ^ b) & 0xFF];
        return c;
    }

    /// <summary>Writes the sync pattern (00h, ten FFh, 00h) at the start of a raw sector.</summary>
    public static void WriteSync(Span<byte> sector)
    {
        sector[0] = 0;
        sector[1..11].Fill(0xFF);
        sector[11] = 0;
    }

    /// <summary>
    /// Computes the P parity (bytes 2076-2247) and Q parity (2248-2351) of a 2352-byte sector from its bytes 12-2075, as they
    /// are (a mode 1 sector: header, user data, EDC, the eight zero bytes).
    /// </summary>
    public static void WriteParity(Span<byte> sector)
    {
        if (sector.Length < CdImage.RawSectorSize) throw new ArgumentException("A raw sector needs 2352 bytes", nameof(sector));
        var s = sector[12..];
        for (int plane = 0; plane < 2; plane++)
        {
            // P: 43 columns, word 43 * m + column for m = 0..23, parity at m = 24 and 25
            for (int col = 0; col < 43; col++)
            {
                int s0 = 0, s1 = 0;
                for (int m = 0; m < 24; m++)
                {
                    int v = s[2 * (43 * m + col) + plane];
                    s0 ^= v; s1 ^= Mul(v, 25 - m);
                }
                Solve(s0, s1, out byte p, out byte q);
                s[2 * (43 * 24 + col) + plane] = p;
                s[2 * (43 * 25 + col) + plane] = q;
            }
            // Q: 26 diagonals, word (44 * m + 43 * diagonal) mod 1118 for m = 0..42, parity at words 1118 + d and 1144 + d
            for (int d = 0; d < 26; d++)
            {
                int s0 = 0, s1 = 0;
                for (int m = 0; m < 43; m++)
                {
                    int v = s[2 * ((44 * m + 43 * d) % 1118) + plane];
                    s0 ^= v; s1 ^= Mul(v, 44 - m);
                }
                Solve(s0, s1, out byte p, out byte q);
                s[2 * (1118 + d) + plane] = p;
                s[2 * (1144 + d) + plane] = q;
            }
        }
    }

    /// <summary>
    /// Puts back what a CHD leaves out of a mode 1 sector: the sync pattern and the P / Q parity (the header, data and EDC are
    /// stored).
    /// </summary>
    public static void Regenerate(Span<byte> sector)
    {
        WriteSync(sector);
        WriteParity(sector);
    }

    // a value times alpha^e
    static int Mul(int v, int e) => v == 0 ? 0 : Exp[Log[v] + e];

    // the two parity symbols p (weight alpha^1) and q (weight 1) that make both syndromes zero:
    // p + q = s0 and alpha * p + q = s1, so p = (s0 + s1) / (alpha + 1) and q = s0 + p
    static void Solve(int s0, int s1, out byte p, out byte q)
    {
        int sum = s0 ^ s1;
        p = sum == 0 ? (byte)0 : Exp[(Log[sum] - Log[3] + 255) % 255]; // alpha + 1 = 3
        q = (byte)(s0 ^ p);
    }
}
