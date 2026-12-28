using System.Buffers.Binary;
using System.Numerics;
using NesCore.Systems;

namespace NesCore;

/// <summary>
/// Rewind support for any <see cref="IConsoleCore"/>: the history of raw (framebuffer-less) snapshots taken every
/// <see cref="Interval"/> frames, with each frame's live controller buttons so a rewound frame re-renders as it was shown.
/// The newest snapshot is kept whole; every older one is stored as its difference to the next newer one (XOR, with the runs of
/// zeros left out), so a frame of history costs what changed in it rather than the whole state: a NES game's ~15 KB snapshot
/// becomes a few hundred bytes. Stepping back undoes one difference; the oldest is dropped for free. The differences live in
/// one arena that grows up to <see cref="MemoryBudget"/> and is never exceeded: past it, the oldest history goes.
/// Not thread-safe: call from the emulation thread (or under the host's emulation lock).
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001", Justification = "owns only a MemoryStream, which holds no OS resource")]
public sealed class RewindBuffer
{
    /// <summary>The rewind speeds a host offers (snapshots stepped back per shown frame).</summary>
    public static readonly int[] Speeds = [1, 2, 4, 8];
    /// <summary>Holding fast-forward while rewinding multiplies the speed by this (scrubbing).</summary>
    public const int ScrubFactor = 4;
    /// <summary>The history lengths a host offers, in seconds (30 s to 10 minutes).</summary>
    public static readonly int[] Lengths = [30, 60, 120, 300, 600];
    /// <summary>The longest history a host may ask for, in seconds.</summary>
    public const int MaxSeconds = 600;
    /// <summary>The largest raw snapshot accepted from a save state's history (no console's comes near it).</summary>
    public const int MaxSnapshotBytes = 64 << 20;

    /// <summary>Capture every Nth frame (1 = every frame, gives real-time reverse playback).</summary>
    public int Interval { get; }
    /// <summary>Requested history length in seconds (at 60 fps).</summary>
    public int Seconds { get; private set; }
    /// <summary>Most bytes the compressed history may take (the newest snapshot and the work buffers come on top: a few states).</summary>
    public long MemoryBudget { get; private set; }

    byte[] _head = [], _alt = [];        // the newest snapshot whole; a work buffer for undoing a difference
    int _headLen;
    bool _hasHead;
    uint[] _headPads = [], _framePads = [];
    int _ports;
    int _cap;                             // most differences kept (Seconds * 60 / Interval - 1)
    int[] _off = [], _len = [];           // ring of differences: arena offset and length
    uint[] _pads = [];                    // buttons (per port) of the frame that ended at each difference's snapshot
    int _first, _n;                       // ring index of the oldest difference, number held
    byte[] _arena = [];
    long _used;                           // bytes of the arena the differences take
    byte[] _enc = [];
    int _frameCounter;
    readonly MemoryStream _tmp = new();

    public RewindBuffer(int seconds = 30, int interval = 1, long memoryBudgetBytes = 64L * 1024 * 1024)
    {
        Seconds = Math.Clamp(seconds, 1, MaxSeconds);
        Interval = Math.Max(1, interval);
        MemoryBudget = Math.Max(1 << 20, memoryBudgetBytes);
        _cap = CapFor(Seconds, Interval);
    }

    static int CapFor(int seconds, int interval) => Math.Max(1, seconds * 60 / interval - 1);

    /// <summary>Number of snapshots currently held.</summary>
    public int Count => _hasHead ? _n + 1 : 0;
    /// <summary>Approximate seconds of history available (at 60 fps).</summary>
    public double SecondsAvailable => Count * Interval / 60.0;
    /// <summary>Bytes currently allocated: the arena, the newest snapshot and the work buffers.</summary>
    public long MemoryUsed => _arena.Length + _head.Length + _alt.Length + _enc.Length + _tmp.Capacity + 4L * (_pads.Length + _off.Length + _len.Length);
    /// <summary>Bytes the compressed history takes (what a save state with history stores, before its own compression).</summary>
    public long HistoryBytes => _used;
    /// <summary>The size of one raw snapshot of the running game (0 before the first capture).</summary>
    public int SnapshotBytes => _headLen;

