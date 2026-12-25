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
/// The Android side of a playlist's files: which library folder holds a document, finding a file of a list in it, and reading or writing
/// a document through the content resolver. The list logic is the shared <c>MusicPlaylist</c>; this file only maps names to documents.
/// Storage: a playlist is written through the storage access framework (a document the user picks, as the WAV export and the battery
/// saves do), because the rips live in the library's folders, which the app reaches only that way; the app's own folder cannot hold
/// the rips beside the list.
/// </summary>
public static class MusicLists
{
    /// <summary>The library folder that holds <paramref name="doc"/> (a document of its tree, or a document the user picked that sits in
    /// one), and the document's folder in it. Null when no library folder holds it, or the storage gives documents no path-like ids (a
    /// list's files are then not found: its folder cannot be told).</summary>
    public static MusicFolder? FolderOf(Android.Net.Uri doc, IEnumerable<string> libraryTrees)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(libraryTrees);
        string? docId = DocumentsContract.GetDocumentId(doc);
        if (string.IsNullOrEmpty(docId)) return null;
        foreach (var treeStr in libraryTrees)
        {
            var tree = Android.Net.Uri.Parse(treeStr);
            if (tree == null || !string.Equals(tree.Authority, doc.Authority, StringComparison.Ordinal)) continue;
            string? treeId = DocumentsContract.GetTreeDocumentId(tree);
            if (string.IsNullOrEmpty(treeId) || !docId.StartsWith(treeId + "/", StringComparison.Ordinal)) continue;
            string dirId = docId[..docId.LastIndexOf('/')];
            string rel = dirId.Length > treeId.Length ? dirId[(treeId.Length + 1)..] + "/" : "";
            return new MusicFolder { Tree = tree, DirId = dirId, Root = "/library/" + Cartridge.Crc32Of(global::System.Text.Encoding.UTF8.GetBytes(treeStr)).ToString("x8", global::System.Globalization.CultureInfo.InvariantCulture) + "/" + rel };
        }
        return null;
    }

    /// <summary>The file a list's name gives inside <paramref name="folder"/>: its document, when the document opens (none: null, the file is
    /// missing). The name is already checked by the shared rules (a relative path, a music file).</summary>
    public static (string Path, string Uri)? Find(ContentResolver resolver, MusicFolder folder, string name)
    {
        var uri = DocumentsContract.BuildDocumentUriUsingTree(folder.Tree, folder.DirId + "/" + name);
        if (uri == null) return null;
        try
        {
            using var s = resolver.OpenInputStream(uri);
            if (s == null) return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or Java.Lang.Exception)
        {
            return null; // not there (or not readable any more): the entry shows as missing
        }
        return (folder.Root + name, uri.ToString()!);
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

    /// <summary>The last part of a document id (the file's name in a path-like id), or null.</summary>
    public static string? NameOf(Android.Net.Uri doc)
    {
        string? id = DocumentsContract.GetDocumentId(doc);
        return string.IsNullOrEmpty(id) ? null : id[(id.LastIndexOf('/') + 1)..];
    }
}
