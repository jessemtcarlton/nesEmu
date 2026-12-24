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
    /// <summary>A recent game: the system it ran as (the library's system filter, when no scan or index knows the file).</summary>
    public NesCore.Systems.ConsoleSystem? RanAs;
    public string Title => Patch?.Name ?? Rom?.Title ?? System.IO.Path.GetFileNameWithoutExtension(Name);
    public string FavKey => Key ?? Uri;
    /// <summary>The key the play counts and "Most played" / "Recent" use (NesCore.Library.PlayStats): a patched game is its own game.</summary>
    public string PlayKey => Patch != null ? NesCore.Library.PlayStats.PatchKey(Patch.Game.Rom, Patch.Game.Patch) : FavKey;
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
    static readonly string[] RomExt = { ".nes", ".zip", ".fds", ".unf", ".unif", ".nsf", ".nsfe", ".gb", ".gbc", ".sfc", ".smc", ".swc", ".fig", ".st", ".bs", ".gba", ".agb", ".sms", ".mk3", ".gg", ".sg", ".sc", ".md", ".gen", ".smd", ".bin", ".32x", ".vb", ".vboy", ".min", ".pce", ".sgx",
        ".gbs", ".vgm", ".vgz", ".spc", ".sid", ".hes", ".kss", ".sap", ".gsf", ".minigsf" }; // music rips: the music player
    static readonly string[] ImgExt = { ".png", ".jpg", ".jpeg" };

    public static bool IsRom(string name) => RomExt.Contains(System.IO.Path.GetExtension(name).ToLowerInvariant());

    static string PathFor(Context c) => System.IO.Path.Combine(c.FilesDir!.AbsolutePath, FileName);
    static string Clean(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');

    public static (List<LibEntry> recent, List<(string uri, string name)> folders) Load(Context c)
    {
        var (recent, folders, _) = LoadAll(c);
        return (recent, folders);
    }

    /// <summary>Recent ROMs (R lines: uri, name, last played, key, system it ran as), folders (F) and favourite keys (V).</summary>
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
                        if (f.Length >= 4 && f[0] == "R") recent.Add(new LibEntry { Uri = f[1], Name = f[2], LastPlayed = long.TryParse(f[3], out var t) ? t : 0, Key = f.Length >= 5 && f[4].Length > 0 ? f[4] : null,
                                                             RanAs = f.Length >= 6 && Enum.TryParse<NesCore.Systems.ConsoleSystem>(f[5], out var sys) ? sys : null });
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
            foreach (var r in recent) lines.Add($"R\t{Clean(r.Uri)}\t{Clean(r.Name)}\t{r.LastPlayed}\t{Clean(r.Key ?? "")}\t{r.RanAs}");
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

    const string StatsFile = "play_stats.txt";

    /// <summary>How often and when each game was played (NesCore.Library.PlayStats: the library's Recent and Most played orders).</summary>
    public static NesCore.Library.PlayStats LoadStats(Context c)
    {
        lock (Gate)
        {
            try
            {
                var p = System.IO.Path.Combine(c.FilesDir!.AbsolutePath, StatsFile);
                return NesCore.Library.PlayStats.Parse(File.Exists(p) ? File.ReadAllText(p) : null);
            }
            catch (IOException) { return new NesCore.Library.PlayStats(); }
        }
    }

    /// <summary>Counts a play under the game's uri and, when known, its CRC key: a scanned game is looked up by its uri
    /// (<see cref="LibEntry.FavKey"/>), an indexed one or a game opened another way by its key.</summary>
    static void CountPlay(Context c, string uri, string? key, long now) => CountPlays(c, s => s.Played(uri, key, now));

    /// <summary>Counts a play of a patched game (its base ROM and patch: NesCore.Library.PlayStats.PatchKey), apart from the plain ROM.</summary>
    public static void CountPatchedPlay(Context c, string romUri, string patchUri)
    {
        lock (Gate) CountPlays(c, s => s.Played(NesCore.Library.PlayStats.PatchKey(romUri, patchUri), null, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
    }

    static void CountPlays(Context c, Action<NesCore.Library.PlayStats> count)
    {
        try
        {
            var stats = LoadStats(c);
            count(stats);
            File.WriteAllText(System.IO.Path.Combine(c.FilesDir!.AbsolutePath, StatsFile), stats.Serialize());
        }
        catch (IOException) { } // a count is not worth an error
    }

    /// <summary>Records that a ROM was just loaded (moves it to the top). <paramref name="key"/>: RomIndex.KeyForRom of the image, so the
    /// play shows up on the matching index entry even when the ROM was opened another way. <paramref name="count"/> false: the
    /// game was resumed at start (not a play of its own), so it moves to the top but is not counted.</summary>
    public static void Touch(Context c, string uri, string name, string? key = null, NesCore.Systems.ConsoleSystem? system = null, bool count = true)
    {
        lock (Gate)
        {
            var (recent, folders) = Load(c);
            recent.RemoveAll(e => e.Uri == uri || (key != null && e.Key == key));
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            recent.Insert(0, new LibEntry { Uri = uri, Name = name, Key = key, LastPlayed = now, RanAs = system });
            if (count) CountPlay(c, uri, key, now);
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

    /// <summary>The scan cache of a folder (<see cref="NesCore.Library.ScanCache"/>, in the app's files, one per tree): each file's
    /// probe with the size and date it was made for, and its document id and box art id (Extra = "id|artId").</summary>
    static string CachePath(Context c, string treeUri) =>
        System.IO.Path.Combine(c.FilesDir!.AbsolutePath, "library-cache", NesCore.Library.ScanCache.FileNameFor(treeUri));

    static LibEntry MakeEntry(Android.Net.Uri tree, string treeUriStr, string folderName, string rel, string id, string? artId, long size, NesCore.Systems.RomProbe probe)
    {
        string name = rel[(rel.LastIndexOf('/') + 1)..];
        var rom = NesCore.Library.RomIndex.ScannedEntry(rel, probe);
        rom.Size = Math.Max(0, size);
        NesCore.Library.RomIndex.Complete(rom, treeUriStr);
        return new LibEntry
        {
            Uri = DocumentsContract.BuildDocumentUriUsingTree(tree, id)!.ToString()!, Name = name, Folder = folderName, Rom = rom,
            Art = string.IsNullOrEmpty(artId) ? null : DocumentsContract.BuildDocumentUriUsingTree(tree, artId)!.ToString(),
        };
    }

    static void SortEntries(List<LibEntry> list) => list.Sort((a, b) =>
    {
        int k = string.CompareOrdinal(a.Rom!.SortTitle, b.Rom!.SortTitle);
        return k != 0 ? k : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
    });

    /// <summary>The games the last scan of the tree saved (no provider query: shown at once while <see cref="Scan"/> checks for
    /// changes); null when there is no cache.</summary>
    public static List<LibEntry>? FromCache(Context c, string treeUriStr, string folderName)
    {
        var cache = NesCore.Library.ScanCache.Load(CachePath(c, treeUriStr), treeUriStr);
        if (cache.Count == 0) return null;
        var tree = Android.Net.Uri.Parse(treeUriStr)!;
        var list = new List<LibEntry>();
        foreach (var (rel, it) in cache.Snapshot())
        {
            var probe = NesCore.Library.RomIndex.WithFolder(folderName + "/" + rel, it.Probe); // the Game & Watch set's folder
            if (probe.System == null) continue;
            var ids = it.Extra.Split('|');
            if (ids[0].Length == 0) continue;
            list.Add(MakeEntry(tree, treeUriStr, folderName, rel, ids[0], ids.Length > 1 ? ids[1] : null, it.Size, probe));
        }
        SortEntries(list);
        return list;
    }

    /// <summary>Looks through a library folder (up to 8 levels) for firmware (NesCore.Firmware.FirmwareIndex.Check: loose files of a
    /// known firmware size, zips named like firmware), adding what it finds to <paramref name="into"/>. Locations are document URIs.</summary>
    public static void ScanFirmware(Context c, string treeUriStr, NesCore.Firmware.FirmwareIndex into, CancellationToken ct, int maxDocs = 40000)
    {
        var tree = Android.Net.Uri.Parse(treeUriStr)!;
        var resolver = c.ContentResolver!;
        var queue = new Queue<(string id, int depth)>();
        queue.Enqueue((DocumentsContract.GetTreeDocumentId(tree)!, 0));
        string[] cols = { DocumentsContract.Document.ColumnDocumentId, DocumentsContract.Document.ColumnDisplayName, DocumentsContract.Document.ColumnMimeType,
                          DocumentsContract.Document.ColumnSize };
        int visited = 0;
        while (queue.Count > 0 && visited < maxDocs && !ct.IsCancellationRequested)
        {
            var (dirId, depth) = queue.Dequeue();
            var found = new List<(string id, string name, long size)>();
            using (var cur = resolver.Query(DocumentsContract.BuildChildDocumentsUriUsingTree(tree, dirId)!, cols, null, null, null))
            {
                if (cur == null) continue;
                while (cur.MoveToNext() && visited < maxDocs)
                {
                    visited++;
                    string id = cur.GetString(0) ?? "", name = cur.GetString(1) ?? "", mime = cur.GetString(2) ?? "";
                    if (mime == DocumentsContract.Document.MimeTypeDir) { if (depth < 8) queue.Enqueue((id, depth + 1)); }
                    else found.Add((id, name, cur.IsNull(3) ? -1 : cur.GetLong(3)));
                }
            }
            foreach (var (id, name, size) in found)
            {
                if (ct.IsCancellationRequested) return;
                bool zip = name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
                if (!zip && !NesCore.Firmware.FirmwareCatalog.IsCandidateSize(size) && !name.Contains("bios", StringComparison.OrdinalIgnoreCase)) continue;
                var uri = DocumentsContract.BuildDocumentUriUsingTree(tree, id)!;
                // the URI ends with the document id, which keeps the file's name and folders for the checks on names ("[BIOS]", "BIOS Files")
                into.Check(uri.ToString()!, size, () => resolver.OpenInputStream(uri) ?? throw new IOException("Cannot open " + name));
            }
        }
    }

    /// <summary>
    /// Scans a tree for ROMs (bounded depth / count). Every entry gets the shared library entry (<see cref="LibEntry.Rom"/>: title,
    /// tags, region from GoodNES or No-Intro names, category from the top-level subfolder) and its system and mapper from the start of
    /// the file (<see cref="NesCore.Systems.RomProbe"/>: a zip is read as a stream up to its first game entry, so zipped Game Boy games
    /// are listed as Game Boy / Color before they are opened). Files that are not games this app runs (a zip of archives, another
    /// system's zip) are left out, and so are folders named after another system (<see cref="NesCore.Library.RomIndex.FolderHint"/>).
    /// Only new or changed files are opened (the scan cache, saved for the next start). <paramref name="progress"/> gets the games
    /// found so far and a status line about every 250 ms. Throws SecurityException-like exceptions if the grant was revoked.
    /// </summary>
    public static List<LibEntry> Scan(Context c, string treeUriStr, string folderName, CancellationToken ct, Action<List<LibEntry>, string>? progress = null,
                                      int maxDepth = 4, int maxDocs = 20000)
    {
        var result = new List<LibEntry>();
        string cachePath = CachePath(c, treeUriStr);
        var cache = NesCore.Library.ScanCache.Load(cachePath, treeUriStr);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long lastReport = 0;
        int files = 0, opened = 0;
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
                    if (mime == DocumentsContract.Document.MimeTypeDir)
                    {
                        if (depth < maxDepth && !NesCore.Library.RomIndex.FolderHint(name).Skip) queue.Enqueue((id, depth + 1, rel + name + "/"));
                    }
                    else if (IsRom(name)) roms.Add((id, name, cur.IsNull(3) ? -1 : cur.GetLong(3), cur.IsNull(4) ? 0 : cur.GetLong(4)));
                    else if (ImgExt.Contains(System.IO.Path.GetExtension(name).ToLowerInvariant())) imgs[System.IO.Path.GetFileNameWithoutExtension(name)] = id;
                }
            }
            foreach (var (id, name, size, mod) in roms)
            {
                if (ct.IsCancellationRequested) break;
                string relPath = rel + name;
                seen.Add(relPath);
                files++;
                imgs.TryGetValue(System.IO.Path.GetFileNameWithoutExtension(name), out var art);
                NesCore.Systems.RomProbe probe;
                bool read = true;
                if (cache.TryGet(relPath, size, mod, out var hit)) probe = hit.Probe;
                else
                {
                    (probe, read) = Probe(resolver, DocumentsContract.BuildDocumentUriUsingTree(tree, id)!.ToString()!, name, size);
                    opened++;
                }
                if (read) cache.Set(relPath, new NesCore.Library.ScanCache.Item(size, mod, probe, id + "|" + art));
                probe = NesCore.Library.RomIndex.WithFolder(folderName + "/" + relPath, probe); // a .bin or zip in the Game & Watch set's folder
                if (probe.System == null) continue; // not a game this app runs
                result.Add(MakeEntry(tree, treeUriStr, folderName, relPath, id, art, size, probe));
                if (progress != null && sw.ElapsedMilliseconds - lastReport >= 250)
                {
                    lastReport = sw.ElapsedMilliseconds;
                    progress(result.ToList(), $"scanning… {files} files, {result.Count} games" + (opened > 0 ? $", {opened} opened" : ""));
                }
            }
        }
        if (!ct.IsCancellationRequested) cache.RetainOnly(seen);
        try { cache.Save(cachePath); }
        catch (IOException) { } // the next start scans again
        SortEntries(result);
        return result;
    }

    /// <summary>System and mapper of a scanned file from its first bytes; by its name when it cannot be read now (Read false: not
    /// cached, so the next scan tries again).</summary>
    static (NesCore.Systems.RomProbe Probe, bool Read) Probe(ContentResolver resolver, string uri, string name, long size)
    {
        NesCore.Systems.RomProbe p;
        try
        {
            using var s = resolver.OpenInputStream(Android.Net.Uri.Parse(uri)!);
            p = s == null ? NesCore.Systems.RomProbe.NotAGame : NesCore.Systems.RomProbe.OfStream(s, name, size);
        }
        catch (Exception ex) when (ex is IOException or Java.Lang.SecurityException or Java.IO.IOException)
        {
            // unreadable now: the name decides (a zip is not listed); opening a listed file reports why
            p = NesCore.Systems.RomFiles.SystemOfName(name) is { } sys ? new(sys, -1)
                : name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)
                    ? NesCore.Systems.RomProbe.NotAGame : new(NesCore.Systems.ConsoleSystem.Nes, -1);
            return (p, false);
        }
        return (p, true);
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
            if (!NesCore.Library.RomIndex.OpensOnAndroid(e)) continue; // a music playlist: the desktop app only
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
