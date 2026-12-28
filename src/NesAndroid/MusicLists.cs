using Android.Content;
using Android.Provider;
using NesCore;

namespace NesAndroid;

/// <summary>
/// The folder a playlist of the library names its files in: the library folder (a document tree the app was given) that holds the
/// playlist. A file of the list is found by its document id (the folder's id, then "/" and the name, as the storage provider names
/// documents), and it gets a path under a synthetic folder, "/library/&lt;tree&gt;/...", so the shared list code (relative names, the
/// state keys, the rules) works as it does on the desktop. The paths are keys, not files: the player reads a file by its document uri.
/// </summary>
public sealed class MusicFolder
{
    /// <summary>The library folder's tree uri (its documents are read through it).</summary>
    public required Android.Net.Uri Tree { get; init; }
    /// <summary>The folder's document id: the playlist's own folder, or the folder a music file sits in.</summary>
    public required string DirId { get; init; }
    /// <summary>The synthetic path of the folder, with its trailing "/".</summary>
    public required string Root { get; init; }
}

/// <summary>
/// The files of a playlist, read from its library folder: which folder holds a document, the folder's children (listed once per folder
/// for the whole list), and reading or writing a document through the content resolver. The list logic is the shared
/// <c>MusicPlaylist</c>; this file only maps names to documents. Storage: a playlist is written through the storage access framework (a
/// document the user picks, as the WAV export and the battery saves do), because the rips live in the library's folders, which the app
/// reaches only that way; the app's own folder cannot hold the rips beside the list.
/// </summary>
public static class MusicLists
{
    /// <summary>The library folder that holds <paramref name="doc"/> (a document of its tree, or a document the user picked that sits in
    /// one), and the document's folder in it. Null with <paramref name="refusal"/> when no library folder holds it: a document that is not
    /// a storage document (a file:// or another app's uri), or whose id does not name its folder (<see cref="MusicFolders"/>).</summary>
    public static MusicFolder? FolderOf(Context context, Android.Net.Uri doc, IEnumerable<string> libraryTrees, out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(libraryTrees);
        bool isDocument = DocumentsContract.IsDocumentUri(context, doc);
        string? docId = isDocument ? DocumentsContract.GetDocumentId(doc) : null;
        var uriOf = new Dictionary<string, string>(StringComparer.Ordinal); // tree id -> tree uri, of the trees of the document's storage
        foreach (var treeStr in libraryTrees)
        {
            var tree = Android.Net.Uri.Parse(treeStr);
            if (tree == null || !string.Equals(tree.Authority, doc.Authority, StringComparison.Ordinal)) continue;
            string? treeId;
            try { treeId = DocumentsContract.GetTreeDocumentId(tree); }
            catch (Java.Lang.Exception) { continue; } // not a tree of the storage: no folder here
            if (!string.IsNullOrEmpty(treeId)) uriOf.TryAdd(treeId, treeStr);
        }
        var found = MusicFolders.OutermostFolderOf(uriOf.Keys, docId, isDocument);
        if (found == null)
        {
            refusal = MusicFolders.NotInLibrary;
            return null;
        }
        string treeUri = uriOf[found.TreeId];
        string root = "/library/" + Cartridge.Crc32Of(global::System.Text.Encoding.UTF8.GetBytes(treeUri)).ToString("x8", global::System.Globalization.CultureInfo.InvariantCulture) + "/" + found.Folder.Rel;
        refusal = null;
        return new MusicFolder { Tree = Android.Net.Uri.Parse(treeUri)!, DirId = found.Folder.DirId, Root = root };
    }

    /// <summary>The last part of a document's name (its id's last part, a path-like id), or null when the uri is not a document of the storage.</summary>
    public static string? NameOf(Context context, Android.Net.Uri doc)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!DocumentsContract.IsDocumentUri(context, doc)) return null;
        string? id = DocumentsContract.GetDocumentId(doc);
        return string.IsNullOrEmpty(id) ? null : id[(id.LastIndexOf('/') + 1)..];
    }

    /// <summary>Finds the files of one playlist's folder: each folder's children are listed once (on first use), and a name is found by
    /// the listing, not by opening it. A name is relative to the folder ("sub/b.spc").</summary>
    public sealed class FolderListing(ContentResolver resolver, MusicFolder folder)
    {
        readonly Dictionary<string, Dictionary<string, string>> _children = new(StringComparer.Ordinal); // folder id -> name -> document id

        /// <summary>The file a list's name gives inside the folder: its path (under the folder's synthetic root) and its document uri; null
        /// when the folder holds no file of that name (the entry shows as missing). A name is relative to the folder ("sub/b.spc").</summary>
        public (string Path, string Uri)? Find(string name)
        {
            ArgumentNullException.ThrowIfNull(name);
            int slash = name.LastIndexOf('/');
            string dirId = slash < 0 ? folder.DirId : MusicFolders.ChildDirId(folder.DirId, name[..slash]);
            string? docId = MusicFolders.FindChild(Children(dirId), name[(slash + 1)..]);
            if (docId == null) return null;
            var uri = DocumentsContract.BuildDocumentUriUsingTree(folder.Tree, docId);
            if (uri == null) return null;
            return (folder.Root + name, uri.ToString()!);
        }

        Dictionary<string, string> Children(string dirId)
        {
            if (_children.TryGetValue(dirId, out var known)) return known;
            // a folder that cannot be listed (missing, or the provider fails) has no children: its names are missing, not a refused list
            List<(string Id, string Name)>? rows = null;
            try
            {
                string[] cols = { DocumentsContract.Document.ColumnDocumentId, DocumentsContract.Document.ColumnDisplayName };
                var children = DocumentsContract.BuildChildDocumentsUriUsingTree(folder.Tree, dirId);
                if (children != null)
                {
                    using var cur = resolver.Query(children, cols, null, null, null);
                    if (cur != null)
                    {
                        rows = new List<(string Id, string Name)>();
                        while (cur.MoveToNext()) rows.Add((cur.GetString(0) ?? "", cur.GetString(1) ?? ""));
                    }
                }
            }
            catch (Java.Lang.Exception) { rows = null; }
            var names = MusicFolders.NamesOf(rows);
            _children[dirId] = names;
            return names;
        }
    }

    /// <summary>Reads a document of at most <paramref name="max"/> bytes.</summary>
    public static byte[] Read(ContentResolver resolver, string uri, long max)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        using var s = resolver.OpenInputStream(Android.Net.Uri.Parse(uri)!) ?? throw new IOException("Cannot open the file");
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        long total = 0;
        for (int n; (n = s.Read(buf, 0, buf.Length)) > 0;)
        {
            total += n;
            if (total > max) throw new InvalidDataException($"The file is larger than {max >> 20} MB.");
            ms.Write(buf, 0, n);
        }
        return ms.ToArray();
    }

    /// <summary>Writes a document the user picked (replacing its text).</summary>
    public static void Write(ContentResolver resolver, Android.Net.Uri doc, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        using var s = resolver.OpenOutputStream(doc, "wt") ?? throw new IOException("Cannot write the playlist");
        s.Write(data, 0, data.Length);
    }
}
