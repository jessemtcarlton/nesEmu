using System.Globalization;

namespace NesCore.Media;

/// <summary>
/// The per-game files that keep what the emulated machine wrote to its disks, next to the game's battery saves: one
/// <c>&lt;game&gt;.&lt;image CRC&gt;.ovl</c> per written image (<see cref="MediaImage.OverlayBytes"/>: the changed blocks only). The
/// user's image file is never written; opening the game again applies the overlay to a fresh copy. The same rule as the FDS
/// disk's <c>.fds.sav</c>, for every machine with media. Desktop paths; Android passes its own (the same name in its save folder).
/// </summary>
public static class MediaOverlay
{
    /// <summary>The overlay file of <paramref name="image"/> for the game whose saves start with <paramref name="saveBase"/>
    /// (the save folder and the game's name, no extension).</summary>
    public static string PathFor(string saveBase, MediaImage image)
    {
        ArgumentNullException.ThrowIfNull(saveBase);
        ArgumentNullException.ThrowIfNull(image);
        return saveBase + "." + image.Crc.ToString("X8", CultureInfo.InvariantCulture) + ".ovl";
    }

    /// <summary>Applies the saved overlays of a set's images (missing ones are fine; a damaged or mismatched one is skipped and
    /// reported in the returned list of messages).</summary>
    /// <param name="rename">Renames a damaged file aside (<see cref="File.Move(string, string)"/> when null); a test passes one that refuses.</param>
    /// <param name="read">Reads an overlay file (the host passes its staged saves, so a write pending in the same lock is read as staged); null: the file.</param>
    public static List<string> LoadAll(string saveBase, MediaSet set, Action<string, string>? rename = null, Func<string, byte[]?>? read = null)
    {
        ArgumentNullException.ThrowIfNull(set);
        var problems = new List<string>();
        foreach (var img in set.Images)
        {
            string p = PathFor(saveBase, img);
            if (read == null && !File.Exists(p)) continue;
            try
            {
                var bytes = read != null ? read(p) : File.ReadAllBytes(p);
                if (bytes == null) continue;
                img.ApplyOverlay(bytes);
                img.Modified = false;
            }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IOException or UnauthorizedAccessException)
            {
                // a damaged file is set aside, not left for the next save to overwrite: the user's earlier changes stay on disk
                // (a cut-short file is an EndOfStreamException, which is an IOException too: damage, not a failed read)
                bool damaged = e is InvalidDataException or EndOfStreamException;
                if (!damaged)
                {
                    // a read that failed (the file is locked by another program) is not damage: the file is left as it is, and this session
                    // writes no overlay for the image, so the file is not replaced by the original's blocks
                    img.OverlayHeld = true;
                    problems.Add($"The saved changes to {img.Name} could not be read ({e.Message}); the disk starts as the original, and its changes are not saved this session.");
                    continue;
                }
                string? kept = SetAside(p, rename ?? ((from, to) => File.Move(from, to)));
                problems.Add($"The saved changes to {img.Name} could not be used ({e.Message}); the disk starts as the original."
                    + (kept != null ? $" The damaged file was kept as {Path.GetFileName(kept)}." : ""));
            }
        }
        return problems;
    }

    /// <summary>Renames a damaged overlay to <c>&lt;name&gt;.bad</c> (then <c>&lt;name&gt;.2.bad</c>, ... so nothing is overwritten);
    /// null when it could not be renamed.</summary>
    static string? SetAside(string path, Action<string, string> rename)
    {
        string bad = path + ".bad";
        for (int n = 2; File.Exists(bad); n++) bad = path + "." + n + ".bad";
        // a refused rename (a permission, a sharing violation) is reported without the kept name: the file stays where it is
        try { rename(path, bad); return bad; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The overlay writes a save of <paramref name="set"/> needs, for a host to stage outside its emulation lock: each modified
    /// image's file, with null data where the image is back to its original (its overlay is then removed). The images are clean
    /// afterwards, as after <see cref="SaveModified"/>.</summary>
    public static List<(string Path, byte[]? Data)> TakeModified(string saveBase, MediaSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        var writes = new List<(string Path, byte[]? Data)>();
        foreach (var img in set.Images)
        {
            if (!img.Modified || img.OverlayHeld) continue;
            writes.Add((PathFor(saveBase, img), img.Changed ? img.OverlayBytes() : null));
            img.Modified = false;
        }
        return writes;
    }

    /// <summary>Writes the overlays of images written since the last save (atomically; an image back to its original removes the
    /// file). Call from the emulation thread or under its lock, every few seconds and when the game closes.</summary>
    public static void SaveModified(string saveBase, MediaSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        foreach (var img in set.Images)
        {
            if (!img.Modified || img.OverlayHeld) continue;
            string p = PathFor(saveBase, img);
            if (!img.Changed) { if (File.Exists(p)) File.Delete(p); }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(p))!);
                Sync.SaveSync.WriteAtomic(p, img.OverlayBytes());
            }
            img.Modified = false;
        }
    }
}