    /// <summary>
    /// The memory a history of <paramref name="seconds"/> would take for the running game: the average compressed snapshot so far
    /// times the snapshots that length holds, plus the newest snapshot and the work buffers, at most the budget. -1 until a few
    /// snapshots have been taken (nothing to measure yet).
    /// </summary>
    public long EstimateBytes(int seconds)
    {
        if (_n < 8) return -1;
        double avg = (double)_used / _n;
        long hist = (long)Math.Min(avg * CapFor(Math.Clamp(seconds, 1, MaxSeconds), Interval), MemoryBudget);
        return hist + 3L * _headLen;
    }

    /// <summary>Drops all history (call when a ROM is loaded/reset or a save state is loaded). Memory is released.</summary>
    public void Clear()
    {
        _hasHead = false; _headLen = 0; _n = 0; _first = 0; _used = 0; _frameCounter = 0; _ports = 0;
        _head = []; _alt = []; _enc = []; _arena = [];
        _off = []; _len = []; _pads = []; _headPads = []; _framePads = [];
    }

    /// <summary>A new length or budget: history past the new length (or memory) is dropped, the rest kept.</summary>
    public void Reconfigure(int seconds, long memoryBudgetBytes)
    {
        seconds = Math.Clamp(seconds, 1, MaxSeconds);
        memoryBudgetBytes = Math.Max(1 << 20, memoryBudgetBytes);
        if (seconds == Seconds && memoryBudgetBytes == MemoryBudget) return;
        Seconds = seconds; MemoryBudget = memoryBudgetBytes;
        int cap = CapFor(seconds, Interval);
        while (_n > cap) DropOldest();
        while (_n > 0 && _used > MemoryBudget) DropOldest();
        if (_off.Length > 0)
        {
            // the ring arrays at the new size, oldest first
            var off = new int[cap]; var len = new int[cap]; var pads = new uint[cap * _ports];
            for (int i = 0; i < _n; i++)
            {
                int j = (_first + i) % _cap;
                off[i] = _off[j]; len[i] = _len[j];
                Array.Copy(_pads, j * _ports, pads, i * _ports, _ports);
            }
            _off = off; _len = len; _pads = pads; _first = 0; _cap = cap;
            if (_arena.Length > MemoryBudget) Compact(MemoryBudget);
        }
        _cap = cap;
    }

    /// <summary>Call once after every emulated frame (between frames); takes a snapshot every Interval frames.</summary>
    public void Capture(IConsoleCore nes)
    {
        ArgumentNullException.ThrowIfNull(nes);
        if (++_frameCounter < Interval) return;
        _frameCounter = 0;
        nes.SaveStateRaw(_tmp);
        Push(nes, _tmp.GetBuffer().AsSpan(0, (int)_tmp.Length));
    }

    void EnsureShape(IConsoleCore nes)
    {
        if (_off.Length == _cap && _ports > 0) return;
        _ports = Math.Max(1, nes.Input.Ports.Count);
        _off = new int[_cap]; _len = new int[_cap]; _pads = new uint[_cap * _ports];
        _headPads = new uint[_ports]; _framePads = new uint[_ports];
        _first = _n = 0; _used = 0;
    }

    /// <summary>The snapshot <paramref name="cur"/> becomes the newest; the one it replaces is kept as its difference.</summary>
    void Push(IConsoleCore nes, ReadOnlySpan<byte> cur)
    {
        EnsureShape(nes);
        if (_hasHead)
        {
            int n = Encode(_head.AsSpan(0, _headLen), cur);
            if (_n == _cap) DropOldest();
            int off = Alloc(n);
            if (off < 0) DropAll(); // one difference larger than the whole budget: no history, the newest snapshot only
            else
            {
                Buffer.BlockCopy(_enc, 0, _arena, off, n);
                int idx = (_first + _n) % _cap;
                _off[idx] = off; _len[idx] = n; _used += n;
                Array.Copy(_headPads, 0, _pads, idx * _ports, _ports);
                _n++;
            }
        }
        if (_head.Length < cur.Length) _head = Pinned(cur.Length);
        cur.CopyTo(_head);
        _headLen = cur.Length;
        _hasHead = true;
        for (int p = 0; p < _ports; p++) _headPads[p] = p < nes.Input.Ports.Count ? nes.GetPortButtons(p) : 0;
    }

