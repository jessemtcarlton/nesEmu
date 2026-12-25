namespace NesCore.GameAndWatch;

/// <summary>
/// A bounded bzip2 decoder (the .mgw simulator packages are bzip2 streams, and .NET has no decoder of its own). Written from the
/// published bzip2 stream format: "BZh" and the block size digit, then blocks (magic 314159265359h, CRC, origin pointer, the used
/// byte map, 2-6 Huffman tables chosen per 50 symbols, MTF and RUNA / RUNB runs, the inverse Burrows-Wheeler transform and the
/// 4-byte run-length stage), an end mark (177245385090h) with the stream CRC. Concatenated streams are read one after another.
/// Every block and stream CRC is checked; a randomised block (an obsolete encoder option) is refused.
/// </summary>
public static class Bzip2
{
    const long BlockMagic = 0x314159265359, EndMagic = 0x177245385090;
    const int MaxGroups = 6, MaxCodeLength = 20, GroupSize = 50, MaxAlpha = 258, MaxSelectors = 32767;

    static readonly uint[] CrcTable = MakeCrcTable();

    static uint[] MakeCrcTable()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i << 24;
            for (int k = 0; k < 8; k++) c = (c & 0x80000000u) != 0 ? (c << 1) ^ 0x04C11DB7u : c << 1;
            t[i] = c;
        }
        return t;
    }

    /// <summary>True when <paramref name="data"/> starts like a bzip2 stream ("BZh1" to "BZh9").</summary>
    public static bool LooksLikeBzip2(ReadOnlySpan<byte> data) => data.Length >= 4 && data[0] == 'B' && data[1] == 'Z' && data[2] == 'h' && data[3] is >= (byte)'1' and <= (byte)'9';

    /// <summary>Decompresses <paramref name="data"/> (one or more bzip2 streams). Throws <see cref="InvalidDataException"/> for
    /// damaged or truncated data, a failed CRC, or output over <paramref name="maxOutput"/> bytes.</summary>
    public static byte[] Decompress(ReadOnlySpan<byte> data, int maxOutput)
    {
        if (!LooksLikeBzip2(data)) throw new InvalidDataException("Not a bzip2 stream.");
        var r = new BitReader(data.ToArray());
        var output = new MemoryStream();
        var tt = Array.Empty<int>();
        bool first = true;
        while (true)
        {
            if (!first)
            {
                r.AlignToByte();
                if (r.BitsLeft < 32) break;           // trailing padding after the last stream
                if (r.Peek(24) != 0x425A68) break;    // "BZh": another stream follows; anything else ends the data
            }
            first = false;
            if (r.Read(24) != 0x425A68) throw new InvalidDataException("Not a bzip2 stream.");
            int level = r.Read(8) - '0';
            if (level is < 1 or > 9) throw new InvalidDataException("Bad bzip2 block size.");
            int blockMax = level * 100000;
            if (tt.Length < blockMax) tt = new int[blockMax];
            uint combined = 0;
            while (true)
            {
                long magic = ((long)r.Read(24) << 24) | (uint)r.Read(24);
                if (magic == EndMagic)
                {
                    uint want = (uint)r.Read(32);
                    if (want != combined) throw new InvalidDataException("bzip2 stream CRC mismatch.");
                    break;
                }
                if (magic != BlockMagic) throw new InvalidDataException("Bad bzip2 block header.");
                uint blockCrc = (uint)r.Read(32);
                uint got = ReadBlock(r, tt, blockMax, output, maxOutput);
                if (got != blockCrc) throw new InvalidDataException("bzip2 block CRC mismatch.");
                combined = ((combined << 1) | (combined >> 31)) ^ blockCrc;
            }
        }
        return output.ToArray();
    }

    /// <summary>One block: its symbols into <paramref name="tt"/>, then the inverse transform and the run-length stage into
    /// <paramref name="output"/>. Returns the block's CRC as computed.</summary>
    static uint ReadBlock(BitReader r, int[] tt, int blockMax, MemoryStream output, int maxOutput)
    {
        if (r.Read(1) != 0) throw new InvalidDataException("Randomised bzip2 blocks are not supported.");
        int origPtr = r.Read(24);
        // the bytes in use: 16 ranges of 16
        Span<byte> seqToUnseq = stackalloc byte[256];
        int inUse = 0;
        int ranges = r.Read(16);
        for (int i = 0; i < 16; i++)
        {
            if ((ranges & (0x8000 >> i)) == 0) continue;
            int bits = r.Read(16);
            for (int j = 0; j < 16; j++)
                if ((bits & (0x8000 >> j)) != 0) seqToUnseq[inUse++] = (byte)((i * 16) + j);
        }
        if (inUse == 0) throw new InvalidDataException("bzip2 block uses no bytes.");
        int alphaSize = inUse + 2;
        int groups = r.Read(3);
        if (groups is < 2 or > MaxGroups) throw new InvalidDataException("Bad bzip2 table count.");
        int selectorCount = r.Read(15);
        if (selectorCount is < 1 or > MaxSelectors) throw new InvalidDataException("Bad bzip2 selector count.");
        var selectors = new byte[selectorCount];
        Span<byte> mtfGroups = stackalloc byte[MaxGroups];
        for (int i = 0; i < groups; i++) mtfGroups[i] = (byte)i;
        for (int i = 0; i < selectorCount; i++)
        {
            int j = 0;
            while (r.Read(1) != 0)
                if (++j >= groups) throw new InvalidDataException("Bad bzip2 selector.");
            byte v = mtfGroups[j];
            for (; j > 0; j--) mtfGroups[j] = mtfGroups[j - 1];
            mtfGroups[0] = v;
            selectors[i] = v;
        }
        // the code lengths of each table (delta coded), then canonical decoding tables
        var limit = new int[MaxGroups, MaxCodeLength + 2];
        var baseOf = new int[MaxGroups, MaxCodeLength + 2];
        var perm = new int[MaxGroups, MaxAlpha];
        var minLen = new int[MaxGroups];
        Span<byte> len = stackalloc byte[MaxAlpha];
        for (int g = 0; g < groups; g++)
        {
            int cur = r.Read(5);
            for (int s = 0; s < alphaSize; s++)
            {
                while (true)
                {
                    if (cur is < 1 or > MaxCodeLength) throw new InvalidDataException("Bad bzip2 code length.");
                    if (r.Read(1) == 0) break;
                    cur += r.Read(1) == 0 ? 1 : -1;
                }
                len[s] = (byte)cur;
            }
            MakeTable(len[..alphaSize], g, limit, baseOf, perm, out minLen[g]);
        }
        // symbols: MTF positions with RUNA / RUNB runs of the front byte, to the end-of-block symbol
        Span<byte> mtf = stackalloc byte[256];
        for (int i = 0; i < 256; i++) mtf[i] = (byte)i;
        Span<int> counts = stackalloc int[256];
        counts.Clear();
        int n = 0, groupIndex = 0, groupLeft = 0, g0 = 0;
        int runLength = 0, runWeight = 1;
        int eob = alphaSize - 1;
        while (true)
        {
            if (groupLeft == 0)
            {
                if (groupIndex >= selectorCount) throw new InvalidDataException("bzip2 block runs past its selectors.");
                g0 = selectors[groupIndex++];
                groupLeft = GroupSize;
            }
            groupLeft--;
            int sym = DecodeSymbol(r, g0, limit, baseOf, perm, minLen[g0], alphaSize);
            if (sym <= 1)
            {
                // RUNA = 1, RUNB = 2 in bijective base 2
                if (runWeight > blockMax) throw new InvalidDataException("bzip2 run too long.");
                runLength += runWeight << sym;
                runWeight <<= 1;
                if (runLength > blockMax) throw new InvalidDataException("bzip2 run too long.");
                continue;
            }
            if (runLength > 0)
            {
                if (n + runLength > blockMax) throw new InvalidDataException("bzip2 block too long.");
                byte b = seqToUnseq[mtf[0]];
                counts[b] += runLength;
                tt.AsSpan(n, runLength).Fill(b);
                n += runLength;
                runLength = 0;
                runWeight = 1;
            }
            if (sym == eob) break;
            int pos = sym - 1;
            if (pos >= inUse) throw new InvalidDataException("Bad bzip2 symbol.");
            byte m = mtf[pos];
            for (int k = pos; k > 0; k--) mtf[k] = mtf[k - 1];
            mtf[0] = m;
            if (n >= blockMax) throw new InvalidDataException("bzip2 block too long.");
            byte bb = seqToUnseq[m];
            counts[bb]++;
            tt[n++] = bb;
        }
        if (n == 0 || origPtr >= n) throw new InvalidDataException("Bad bzip2 origin pointer.");
        // inverse BWT: the low byte of tt[i] is the byte, the upper bits the link to the next position
        Span<int> start = stackalloc int[256];
        int sum = 0;
        for (int i = 0; i < 256; i++) { start[i] = sum; sum += counts[i]; }
        for (int i = 0; i < n; i++)
        {
            int b = tt[i] & 0xFF;
            tt[start[b]++] |= i << 8;
        }
        uint crc = 0xFFFFFFFFu;
        int p = tt[origPtr] >> 8;
        int last = -1, same = 0;
        for (int i = 0; i < n; i++)
        {
            int v = tt[p];
            byte b = (byte)v;
            p = v >> 8;
            if (same == 4)
            {
                // after four equal bytes the next one is a repeat count
                if (output.Length + b > maxOutput) throw new InvalidDataException($"bzip2 data larger than {maxOutput >> 20} MB.");
                for (int k = 0; k < b; k++) { output.WriteByte((byte)last); crc = (crc << 8) ^ CrcTable[(crc >> 24) ^ (uint)last]; }
                same = 0;
                last = -1;
                continue;
            }
            if (b == last) same++;
            else { same = 1; last = b; }
            if (output.Length >= maxOutput) throw new InvalidDataException($"bzip2 data larger than {maxOutput >> 20} MB.");
            output.WriteByte(b);
            crc = (crc << 8) ^ CrcTable[(crc >> 24) ^ b];
        }
        return ~crc;
    }

    static void MakeTable(ReadOnlySpan<byte> len, int g, int[,] limit, int[,] baseOf, int[,] perm, out int minLen)
    {
        int lo = MaxCodeLength, hi = 0;
        foreach (byte l in len) { lo = Math.Min(lo, l); hi = Math.Max(hi, l); }
        int pp = 0;
        for (int l = lo; l <= hi; l++)
            for (int s = 0; s < len.Length; s++)
                if (len[s] == l) perm[g, pp++] = s;
        // canonical codes: for each length, the first code and where its symbols start in perm
        int code = 0, index = 0;
        for (int l = 1; l <= MaxCodeLength; l++)
        {
            int count = 0;
            foreach (byte x in len) if (x == l) count++;
            baseOf[g, l] = index - code;   // symbol position = code + baseOf
            code += count;
            index += count;
            limit[g, l] = code - 1;        // the last code of this length (-1 = none)
            code <<= 1;
        }
        minLen = lo;
    }

    static int DecodeSymbol(BitReader r, int g, int[,] limit, int[,] baseOf, int[,] perm, int minLen, int alphaSize)
    {
        int l = minLen;
        int code = r.Read(l);
        while (true)
        {
            if (code <= limit[g, l] && code >= 0)
            {
                int i = code + baseOf[g, l];
                if ((uint)i >= (uint)alphaSize) throw new InvalidDataException("Bad bzip2 code.");
                return perm[g, i];
            }
            if (++l > MaxCodeLength) throw new InvalidDataException("Bad bzip2 code.");
            code = (code << 1) | r.Read(1);
        }
    }

    /// <summary>MSB-first bits of a byte array; reading past the end throws.</summary>
    sealed class BitReader(byte[] data)
    {
        readonly byte[] _data = data;
        long _bit;

        public long BitsLeft => ((long)_data.Length * 8) - _bit;

        public void AlignToByte() => _bit = (_bit + 7) & ~7L;

        public int Peek(int n)
        {
            long at = _bit;
            int v = Read(n);
            _bit = at;
            return v;
        }

        public int Read(int n)
        {
            if (BitsLeft < n) throw new InvalidDataException("bzip2 data is truncated.");
            int v = 0;
            for (int i = 0; i < n; i++)
            {
                int b = _data[(int)(_bit >> 3)] >> (7 - (int)(_bit & 7)) & 1;
                v = (v << 1) | b;
                _bit++;
            }
            return v;
        }
    }
}
