namespace NesCore.Media;

/// <summary>
/// A forward-only stream that decodes LZMA or LZMA2 as it is read, with a sliding dictionary of the size the archive names (so a
/// disc of hundreds of megabytes never sits in memory whole). LZMA is decoded as Igor Pavlov's LZMA specification
/// (lzma-specification.txt of the public-domain LZMA SDK) describes it: the range decoder, the literal / match / rep model and the
/// length and distance coders. LZMA2 is that decoder run over chunks: a control byte, the chunk's unpacked and packed sizes, new
/// properties and resets of the state or dictionary, and stored chunks (the chunk layout as the 7z and xz format descriptions give
/// it). Written for BeamRacer from those descriptions (docs/cleanroom/ARCHIVES.md). The input is untrusted: every distance is
/// checked against the bytes in the dictionary, a chunk that needs more bytes than it says it has is damage, and damage is an
/// <see cref="InvalidDataException"/>.
/// </summary>
public sealed class LzmaStream : Stream
{
    /// <summary>Largest dictionary this decoder allocates; an archive that asks for more is refused (its window would not fit
    /// the memory a phone gives an app). 7-Zip's strongest preset uses 64 MiB.</summary>
    public const int MaxDictionary = 256 << 20;

    const int ModelBits = 11, MoveBits = 5, ProbInit = 1 << ModelBits >> 1, TopValue = 1 << 24;
    const int States = 12, PosStatesMax = 16, EndPosModel = 14, FullDistances = 128, AlignBits = 4;

    readonly Stream _in;
    readonly bool _lzma2;
    readonly long _outSize; // the bytes this stream gives (the folder's unpack size), -1 when unknown
    readonly byte[] _inBuf = new byte[1 << 16];
    int _inPos, _inLen;
    long _inLimit = long.MaxValue; // bytes the current chunk may still read
    bool _inOver;

    // the dictionary: a ring of _win.Length bytes, _wpos the next write, _filled the bytes written since it was reset; it starts
    // small and doubles as bytes come out, up to _dictSize, so a header that claims a large dictionary costs nothing until the
    // data really fills it
    byte[] _win;
    readonly int _dictSize;
    int _wpos;
    long _filled;

    // the model
    int _lc, _lp, _pb;
    ushort[] _literal = [];
    readonly ushort[] _isMatch = new ushort[States * PosStatesMax], _isRep0Long = new ushort[States * PosStatesMax];
    readonly ushort[] _isRep = new ushort[States], _isRepG0 = new ushort[States], _isRepG1 = new ushort[States], _isRepG2 = new ushort[States];
    readonly ushort[] _posSlot = new ushort[4 << 6], _specPos = new ushort[1 + FullDistances - EndPosModel], _align = new ushort[1 << AlignBits];
    readonly ushort[] _lenLow = new ushort[PosStatesMax << 3], _lenMid = new ushort[PosStatesMax << 3], _lenHigh = new ushort[256];
    readonly ushort[] _repLow = new ushort[PosStatesMax << 3], _repMid = new ushort[PosStatesMax << 3], _repHigh = new ushort[256];
    ushort _lenChoice, _lenChoice2, _repChoice, _repChoice2;
    int _state;
    uint _rep0, _rep1, _rep2, _rep3;
    int _pending; // bytes of the current match still to copy

    uint _range, _code;
    long _pos;      // bytes given out
    bool _end;      // the stream's end (LZMA2's end chunk, LZMA's end marker, or the known size reached)

    // LZMA2: the chunk being read
    long _chunkLeft;   // unpacked bytes left in the chunk
    bool _chunkStored; // a stored (uncompressed) chunk
    bool _needDictReset = true, _needProps = true;