    // on the pinned heap: these live for the whole history, and as ordinary arrays the collector would copy them from the young
    // generation to the old; its pauses showed on phones
    static byte[] Pinned(int n) => GC.AllocateUninitializedArray<byte>(n + n / 8, pinned: true);

    void DropOldest()
    {
        if (_n == 0) return;
        _used -= _len[_first];
        _first = (_first + 1) % _cap;
        _n--;
        if (_n == 0) _first = 0;
    }

    void DropAll() { _n = 0; _first = 0; _used = 0; }

    /// <summary>Room for <paramref name="n"/> bytes in the arena: grows it (up to the budget), else drops the oldest history.
    /// -1 when even an empty arena of the whole budget cannot hold it.</summary>
    int Alloc(int n)
    {
        while (true)
        {
            if (_n == 0)
            {
                if (_arena.Length >= n) return 0;
                if (!Grow(n)) return -1;
                continue;
            }
            int lo = _off[_first];
            int last = (_first + _n - 1) % _cap;
            int hiOff = _off[last], tail = hiOff + _len[last];
            if (hiOff >= lo)
            {
                // one run [lo, tail): room after it, or before it at the start
                if (_arena.Length - tail >= n) return tail;
                if (lo >= n) return 0;
            }
            else if (lo - tail >= n) return tail; // wrapped: [lo, end) and [0, tail), room between
            if (!Grow(_used + n)) DropOldest();
        }
    }

    /// <summary>A larger arena for <paramref name="need"/> bytes of history (doubling, at most the budget), oldest first.</summary>
    bool Grow(long need)
    {
        if (_arena.Length >= MemoryBudget) return false;
        long size = Math.Min(MemoryBudget, Math.Max(Math.Max(_arena.Length * 2L, 256L * 1024), need + need / 4));
        if (size < need || size <= _arena.Length) return false;
        Compact(size);
        return true;
    }

    /// <summary>Moves the differences, oldest first, into a new arena of <paramref name="size"/> bytes.</summary>
    void Compact(long size)
    {
        var a = GC.AllocateUninitializedArray<byte>((int)Math.Min(size, Array.MaxLength), pinned: true);
        int at = 0;
        for (int i = 0; i < _n; i++)
        {
            int j = (_first + i) % _cap;
            Buffer.BlockCopy(_arena, _off[j], a, at, _len[j]);
            _off[j] = at;
            at += _len[j];
        }
        _arena = a;
    }

    /// <summary>
    /// Steps back: drops the newest <paramref name="steps"/> snapshots, restores the one before them and renders it (runs one
    /// frame with the buttons it had, then restores again so the emulation state equals the history's newest snapshot). Returns
    /// false if there is nothing older to go back to. Afterwards the frame buffer holds a picture to show. The audio buffer is
    /// cleared, or with <paramref name="keepAudio"/> holds the sound of the re-rendered frame: played reversed, one frame per step,
    /// that is the game's sound running backwards (the hosts' rewind sound).
    /// </summary>
    public bool StepBack(IConsoleCore nes, bool keepAudio = false, int steps = 1)
    {
        ArgumentNullException.ThrowIfNull(nes);
        if (!_hasHead || _n < 1) return false;
        steps = Math.Clamp(steps, 1, _n);
        for (int s = 0; s < steps; s++)
        {
            Array.Copy(_headPads, _framePads, _ports); // the frame between the restored snapshot and the dropped one
            Pop();
        }
        var mem = new ReadOnlyMemory<byte>(_head, 0, _headLen);
        nes.LoadStateRaw(mem);
        // Re-render (snapshots do not contain the frame buffer) with the input that frame originally had, so the
        // picture matches what was shown when it was first played.
        for (int p = 0; p < _ports && p < nes.Input.Ports.Count; p++) nes.SetPortButtons(p, _framePads[p]);
        nes.RunFrame();
        nes.LoadStateRaw(mem, keepAudio);
        _frameCounter = 0;
        return true;
    }

    /// <summary>Undoes the newest difference: the snapshot before the newest becomes the newest.</summary>
    void Pop()
    {
        int idx = (_first + _n - 1) % _cap;
        int len = Decode(_arena.AsSpan(_off[idx], _len[idx]), _head.AsSpan(0, _headLen), ref _alt);
        (_head, _alt) = (_alt, _head);
        _headLen = len;
        Array.Copy(_pads, idx * _ports, _headPads, 0, _ports);
        _used -= _len[idx];
        _n--;
        if (_n == 0) _first = 0;
    }

