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
    static readonly string[] RomExt = { ".nes", ".zip", ".fds", ".unf", ".unif" };
    static readonly string[] ImgExt = { ".png", ".jpg", ".jpeg" };

    public static bool IsRom(string name) => RomExt.Contains(System.IO.Path.GetExtension(name).ToLowerInvariant());

    static string PathFor(Context c) => System.IO.Path.Combine(c.FilesDir!.AbsolutePath, FileName);
    static string Clean(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');

    public static (List<LibEntry> recent, List<(string uri, string name)> folders) Load(Context c)
    {
        var recent = new List<LibEntry>();
        var folders = new List<(string, string)>();
        lock (Gate)
        {
            try
            {
                var p = PathFor(c);
                if (File.Exists(p))
                    foreach (var line in File.ReadAllLines(p))
                    {
                        var f = line.Split('\t');
                        if (f.Length >= 4 && f[0] == "R") recent.Add(new LibEntry { Uri = f[1], Name = f[2], LastPlayed = long.TryParse(f[3], out var t) ? t : 0 });
                        else if (f.Length >= 3 && f[0] == "F") folders.Add((f[1], f[2]));
                    }
            }
            catch { }
        }
        return (recent, folders);
    }

    static void Save(Context c, List<LibEntry> recent, List<(string uri, string name)> folders)
    {
        try
        {
            var lines = new List<string>();
            foreach (var r in recent) lines.Add($"R\t{Clean(r.Uri)}\t{Clean(r.Name)}\t{r.LastPlayed}");
            foreach (var f in folders) lines.Add($"F\t{Clean(f.uri)}\t{Clean(f.name)}");
            File.WriteAllLines(PathFor(c), lines);
        }
        catch { }
    }

    /// <summary>Records that a ROM was just loaded (moves it to the top).</summary>
    public static void Touch(Context c, string uri, string name)
    {
        lock (Gate)
        {
            var (recent, folders) = Load(c);
            recent.RemoveAll(e => e.Uri == uri);
            recent.Insert(0, new LibEntry { Uri = uri, Name = name, LastPlayed = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() });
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
            c.ContentResolver!.ReleasePersistableUriPermission(Android.Net.Uri.Parse(uri)!, ActivityFlags.GrantReadUriPermission);
        }
        catch { }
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

    /// <summary>Scans a tree for ROMs (bounded depth / count). Throws SecurityException-like exceptions if the grant was revoked.</summary>
    public static List<LibEntry> Scan(Context c, string treeUriStr, string folderName, CancellationToken ct, int maxDepth = 4, int maxDocs = 3000)
    {
        var result = new List<LibEntry>();
        var tree = Android.Net.Uri.Parse(treeUriStr)!;
        var resolver = c.ContentResolver!;
        var queue = new Queue<(string id, int depth)>();
        queue.Enqueue((DocumentsContract.GetTreeDocumentId(tree)!, 0));
        int visited = 0;
        string[] cols = { DocumentsContract.Document.ColumnDocumentId, DocumentsContract.Document.ColumnDisplayName, DocumentsContract.Document.ColumnMimeType };
        while (queue.Count > 0 && visited < maxDocs && !ct.IsCancellationRequested)
        {
            var (dirId, depth) = queue.Dequeue();
            var children = DocumentsContract.BuildChildDocumentsUriUsingTree(tree, dirId)!;
            var roms = new List<(string id, string name)>();
            var imgs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (var cur = resolver.Query(children, cols, null, null, null))
            {
                if (cur == null) { if (depth == 0) throw new IOException("Folder not accessible"); continue; }
                while (cur.MoveToNext() && visited < maxDocs)
                {
                    visited++;
                    string id = cur.GetString(0) ?? "", name = cur.GetString(1) ?? "", mime = cur.GetString(2) ?? "";
                    if (mime == DocumentsContract.Document.MimeTypeDir) { if (depth < maxDepth) queue.Enqueue((id, depth + 1)); }
                    else if (IsRom(name)) roms.Add((id, name));
                    else if (ImgExt.Contains(System.IO.Path.GetExtension(name).ToLowerInvariant())) imgs[System.IO.Path.GetFileNameWithoutExtension(name)] = id;
                }
            }
            foreach (var (id, name) in roms)
            {
                var e = new LibEntry { Uri = DocumentsContract.BuildDocumentUriUsingTree(tree, id)!.ToString()!, Name = name, Folder = folderName };
                if (imgs.TryGetValue(System.IO.Path.GetFileNameWithoutExtension(name), out var art))
                    e.Art = DocumentsContract.BuildDocumentUriUsingTree(tree, art)!.ToString();
                result.Add(e);
            }
        }
        result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return result;
    }
}
