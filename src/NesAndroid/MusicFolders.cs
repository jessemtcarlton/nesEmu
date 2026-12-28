namespace NesAndroid;

/// <summary>
/// Which library folder a playlist's document sits in, from the storage provider's ids alone (strings in, a folder or a refusal out: no
/// Android types). A library folder is a document tree whose id is "volume:path" (the storage's own path-like ids: "primary:Music"); a
/// volume's root is a tree with the id "volume:" ("primary:"). A document in it has an id below the tree's ("primary:Music/sub/list.m3u").
/// An id that does not start with the tree's id, or has no folder part (an opaque id such as "msf:123" under another tree), is not in the
/// folder: its folder cannot be read, and the playlist is refused. Plain C# so NesTest compiles it (tools/NesTest/NesTest.csproj links
/// it, as it links MenuScope.cs; musictest checks the rules in MusicTest.Lists.cs).
/// </summary>
public static class MusicFolders
{
    /// <summary>The refusal for a file whose folder cannot be read: what the user does (the message is shown as it is).</summary>
    public const string NotInLibrary = "This file is not in a library folder, so its folder cannot be read. Open it from the library.";

    /// <summary>The folder of a document: its own folder's id (<see cref="DirId"/>) and its path below the tree ("sub/", or "" at the tree's root,
    /// with the trailing "/" when there is one).</summary>
    public sealed record Folder(string DirId, string Rel);

    /// <summary>The folder of the document <paramref name="docId"/> in the library tree <paramref name="treeId"/>. Null with
    /// <paramref name="refusal"/> when the document is not a document of the storage (<paramref name="isDocument"/>), when it has no
    /// id, or when it is not below the tree.</summary>
    public static Folder? FolderOf(string? treeId, string? docId, bool isDocument, out string? refusal)
    {
        refusal = null;
        if (!isDocument || string.IsNullOrEmpty(treeId) || string.IsNullOrEmpty(docId))
        {
            refusal = NotInLibrary;
            return null;
        }
        // a volume's root ("primary:") is followed by the path with no "/"; any other tree by "/" (so "Music" does not match "Music2")
        string prefix = treeId.EndsWith(':') ? treeId : treeId + "/";
        if (!docId.StartsWith(prefix, StringComparison.Ordinal))
        {
            refusal = NotInLibrary;
            return null;
        }
        int slash = docId.LastIndexOf('/');
        if (slash < 0)
        {
            // no folder part: only a file directly in a volume's root ("primary:list.m3u") has one, the root. Its id carries the file's name with
            // an extension; an opaque id ("msf:123") carries none, so its name, and the file, cannot be told: refused
            string name = docId[prefix.Length..];
            if (!treeId.EndsWith(':') || name.Length == 0 || !name.Contains('.', StringComparison.Ordinal)) { refusal = NotInLibrary; return null; }
            return new Folder(treeId, "");
        }
        // the document's own folder ("primary:Music" for "primary:Music/list.m3u" in the tree "primary:Music": the tree itself, rel "")
        string dirId = docId[..slash];
        string rel = slash >= prefix.Length ? docId[prefix.Length..slash] + "/" : "";
        return new Folder(dirId, rel);
    }

    /// <summary>Whether a list at <paramref name="listPath"/> is saved in the folder <paramref name="folderRoot"/> (the synthetic
    /// path of the folder, with its trailing "/"): a list is saved only where its files are, so the names it writes are inside it.</summary>
    public static bool SameFolder(string listPath, string folderRoot)
    {
        ArgumentNullException.ThrowIfNull(listPath);
        ArgumentNullException.ThrowIfNull(folderRoot);
        return string.Equals(listPath[..(listPath.LastIndexOf('/') + 1)], folderRoot, StringComparison.Ordinal);
    }

    /// <summary>A folder of the library and the library tree it was found through (the outermost one that holds the document).</summary>
    public sealed record Found(string TreeId, Folder Folder);

    /// <summary>The folder of the document in the library tree that holds it at the top: the shortest tree id that matches (a volume's root
    /// over a folder below it), so the same file has the same folder whichever tree the library lists first. Null when no tree holds it.</summary>
    public static Found? OutermostFolderOf(IEnumerable<string> treeIds, string? docId, bool isDocument)
    {
        ArgumentNullException.ThrowIfNull(treeIds);
        Found? best = null;
        foreach (var treeId in treeIds)
        {
            var folder = FolderOf(treeId, docId, isDocument, out _);
            if (folder != null && (best == null || treeId.Length < best.TreeId.Length)) best = new Found(treeId, folder);
        }
        return best;
    }

    /// <summary>The id of the child folder <paramref name="name"/> of the folder <paramref name="dirId"/>: a volume's root ("primary:") takes
    /// the name with no "/" between.</summary>
    public static string ChildDirId(string dirId, string name)
    {
        ArgumentNullException.ThrowIfNull(dirId);
        ArgumentNullException.ThrowIfNull(name);
        return dirId.EndsWith(':') ? dirId + name : dirId + "/" + name;
    }

    /// <summary>The children of a folder by name (name to document id; the first of two of the same name). Rows null: the folder's listing could
    /// not be read (the folder is missing, or the provider failed), and the folder has no children: a line that names a file there is missing,
    /// not a refused list.</summary>
    public static Dictionary<string, string> NamesOf(IEnumerable<(string Id, string Name)>? rows)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (rows == null) return names;
        foreach (var (id, name) in rows)
            if (id.Length > 0 && name.Length > 0) names.TryAdd(name, id);
        return names;
    }

    /// <summary>The document id of the file <paramref name="file"/> among a folder's children: its exact name, else the one child whose name
    /// matches it ignoring case (two such children: none, the name is ambiguous). Null when the folder holds no such file.</summary>
    public static string? FindChild(IReadOnlyDictionary<string, string> names, string file)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(file);
        if (names.TryGetValue(file, out var exact)) return exact;
        var hits = names.Where(kv => string.Equals(kv.Key, file, StringComparison.OrdinalIgnoreCase)).ToList();
        return hits.Count == 1 ? hits[0].Value : null;
    }
}