    /// <summary>Goes back about <paramref name="seconds"/> seconds at once (Mesen's emu.rewind): drops the newer snapshots and
    /// restores the one that far back (or the oldest), rendering it like <see cref="StepBack"/>. False when there is no history.</summary>
    public bool RewindSeconds(IConsoleCore nes, double seconds)
    {
        ArgumentNullException.ThrowIfNull(nes);
        int snaps = Math.Max(1, (int)Math.Round(seconds * nes.FrameRate / Interval));
        return StepBack(nes, false, snaps);
    }

    /// <summary>Snapshots stepped back per shown frame at a speed (1, 2, 4 or 8), times <see cref="ScrubFactor"/> while
    /// fast-forward is held.</summary>
    public static int StepsPerFrame(int speed, bool scrub) => Math.Clamp(speed, 1, Speeds[^1]) * (scrub ? ScrubFactor : 1);

    /// <summary>The nearest offered speed (settings files may hold anything).</summary>
    public static int ValidSpeed(int speed) => Speeds.MinBy(s => Math.Abs(s - speed));

    /// <summary>The nearest offered length in seconds.</summary>
    public static int ValidLength(int seconds) => Lengths.MinBy(s => Math.Abs(s - seconds));

    // ---------------------------------------------------------------- differences
    // A difference is: the older snapshot's length (varint), then pairs of (zero run, literal run) lengths (varints), each literal
    // followed by its bytes; byte i of the older snapshot is the literal (or 0 in a zero run) XOR byte i of the newer one (0 past
    // its end).
    const int MinZeroRun = 8;

    int Encode(ReadOnlySpan<byte> older, ReadOnlySpan<byte> newer)
    {
        int n = older.Length;
        int max = n + n / 32 + 32;
        if (_enc.Length < max) _enc = Pinned(max);
        if (_alt.Length < n) _alt = Pinned(n);
        var x = _alt.AsSpan(0, n);
        int common = Math.Min(n, newer.Length);
        Xor(older[..common], newer[..common], x);
        older[common..].CopyTo(x[common..]);
        var o = _enc.AsSpan();
        int w = PutVar(o, 0, (uint)n);
        Span<byte> zeros = stackalloc byte[MinZeroRun];
        zeros.Clear();
        int pos = 0;
        while (pos < n)
        {
            int z = x[pos..].IndexOfAnyExcept((byte)0);
            int zr = z < 0 ? n - pos : z;
            pos += zr;
            int k = pos < n ? x[pos..].IndexOf(zeros) : -1;
            int lit = pos >= n ? 0 : k < 0 ? n - pos : k;
            if (w + 10 + lit > o.Length) // incompressible: grow the scratch (worst case is about the snapshot's size)
            {
                var bigger = Pinned(w + 10 + lit + n / 8);
                o[..w].CopyTo(bigger);
                _enc = bigger; o = _enc.AsSpan();
            }
            w = PutVar(o, w, (uint)zr);
            w = PutVar(o, w, (uint)lit);
            x.Slice(pos, lit).CopyTo(o[w..]);
            w += lit; pos += lit;
        }
        return w;
    }

    /// <summary>The older snapshot from its difference and the newer one, into <paramref name="dst"/> (grown as needed). A damaged
    /// difference is an <see cref="InvalidDataException"/>; nothing outside the buffers is touched.</summary>
    static int Decode(ReadOnlySpan<byte> d, ReadOnlySpan<byte> newer, ref byte[] dst)
    {
        int r = 0;
        uint n = GetVar(d, ref r);
        if (n > MaxSnapshotBytes) throw new InvalidDataException("Rewind history is damaged (snapshot too large)");
        if (dst.Length < n) dst = Pinned((int)n);
        var o = dst.AsSpan(0, (int)n);
        int pos = 0;
        while (pos < n)
        {
            uint zr = GetVar(d, ref r), lit = GetVar(d, ref r);
            if (zr > n - pos || lit > n - pos - zr || lit > d.Length - r) throw new InvalidDataException("Rewind history is damaged (bad run)");
            if (zr == 0 && lit == 0) throw new InvalidDataException("Rewind history is damaged (empty run)");
            CopyRef(newer, pos, (int)zr, o);
            pos += (int)zr;
            int l = (int)lit;
            CopyRef(newer, pos, l, o);
            XorInto(o.Slice(pos, l), d.Slice(r, l));
            r += l; pos += l;
        }
        if (r != d.Length) throw new InvalidDataException("Rewind history is damaged (trailing bytes)");
        return (int)n;
    }

