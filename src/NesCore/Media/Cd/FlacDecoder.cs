namespace NesCore.Media;

/// <summary>
/// Decodes FLAC frames (RFC 9639, "Free Lossless Audio Codec"): the frame header with its CRC-8, constant, verbatim, fixed and LPC
/// subframes, wasted bits, Rice-coded residuals in partitions (escape codes included), the stereo decorrelation modes and the
/// frame's CRC-16. No stream header is needed: a CHD stores bare frames, so a frame that refers to the stream's sample size gets
/// <see cref="DefaultBits"/>. Written for BeamRacer from the RFC (docs/cleanroom/CHD.md). Untrusted input: every count is checked,
/// a bad frame returns false.
/// </summary>
public sealed class FlacDecoder
{
    /// <summary>Most channels a frame may have.</summary>
    public const int MaxChannels = 8;
    /// <summary>Longest block (samples per channel) this decoder takes.</summary>
    public const int MaxBlock = 65536;

    /// <summary>Sample size used when a frame header says "as in the stream header".</summary>
    public int DefaultBits { get; set; } = 16;

    readonly int[][] _ch = new int[MaxChannels][];
    byte[] _src = [];
    int _end;
    long _bit; // bit position in _src

    /// <summary>Samples per channel of the last decoded frame.</summary>
    public int BlockSize { get; private set; }
    /// <summary>Channels of the last decoded frame.</summary>
    public int Channels { get; private set; }
    /// <summary>Bits per sample of the last decoded frame.</summary>
    public int BitsPerSample { get; private set; }

    /// <summary>The last frame's samples of channel <paramref name="c"/> (<see cref="BlockSize"/> of them).</summary>
    public ReadOnlySpan<int> Samples(int c) => _ch[c].AsSpan(0, BlockSize);

    /// <summary>
    /// Decodes the frame that starts at <paramref name="offset"/>. On success <paramref name="next"/> is the byte after the frame
    /// (after its CRC-16) and the samples are in <see cref="Samples"/>.
    /// </summary>
    public bool DecodeFrame(byte[] src, int offset, int end, out int next)
    {
        ArgumentNullException.ThrowIfNull(src);
        next = offset;
        if (offset < 0 || end > src.Length || end - offset < 6) return false;
        _src = src; _end = end; _bit = (long)offset * 8;
        try
        {
            if (!Header(offset, out int block, out int channels, out int assignment, out int bps)) return false;
            for (int c = 0; c < channels; c++)
            {
                if (_ch[c] == null || _ch[c].Length < block) _ch[c] = new int[Math.Max(block, 4608)];
                // the side channel of a stereo pair has one more bit
                int extra = assignment == 8 && c == 1 || assignment == 9 && c == 0 || assignment == 10 && c == 1 ? 1 : 0;
                if (!Subframe(_ch[c], block, bps + extra)) return false;
            }
            Decorrelate(assignment, block);
            _bit = (_bit + 7) & ~7L;
            int frameEnd = (int)(_bit >> 3);
            if (frameEnd + 2 > end) return false;
            ushort crc = (ushort)(src[frameEnd] << 8 | src[frameEnd + 1]);
            if (Crc16(src.AsSpan(offset, frameEnd - offset)) != crc) return false;
            next = frameEnd + 2;
            BlockSize = block; Channels = channels; BitsPerSample = bps;
            return true;
        }
        catch (EndOfStreamException) { return false; }
    }

    bool Header(int offset, out int block, out int channels, out int assignment, out int bps)
    {
        block = channels = assignment = bps = 0;
        if (Read(15) != 0x7FFC) return false; // the sync code 11111111111110 and a reserved 0
        Read(1); // blocking strategy: fixed or variable, either way the header says the block's size
        int sizeCode = (int)Read(4), rateCode = (int)Read(4);
        assignment = (int)Read(4);
        int bitsCode = (int)Read(3);
        if (Read(1) != 0 || rateCode == 15 || assignment > 10 || bitsCode == 3 || sizeCode == 0) return false;
        // the frame or sample number, coded like UTF-8 (up to 7 bytes): only its length matters here
        uint first = Read(8);
        int more = first < 0x80 ? 0 : first >= 0xFE ? 6 : first >= 0xFC ? 5 : first >= 0xF8 ? 4 : first >= 0xF0 ? 3 : first >= 0xE0 ? 2 : first >= 0xC0 ? 1 : -1;
        if (more < 0) return false;
        for (int i = 0; i < more; i++) if ((Read(8) & 0xC0) != 0x80) return false;
        block = sizeCode switch
        {
            1 => 192,
            >= 2 and <= 5 => 576 << (sizeCode - 2),
            6 => (int)Read(8) + 1,
            7 => (int)Read(16) + 1,
            _ => 256 << (sizeCode - 8),
        };
        if (rateCode == 12) Read(8); else if (rateCode is 13 or 14) Read(16);
        int headerEnd = (int)(_bit >> 3);
        if (Read(8) != Crc8(_src.AsSpan(offset, headerEnd - offset))) return false;
        channels = assignment < 8 ? assignment + 1 : 2;
        bps = bitsCode switch { 0 => DefaultBits, 1 => 8, 2 => 12, 4 => 16, 5 => 20, 6 => 24, _ => 32 };
        return block <= MaxBlock && bps is >= 4 and <= 32;
    }

