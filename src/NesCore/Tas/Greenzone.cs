namespace NesCore.Tas;

/// <summary>
/// TAS editor "greenzone": raw snapshots (<see cref="Nes.SaveStateRaw"/>, no frame buffer) of the emulation state at frame
/// boundaries, indexed by frame: state f = the state after f frames of the movie (before frame f is emulated). A state stays valid
/// as long as the input of frames &lt; f is unchanged, so an edit of frame e drops every state after e (<see cref="InvalidateAfter"/>).
/// Every frame is captured; when <see cref="MemoryBudget"/> is exceeded the states far from the cursor are thinned out in tiers
/// (keep every <see cref="SparseInterval"/>th, then every 10x that, ...) while the <see cref="DenseWindow"/> frames before the
/// cursor stay every-frame, like the rewind buffer's budget. Frame 0 is always kept.
/// Not thread-safe: use under the host's emulation lock.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001", Justification = "owns only a MemoryStream, which holds no OS resource")]
public sealed class Greenzone
{
    public long MemoryBudget = 512L * 1024 * 1024;
    public int DenseWindow = 600;
    public int SparseInterval = 60;

    byte[]?[] _states = new byte[1024][];
    int _count, _top = -1;
    long _bytes;
    readonly MemoryStream _tmp = new();

    public int Count => _count;
    public long MemoryUsed => _bytes;
    /// <summary>Highest frame with a state, -1 if none.</summary>
    public int LastFrame => _top;

    public void Clear()
    {
        _states = new byte[1024][];
        _count = 0; _bytes = 0; _top = -1;
    }

    public bool Has(int frame) => frame >= 0 && frame < _states.Length && _states[frame] != null;

    /// <summary>Snapshot of the current emulation state as the state of <paramref name="frame"/>.</summary>
    public void Capture(int frame, Nes nes)
    {
        if (frame < 0) return;
        nes.SaveStateRaw(_tmp);
        if (frame >= _states.Length) Array.Resize(ref _states, Math.Max(frame + 1, _states.Length * 2));
        var old = _states[frame];
        int len = (int)_tmp.Length;
        var b = old != null && old.Length == len ? old : new byte[len];
        Buffer.BlockCopy(_tmp.GetBuffer(), 0, b, 0, len);
        if (old == null) _count++; else _bytes -= old.Length;
        _bytes += len;
        _states[frame] = b;
        if (frame > _top) _top = frame;
    }

    /// <summary>Restores the state of <paramref name="frame"/> (must exist). The frame buffer is not restored.</summary>
    public void Load(int frame, Nes nes) => nes.LoadStateRaw(_states[frame]!);

    /// <summary>The highest frame &lt;= <paramref name="frame"/> that has a state, or -1.</summary>
    public int NearestAtOrBefore(int frame)
    {
        for (int f = Math.Min(frame, _top); f >= 0; f--) if (_states[f] != null) return f;
        return -1;
    }

    /// <summary>Drops every state after <paramref name="frame"/> (the input of frame <paramref name="frame"/> changed).</summary>
    public void InvalidateAfter(int frame)
    {
        for (int f = Math.Max(0, frame + 1); f <= _top; f++) Drop(f);
        _top = Math.Min(_top, Math.Max(-1, frame));
        while (_top >= 0 && _states[_top] == null) _top--;
    }

    void Drop(int f)
    {
        var s = _states[f];
        if (s == null) return;
        _bytes -= s.Length; _count--; _states[f] = null;
    }

    /// <summary>Enforces <see cref="MemoryBudget"/>: thins out states outside the dense window before <paramref name="cursor"/>.</summary>
    public void Prune(int cursor)
    {
        if (_bytes <= MemoryBudget) return;
        long interval = Math.Max(2, SparseInterval);
        while (_bytes > MemoryBudget && interval < int.MaxValue / 4)
        {
            // farthest from the cursor first: after the cursor from the end, then before the window from the start
            for (int f = _top; f > cursor && _bytes > MemoryBudget; f--) if (f % interval != 0) Drop(f);
            int windowStart = cursor - DenseWindow;
            for (int f = 1; f < windowStart && _bytes > MemoryBudget; f++) if (f % interval != 0) Drop(f);
            interval *= 10;
        }
        if (_bytes > MemoryBudget) // still too much (tiny budget): the dense window too, oldest first
            for (int f = 1; f <= _top && _bytes > MemoryBudget; f++) if (f != cursor) Drop(f);
        while (_top >= 0 && _states[_top] == null) _top--;
    }
}
