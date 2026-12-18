using System.Text;

namespace NesCore.Sync;

/// <summary>
/// The per-game list files both front ends keep next to the battery save: cheats (.cht) and the RAM watch list
/// (.ramwatch.json). A file that can't be read is kept as "file.bad" before the list is cleared, because the next edit
/// rewrites the file and would otherwise destroy the user's list for good.
/// </summary>
public static class GameListFile
{
    /// <summary>Reads <paramref name="path"/> into a list. <paramref name="parse"/> returns false for content it can't read.
    /// The list is cleared when there is no file or it can't be read.</summary>
    /// <returns>A message for the user, or null when all went well.</returns>
    public static string? Load(string? path, Func<string, bool> parse, Action clear, string what)
    {
        if (path == null || !File.Exists(path)) { clear(); return null; }
        try
        {
            if (parse(File.ReadAllText(path))) return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            clear();
            return $"Could not read the {what}: {e.Message}";
        }
        clear();
        try { File.Copy(path, path + ".bad", true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"The {what} file is damaged and could not be kept: {e.Message}"; }
        return $"The {what} file is damaged; it was kept as {Path.GetFileName(path)}.bad";
    }

    /// <summary>Writes the list (atomically), or deletes the file when the list is <paramref name="empty"/>.</summary>
    /// <returns>A message for the user, or null when all went well.</returns>
    public static string? Save(string? path, string dir, bool empty, Func<string> text, string what)
    {
        if (path == null) return null;
        try
        {
            if (empty) { if (File.Exists(path)) File.Delete(path); return null; }
            Directory.CreateDirectory(dir);
            SaveSync.WriteAtomic(path, Encoding.UTF8.GetBytes(text()));
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"Could not save the {what}: {e.Message}"; }
    }
}
