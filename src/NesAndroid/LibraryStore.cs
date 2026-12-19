using Android.Content;
using Android.Provider;

namespace NesAndroid;

public sealed class LibEntry
{
    public string Uri = "";
    public string Name = "";
    public long LastPlayed;     // unix ms, 0 = never (scanned only)
    public string? Art;         // image document uri (same base name, same folder), if any
    public string? Folder;      // display name of the scanned folder
    /// <summary>Favourite / history key: "crc:..." (CRC32 without iNES header) when known, else the uri.</summary>
    public string? Key;
    /// <summary>The index.csv entry when the ROM comes from an indexed folder (title, category, region, ...).</summary>
    public NesCore.Library.RomEntry? Rom;
    /// <summary>Set for a patched game (ROM + patch): Uri / Name are the base ROM's, Rom / Art its base's index entry and art.</summary>
    public PatchRecord? Patch;
    /// <summary>Patched game whose ROM or patch cannot be read: the reason (shown greyed).</summary>
    public string? Problem;
    public string Title => Patch?.Name ?? Rom?.Title ?? System.IO.Path.GetFileNameWithoutExtension(Name);
    public string FavKey => Key ?? Uri;
}

/// <summary>A folder with an index.csv: its parsed index and the ROMs resolved to SAF document uris.</summary>
public sealed class IndexedFolder
{
    public NesCore.Library.RomIndex Index = null!;
    public List<LibEntry> Games = new();
    public int Missing;            // index rows whose file was not found in the tree
    public double ListMs, ParseMs, TotalMs;
    public bool FromCache;
}

/// <summary>
/// Persisted game library: recently played ROM uris and user-added folder (tree) uris. Stored as a small tab separated
/// file in the app files dir (excluded from backup: uri grants do not survive a restore). Also scans folders.
/// </summary>
public static class LibraryStore
{
    public const int MaxRecent = 50;
    const string FileName = "library.json"; // historical name used in the backup rules; the content is plain text lines
    static readonly object Gate = new();
    static readonly string[] RomExt = { ".nes", ".zip", ".fds", ".unf", ".unif", ".nsf", ".nsfe", ".gb", ".gbc" };
    static readonly string[] ImgExt = { ".png", ".jpg", ".jpeg" };

    public static bool IsRom(string name) => RomExt.Contains(System.IO.Path.GetExtension(name).ToLowerInvariant());

