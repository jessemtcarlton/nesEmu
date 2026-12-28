namespace NesCore.Media;

/// <summary>
/// A deflated stream (RFC 1951) that can be read at any position without inflating it again from its start: while it inflates it
/// keeps a checkpoint at a block boundary about every <see cref="CheckpointSpacing"/> bytes of output (where the compressed bits
/// stood and the 32 KiB of output before it), and a seek starts from the nearest checkpoint at or before the target. A seek back
/// therefore inflates at most about 1 MiB; a disc's data track in a zip reads like a file. The decoder is written from the RFC
/// (stored, fixed and dynamic Huffman blocks); it refuses damaged data with <see cref="InvalidDataException"/>.
/// <para>Memory: one 32 KiB window per checkpoint (about 32 KiB per MiB of output) plus the decoder's 64 KiB.</para>
/// </summary>
public sealed class SeekableInflateStream : Stream
{
    /// <summary>Output bytes between two checkpoints (at least; the next block boundary after it).</summary>
    public const int CheckpointSpacing = 1 << 20;
    const int WindowSize = 1 << 15, WindowMask = WindowSize - 1;
    const int InSize = 1 << 15;

    readonly Stream _in;
    readonly long _inLength, _length;
    readonly bool _ownsInput;

    // input: a buffer over the compressed stream and the bit reader
    readonly byte[] _inBuf = new byte[InSize];
    long _inBufStart;  // compressed offset of _inBuf[0]
    int _inPos, _inEnd;
    uint _bits;
    int _bitCount;

    // the last 32 KiB of output (the LZ77 window)
    readonly byte[] _window = new byte[WindowSize];
    long _out;          // bytes produced so far
    long _pos;          // the caller's position

    // block state
    enum State { Header, Stored, Huffman, Done }
    State _state;
    bool _last;
    int _storedLeft;
    int _copyLen, _copyDist;
    readonly Huffman _lit = new(288), _dist = new(32);

    // checkpoints
    readonly List<Checkpoint> _checkpoints = [];
    long _nextCheckpoint;

    sealed class Checkpoint
    {
        public long Out, InOffset;
        public uint Bits;
        public int BitCount;
        public byte[] Window = [];
    }

    /// <summary>Inflates <paramref name="compressed"/> (seekable, read only; positioned anywhere) whose output is
    /// <paramref name="length"/> bytes. <paramref name="ownsInput"/>: dispose it with this stream.</summary>
    public SeekableInflateStream(Stream compressed, long length, bool ownsInput = true)
    {
        ArgumentNullException.ThrowIfNull(compressed);
        if (!compressed.CanSeek) throw new ArgumentException("The compressed stream must be seekable.", nameof(compressed));
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        _in = compressed; _inLength = compressed.Length; _length = length; _ownsInput = ownsInput;
        Restore(new Checkpoint { Out = 0, InOffset = 0, Window = [] });
        _checkpoints.Add(new Checkpoint { Out = 0, InOffset = 0, Window = [] });
        _nextCheckpoint = CheckpointSpacing;
    }