    /// <summary>o[pos..pos+len) = the newer snapshot's bytes there (0 past its end).</summary>
    static void CopyRef(ReadOnlySpan<byte> newer, int pos, int len, Span<byte> o)
    {
        int have = Math.Clamp(newer.Length - pos, 0, len);
        if (have > 0) newer.Slice(pos, have).CopyTo(o[pos..]);
        if (have < len) o.Slice(pos + have, len - have).Clear();
    }

    static void Xor(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, Span<byte> dst)
    {
        int i = 0, vc = Vector<byte>.Count;
        for (; i + vc <= a.Length; i += vc) (new Vector<byte>(a[i..]) ^ new Vector<byte>(b[i..])).CopyTo(dst[i..]);
        for (; i < a.Length; i++) dst[i] = (byte)(a[i] ^ b[i]);
    }

    static void XorInto(Span<byte> dst, ReadOnlySpan<byte> b)
    {
        int i = 0, vc = Vector<byte>.Count;
        for (; i + vc <= dst.Length; i += vc) (new Vector<byte>(dst[i..]) ^ new Vector<byte>(b[i..])).CopyTo(dst[i..]);
        for (; i < dst.Length; i++) dst[i] ^= b[i];
    }

    static int PutVar(Span<byte> o, int w, uint v)
    {
        while (v >= 0x80) { o[w++] = (byte)(v | 0x80); v >>= 7; }
        o[w++] = (byte)v;
        return w;
    }

    static uint GetVar(ReadOnlySpan<byte> d, ref int r)
    {
        uint v = 0;
        for (int shift = 0; shift < 35; shift += 7)
        {
            if (r >= d.Length) throw new InvalidDataException("Rewind history is damaged (cut short)");
            byte b = d[r++];
            v |= (uint)(b & 0x7F) << shift;
            if (b < 0x80) return v;
        }
        throw new InvalidDataException("Rewind history is damaged (bad number)");
    }

    // ---------------------------------------------------------------- history in save states
    const int ExportVersion = 1;

