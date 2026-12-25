using Android.Provider;

namespace NesAndroid;

/// <summary>The Game &amp; Watch's artwork: the host opens the unit's .mgw package (the user's file, read in memory only) by the
/// name its built-in map gives, through the document provider: first beside the game in its folder, then at the top of each
/// library folder and in its "Nintendo - Game &amp; Watch" folder (the No-Intro set's name).</summary>
public partial class MainActivity
{
    /// <summary>Sets <see cref="EmulatorHost.GwArtworkOpener"/> for the game at <paramref name="game"/>. Nothing is listed until
    /// a Game &amp; Watch game with a map asks for its package.</summary>
    void PrepareGwArtwork(Android.Net.Uri game)
    {
        _host.GwArtworkOpener = name =>
        {
            var hit = SiblingDocuments(game)?.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)).Uri
                ?? InLibraryFolders(name);
            if (hit == null) return null;
            try { return ContentResolver!.OpenInputStream(hit) is { } s ? (s, name) : null; }
            catch (Exception e) when (e is Java.Lang.Exception or IOException) { return null; }
        };
    }

    /// <summary>The document named <paramref name="name"/> at the top of a library folder or in its "Nintendo - Game &amp; Watch"
    /// folder, or null.</summary>
    Android.Net.Uri? InLibraryFolders(string name)
    {
        foreach (var (treeUri, _) in LibraryStore.Load(this).folders)
        {
            try
            {
                var tree = Android.Net.Uri.Parse(treeUri)!;
                string root = DocumentsContract.GetTreeDocumentId(tree)!;
                var top = Children(tree, root);
                if (top.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) is { Id: not null } f)
                    return DocumentsContract.BuildDocumentUriUsingTree(tree, f.Id);
                if (top.FirstOrDefault(c => c.Dir && string.Equals(c.Name, "Nintendo - Game & Watch", StringComparison.OrdinalIgnoreCase)) is { Id: not null } d
                    && Children(tree, d.Id).FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) is { Id: not null } g)
                    return DocumentsContract.BuildDocumentUriUsingTree(tree, g.Id);
            }
            catch (Exception e) when (e is Java.Lang.Exception or IOException or ArgumentException) { } // a folder whose grant was revoked: the next one
        }
        return null;
    }

    /// <summary>The children of a folder of a document tree (at most 4096).</summary>
    List<(string? Id, string Name, bool Dir)> Children(Android.Net.Uri tree, string dirId)
    {
        var list = new List<(string?, string, bool)>();
        string[] cols = [DocumentsContract.Document.ColumnDocumentId, DocumentsContract.Document.ColumnDisplayName, DocumentsContract.Document.ColumnMimeType];
        using var cur = ContentResolver!.Query(DocumentsContract.BuildChildDocumentsUriUsingTree(tree, dirId)!, cols, null, null, null);
        while (cur != null && cur.MoveToNext() && list.Count < 4096)
            list.Add((cur.GetString(0), cur.GetString(1) ?? "", cur.GetString(2) == DocumentsContract.Document.MimeTypeDir));
        return list;
    }
}