    static string PathFor(Context c) => System.IO.Path.Combine(c.FilesDir!.AbsolutePath, FileName);
    static string Clean(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');

    public static (List<LibEntry> recent, List<(string uri, string name)> folders) Load(Context c)
    {
        var (recent, folders, _) = LoadAll(c);
        return (recent, folders);
    }

    /// <summary>Recent ROMs (R lines: uri, name, last played, key), folders (F) and favourite keys (V).</summary>
    public static (List<LibEntry> recent, List<(string uri, string name)> folders, HashSet<string> favourites) LoadAll(Context c)
    {
        var recent = new List<LibEntry>();
        var folders = new List<(string, string)>();
        var favs = new HashSet<string>(StringComparer.Ordinal);
        lock (Gate)
        {
            try
            {
                var p = PathFor(c);
                if (File.Exists(p))
                    foreach (var line in File.ReadAllLines(p))
                    {
                        var f = line.Split('\t');
                        if (f.Length >= 4 && f[0] == "R") recent.Add(new LibEntry { Uri = f[1], Name = f[2], LastPlayed = long.TryParse(f[3], out var t) ? t : 0, Key = f.Length >= 5 && f[4].Length > 0 ? f[4] : null });
                        else if (f.Length >= 3 && f[0] == "F") folders.Add((f[1], f[2]));
                        else if (f.Length >= 2 && f[0] == "V") favs.Add(f[1]);
                    }
            }
            catch { }
        }
        return (recent, folders, favs);
    }

    static void Save(Context c, List<LibEntry> recent, List<(string uri, string name)> folders, HashSet<string>? favourites = null)
    {
        try
        {
            favourites ??= LoadAll(c).favourites;
            var lines = new List<string>();
            foreach (var r in recent) lines.Add($"R\t{Clean(r.Uri)}\t{Clean(r.Name)}\t{r.LastPlayed}\t{Clean(r.Key ?? "")}");
            foreach (var f in folders) lines.Add($"F\t{Clean(f.uri)}\t{Clean(f.name)}");
            foreach (var v in favourites) lines.Add($"V\t{Clean(v)}");
            File.WriteAllLines(PathFor(c), lines);
        }
        catch { }
    }

    /// <summary>Adds or removes a favourite (key: <see cref="LibEntry.FavKey"/>). Returns the new state.</summary>
    public static bool ToggleFavourite(Context c, string key)
    {
        lock (Gate)
        {
            var (recent, folders, favs) = LoadAll(c);
            bool on = !favs.Remove(key);
            if (on) favs.Add(key);
            Save(c, recent, folders, favs);
            return on;
        }
    }

    /// <summary>Records that a ROM was just loaded (moves it to the top). <paramref name="key"/>: RomIndex.KeyForRom of the image, so the
    /// play shows up on the matching index entry even when the ROM was opened another way.</summary>
    public static void Touch(Context c, string uri, string name, string? key = null)
    {
        lock (Gate)
        {
            var (recent, folders) = Load(c);
            recent.RemoveAll(e => e.Uri == uri || (key != null && e.Key == key));
            recent.Insert(0, new LibEntry { Uri = uri, Name = name, Key = key, LastPlayed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
            if (recent.Count > MaxRecent)
            {
                foreach (var old in recent.Skip(MaxRecent)) Release(c, old.Uri, folders);
                recent.RemoveRange(MaxRecent, recent.Count - MaxRecent);
            }
            Save(c, recent, folders);
        }
    }

    public static void RemoveRecent(Context c, string uri)
    {
        lock (Gate)
        {
            var (recent, folders) = Load(c);
            recent.RemoveAll(e => e.Uri == uri);
            Release(c, uri, folders);
            Save(c, recent, folders);
        }
    }

    public static void AddFolder(Context c, string uri, string name)
    {
        lock (Gate)
        {
            var (recent, folders) = Load(c);
            if (folders.Any(f => f.uri == uri)) return;
            folders.Add((uri, name));
            Save(c, recent, folders);
        }
    }

    public static void RemoveFolder(Context c, string uri)
    {
        lock (Gate)
        {
            var (recent, folders) = Load(c);
            folders.RemoveAll(f => f.uri == uri);
            Save(c, recent, folders);
            try { c.ContentResolver!.ReleasePersistableUriPermission(Android.Net.Uri.Parse(uri)!, ActivityFlags.GrantReadUriPermission); } catch { }
        }
    }

    // Drops the persisted grant of a single-document uri (ones under a saved folder are covered by the tree grant).
    static void Release(Context c, string uri, List<(string uri, string name)> folders)
    {
        try
        {
            if (folders.Any(f => uri.StartsWith(f.uri, StringComparison.Ordinal))) return;
            if (uri.Contains("/tree/")) return;
            if (PatchStore.Uses(c, uri)) return; // still the ROM or the patch of a patched game
            c.ContentResolver!.ReleasePersistableUriPermission(Android.Net.Uri.Parse(uri)!, ActivityFlags.GrantReadUriPermission);
        }
        catch { }
    }

    /// <summary>Drops the read grant of a single document nothing refers to any more (not a recent ROM, not under a saved folder,
    /// not part of a patched game).</summary>
    public static void ReleaseIfUnused(Context c, string uri)
    {
        lock (Gate)
        {
            var (recent, folders) = Load(c);
            if (recent.Any(e => e.Uri == uri)) return;
            Release(c, uri, folders);
        }
    }

    /// <summary>True if we still hold a persisted read grant covering the uri (or it is not a SAF uri at all).</summary>
    public static bool CanRead(Context c, string uri)
    {
        try
        {
            using var s = c.ContentResolver!.OpenInputStream(Android.Net.Uri.Parse(uri)!);
            return s != null;
        }
        catch { return false; }
    }

    /// <summary>Probe results by document uri, with the size and modification time they were made for (a rescan only opens new or
    /// changed files).</summary>
    static readonly Dictionary<string, (long size, long mod, NesCore.Systems.RomProbe probe)> ProbeCache = new();

    /// <summary>
    /// Scans a tree for ROMs (bounded depth / count). Every entry gets the shared library entry (<see cref="LibEntry.Rom"/>: title,
    /// tags, region from GoodNES or No-Intro names, category from the top-level subfolder) and its system and mapper from the start of
    /// the file (<see cref="NesCore.Systems.RomProbe"/>: a zip is read as a stream up to its first game entry, so zipped Game Boy games
    /// are listed as Game Boy / Color before they are opened). A zip of archives (a whole set packed up) is left out. Throws
    /// SecurityException-like exceptions if the grant was revoked.
    /// </summary>
    public static List<LibEntry> Scan(Context c, string treeUriStr, string folderName, CancellationToken ct, int maxDepth = 4, int maxDocs = 20000)
    {
        var result = new List<LibEntry>();
        var tree = Android.Net.Uri.Parse(treeUriStr)!;
        var resolver = c.ContentResolver!;
        var queue = new Queue<(string id, int depth, string rel)>();
        queue.Enqueue((DocumentsContract.GetTreeDocumentId(tree)!, 0, ""));
        int visited = 0;
        string[] cols = { DocumentsContract.Document.ColumnDocumentId, DocumentsContract.Document.ColumnDisplayName, DocumentsContract.Document.ColumnMimeType,
                          DocumentsContract.Document.ColumnSize, DocumentsContract.Document.ColumnLastModified };
        while (queue.Count > 0 && visited < maxDocs && !ct.IsCancellationRequested)
        {
            var (dirId, depth, rel) = queue.Dequeue();
            var children = DocumentsContract.BuildChildDocumentsUriUsingTree(tree, dirId)!;
            var roms = new List<(string id, string name, long size, long mod)>();
            var imgs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var cur = resolver.Query(children, cols, null, null, null))
            {
                if (cur == null) { if (depth == 0) throw new IOException("Folder not accessible"); continue; }
                while (cur.MoveToNext() && visited < maxDocs)
                {
                    visited++;
                    string id = cur.GetString(0) ?? "", name = cur.GetString(1) ?? "", mime = cur.GetString(2) ?? "";
                    if (mime == DocumentsContract.Document.MimeTypeDir) { if (depth < maxDepth) queue.Enqueue((id, depth + 1, rel + name + "/")); }
                    else if (IsRom(name)) roms.Add((id, name, cur.IsNull(3) ? -1 : cur.GetLong(3), cur.IsNull(4) ? 0 : cur.GetLong(4)));
                    else if (ImgExt.Contains(System.IO.Path.GetExtension(name).ToLowerInvariant())) imgs[System.IO.Path.GetFileNameWithoutExtension(name)] = id;
                }
            }
            foreach (var (id, name, size, mod) in roms)
            {
                if (ct.IsCancellationRequested) break;
                string uri = DocumentsContract.BuildDocumentUriUsingTree(tree, id)!.ToString()!;
                var probe = Probe(resolver, uri, name, size, mod);
                if (probe.System == null) continue; // not a game
                var rom = NesCore.Library.RomIndex.ScannedEntry(rel + name, probe);
                rom.Size = Math.Max(0, size);
                NesCore.Library.RomIndex.Complete(rom, treeUriStr);
                var e = new LibEntry { Uri = uri, Name = name, Folder = folderName, Rom = rom };
                if (imgs.TryGetValue(System.IO.Path.GetFileNameWithoutExtension(name), out var art))
                    e.Art = DocumentsContract.BuildDocumentUriUsingTree(tree, art)!.ToString();
                result.Add(e);
            }
        }
        result.Sort((a, b) =>
        {
            int k = string.CompareOrdinal(a.Rom!.SortTitle, b.Rom!.SortTitle);
            return k != 0 ? k : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });
        return result;
    }

    /// <summary>System and mapper of a scanned file from its first bytes (cached per uri, size and date); by its name when it cannot be read.</summary>
    static NesCore.Systems.RomProbe Probe(ContentResolver resolver, string uri, string name, long size, long mod)
    {
        lock (ProbeCache)
            if (ProbeCache.TryGetValue(uri, out var hit) && hit.size == size && hit.mod == mod) return hit.probe;
        NesCore.Systems.RomProbe p;
        try
        {
            using var s = resolver.OpenInputStream(Android.Net.Uri.Parse(uri)!);
            p = s == null ? new(NesCore.Systems.RomFiles.SystemOfName(name) ?? NesCore.Systems.ConsoleSystem.Nes, -1) : NesCore.Systems.RomProbe.OfStream(s, name);
        }
        catch (Exception ex) when (ex is IOException or Java.Lang.SecurityException or Java.IO.IOException)
        {
            p = new(NesCore.Systems.RomFiles.SystemOfName(name) ?? NesCore.Systems.ConsoleSystem.Nes, -1); // unreadable now: the name decides; opening it reports why
        }
        lock (ProbeCache) ProbeCache[uri] = (size, mod, p);
        return p;
    }

    // ------------------------------------------------------------------ folders with an index.csv
    static readonly Dictionary<string, (string csvId, long mod, long size, IndexedFolder folder)> IndexCache = new();

    /// <summary>
    /// If the tree's top level holds index.csv (tools/romset/definitive.py), parses it with the shared NesCore RomIndex and maps every
    /// row's relative path to a SAF document uri with one children query per directory used (the top level plus one per subfolder),
    /// so ~3000 ROMs cost ~6 provider queries. Cached for the process while index.csv is unchanged. Returns null without an index.
    /// </summary>
    public static IndexedFolder? ScanIndexed(Context c, string treeUriStr, string folderName, CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var tree = Android.Net.Uri.Parse(treeUriStr)!;
        var resolver = c.ContentResolver!;
        string rootId = DocumentsContract.GetTreeDocumentId(tree)!;
        string[] cols = { DocumentsContract.Document.ColumnDocumentId, DocumentsContract.Document.ColumnDisplayName, DocumentsContract.Document.ColumnMimeType };
        string[] stamp = { DocumentsContract.Document.ColumnLastModified, DocumentsContract.Document.ColumnSize };
        (long mod, long size) Stamp(string docId)
        {
            using var cur = resolver.Query(DocumentsContract.BuildDocumentUriUsingTree(tree, docId)!, stamp, null, null, null);
            return cur != null && cur.MoveToFirst() ? (cur.IsNull(0) ? 0 : cur.GetLong(0), cur.IsNull(1) ? 0 : cur.GetLong(1)) : (0, 0);
        }
        // one listing per directory: name -> (id, isDir)
        Dictionary<string, (string id, bool dir)> List(string dirId)
        {
            var d = new Dictionary<string, (string, bool)>(StringComparer.OrdinalIgnoreCase);
            using var cur = resolver.Query(DocumentsContract.BuildChildDocumentsUriUsingTree(tree, dirId)!, cols, null, null, null);
            if (cur == null) throw new IOException("Folder not accessible");
            while (cur.MoveToNext())
            {
                string name = cur.GetString(1) ?? "";
                d[name] = (cur.GetString(0) ?? "", cur.GetString(2) == DocumentsContract.Document.MimeTypeDir);
            }
            return d;
        }
        // cached: revalidate with a one-row query of index.csv (modified / size) instead of listing the folder again
        (string csvId, long mod, long size, IndexedFolder folder) hit;
        bool cached;
        lock (IndexCache) cached = IndexCache.TryGetValue(treeUriStr, out hit);
        if (cached)
        {
            try
            {
                if (Stamp(hit.csvId) == (hit.mod, hit.size))
                {
                    hit.folder.FromCache = true;
                    hit.folder.TotalMs = sw.Elapsed.TotalMilliseconds;
                    return hit.folder;
                }
            }
            catch { }
        }
        var root = List(rootId);
        if (!root.TryGetValue(NesCore.Library.RomIndex.IndexFileName, out var csv) || csv.dir) return null;
        var csvStamp = Stamp(csv.id);
        var res = new IndexedFolder();
        double listMs = sw.Elapsed.TotalMilliseconds;
        var t0 = sw.Elapsed.TotalMilliseconds;
        using (var s = resolver.OpenInputStream(DocumentsContract.BuildDocumentUriUsingTree(tree, csv.id)!) ?? throw new IOException("Cannot read index.csv"))
        using (var r = new StreamReader(s, System.Text.Encoding.UTF8, true))
            res.Index = NesCore.Library.RomIndex.Parse(r, treeUriStr);
        res.ParseMs = sw.Elapsed.TotalMilliseconds - t0;

        var dirs = new Dictionary<string, Dictionary<string, (string id, bool dir)>?>(StringComparer.OrdinalIgnoreCase) { [""] = root };
        Dictionary<string, (string id, bool dir)>? Dir(string rel)
        {
            if (dirs.TryGetValue(rel, out var d)) return d;
            int slash = rel.LastIndexOf('/');
            var parent = Dir(slash < 0 ? "" : rel[..slash]);
            string leaf = slash < 0 ? rel : rel[(slash + 1)..];
            d = null;
            if (parent != null && parent.TryGetValue(leaf, out var de) && de.dir)
            {
                var t = sw.Elapsed.TotalMilliseconds;
                try { d = List(de.id); } catch { d = null; }
                listMs += sw.Elapsed.TotalMilliseconds - t;
            }
            dirs[rel] = d;
            return d;
        }
        foreach (var e in res.Index.Entries)
        {
            if (ct.IsCancellationRequested) return null;
            int slash = e.File.LastIndexOf('/');
            var dir = Dir(slash < 0 ? "" : e.File[..slash]);
            string name = e.File[(slash + 1)..];
            if (dir == null || !dir.TryGetValue(name, out var f) || f.dir) { res.Missing++; continue; }
            var le = new LibEntry { Uri = DocumentsContract.BuildDocumentUriUsingTree(tree, f.id)!.ToString()!, Name = name, Folder = folderName, Rom = e, Key = e.Key };
            string stem = System.IO.Path.GetFileNameWithoutExtension(name);
            foreach (var ext in ImgExt)
                if (dir.TryGetValue(stem + ext, out var img)) { le.Art = DocumentsContract.BuildDocumentUriUsingTree(tree, img.id)!.ToString(); break; }
            res.Games.Add(le);
        }
        res.ListMs = listMs;
        res.TotalMs = sw.Elapsed.TotalMilliseconds;
        res.FromCache = false;
        Android.Util.Log.Info("NesLibrary", $"{folderName}: index.csv {res.Index.Entries.Count} rows, {res.Games.Count} resolved, {res.Missing} missing, " +
                                             $"{dirs.Count} dirs listed in {res.ListMs:0} ms, parse {res.ParseMs:0} ms, total {res.TotalMs:0} ms");
        lock (IndexCache) IndexCache[treeUriStr] = (csv.id, csvStamp.mod, csvStamp.size, res);
        return res;
    }
}
