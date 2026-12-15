using Android.Content;
using Android.Provider;
using NesCore.Sync;

namespace NesAndroid;

/// <summary>
/// The user's sync folder through the Storage Access Framework (ACTION_OPEN_DOCUMENT_TREE): any provider that offers a folder,
/// e.g. local storage synced by Syncthing / FolderSync, Google Drive or OneDrive. Flat: only files directly in the folder.
/// Document providers set the modification time themselves (it cannot be carried over), which the sync manifest absorbs.
/// </summary>
public sealed class SafSyncStore : ISyncStore
{
    static readonly string[] Cols = { DocumentsContract.Document.ColumnDocumentId, DocumentsContract.Document.ColumnDisplayName,
        DocumentsContract.Document.ColumnSize, DocumentsContract.Document.ColumnLastModified, DocumentsContract.Document.ColumnMimeType };

    readonly ContentResolver _cr;
    readonly Android.Net.Uri _tree;
    readonly string _rootId;
    readonly Dictionary<string, string> _ids = new(StringComparer.OrdinalIgnoreCase); // display name -> document id (from List)

    public SafSyncStore(Context c, Android.Net.Uri tree)
    {
        _cr = c.ContentResolver!;
        _tree = tree;
        _rootId = DocumentsContract.GetTreeDocumentId(tree)!;
    }

    static DateTime FromMs(long ms) => ms > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime : DateTime.UnixEpoch;

    public IReadOnlyList<SyncFileInfo> List()
    {
        var list = new List<SyncFileInfo>();
        _ids.Clear();
        var children = DocumentsContract.BuildChildDocumentsUriUsingTree(_tree, _rootId)!;
        using var cur = _cr.Query(children, Cols, null, null, null) ?? throw new IOException("The sync folder cannot be read (access revoked or provider unavailable)");
        while (cur.MoveToNext())
        {
            string id = cur.GetString(0) ?? "", name = cur.GetString(1) ?? "";
            if (cur.GetString(4) == DocumentsContract.Document.MimeTypeDir || name.Length == 0) continue;
            _ids[name] = id;
            list.Add(new SyncFileInfo(name, cur.IsNull(2) ? 0 : cur.GetLong(2), FromMs(cur.IsNull(3) ? 0 : cur.GetLong(3))));
        }
        return list;
    }

    Android.Net.Uri DocUri(string name)
    {
        if (!_ids.TryGetValue(name, out var id)) throw new FileNotFoundException(name);
        return DocumentsContract.BuildDocumentUriUsingTree(_tree, id)!;
    }

    public byte[] Read(string name)
    {
        using var s = _cr.OpenInputStream(DocUri(name)) ?? throw new IOException("Cannot open " + name);
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public SyncFileInfo Write(string name, byte[] data, DateTime modifiedUtc)
    {
        Android.Net.Uri uri;
        if (_ids.ContainsKey(name)) uri = DocUri(name);
        else
        {
            var parent = DocumentsContract.BuildDocumentUriUsingTree(_tree, _rootId)!;
            uri = DocumentsContract.CreateDocument(_cr, parent, "application/octet-stream", name) ?? throw new IOException("Cannot create " + name);
            _ids[name] = DocumentsContract.GetDocumentId(uri)!;
        }
        Stream? os;
        try { os = _cr.OpenOutputStream(uri, "wt"); } // truncate: plain "w" does not truncate on every provider
        catch (Java.Lang.Exception) { os = null; }
        if (os == null)
        {
            // provider without "wt": replace the document
            DocumentsContract.DeleteDocument(_cr, uri);
            var parent = DocumentsContract.BuildDocumentUriUsingTree(_tree, _rootId)!;
            uri = DocumentsContract.CreateDocument(_cr, parent, "application/octet-stream", name) ?? throw new IOException("Cannot create " + name);
            _ids[name] = DocumentsContract.GetDocumentId(uri)!;
            os = _cr.OpenOutputStream(uri, "w") ?? throw new IOException("Cannot write " + name);
        }
        using (os) os.Write(data, 0, data.Length);
        using var cur = _cr.Query(uri, Cols, null, null, null);
        if (cur != null && cur.MoveToFirst())
            return new SyncFileInfo(name, cur.IsNull(2) ? data.Length : cur.GetLong(2), FromMs(cur.IsNull(3) ? 0 : cur.GetLong(3)));
        return new SyncFileInfo(name, data.Length, DateTime.UnixEpoch);
    }

    public void Delete(string name)
    {
        if (!_ids.ContainsKey(name)) return;
        DocumentsContract.DeleteDocument(_cr, DocUri(name));
        _ids.Remove(name);
    }
}

/// <summary>Save sync glue for the Android app: the chosen folder (persisted tree uri), the manifest and one-at-a-time runs.</summary>
public static class AndroidSync
{
    const string Prefs = "nesemu", PrefTree = "sync_tree", PrefTreeName = "sync_tree_name";

    public static Android.Net.Uri? Tree(Context c)
    {
        var s = c.GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetString(PrefTree, null);
        return string.IsNullOrEmpty(s) ? null : Android.Net.Uri.Parse(s);
    }

    public static string? TreeName(Context c) => Tree(c) == null ? null : c.GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetString(PrefTreeName, "folder");

    public static void SetTree(Context c, Android.Net.Uri? tree, string? name)
    {
        var old = Tree(c);
        if (old != null && (tree == null || old.ToString() != tree.ToString()))
            try { c.ContentResolver!.ReleasePersistableUriPermission(old, ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission); } catch { }
        var e = c.GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!;
        if (tree == null) e.Remove(PrefTree)!.Remove(PrefTreeName); else e.PutString(PrefTree, tree.ToString())!.PutString(PrefTreeName, name ?? "folder");
        e.Apply();
    }

    /// <summary>Runs a sync (one game identity, or all) on the calling thread; null when no folder is set. Never throws.</summary>
    public static SyncReport? Run(Context c, string saveDir, string? game)
    {
        var tree = Tree(c);
        if (tree == null) return null;
        try
        {
            lock (SaveSync.Gate)
            {
                string files = c.FilesDir!.AbsolutePath, mp = System.IO.Path.Combine(files, "sync-manifest.tsv");
                var m = SyncManifest.Load(mp, tree.ToString()!);
                var rep = SaveSync.Run(new DirectorySyncStore(saveDir), new SafSyncStore(c, tree), m, game,
                                       SaveSync.KeepIn(System.IO.Path.Combine(files, "sync-conflicts")));
                m.Save(mp);
                return rep;
            }
        }
        catch (Exception ex)
        {
            var r = new SyncReport();
            r.Errors.Add(ex is Java.Lang.SecurityException ? "no access to the sync folder (choose it again)" : ex.Message);
            return r;
        }
    }
}