    /// <summary>
    /// A decoder of <paramref name="input"/>. <paramref name="props"/> are the coder's properties as a 7z folder stores them: for
    /// LZMA five bytes (lc / lp / pb in one byte, then the dictionary size, little-endian), for LZMA2 one byte (the dictionary
    /// size code). <paramref name="outSize"/> is the number of bytes the stream gives (required for LZMA, whose 7z streams have
    /// no end marker; a cap for LZMA2). Throws <see cref="InvalidDataException"/> for bad properties or a dictionary over
    /// <see cref="MaxDictionary"/>.
    /// </summary>
    public LzmaStream(Stream input, ReadOnlySpan<byte> props, bool lzma2, long outSize)
    {
        ArgumentNullException.ThrowIfNull(input);
        _in = input; _lzma2 = lzma2; _outSize = outSize;
        long dict;
        if (lzma2)
        {
            if (props.Length != 1 || props[0] > 40) throw new InvalidDataException("The LZMA2 coder's properties are damaged.");
            dict = props[0] == 40 ? uint.MaxValue : (2L | (props[0] & 1u)) << (props[0] / 2 + 11);
        }
        else
        {
            if (props.Length != 5 || props[0] >= 9 * 5 * 5) throw new InvalidDataException("The LZMA coder's properties are damaged.");
            dict = BitConverter.ToUInt32(props[1..5]);
            SetProps(props[0]);
            _needProps = false;
        }
        // the window never needs to be larger than what the stream gives
        if (outSize >= 0 && dict > outSize) dict = outSize;
        if (dict > MaxDictionary) throw new InvalidDataException($"The archive needs a {dict >> 20} MiB dictionary; BeamRacer reads up to {MaxDictionary >> 20} MiB.");
        _dictSize = Math.Max(4096, (int)dict);
        _win = new byte[Math.Min(_dictSize, 1 << 16)];
        if (!lzma2)
        {
            ResetState();
            InitRange();
            _needDictReset = false;
        }
    }

    void SetProps(int p)
    {
        int lc = p % 9, lp = p / 9 % 5, pb = p / 45;
        if (_lzma2 && lc + lp > 4) throw new InvalidDataException("An LZMA2 chunk's properties are damaged.");
        int size = 0x300 << (lc + lp);
        if (_literal.Length != size) _literal = new ushort[size];
        _lc = lc; _lp = lp; _pb = pb;
    }

    void ResetState()
    {
        Array.Fill(_literal, (ushort)ProbInit);
        Array.Fill(_isMatch, (ushort)ProbInit); Array.Fill(_isRep0Long, (ushort)ProbInit);
        Array.Fill(_isRep, (ushort)ProbInit); Array.Fill(_isRepG0, (ushort)ProbInit); Array.Fill(_isRepG1, (ushort)ProbInit); Array.Fill(_isRepG2, (ushort)ProbInit);
        Array.Fill(_posSlot, (ushort)ProbInit); Array.Fill(_specPos, (ushort)ProbInit); Array.Fill(_align, (ushort)ProbInit);
        Array.Fill(_lenLow, (ushort)ProbInit); Array.Fill(_lenMid, (ushort)ProbInit); Array.Fill(_lenHigh, (ushort)ProbInit);
        Array.Fill(_repLow, (ushort)ProbInit); Array.Fill(_repMid, (ushort)ProbInit); Array.Fill(_repHigh, (ushort)ProbInit);
        _lenChoice = _lenChoice2 = _repChoice = _repChoice2 = ProbInit;
        _state = 0; _rep0 = _rep1 = _rep2 = _rep3 = 0; _pending = 0;
    }

    void InitRange()
    {
        if (InByte() != 0) throw Damaged();
        _range = 0xFFFFFFFF;
        _code = 0;
        for (int i = 0; i < 4; i++) _code = _code << 8 | InByte();
        if (_code == _range) throw Damaged();
    }

    static InvalidDataException Damaged() => new("The archive's compressed data is damaged.");

    uint InByte()
    {
        if (_inLimit <= 0) { _inOver = true; return 0; }
        if (_inPos == _inLen)
        {
            int want = (int)Math.Min(_inBuf.Length, _inLimit);
            _inLen = _in.Read(_inBuf, 0, want);
            _inPos = 0;
            if (_inLen <= 0) { _inLen = 0; _inOver = true; return 0; }
        }
        _inLimit--;
        return _inBuf[_inPos++];
    }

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
        if (_range < TopValue) { _range <<= 8; _code = _code << 8 | InByte(); }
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
            if (_range < TopValue) { _range <<= 8; _code = _code << 8 | InByte(); }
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

