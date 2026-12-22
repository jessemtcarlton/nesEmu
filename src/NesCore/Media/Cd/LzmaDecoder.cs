namespace NesCore.Media;

/// <summary>
/// A raw LZMA decoder (no .lzma header, no end marker needed): the range decoder, the literal / match / rep model and the
/// distance and length coders as Igor Pavlov's LZMA specification describes them (lzma-specification.txt of the public-domain
/// LZMA SDK). The output size is known in advance and the whole output is the dictionary, so a CHD hunk decodes straight into
/// its buffer. Written for BeamRacer from that description (docs/cleanroom/CHD.md); untrusted input: every distance is checked
/// against the bytes already written, and a stream that runs out reads zeros and fails the caller's CRC.
/// </summary>
public sealed class LzmaDecoder
{
    const int ModelBits = 11, MoveBits = 5, ProbInit = 1 << ModelBits >> 1;
    const int States = 12, PosStatesMax = 16;
    const int EndPosModel = 14, FullDistances = 128, AlignBits = 4;

    readonly int _lc, _lp, _pb;
    readonly ushort[] _literal;
    readonly ushort[] _isMatch = new ushort[States * PosStatesMax], _isRep0Long = new ushort[States * PosStatesMax];
    readonly ushort[] _isRep = new ushort[States], _isRepG0 = new ushort[States], _isRepG1 = new ushort[States], _isRepG2 = new ushort[States];
    readonly ushort[] _posSlot = new ushort[4 * 64], _specPos = new ushort[FullDistances - EndPosModel], _align = new ushort[1 << AlignBits];
    readonly LengthCoder _len = new(), _repLen = new();

    // the range decoder
    byte[] _in = [];
    int _inPos, _inEnd;
    uint _range, _code;

    /// <summary>A decoder for streams made with these literal context, literal position and position bits.</summary>
    public LzmaDecoder(int lc = 3, int lp = 0, int pb = 2)
    {
        if (lc is < 0 or > 8 || lp is < 0 or > 4 || pb is < 0 or > 4) throw new ArgumentOutOfRangeException(nameof(lc), "LZMA lc 0-8, lp 0-4, pb 0-4");
        _lc = lc; _lp = lp; _pb = pb;
        _literal = new ushort[0x300 << (lc + lp)];
    }

    sealed class LengthCoder
    {
        public ushort Choice, Choice2;
        public readonly ushort[] Low = new ushort[PosStatesMax << 3], Mid = new ushort[PosStatesMax << 3], High = new ushort[256];
        public void Reset()
        {
            Choice = Choice2 = ProbInit;
            Array.Fill(Low, (ushort)ProbInit); Array.Fill(Mid, (ushort)ProbInit); Array.Fill(High, (ushort)ProbInit);
        }
    }

