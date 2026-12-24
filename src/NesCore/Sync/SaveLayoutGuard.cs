namespace NesCore.Sync;

/// <summary>
/// Keeps a copy of a save file before a write changes its layout. A Sega CD's backup RAM is in one of two layouts (the built-in
/// BIOS's or Sega's), and the BIOS that last formatted it decides which: a file written in the other layout would hide the
/// saves in it from the BIOS that wrote them. Before a write, the layout is read from the file on disk (not from what the host
/// last loaded: a write staged over a load has not reached the disk yet), and when the new data's layout is not that one, the file
/// is copied to <c>&lt;save&gt;.&lt;layout&gt;.bak</c> first, one copy per layout (<see cref="BackupPath"/>): a change back and
/// forth never replaces the only copy of an earlier layout, because the copy of a layout is only ever replaced by a later file of
/// that same layout.
/// </summary>
public sealed class SaveLayoutGuard
{
    /// <summary>The layout of no file (a save the host has not read, or none on disk).</summary>
    public const int NoFile = -1;

    readonly Func<int, string> _layoutName;
    readonly Func<byte[], int> _layoutOf;

    /// <param name="layoutName">The name of a layout in a backup's file name (for a Sega CD save: "sega", "beamracer").</param>
    /// <param name="layoutOf">The layout of a save file's contents.</param>
    public SaveLayoutGuard(Func<int, string> layoutName, Func<byte[], int> layoutOf)
    {
        _layoutName = layoutName;
        _layoutOf = layoutOf;
    }

    /// <summary>The copy kept for <paramref name="layout"/> of the save at <paramref name="path"/>: <c>&lt;path&gt;.&lt;name&gt;.bak</c>.</summary>
    public string BackupPath(string path, int layout) => path + "." + _layoutName(layout) + ".bak";

    /// <summary>Writes <paramref name="data"/>, a save of <paramref name="layout"/>, to <paramref name="path"/> (atomically), after
    /// keeping the file on disk as its layout's backup when the layout changes. A failed backup stops the write (the file is
    /// left as it was), so the caller can try again.</summary>
    public void Write(string path, byte[] data, int layout)
    {
        if (File.Exists(path))
        {
            int before = _layoutOf(File.ReadAllBytes(path));
            if (layout != before) File.Copy(path, BackupPath(path, before), overwrite: true);
        }
        SaveSync.WriteAtomic(path, data);
    }
}