    /// <summary>Checkpoints kept so far (tests).</summary>
    public int Checkpoints => _checkpoints.Count;

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _length;
    public override long Position { get => _pos; set => Seek(value, SeekOrigin.Begin); }
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin)
    {
        long t = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _pos + offset, _ => _length + offset };
        if (t < 0) throw new IOException("Seek before the start of the stream");
        _pos = Math.Min(t, _length);
        return _pos;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> dest)
    {
        if (_pos >= _length || dest.Length == 0) return 0;
        // behind the decoder, or far ahead of it: start from the best checkpoint
        if (_pos < _out || _pos - _out > CheckpointSpacing)
        {
            Checkpoint? best = null;
            foreach (var c in _checkpoints) if (c.Out <= _pos && (best == null || c.Out > best.Out)) best = c;
            if (best != null && (_pos < _out || best.Out > _out)) Restore(best);
        }
        Span<byte> skip = stackalloc byte[4096];
        while (_out < _pos)
        {
            int n = Produce(skip[..(int)Math.Min(skip.Length, _pos - _out)]);
            if (n == 0) throw new InvalidDataException("The deflated data ends before its stated size.");
        }
        int want = (int)Math.Min(dest.Length, _length - _pos);
        int got = 0;
        while (got < want)
        {
            int n = Produce(dest[got..want]);
            if (n == 0) break;
            got += n;
        }
        _pos += got;
        return got;
    }

    void Restore(Checkpoint c)
    {
        _out = c.Out;
        _inBufStart = c.InOffset; _inPos = _inEnd = 0;
        _bits = c.Bits; _bitCount = c.BitCount;
        Array.Clear(_window);
        if (c.Window.Length > 0)
            for (int i = 0; i < c.Window.Length; i++) _window[(c.Out - c.Window.Length + i) & WindowMask] = c.Window[i];
        _state = State.Header; _last = false; _copyLen = 0;
    }

    void TakeCheckpoint()
    {
        int keep = (int)Math.Min(_out, WindowSize);
        var w = new byte[keep];
        for (int i = 0; i < keep; i++) w[i] = _window[(_out - keep + i) & WindowMask];
        long inOffset = _inBufStart + _inPos;
        foreach (var c in _checkpoints) if (c.Out == _out) return;
        _checkpoints.Add(new Checkpoint { Out = _out, InOffset = inOffset, Bits = _bits, BitCount = _bitCount, Window = w });
    }

    // ---------------------------------------------------------------- bits

    int NextByte()
    {
        if (_inPos == _inEnd)
        {
            _inBufStart += _inEnd;
            _inPos = _inEnd = 0;
            if (_inBufStart >= _inLength) return -1;
            _in.Position = _inBufStart;
            _inEnd = _in.Read(_inBuf, 0, (int)Math.Min(InSize, _inLength - _inBufStart));
            if (_inEnd <= 0) { _inEnd = 0; return -1; }
        }
        return _inBuf[_inPos++];
    }

    void Need(int n)
    {
        while (_bitCount < n)
        {
            int b = NextByte();
            if (b < 0) throw new InvalidDataException("The deflated data ends early.");
            _bits |= (uint)b << _bitCount;
            _bitCount += 8;
        }
    }

    int GetBits(int n)
    {
        if (n == 0) return 0;
        Need(n);
        int v = (int)(_bits & ((1u << n) - 1));
        _bits >>= n; _bitCount -= n;
        return v;
    }

    // ---------------------------------------------------------------- decoding

    void Put(byte b) { _window[_out & WindowMask] = b; _out++; }

    /// <summary>Inflates up to dest.Length bytes into dest (and the window); 0 at the end of the data.</summary>
    int Produce(Span<byte> dest)
    {
        int n = 0;
        while (n < dest.Length)
        {
            if (_copyLen > 0)
            {
                byte b = _window[(_out - _copyDist) & WindowMask];
                Put(b); dest[n++] = b; _copyLen--;
                continue;
            }
            switch (_state)
            {
                case State.Done: return n;
                case State.Header:
                    if (_last) { _state = State.Done; return n; }
                    if (_out >= _nextCheckpoint) { TakeCheckpoint(); _nextCheckpoint = _out + CheckpointSpacing; }
                    _last = GetBits(1) == 1;
                    switch (GetBits(2))
                    {
                        case 0:
                            _bits >>= _bitCount & 7; _bitCount -= _bitCount & 7; // to a byte boundary
                            int len = GetBits(16), nlen = GetBits(16);
                            if ((len ^ 0xFFFF) != nlen) throw new InvalidDataException("A stored deflate block's length is damaged.");
                            _storedLeft = len; _state = State.Stored;
                            break;
                        case 1: FixedTables(); _state = State.Huffman; break;
                        case 2: DynamicTables(); _state = State.Huffman; break;
                        default: throw new InvalidDataException("A deflate block has the reserved type 3.");
                    }
                    break;
                case State.Stored:
                    if (_storedLeft == 0) { _state = State.Header; break; }
                    {
                        byte b = (byte)GetBits(8);
                        Put(b); dest[n++] = b; _storedLeft--;
                    }
                    break;
                case State.Huffman:
                    {
                        int sym = Decode(_lit);
                        if (sym < 256) { Put((byte)sym); dest[n++] = (byte)sym; break; }
                        if (sym == 256) { _state = State.Header; break; }
                        sym -= 257;
                        if (sym >= 29) throw new InvalidDataException("A deflate length code is out of range.");
                        int length = LengthBase[sym] + GetBits(LengthExtra[sym]);
                        int ds = Decode(_dist);
                        if (ds >= 30) throw new InvalidDataException("A deflate distance code is out of range.");
                        int dist = DistBase[ds] + GetBits(DistExtra[ds]);
                        if (dist > _out) throw new InvalidDataException("A deflate distance reaches before the data.");
                        _copyLen = length; _copyDist = dist;
                    }
                    break;
            }
        }
        return n;
    }

    static readonly int[] LengthBase = [3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258];
    static readonly int[] LengthExtra = [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0];
    static readonly int[] DistBase = [1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577];
    static readonly int[] DistExtra = [0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13];
    static readonly int[] CodeLengthOrder = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

    void FixedTables()
    {
        Span<byte> l = stackalloc byte[288];
        for (int i = 0; i < 144; i++) l[i] = 8;
        for (int i = 144; i < 256; i++) l[i] = 9;
        for (int i = 256; i < 280; i++) l[i] = 7;
        for (int i = 280; i < 288; i++) l[i] = 8;
        _lit.Build(l);
        Span<byte> d = stackalloc byte[30];
        d.Fill(5);
        _dist.Build(d);
    }

    void DynamicTables()
    {
        int hlit = GetBits(5) + 257, hdist = GetBits(5) + 1, hclen = GetBits(4) + 4;
        if (hlit > 286 || hdist > 30) throw new InvalidDataException("A deflate block has too many codes.");
        Span<byte> cl = stackalloc byte[19];
        cl.Clear();
        for (int i = 0; i < hclen; i++) cl[CodeLengthOrder[i]] = (byte)GetBits(3);
        var clh = new Huffman(19);
        clh.Build(cl);
        Span<byte> lens = stackalloc byte[286 + 30];
        lens.Clear();
        int k = 0;
        while (k < hlit + hdist)
        {
            int sym = Decode(clh);
            if (sym < 16) { lens[k++] = (byte)sym; continue; }
            int rep, val = 0;
            if (sym == 16)
            {
                if (k == 0) throw new InvalidDataException("A deflate code length repeats nothing.");
                val = lens[k - 1]; rep = 3 + GetBits(2);
            }
            else if (sym == 17) rep = 3 + GetBits(3);
            else rep = 11 + GetBits(7);
            if (k + rep > hlit + hdist) throw new InvalidDataException("Deflate code lengths run past their count.");
            for (int i = 0; i < rep; i++) lens[k++] = (byte)val;
        }
        if (lens[256] == 0) throw new InvalidDataException("A deflate block has no end code.");
        _lit.Build(lens[..hlit]);
        _dist.Build(lens.Slice(hlit, hdist));
    }

    /// <summary>A canonical Huffman code: a 9-bit lookup table for short codes, the counts (RFC 1951 3.2.2) for the rest.</summary>
    sealed class Huffman(int maxSymbols)
    {
        public const int FastBits = 9;
        public readonly short[] Fast = new short[1 << FastBits]; // symbol << 4 | length; -1 = longer code
        public readonly short[] Count = new short[16];
        public readonly short[] Symbol = new short[maxSymbols];

        public void Build(ReadOnlySpan<byte> lengths)
        {
            Array.Clear(Count);
            foreach (byte l in lengths) Count[l]++;
            Count[0] = 0;
            Span<short> offs = stackalloc short[16];
            offs[1] = 0;
            for (int i = 1; i < 15; i++) offs[i + 1] = (short)(offs[i] + Count[i]);
            for (int s = 0; s < lengths.Length; s++) if (lengths[s] != 0) Symbol[offs[lengths[s]]++] = (short)s;
            Array.Fill(Fast, (short)-1);
            // the codes in canonical order, written bit-reversed into the table (deflate sends codes most significant bit first)
            int code = 0, index = 0;
            for (int len = 1; len <= 15; len++)
            {
                for (int i = 0; i < Count[len]; i++, code++, index++)
                {
                    if (len > FastBits) continue;
                    int rev = 0;
                    for (int b = 0; b < len; b++) rev |= ((code >> b) & 1) << (len - 1 - b);
                    for (int fill = rev; fill < 1 << FastBits; fill += 1 << len) Fast[fill] = (short)(Symbol[index] << 4 | len);
                }
                code <<= 1;
            }
        }
    }

    int Decode(Huffman h)
    {
        // fast path: the next 9 bits (fewer at the very end of the data)
        while (_bitCount < Huffman.FastBits)
        {
            int b = NextByte();
            if (b < 0) break;
            _bits |= (uint)b << _bitCount;
            _bitCount += 8;
        }
        short f = h.Fast[_bits & ((1 << Huffman.FastBits) - 1)];
        if (f >= 0 && (f & 15) <= _bitCount)
        {
            int len = f & 15;
            _bits >>= len; _bitCount -= len;
            return f >> 4;
        }
        // slow path: bit by bit with the counts
        int code = 0, first = 0, index = 0;
        for (int len = 1; len <= 15; len++)
        {
            code |= GetBits(1);
            int count = h.Count[len];
            if (code - count < first) return h.Symbol[index + (code - first)];
            index += count;
            first += count;
            first <<= 1;
            code <<= 1;
        }
        throw new InvalidDataException("A deflate code is not in its table.");
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _ownsInput) _in.Dispose();
        base.Dispose(disposing);
    }
}
