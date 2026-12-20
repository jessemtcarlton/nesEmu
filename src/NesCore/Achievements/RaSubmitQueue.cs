using System.Text.Json;

namespace NesCore.Achievements;

/// <summary>An unlock or leaderboard entry waiting to reach the server.</summary>
public sealed class RaPendingSubmit
{
    /// <summary>"award" or "lboard".</summary>
    public string Kind = "award";
    public string User = "";
    public uint Id;
    public bool Hardcore;
    public int Score;
    public string Hash = "";
    public DateTime WhenUtc;
    /// <summary>Title for notifications once it goes through.</summary>
    public string Title = "";
    /// <summary>Submission attempts so far (not persisted; entries read back from disk count as already tried).</summary>
    public int Attempts;
}

/// <summary>
/// Unlocks and leaderboard entries that have not reached RetroAchievements yet (no network, server busy). They are
/// written to disk at once, so a crash or quitting offline does not lose them, and are retried with exponential backoff
/// (1 s doubling to 120 s, as rc_client does); a late submission reports how long ago it happened ("o" parameter).
/// Entries the server rejects outright are dropped. The file holds no password or token. Every entry names the user who
/// earned it and is only ever submitted while that user is logged in (with their token); entries of a user who logged out
/// or switched account wait here until that user logs in again.
/// </summary>
public sealed class RaSubmitQueue
{
    readonly string? _path;
    readonly object _lock = new();
    readonly List<RaPendingSubmit> _items = new();

    public RaSubmitQueue(string? path)
    {
        _path = path;
        Load();
    }

    public int Count { get { lock (_lock) return _items.Count; } }

    /// <summary>Entries earned by <paramref name="user"/> (user names compare case-insensitively, as the server does).</summary>
    public int CountFor(string user) { lock (_lock) return _items.Count(i => string.Equals(i.User, user, StringComparison.OrdinalIgnoreCase)); }

    public List<RaPendingSubmit> Snapshot() { lock (_lock) return new List<RaPendingSubmit>(_items); }

    public void Add(RaPendingSubmit item)
    {
        lock (_lock)
        {
            // one entry per achievement/mode (re-triggering offline must not queue duplicates)
            if (item.Kind == "award" && _items.Exists(i => i.Kind == "award" && i.Id == item.Id && i.User == item.User && i.Hardcore == item.Hardcore))
                return;
            _items.Add(item);
            Save();
        }
    }

    public void Remove(RaPendingSubmit item)
    {
        lock (_lock)
        {
            if (_items.Remove(item)) Save();
        }
    }

    void Load()
    {
        if (_path == null || !File.Exists(_path)) return;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(_path));
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                _items.Add(new RaPendingSubmit
                {
                    Kind = e.GetProperty("kind").GetString() ?? "award",
                    User = e.GetProperty("user").GetString() ?? "",
                    Id = e.GetProperty("id").GetUInt32(),
                    Hardcore = e.GetProperty("hardcore").GetBoolean(),
                    Score = e.TryGetProperty("score", out var s) ? s.GetInt32() : 0,
                    Hash = e.TryGetProperty("hash", out var h) ? h.GetString() ?? "" : "",
                    WhenUtc = DateTime.SpecifyKind(new DateTime(e.GetProperty("when").GetInt64()), DateTimeKind.Utc),
                    Title = e.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "",
                    Attempts = 1,
                });
            }
        }
        catch (Exception)
        {
            // a damaged queue file is not fatal; keep what parsed
        }
    }

    void Save()
    {
        if (_path == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartArray();
                foreach (var i in _items)
                {
                    w.WriteStartObject();
                    w.WriteString("kind", i.Kind);
                    w.WriteString("user", i.User);
                    w.WriteNumber("id", i.Id);
                    w.WriteBoolean("hardcore", i.Hardcore);
                    w.WriteNumber("score", i.Score);
                    w.WriteString("hash", i.Hash);
                    w.WriteNumber("when", i.WhenUtc.Ticks);
                    w.WriteString("title", i.Title);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            string tmp = _path + ".tmp";
            File.WriteAllBytes(tmp, ms.ToArray());
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception)
        {
            // disk full / read-only: the entries stay queued in memory
        }
    }
}