    /// <summary>
    /// The history as bytes for a save state (<see cref="StateHistoryChunk"/>): the differences oldest first with their buttons.
    /// The newest snapshot is not stored: it is the state itself, which the load restores first; <see cref="Import"/> checks the
    /// loaded console against its length and checksum. Takes the console's present state as the newest snapshot first (between
    /// frames), so the history ends exactly at the saved state. Null when there is no history to keep.
    /// </summary>
    public byte[]? Export(IConsoleCore nes)
    {
        ArgumentNullException.ThrowIfNull(nes);
        if (!_hasHead) return null;
        nes.SaveStateRaw(_tmp);
        var cur = _tmp.GetBuffer().AsSpan(0, (int)_tmp.Length);
        if (!cur.SequenceEqual(_head.AsSpan(0, _headLen))) Push(nes, cur);
        if (_n == 0) return null;
        using var ms = new MemoryStream((int)Math.Min(int.MaxValue, _used + 64 + 4L * _ports * (_n + 1) + 4L * _n));
        using var w = new BinaryWriter(ms);
        w.Write(ExportVersion); w.Write(Interval); w.Write(_ports); w.Write(_n); w.Write(_headLen);
        w.Write(Cartridge.Crc32Of(_head.AsSpan(0, _headLen)));
        for (int p = 0; p < _ports; p++) w.Write(_headPads[p]);
        for (int i = 0; i < _n; i++)
        {
            int j = (_first + i) % _cap;
            w.Write(_len[j]);
            for (int p = 0; p < _ports; p++) w.Write(_pads[j * _ports + p]);
            w.Write(_arena, _off[j], _len[j]);
        }
        w.Flush();
        w.Write(Cartridge.Crc32Of(ms.GetBuffer().AsSpan(0, (int)ms.Length))); // last: the whole history's checksum
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>
    /// Reads a history made by <see cref="Export"/> into a new buffer, right after the save state it came with was loaded into
    /// <paramref name="nes"/>. Null with the reason when it does not fit: another build (the loaded console's snapshot differs
    /// from the one the history ends at), another console, or damage (every difference is undone once here, so a damaged one is
    /// refused now rather than during a rewind). Past <paramref name="seconds"/> or the budget, the oldest history is left out.
    /// </summary>
    public static RewindBuffer? Import(IConsoleCore nes, byte[] data, int seconds, long memoryBudgetBytes, out string? why)
    {
        ArgumentNullException.ThrowIfNull(nes);
        why = null;
        try
        {
            int r = 0, end = data.Length - 4;
            if (end < 0 || Cartridge.Crc32Of(data.AsSpan(0, end)) != BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(end))) { why = "it is damaged"; return null; }
            int Int() { if (r + 4 > end) throw new InvalidDataException("cut short"); int v = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(r)); r += 4; return v; }
            if (Int() != ExportVersion) { why = "it was made by a newer version"; return null; }
            int interval = Int(), ports = Int(), n = Int(), headLen = Int();
            uint crc = (uint)Int();
            if (interval is < 1 or > 60 || ports is < 1 or > 16 || n < 1 || headLen is < 1 or > MaxSnapshotBytes) { why = "it is damaged"; return null; }
            if (ports != Math.Max(1, nes.Input.Ports.Count)) { why = "it is for another controller setup"; return null; }
            var rb = new RewindBuffer(seconds, interval, memoryBudgetBytes);
            nes.SaveStateRaw(rb._tmp);
            var cur = rb._tmp.GetBuffer().AsSpan(0, (int)rb._tmp.Length);
            if (cur.Length != headLen || Cartridge.Crc32Of(cur) != crc) { why = "it was made by another build of BeamRacer"; return null; }
            var headPads = new uint[ports];
            for (int p = 0; p < ports; p++) headPads[p] = (uint)Int();
            // the entries, oldest first; only the newest that fit the length and the budget are kept
            var offs = new List<(int Off, int Len, int Pads)>();
            for (int i = 0; i < n; i++)
            {
                int len = Int();
                int padsAt = r;
                r += 4 * ports;
                if (len < 1 || r > end || len > end - r) { why = "it is damaged"; return null; }
                offs.Add((r, len, padsAt));
                r += len;
            }
            if (r != end) { why = "it is damaged"; return null; }
            int keep = Math.Min(n, rb._cap);
            long bytes = 0;
            int from = n;
            while (from > n - keep && bytes + offs[from - 1].Len <= rb.MemoryBudget) { from--; bytes += offs[from].Len; }
            if (from == n) { why = "it does not fit the rewind memory"; return null; }
            // undo every kept difference once, newest first: a damaged one is refused before anything is used
            byte[] a = cur.ToArray(), b = [];
            int aLen = a.Length;
            for (int i = n - 1; i >= from; i--)
            {
                aLen = Decode(data.AsSpan(offs[i].Off, offs[i].Len), a.AsSpan(0, aLen), ref b);
                (a, b) = (b, a);
            }
            rb.EnsureShapeFor(ports);
            rb._arena = GC.AllocateUninitializedArray<byte>((int)Math.Max(bytes, 1), pinned: true);
            int at = 0;
            for (int i = from; i < n; i++)
            {
                int j = i - from;
                data.AsSpan(offs[i].Off, offs[i].Len).CopyTo(rb._arena.AsSpan(at));
                rb._off[j] = at; rb._len[j] = offs[i].Len; at += offs[i].Len;
                for (int p = 0; p < ports; p++) rb._pads[j * ports + p] = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offs[i].Pads + 4 * p));
            }
            rb._n = n - from; rb._first = 0; rb._used = bytes;
            rb._head = Pinned(cur.Length);
            cur.CopyTo(rb._head);
            rb._headLen = cur.Length; rb._hasHead = true;
            headPads.CopyTo(rb._headPads, 0);
            return rb;
        }
        catch (InvalidDataException) { why = "it is damaged"; return null; }
    }

    void EnsureShapeFor(int ports)
    {
        _ports = ports;
        _off = new int[_cap]; _len = new int[_cap]; _pads = new uint[_cap * _ports];
        _headPads = new uint[_ports]; _framePads = new uint[_ports];
        _first = _n = 0; _used = 0;
    }
}
