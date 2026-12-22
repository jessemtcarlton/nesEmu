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
    public static List<string> LoadAll(string saveBase, MediaSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        var problems = new List<string>();
        foreach (var img in set.Images)
        {
            string p = PathFor(saveBase, img);
            if (!File.Exists(p)) continue;
            try { img.ApplyOverlay(File.ReadAllBytes(p)); img.Modified = false; }
            catch (Exception e) when (e is InvalidDataException or EndOfStreamException or IOException)
            {
                problems.Add($"The saved changes to {img.Name} could not be used ({e.Message}); the disk starts as the original.");
            }
        }
        return problems;
    }

    /// <summary>Writes the overlays of images written since the last save (atomically; an image back to its original removes the
    /// file). Call from the emulation thread or under its lock, every few seconds and when the game closes.</summary>
    public static void SaveModified(string saveBase, MediaSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        foreach (var img in set.Images)
        {
            if (!img.Modified) continue;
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
