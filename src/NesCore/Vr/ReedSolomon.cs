namespace NesCore.Vr;

/// <summary>
/// Reed-Solomon codes over GF(256) with the QR code's field polynomial (x^8 + x^4 + x^3 + x^2 + 1, 0x11D) and generator roots
/// alpha^0 .. alpha^(n-1): <see cref="Encode"/> computes the error correction codewords, <see cref="Correct"/> finds and fixes up
/// to n/2 wrong codewords (syndromes, Berlekamp-Massey, Chien search, Forney).
/// </summary>
public static class ReedSolomon
{
    static readonly byte[] Exp = new byte[512];
    static readonly byte[] Log = new byte[256];

#pragma warning disable CA1810 // the tables are computed, not constant: a static constructor is the clear way
    static ReedSolomon()
#pragma warning restore CA1810
    {
        int x = 1;
        for (int i = 0; i < 255; i++)
        {
            Exp[i] = (byte)x;
            Log[x] = (byte)i;
            x <<= 1;
            if (x >= 256) x ^= 0x11D;
        }
        for (int i = 255; i < 512; i++) Exp[i] = Exp[i - 255];
    }

    static byte Mul(int a, int b) => a == 0 || b == 0 ? (byte)0 : Exp[Log[a] + Log[b]];
    static byte Div(int a, int b) => a == 0 ? (byte)0 : Exp[Log[a] + 255 - Log[b]];
    static byte Pow(int i) => Exp[((i % 255) + 255) % 255];

    /// <summary>The <paramref name="ecCount"/> error correction codewords of <paramref name="data"/>.</summary>
    public static byte[] Encode(ReadOnlySpan<byte> data, int ecCount)
    {
        // generator: product of (x - alpha^i), highest power first
        var gen = new byte[ecCount + 1];
        gen[0] = 1;
        for (int i = 0; i < ecCount; i++)
        {
            for (int j = i + 1; j >= 1; j--) gen[j] = (byte)(gen[j] ^ Mul(gen[j - 1], Pow(i)));
        }
        var rem = new byte[ecCount];
        foreach (byte d in data)
        {
            byte f = (byte)(d ^ rem[0]);
            Array.Copy(rem, 1, rem, 0, ecCount - 1);
            rem[ecCount - 1] = 0;
            for (int j = 0; j < ecCount; j++) rem[j] ^= Mul(gen[j + 1], f);
        }
        return rem;
    }

    /// <summary>Corrects <paramref name="block"/> (data then <paramref name="ecCount"/> error correction codewords, first
    /// codeword = highest power) in place; false when it has more errors than the code can fix.</summary>
    public static bool Correct(byte[] block, int ecCount)
    {
        ArgumentNullException.ThrowIfNull(block);
        int n = block.Length;
        if (ecCount <= 0 || ecCount >= n || n > 255) return false;
        var syn = new byte[ecCount];
        bool clean = true;
        for (int i = 0; i < ecCount; i++)
        {
            int s = 0;
            foreach (byte b in block) s = Mul(s, Pow(i)) ^ b;
            syn[i] = (byte)s;
            if (s != 0) clean = false;
        }
        if (clean) return true;

        // Berlekamp-Massey: the error locator sigma(x), lowest power first
        var sigma = new byte[ecCount + 1];
        var prev = new byte[ecCount + 1];
        sigma[0] = prev[0] = 1;
        int len = 0, shift = 1;
        byte prevDisc = 1;
        for (int k = 0; k < ecCount; k++)
        {
            int disc = syn[k];
            for (int i = 1; i <= len; i++) disc ^= Mul(sigma[i], syn[k - i]);
            if (disc == 0) { shift++; continue; }
            var copy = (byte[])sigma.Clone();
            byte f = Div(disc, prevDisc);
            for (int i = 0; i + shift <= ecCount; i++) sigma[i + shift] ^= Mul(f, prev[i]);
            if (2 * len <= k)
            {
                len = k + 1 - len;
                prev = copy;
                prevDisc = (byte)disc;
                shift = 1;
            }
            else shift++;
        }
        if (len == 0 || 2 * len > ecCount) return false;

        // Chien search: the roots of sigma are the inverses of the error positions' locators alpha^(n-1-pos)
        var positions = new List<int>();
        for (int pos = 0; pos < n; pos++)
        {
            int inv = Pow(-(n - 1 - pos));
            int v = 0;
            for (int i = len; i >= 0; i--) v = Mul(v, inv) ^ sigma[i];
            if (v == 0) positions.Add(pos);
        }
        if (positions.Count != len) return false;

        // Forney: omega(x) = S(x) sigma(x) mod x^ecCount; error value = X * omega(X^-1) / sigma'(X^-1) (roots from alpha^0)
        var omega = new byte[ecCount];
        for (int i = 0; i < ecCount; i++)
        {
            int v = 0;
            for (int j = 0; j <= Math.Min(i, len); j++) v ^= Mul(sigma[j], syn[i - j]);
            omega[i] = (byte)v;
        }
        foreach (int pos in positions)
        {
            int xk = Pow(n - 1 - pos), inv = Pow(-(n - 1 - pos));
            int num = 0;
            for (int i = ecCount - 1; i >= 0; i--) num = Mul(num, inv) ^ omega[i];
            int den = 0;
            for (int i = 1; i <= len; i += 2) den ^= Mul(sigma[i], Pow(-(n - 1 - pos) * (i - 1)));
            if (den == 0) return false;
            block[pos] ^= Mul(xk, Div(num, den));
        }
        // the corrected block must have zero syndromes
        for (int i = 0; i < ecCount; i++)
        {
            int s = 0;
            foreach (byte b in block) s = Mul(s, Pow(i)) ^ b;
            if (s != 0) return false;
        }
        return true;
    }
}
