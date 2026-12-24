namespace NesCore.Sync;

/// <summary>
/// Save files a host has decided to write, staged while it holds its emulation lock and written after the lock is let go, so
/// the emulation thread never waits on a disk. <see cref="Stage"/> keeps no copy of its own: the caller passes data it has
/// already cloned. Each path keeps only its latest staged data. A write that fails (for any reason) is kept and tried again after
/// <see cref="RetryMs"/> (or at the next <c>Flush(all: true)</c>, which the host calls when it closes a game or exits). The first
/// failure of a run of failures on a path is reported once through the notice, and a successful write ends that run.
/// <see cref="Read"/> gives a host the file as it will be once the staged writes are done, so a load that follows a save in the
/// same lock reads what was saved.
/// </summary>
public sealed class StagedSaves
{
    /// <summary>How long a failed write waits before it is tried again (the battery flush interval).</summary>
    public const long RetryMs = 5000;

    sealed class Item
    {
        public byte[]? Data;     // null: delete the file
        public SaveLayoutGuard? Guard;
        public int Layout;
        public long NotBefore;   // Environment.TickCount64 before which a failed write is not tried again
    }

    readonly object _io = new();   // one flush at a time: the files are written in the order they were staged
    readonly object _lk = new();   // guards _items, _writing and _busy (taken under the host's lock: never wait on _io while holding it)
    readonly Dictionary<string, Item> _items = new(StringComparer.Ordinal);   // staged, not yet being written
    readonly Dictionary<string, Item> _writing = new(StringComparer.Ordinal); // being written by the flush in progress
    readonly HashSet<string> _failing = new(StringComparer.Ordinal);          // under _io: paths whose failure was reported and not yet written
    readonly Action<string> _notice;
    volatile bool _busy;           // something is staged or being written

    /// <param name="notice">Receives the first failure of a run of failures on a file (the host's notice, shown to the user).</param>
    public StagedSaves(Action<string> notice) => _notice = notice;

    /// <summary>Test seam: called with the path of each file just before the flush writes it (outside the host's lock, under the
    /// flush's own lock). A hook that throws makes that write fail, as a locked file would.</summary>
    public Action<string>? BeforeWrite { get; set; }

    /// <summary>Something is staged or being written and is not yet done.</summary>
    public bool Pending => _busy;

    /// <summary>Stages a write of <paramref name="data"/> to <paramref name="path"/> (null: delete the file). With a
    /// <paramref name="guard"/>, the write goes through it (the file's old layout is kept as a backup first). Call under the
    /// host's emulation lock; <see cref="Flush"/> writes it outside that lock.</summary>
    public void Stage(string path, byte[]? data, SaveLayoutGuard? guard = null, int layout = 0)
    {
        lock (_lk)
        {
            _items[path] = new Item { Data = data, Guard = guard, Layout = layout };
            _busy = true;
        }
    }

    /// <summary>Drops what is staged for <paramref name="path"/>: the file was replaced from outside (an import), so the staged data
    /// is not its newer data.</summary>
    public void Discard(string path)
    {
        lock (_lk)
        {
            _items.Remove(path);
            _busy = _items.Count > 0 || _writing.Count > 0;
        }
    }

    /// <summary>The file at <paramref name="path"/> as it will be once the staged writes are done: the staged data when a write for it is
    /// pending or in progress (null for a pending delete), else the file's bytes (null when there is no file). Callers read saves through
    /// this, under their lock too, so a save staged a moment ago is read as staged.</summary>
    public byte[]? Read(string path)
    {
        lock (_lk)
        {
            if ((_items.TryGetValue(path, out var item) || _writing.TryGetValue(path, out item)) && item is { } staged)
                return staged.Data is null ? null : (byte[])staged.Data.Clone();
        }
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    /// <summary>Writes what is staged and due, in the order of the paths' staging. Call it outside the emulation lock: it is file
    /// I/O. Flushes are serialised, so a later flush never writes before an earlier one. With <paramref name="all"/>, a failed
    /// write is tried now, not after its retry interval (the host's close, exit and game swap).</summary>
    public void Flush(bool all = false)
    {
        if (!_busy) return;
        // nothing due and nothing in flight: return without the list or the '_io' wait (the frame calls this every frame)
        bool any;
        lock (_lk)
        {
            any = _writing.Count > 0;
            if (!any) foreach (var it in _items.Values) if (all || it.NotBefore <= Environment.TickCount64) { any = true; break; }
        }
        if (!any) return;
        var notices = new List<string>(); // raised after _io is let go: a notice handler may wait for the emulation thread
        lock (_io)
        {
            var due = new List<KeyValuePair<string, Item>>();
            long now = Environment.TickCount64;
            lock (_lk)
            {
                foreach (var kv in _items) if (all || kv.Value.NotBefore <= now) due.Add(kv);
                foreach (var kv in due) { _items.Remove(kv.Key); _writing[kv.Key] = kv.Value; }
            }
            foreach (var (path, item) in due)
            {
                try
                {
                    BeforeWrite?.Invoke(path);
                    if (item.Data is null) { if (File.Exists(path)) File.Delete(path); }
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                        if (item.Guard is { } guard) guard.Write(path, item.Data, item.Layout);
                        else SaveSync.WriteAtomic(path, item.Data);
                    }
                    lock (_lk) _writing.Remove(path);
                    _failing.Remove(path);
                }
                catch (Exception e)
                {
                    // kept for the next try, unless the host has staged newer data for the path meanwhile; never thrown to the host
                    lock (_lk)
                    {
                        _writing.Remove(path);
                        if (!_items.ContainsKey(path)) { item.NotBefore = now + RetryMs; _items[path] = item; }
                    }
                    if (_failing.Add(path))
                        notices.Add($"Could not write {Path.GetFileName(path)}: {e.Message} (the save is kept in memory and written again)");
                }
            }
            lock (_lk) _busy = _items.Count > 0 || _writing.Count > 0;
        }
        foreach (var n in notices) _notice(n);
    }
}
