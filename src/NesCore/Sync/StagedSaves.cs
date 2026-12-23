namespace NesCore.Sync;

/// <summary>
/// Save files a host has decided to write, staged while it holds its emulation lock and written after the lock is let go, so
/// the emulation thread never waits on a disk. <see cref="Stage"/> keeps no copy of its own: the caller passes data it has
/// already cloned. Each path keeps only its latest staged data. A write that fails is kept and tried again after
/// <see cref="RetryMs"/>, the first failure of a run of failures is reported once through the notice, and a successful write
/// ends the run.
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
    readonly object _lk = new();   // guards _items and _pending (taken under the host's lock: never wait on _io while holding it)
    readonly Dictionary<string, Item> _items = new(StringComparer.Ordinal);
    readonly Action<string> _notice;
    bool _reported;                // under _io
    volatile bool _pending;

    /// <param name="notice">Receives the first failure of a run of failures (the host's notice, shown to the user).</param>
    public StagedSaves(Action<string> notice) => _notice = notice;

    /// <summary>Something is staged and not yet written.</summary>
    public bool Pending => _pending;

    /// <summary>Stages a write of <paramref name="data"/> to <paramref name="path"/> (null: delete the file). With a
    /// <paramref name="guard"/>, the write goes through it (the file's old layout is kept as a backup first). Call under the
    /// host's emulation lock; <see cref="Flush"/> writes it outside that lock.</summary>
    public void Stage(string path, byte[]? data, SaveLayoutGuard? guard = null, int layout = 0)
    {
        lock (_lk)
        {
            _items[path] = new Item { Data = data, Guard = guard, Layout = layout };
            _pending = true;
        }
    }

    /// <summary>Writes what is staged and due, in the order of the paths' staging. Call it outside the emulation lock: it is file
    /// I/O. Flushes are serialised, so a later flush never writes before an earlier one.</summary>
    public void Flush()
    {
        if (!_pending) return;
        string? report = null; // the notice is raised after _io is let go: its handler may wait for the emulation thread
        lock (_io)
        {
            var due = new List<KeyValuePair<string, Item>>();
            long now = Environment.TickCount64;
            lock (_lk)
            {
                foreach (var kv in _items) if (kv.Value.NotBefore <= now) due.Add(kv);
                foreach (var kv in due) _items.Remove(kv.Key);
                _pending = _items.Count > 0;
            }
            bool wrote = false;
            foreach (var (path, item) in due)
            {
                try
                {
                    if (item.Data is null) { if (File.Exists(path)) File.Delete(path); }
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                        if (item.Guard is { } guard) guard.Write(path, item.Data, item.Layout);
                        else SaveSync.WriteAtomic(path, item.Data);
                    }
                    wrote = true;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // kept for the next try, unless the host has staged newer data for the path meanwhile
                    lock (_lk)
                    {
                        if (!_items.ContainsKey(path)) { item.NotBefore = now + RetryMs; _items[path] = item; _pending = true; }
                    }
                    if (!_reported)
                    {
                        _reported = true;
                        report ??= $"Could not write {Path.GetFileName(path)}: {e.Message} (the save is kept in memory and written again)";
                    }
                }
            }
            if (wrote && due.Count > 0) _reported = false;
        }
        if (report != null) _notice(report);
    }
}