    bool Subframe(int[] s, int block, int bps)
    {
        if (Read(1) != 0) return false;
        int type = (int)Read(6);
        int wasted = 0;
        if (Read(1) != 0)
        {
            wasted = 1;
            while (Read(1) == 0) wasted++;
            if (wasted >= bps) return false;
            bps -= wasted;
        }
        if (type == 0)
        {
            int v = Signed(bps);
            s.AsSpan(0, block).Fill(v);
        }
        else if (type == 1)
        {
            for (int i = 0; i < block; i++) s[i] = Signed(bps);
        }
        else if (type is >= 8 and <= 12)
        {
            int order = type - 8;
            if (order > block) return false;
            for (int i = 0; i < order; i++) s[i] = Signed(bps);
            if (!Residual(s, block, order)) return false;
            Fixed(s, block, order);
        }
        else if (type >= 32)
        {
            int order = type - 31;
            if (order > block) return false;
            for (int i = 0; i < order; i++) s[i] = Signed(bps);
            int precision = (int)Read(4) + 1;
            if (precision == 16) return false;
            int shift = Signed(5);
            if (shift < 0) return false;
            Span<int> coef = stackalloc int[32];
            for (int i = 0; i < order; i++) coef[i] = Signed(precision);
            if (!Residual(s, block, order)) return false;
            for (int i = order; i < block; i++)
            {
                long sum = 0;
                for (int j = 0; j < order; j++) sum += (long)coef[j] * s[i - 1 - j];
                s[i] += (int)(sum >> shift);
            }
        }
        else return false;
        if (wasted > 0) for (int i = 0; i < block; i++) s[i] <<= wasted;
        return true;
    }

    // the residual is written into s[order..block); the predictor then adds the prediction in place
    bool Residual(int[] s, int block, int order)
    {
        int method = (int)Read(2);
        if (method > 1) return false;
        int paramBits = method == 0 ? 4 : 5, escape = method == 0 ? 15 : 31;
        int partOrder = (int)Read(4);
        int parts = 1 << partOrder;
        if ((block & (parts - 1)) != 0 || (block >> partOrder) < order) return false;
        int perPart = block >> partOrder;
        int i = order;
        for (int p = 0; p < parts; p++)
        {
            int count = p == 0 ? perPart - order : perPart;
            int k = (int)Read(paramBits);
            if (k == escape)
            {
                int bits = (int)Read(5);
                for (int n = 0; n < count; n++) s[i++] = bits == 0 ? 0 : Signed(bits);
            }
            else
            {
                for (int n = 0; n < count; n++)
                {
                    uint v = Unary() << k | Read(k);
                    s[i++] = (int)(v >> 1) ^ -(int)(v & 1);
                }
            }
        }
        return true;
    }

    static void Fixed(int[] s, int block, int order)
    {
        for (int i = order; i < block; i++)
        {
            s[i] += order switch
            {
                0 => 0,
                1 => s[i - 1],
                2 => 2 * s[i - 1] - s[i - 2],
                3 => 3 * s[i - 1] - 3 * s[i - 2] + s[i - 3],
                _ => 4 * s[i - 1] - 6 * s[i - 2] + 4 * s[i - 3] - s[i - 4],
            };
        }
    }

    void Decorrelate(int assignment, int block)
    {
        int[] a = _ch[0], b = _ch[1];
        switch (assignment)
        {
            case 8: for (int i = 0; i < block; i++) b[i] = a[i] - b[i]; break;          // left, side
            case 9: for (int i = 0; i < block; i++) a[i] += b[i]; break;                // side, right
            case 10:                                                                    // mid, side
                for (int i = 0; i < block; i++)
                {
                    int side = b[i];
                    int mid = a[i] << 1 | side & 1;
                    a[i] = (mid + side) >> 1;
                    b[i] = (mid - side) >> 1;
                }
                break;
        }
    }

    uint Read(int n)
    {
        if (n == 0) return 0;
        if (_bit + n > (long)_end * 8) throw new EndOfStreamException();
        int at = (int)(_bit >> 3), shift = (int)(_bit & 7), bytes = (shift + n + 7) >> 3;
        ulong v = 0;
        for (int i = 0; i < bytes; i++) v = v << 8 | _src[at + i];
        _bit += n;
        return (uint)(v >> (bytes * 8 - shift - n) & ((1UL << n) - 1));
    }

    // the zeros before the next 1 bit (a Rice quotient), the 1 consumed
    uint Unary()
    {
        uint zeros = 0;
        long endBit = (long)_end * 8;
        while (true)
        {
            if (_bit >= endBit) throw new EndOfStreamException();
            int shift = (int)(_bit & 7);
            int b = _src[(int)(_bit >> 3)] << shift & 0xFF;
            if (b != 0)
            {
                int lead = System.Numerics.BitOperations.LeadingZeroCount((uint)b) - 24;
                _bit += lead + 1;
                return zeros + (uint)lead;
            }
            zeros += (uint)(8 - shift);
            _bit += 8 - shift;
            if (zeros > 1u << 26) throw new EndOfStreamException();
        }
    }

    int Signed(int n)
    {
        uint v = Read(n);
        return n == 32 ? (int)v : (int)(v << (32 - n)) >> (32 - n);
    }

    /// <summary>The header's CRC-8 (polynomial 07h, initial 0).</summary>
    static byte Crc8(ReadOnlySpan<byte> d)
    {
        int c = 0;
        foreach (byte x in d)
        {
            c ^= x;
            for (int k = 0; k < 8; k++) c = (c & 0x80) != 0 ? (c << 1 ^ 0x07) & 0xFF : c << 1 & 0xFF;
        }
        return (byte)c;
    }

    /// <summary>The frame's CRC-16 (polynomial 8005h, initial 0).</summary>
    static ushort Crc16(ReadOnlySpan<byte> d)
    {
        int c = 0;
        foreach (byte x in d)
        {
            c ^= x << 8;
            for (int k = 0; k < 8; k++) c = (c & 0x8000) != 0 ? (c << 1 ^ 0x8005) & 0xFFFF : c << 1 & 0xFFFF;
        }
        return (ushort)c;
    }
}