    int MatchLength(bool rep, int posState)
    {
        ref ushort choice = ref rep ? ref _repChoice : ref _lenChoice;
        if (Bit(ref choice) == 0) return Tree(rep ? _repLow : _lenLow, posState << 3, 3);
        ref ushort choice2 = ref rep ? ref _repChoice2 : ref _lenChoice2;
        if (Bit(ref choice2) == 0) return 8 + Tree(rep ? _repMid : _lenMid, posState << 3, 3);
        return 16 + Tree(rep ? _repHigh : _lenHigh, 0, 8);
    }

    uint Distance(int len)
    {
        int slot = Tree(_posSlot, Math.Min(len, 3) << 6, 6);
        if (slot < 4) return (uint)slot;
        int direct = (slot >> 1) - 1;
        uint dist = (uint)(2 | slot & 1) << direct;
        if (slot < EndPosModel) return dist + (uint)ReverseTree(_specPos, (int)dist - slot, direct);
        dist += DirectBits(direct - AlignBits) << AlignBits;
        return dist + (uint)ReverseTree(_align, 0, AlignBits);
    }

    byte Back(uint dist)
    {
        int i = _wpos - (int)dist - 1;
        if (i < 0) i += _win.Length;
        return _win[i];
    }

    void Put(byte b, Span<byte> dest, ref int n)
    {
        _win[_wpos] = b;
        if (++_wpos == _win.Length)
        {
            if (_win.Length < _dictSize && _filled + 1 == _win.Length) Array.Resize(ref _win, (int)Math.Min(_dictSize, (long)_win.Length * 2));
            else _wpos = 0;
        }
        _filled++;
        dest[n++] = b;
    }

    bool Reaches(uint dist) => dist < (ulong)Math.Min(_filled, _win.Length);

