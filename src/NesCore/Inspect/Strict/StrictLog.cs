namespace NesCore.Inspect.Strict;

/// <summary>
/// The warnings of the strict-hardware checks, each kind, instruction and address once (later meetings only count). Written on the
/// emulation thread, read by the windows and the debug server through <see cref="Since"/>; every member is thread-safe. Holds at
/// most <see cref="MaxWarnings"/> different warnings: the rest are counted in <see cref="Dropped"/>.
/// </summary>
public sealed class StrictLog
{
    /// <summary>Different warnings kept.</summary>
    public const int MaxWarnings = 5000;

    readonly object _lock = new();
    readonly List<StrictWarning> _list = [];
    readonly Dictionary<(StrictKind, int, long, long), StrictWarning> _seen = [];
    long _next = 1;

    /// <summary>Warnings not kept because the log was full.</summary>
    public long Dropped { get; private set; }

    /// <summary>Different warnings kept.</summary>
    public int Count { get { lock (_lock) return _list.Count; } }

    /// <summary>True when this kind, processor, instruction and address have not been reported yet; else counts the meeting and
    /// returns false. Call before building the text, so a repeated warning costs no string.</summary>
    public bool IsNew(StrictKind kind, int cpu, long pc, long address)
    {
        lock (_lock)
        {
            if (_seen.TryGetValue((kind, cpu, pc, address), out var w)) { w.Count++; return false; }
            if (_list.Count >= MaxWarnings) { Dropped++; return false; }
            return true;
        }
    }

    /// <summary>Adds a warning that <see cref="IsNew"/> said is new (<paramref name="info"/>: <see cref="StrictWarning.Info"/>).</summary>
    public void Add(StrictKind kind, int cpu, string cpuName, long pc, long address, long frame, string text, bool info = false)
    {
        lock (_lock)
        {
            var key = (kind, cpu, pc, address);
            if (_seen.ContainsKey(key) || _list.Count >= MaxWarnings) return;
            var w = new StrictWarning(_next++, kind, cpuName, pc, address, frame, text) { Info = info };
            _seen[key] = w;
            _list.Add(w);
        }
    }

    /// <summary>The warnings after sequence number <paramref name="sequence"/> (0: all), oldest first.</summary>
    public List<StrictWarning> Since(long sequence)
    {
        lock (_lock)
        {
            int i = _list.Count;
            while (i > 0 && _list[i - 1].Sequence > sequence) i--;
            return _list.GetRange(i, _list.Count - i);
        }
    }

    /// <summary>Forgets every warning.</summary>
    public void Clear()
    {
        lock (_lock) { _list.Clear(); _seen.Clear(); Dropped = 0; }
    }
}
