using System.Globalization;
using System.Text;

namespace NesCore.Library;

/// <summary>
/// What a library scan learnt about each file of one folder, kept by the host in its own data folder (never in the ROM folder):
/// the file's relative path, size and modification time, and the <see cref="Systems.RomProbe"/> made from its first bytes. A
/// rescan opens only files that are new or whose size or time changed; files that are gone drop out. Files that are not games
/// are remembered too (a null system), so they are not opened again either. <see cref="Item.Extra"/> is free text for the host
/// (Android keeps the document ids there). Thread-safe.
/// </summary>
public sealed class ScanCache
{
    /// <summary>One file: size and modification time (any unit the host uses consistently) when probed, and the probe.</summary>
    public readonly record struct Item(long Size, long Modified, Systems.RomProbe Probe, string Extra = "");

    const string Magic = "BeamRacer library scan cache 1";
    readonly Dictionary<string, Item> _items = new(StringComparer.Ordinal);

    /// <summary>The folder (path or uri) the relative paths belong to.</summary>
    public string Root { get; }

    public ScanCache(string root) { Root = root ?? ""; }

    public int Count { get { lock (_items) return _items.Count; } }

    /// <summary>A copy of the items, path order.</summary>
    public List<KeyValuePair<string, Item>> Snapshot()
    {
        lock (_items) return _items.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>The item for <paramref name="relPath"/> if the file still has this size and time.</summary>
    public bool TryGet(string relPath, long size, long modified, out Item item)
    {
        lock (_items)
            if (_items.TryGetValue(relPath, out item) && item.Size == size && item.Modified == modified) return true;
        item = default;
        return false;
    }

    public void Set(string relPath, Item item)
    {
        lock (_items) _items[relPath] = item;
    }

    /// <summary>Drops every file not in <paramref name="present"/> (deleted or moved away).</summary>
    public void RetainOnly(IReadOnlySet<string> present)
    {
        ArgumentNullException.ThrowIfNull(present);
        lock (_items)
            foreach (var k in _items.Keys.Where(k => !present.Contains(k)).ToList()) _items.Remove(k);
    }

    /// <summary>The cache file name for a folder: a hash of its path, so each library folder has its own file.</summary>
    public static string FileNameFor(string root)
    {
        ArgumentNullException.ThrowIfNull(root);
        ulong h = 14695981039346656037;
        foreach (char c in root.Replace('\\', '/').TrimEnd('/').ToLowerInvariant()) { h ^= c; h *= 1099511628211; }
        return "scan-" + h.ToString("x16", CultureInfo.InvariantCulture) + ".tsv";
    }

    /// <summary>Reads a cache written by <see cref="Save"/>; an empty cache when the file is missing, damaged, or for another folder.</summary>
    public static ScanCache Load(string path, string root)
    {
        var cache = new ScanCache(root);
        try
        {
            using var r = new StreamReader(path, Encoding.UTF8);
            // the header names the folder and, after a tab, the plugin platforms the probes were made with: when they changed,
            // files that were "not a game" are probed again (a new plugin may claim them)
            if (r.ReadLine() is not { } head || !head.StartsWith(Magic + "\t" + root, StringComparison.Ordinal)) return cache;
            string rest = head[(Magic.Length + 1 + root.Length)..];
            if (rest.Length > 0 && rest[0] != '\t') return cache;
            bool samePlugins = (rest.Length > 0 ? rest[1..] : "") == Systems.Platforms.Signature;
            string? line;
            while ((line = r.ReadLine()) != null)
            {
                var f = line.Split('\t');
                if (f.Length < 5 || !long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long size)
                    || !long.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long mod)
                    || !int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int mapper)) continue;
                Systems.RomProbe probe;
                if (f[3].StartsWith("p:", StringComparison.Ordinal))
                {
                    // a plugin platform, by its id (its runtime value changes from run to run); gone: probed again
                    if (Systems.Platforms.Find(f[3][2..]) is not { IsBuiltIn: false } pe) continue;
                    probe = new Systems.RomProbe(pe.System, mapper);
                }
                else if (!int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int sys)) continue;
                else if (sys < 0 && !samePlugins) continue;
                else probe = sys < 0 ? Systems.RomProbe.NotAGame : new Systems.RomProbe((Systems.ConsoleSystem)sys, mapper);
                cache._items[f[0]] = new Item(size, mod, probe, f.Length > 5 ? f[5] : "");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { cache._items.Clear(); }
        return cache;
    }

    /// <summary>Writes the cache (to a temporary file first, so a crash never leaves half a file).</summary>
    public void Save(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var sb = new StringBuilder(Magic).Append('\t').Append(Root);
        if (Systems.Platforms.Signature is { Length: > 0 } plugins) sb.Append('\t').Append(plugins);
        sb.Append('\n');
        foreach (var (rel, it) in Snapshot())
        {
            if (rel.Contains('\t', StringComparison.Ordinal) || rel.Contains('\n', StringComparison.Ordinal)) continue;
            sb.Append(rel).Append('\t').Append(it.Size.ToString(CultureInfo.InvariantCulture)).Append('\t')
              .Append(it.Modified.ToString(CultureInfo.InvariantCulture)).Append('\t')
              .Append(it.Probe.System is { } s ? (Systems.Platforms.IsPlugin(s) ? "p:" + Systems.Platforms.IdOf(s) : ((int)s).ToString(CultureInfo.InvariantCulture)) : "-1").Append('\t')
              .Append(it.Probe.Mapper.ToString(CultureInfo.InvariantCulture)).Append('\t')
              .Append(it.Extra.Replace('\t', ' ').Replace('\n', ' ')).Append('\n');
        }
        if (Path.GetDirectoryName(path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
        File.Move(tmp, path, true);
    }
}
