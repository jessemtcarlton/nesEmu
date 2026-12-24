namespace NesEmu;

/// <summary>
/// Opens folders in Explorer, and shows files there, only for paths that exist. Explorer given an empty, partial or badly quoted
/// path (a trailing backslash inside quotes escapes the quote) shows "Windows cannot find ..." instead of a folder.
/// </summary>
static class ShellOpen
{
    /// <summary>Opens a folder (created first when <paramref name="create"/>). False when it does not exist.</summary>
    public static bool Folder(string? path, bool create = false)
    {
        if (create && !string.IsNullOrWhiteSpace(path)) { try { Directory.CreateDirectory(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { } }
        return Start(ExplorerTarget(path, select: false));
    }

    /// <summary>Shows a file selected in its folder (a game inside an archive selects the archive). False when nothing exists.</summary>
    public static bool ShowFile(string? path) => Start(ExplorerTarget(path, select: true));

    static bool Start(string? target)
    {
        if (target == null) return false;
        try { System.Diagnostics.Process.Start("explorer.exe", target)?.Dispose(); return true; }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    /// <summary>Explorer's argument for a folder, or /select of a file, or null when nothing on disk matches. Paths are made full
    /// and lose a trailing separator; a drive root keeps its backslash and gets a "." so the quote is not escaped.</summary>
    internal static string? ExplorerTarget(string? path, bool select)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string full;
        try { full = Path.GetFullPath(path.Trim().Trim('"')); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
        string root = Path.GetPathRoot(full) ?? "";
        if (root.Length == 0 || root.TrimEnd('\\', '/').Length <= 2 && root.StartsWith(@"\\", StringComparison.Ordinal)) return null; // no drive, or a bare "\\"
        if (full.Length > root.Length) full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        static string Quote(string p) => "\"" + p + (p.EndsWith('\\') ? "." : "") + "\"";
        if (!select) return Directory.Exists(full) ? Quote(full) : null;
        for (string? p = full; !string.IsNullOrEmpty(p); p = Path.GetDirectoryName(p))
        {
            if (File.Exists(p)) return "/select," + Quote(p);
            if (Directory.Exists(p)) return Quote(p);
            if (p.Length <= root.Length) break;
        }
        return null;
    }
}