    /// <summary>Decodes LZMA symbols until <paramref name="want"/> bytes are in <paramref name="dest"/> from <paramref name="n"/> on,
    /// or the end marker. Returns false at the end marker.</summary>
    bool DecodeLzma(Span<byte> dest, ref int n, int want)
    {
        int pbMask = (1 << _pb) - 1, lpMask = (1 << _lp) - 1;
        while (n < want)
        {
            if (_pending > 0)
            {
                int k = Math.Min(_pending, want - n);
                for (int i = 0; i < k; i++) Put(Back(_rep0), dest, ref n);
                _pending -= k;
                continue;
            }
            int posState = (int)_filled & pbMask;
            if (Bit(ref _isMatch[(_state << 4) + posState]) == 0)
            {
                int prev = _filled > 0 ? Back(0) : 0;
                int litBase = 0x300 * ((((int)_filled & lpMask) << _lc) + (prev >> (8 - _lc)));
                int sym = 1;
                if (_state >= 7)
                {
                    // a literal after a match is coded against the byte at the last distance
                    if (!Reaches(_rep0)) throw Damaged();
                    int match = Back(_rep0);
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
                Put((byte)sym, dest, ref n);
                _state = _state < 4 ? 0 : _state < 10 ? _state - 3 : _state - 6;
                continue;
            }
            int len;
            if (Bit(ref _isRep[_state]) != 0)
            {
                if (_filled == 0) throw Damaged();
                if (Bit(ref _isRepG0[_state]) == 0)
                {
                    if (Bit(ref _isRep0Long[(_state << 4) + posState]) == 0)
                    {
                        // a "short rep": one byte at the last distance
                        if (!Reaches(_rep0)) throw Damaged();
                        _state = _state < 7 ? 9 : 11;
                        Put(Back(_rep0), dest, ref n);
                        continue;
                    }
                }
                else
                {
                    uint dist;
                    if (Bit(ref _isRepG1[_state]) == 0) dist = _rep1;
                    else
                    {
                        if (Bit(ref _isRepG2[_state]) == 0) dist = _rep2;
                        else { dist = _rep3; _rep3 = _rep2; }
                        _rep2 = _rep1;
                    }
                    _rep1 = _rep0;
                    _rep0 = dist;
                }
                len = MatchLength(true, posState);
                _state = _state < 7 ? 8 : 11;
            }
            else
            {
                _rep3 = _rep2; _rep2 = _rep1; _rep1 = _rep0;
                len = MatchLength(false, posState);
                _state = _state < 7 ? 7 : 10;
                _rep0 = Distance(len);
                if (_rep0 == 0xFFFFFFFF) return false; // the end marker
            }
            if (!Reaches(_rep0)) throw Damaged();
            _pending = len + 2;
        }
        return true;
    }

    /// <summary>Reads the next LZMA2 chunk's header; false at the end chunk.</summary>
    bool NextChunk()
    {
        _inLimit = long.MaxValue;
        int c = (int)InByte();
        if (_inOver) throw Damaged();
        if (c == 0) return false;
        if (c is 1 or 2)
        {
            if (c == 1) { _wpos = 0; _filled = 0; _needDictReset = false; }
            else if (_needDictReset) throw Damaged();
            _chunkLeft = (InByte() << 8 | InByte()) + 1;
            _chunkStored = true;
            _inLimit = _chunkLeft;
            return true;
        }
        if (c < 0x80) throw Damaged();
        long unpacked = ((long)(c & 0x1F) << 16 | InByte() << 8 | InByte()) + 1;
        long packed = (InByte() << 8 | InByte()) + 1;
        int mode = c >> 5 & 3;
        if (mode == 3) { _wpos = 0; _filled = 0; _needDictReset = false; }
        else if (_needDictReset) throw Damaged();
        if (mode >= 2) { SetProps((int)InByte()); _needProps = false; }
        else if (_needProps) throw Damaged();
        if (_inOver) throw Damaged();
        if (mode >= 1) ResetState();
        _chunkLeft = unpacked;
        _chunkStored = false;
        _inLimit = packed;
        InitRange();
        return true;
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    /// <inheritdoc/>
    public override int Read(Span<byte> buffer)
    {
        int n = 0;
        while (n < buffer.Length && !_end)
        {
            long wantTotal = buffer.Length - n;
            if (_outSize >= 0) wantTotal = Math.Min(wantTotal, _outSize - _pos - n);
            if (wantTotal <= 0) { _end = true; break; }
            if (!_lzma2)
            {
                int start = n;
                bool more = DecodeLzma(buffer, ref n, n + (int)wantTotal);
                if (_inOver) throw Damaged();
                if (!more) { if (_outSize >= 0 && _pos + n < _outSize) throw Damaged(); _end = true; }
                if (n == start && more) break;
                continue;
            }
            if (_chunkLeft == 0)
            {
                if (!NextChunk()) { _end = true; if (_outSize >= 0 && _pos + n < _outSize) throw Damaged(); break; }
            }
            int take = (int)Math.Min(wantTotal, _chunkLeft);
            if (_chunkStored)
            {
                for (int i = 0; i < take; i++) Put((byte)InByte(), buffer, ref n);
                if (_inOver) throw Damaged();
            }
            else
            {
                int before = n;
                if (!DecodeLzma(buffer, ref n, n + take)) throw Damaged(); // LZMA2 chunks carry no end marker
                if (_inOver) throw Damaged();
                take = n - before;
            }
            _chunkLeft -= take;
            if (_chunkLeft == 0 && !_chunkStored)
            {
                if (_pending > 0) throw Damaged(); // a match runs past its chunk
                // the bytes of the chunk the range decoder did not need (its flush) are skipped
                while (_inLimit > 0 && !_inOver) InByte();
                _inOver = false;
            }
        }
        _pos += n;
        return n;
    }

    /// <inheritdoc/>
    public override bool CanRead => true;
    /// <inheritdoc/>
    public override bool CanSeek => false;
    /// <inheritdoc/>
    public override bool CanWrite => false;
    /// <inheritdoc/>
    public override long Length => _outSize >= 0 ? _outSize : throw new NotSupportedException();
    /// <inheritdoc/>
    public override long Position { get => _pos; set => throw new NotSupportedException(); }
    /// <inheritdoc/>
    public override void Flush() { }
    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();
    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing) _in.Dispose();
        base.Dispose(disposing);
    }
}
