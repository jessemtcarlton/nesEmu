namespace NesCore.Media;

/// <summary>
/// The rules for a name a playlist gives for a file. A playlist is text from whoever wrote it, so the file it names is taken only
/// inside the playlist's own folder: a bare name or a relative path (no drive, no rooted or network path, no colon, no ".." or
/// empty part; "\" is a separator too), of an extension the caller allows, a regular file (not a folder, not a link), and under
/// the caller's size cap when it has one. Shared by the music player's playlists (<c>MusicPlaylist.ResolveFile</c>, with the music
/// extensions and a size cap) and the disk sets (<c>MediaSet.PlaylistFile</c> calls this: the slot's extensions
/// plus ".zip", no size cap, since a CD is read in place).
/// </summary>
public static class PathRules
{
    /// <summary>Resolves <paramref name="name"/> against <paramref name="dir"/>. Throws <see cref="InvalidDataException"/> with a
    /// message for the user when a rule is broken; nothing is opened.</summary>
    /// <param name="dir">The playlist's folder.</param>
    /// <param name="name">The name as the playlist wrote it.</param>
    /// <param name="extensions">The extensions taken, with the dot (compared without regard to case).</param>
    /// <param name="maxBytes">The largest size taken, or null for no cap.</param>
    /// <param name="what">What the file has to be, for the message ("music file", "NES image"): "which is not a {what}".</param>
    public static string PlaylistFile(string dir, string name, IReadOnlyCollection<string> extensions, long? maxBytes, string what)
    {
        ArgumentNullException.ThrowIfNull(dir);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(extensions);
        ArgumentNullException.ThrowIfNull(what);
        string rel = name.Replace('\\', '/');
        if (!IsRelativeName(name)) throw new InvalidDataException($"The playlist names {name}, which is not a file in its folder.");
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
        string root = folder + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(root, rel));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"The playlist names {name}, which is not a file in its folder.");
        // every folder between the list's and the file is checked, not only the last part: a junction or a directory symbolic link
        // in the middle sends the name to another folder. With no reparse point on the way the final path is the lexical one, so
        // the file is read where the name says (a file symbolic link is refused by the last check)
        string[] parts = rel.Split('/');
        string at = folder;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            at = Path.Combine(at, parts[i]);
            if (IsLink(at)) throw new InvalidDataException($"The playlist names {name}, which goes through a link ({parts[i]}).");
        }
        if (!extensions.Contains(Path.GetExtension(full), StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException($"The playlist names {name}, which is not a {what}.");
        var fi = new FileInfo(full);
        if (!fi.Exists) throw new InvalidDataException($"The playlist names {name}, which was not found next to it.");
        if ((fi.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException($"The playlist names {name}, which is not a plain file.");
        if (maxBytes is long cap && fi.Length > cap) throw new InvalidDataException($"{fi.Name} is too large ({fi.Length >> 20} MB).");
        return full;
    }

    /// <summary>True when a name is a bare name or a relative path that stays inside its folder: no drive, no rooted or network path, no
    /// colon, no ".." or empty part ("\" is a separator too). Only the text is checked: no folder is opened. The Android app uses it
    /// before it resolves a name in a library folder (<c>MusicPlaylist.Bind</c>).</summary>
    public static bool IsRelativeName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string rel = name.Replace('\\', '/');
        return rel.Length > 0 && !rel.StartsWith('/') && !rel.Contains(':', StringComparison.Ordinal) && !Path.IsPathRooted(name)
            && rel.Split('/').All(part => part.Length > 0 && part != "..");
    }

    /// <summary>True when a folder on the way is a reparse point (a junction, a directory symbolic link, a mount point).</summary>
    static bool IsLink(string folder)
    {
        var di = new DirectoryInfo(folder);
        return di.Exists && (di.Attributes & FileAttributes.ReparsePoint) != 0;
    }
}