    /// <summary>
    /// Decodes <paramref name="src"/> (starting with the range coder's five bytes) until <paramref name="dest"/> is full. False
    /// when the stream is not LZMA (a bad first byte, a distance before the start of the output, an end marker too early).
    /// </summary>
    public bool Decode(byte[] src, int offset, int count, Span<byte> dest)
    {
        ArgumentNullException.ThrowIfNull(src);
        if ((uint)offset > (uint)src.Length || (uint)count > (uint)(src.Length - offset) || count < 5) return false;
        _in = src; _inPos = offset; _inEnd = offset + count;
        if (NextByte() != 0) return false;
        _range = 0xFFFFFFFF;
        _code = 0;
        for (int i = 0; i < 4; i++) _code = _code << 8 | NextByte();
        if (_code == _range) return false;
        Array.Fill(_literal, (ushort)ProbInit);
        Array.Fill(_isMatch, (ushort)ProbInit); Array.Fill(_isRep0Long, (ushort)ProbInit);
        Array.Fill(_isRep, (ushort)ProbInit); Array.Fill(_isRepG0, (ushort)ProbInit); Array.Fill(_isRepG1, (ushort)ProbInit); Array.Fill(_isRepG2, (ushort)ProbInit);
        Array.Fill(_posSlot, (ushort)ProbInit); Array.Fill(_specPos, (ushort)ProbInit); Array.Fill(_align, (ushort)ProbInit);
        _len.Reset(); _repLen.Reset();

        int state = 0, pos = 0, size = dest.Length;
        uint rep0 = 0, rep1 = 0, rep2 = 0, rep3 = 0;
        int pbMask = (1 << _pb) - 1, lpMask = (1 << _lp) - 1;
        while (pos < size)
        {
            int posState = pos & pbMask;
            if (Bit(ref _isMatch[(state << 4) + posState]) == 0)
            {
                byte prev = pos > 0 ? dest[pos - 1] : (byte)0;
                int litBase = 0x300 * (((pos & lpMask) << _lc) + (prev >> (8 - _lc)));
                int sym = 1;
                if (state >= 7)
                {
                    // a literal after a match is coded against the byte the last match would have given
                    if (rep0 >= pos) return false;
                    int match = dest[pos - (int)rep0 - 1];
                    do
                    {
                        int matchBit = match >> 7 & 1;
                        match <<= 1;
                        int bit = Bit(ref _literal[litBase + ((1 + matchBit) << 8) + sym]);
                        sym = sym << 1 | bit;
                        if (matchBit != bit) break;
                    } while (sym < 0x100);
                }
                while (sym < 0x100) sym = sym << 1 | Bit(ref _literal[litBase + sym]);
                dest[pos++] = (byte)sym;
                state = state < 4 ? 0 : state < 10 ? state - 3 : state - 6;
                continue;
            }
            int len;
            if (Bit(ref _isRep[state]) != 0)
            {
                if (pos == 0) return false;
                if (Bit(ref _isRepG0[state]) == 0)
                {
                    if (Bit(ref _isRep0Long[(state << 4) + posState]) == 0)
                    {
                        // a "short rep": one byte at the last distance
                        if (rep0 >= pos) return false;
                        dest[pos] = dest[pos - (int)rep0 - 1];
                        pos++;
                        state = state < 7 ? 9 : 11;
                        continue;
                    }
                }
                else
                {
                    uint dist;
                    if (Bit(ref _isRepG1[state]) == 0) dist = rep1;
                    else
                    {
                        if (Bit(ref _isRepG2[state]) == 0) dist = rep2;
                        else { dist = rep3; rep3 = rep2; }
                        rep2 = rep1;
                    }
                    rep1 = rep0;
                    rep0 = dist;
                }
                len = Length(_repLen, posState);
                state = state < 7 ? 8 : 11;
            }
            else
            {
                rep3 = rep2; rep2 = rep1; rep1 = rep0;
                len = Length(_len, posState);
                state = state < 7 ? 7 : 10;
                rep0 = Distance(len);
                if (rep0 == 0xFFFFFFFF) return false; // the end marker, before the output is full
            }
            len += 2;
            if (rep0 >= pos) return false;
            int from = pos - (int)rep0 - 1;
            int n = Math.Min(len, size - pos);
            for (int i = 0; i < n; i++) dest[pos + i] = dest[from + i]; // overlapping copies repeat the pattern, byte by byte
            pos += n;
        }
        return true;
    }

    uint NextByte() => _inPos < _inEnd ? _in[_inPos++] : 0u;

    int Bit(ref ushort prob)
    {
        uint bound = (_range >> ModelBits) * prob;
        int bit;
        if (_code < bound)
        {
            _range = bound;
            prob += (ushort)(((1 << ModelBits) - prob) >> MoveBits);
            bit = 0;
        }
        else
        {
            _range -= bound;
            _code -= bound;
            prob -= (ushort)(prob >> MoveBits);
            bit = 1;
        }
        if (_range < 1u << 24) { _range <<= 8; _code = _code << 8 | NextByte(); }
        return bit;
    }

    uint DirectBits(int count)
    {
        uint v = 0;
        for (int i = 0; i < count; i++)
        {
            _range >>= 1;
            uint t = _code >= _range ? 1u : 0u;
            if (t != 0) _code -= _range;
            v = v << 1 | t;
            if (_range < 1u << 24) { _range <<= 8; _code = _code << 8 | NextByte(); }
        }
        return v;
    }

    int Tree(ushort[] probs, int offset, int bits)
    {
        int m = 1;
        for (int i = 0; i < bits; i++) m = m << 1 | Bit(ref probs[offset + m]);
        return m - (1 << bits);
    }

    int ReverseTree(ushort[] probs, int offset, int bits)
    {
        int m = 1, sym = 0;
        for (int i = 0; i < bits; i++)
        {
            int bit = Bit(ref probs[offset + m]);
            m = m << 1 | bit;
            sym |= bit << i;
        }
        return sym;
    }

    int Length(LengthCoder c, int posState)
    {
        if (Bit(ref c.Choice) == 0) return Tree(c.Low, posState << 3, 3);
        if (Bit(ref c.Choice2) == 0) return 8 + Tree(c.Mid, posState << 3, 3);
        return 16 + Tree(c.High, 0, 8);
    }

    uint Distance(int len)
    {
        int lenState = Math.Min(len, 3);
        int slot = Tree(_posSlot, lenState << 6, 6);
        if (slot < 4) return (uint)slot;
        int direct = (slot >> 1) - 1;
        uint dist = (uint)(2 | slot & 1) << direct;
        if (slot < EndPosModel) return dist + (uint)ReverseTree(_specPos, (int)dist - slot - 1, direct);
        dist += DirectBits(direct - AlignBits) << AlignBits;
        return dist + (uint)ReverseTree(_align, -1, AlignBits);
    }
}
