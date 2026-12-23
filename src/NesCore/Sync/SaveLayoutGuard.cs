namespace NesCore.Sync;

/// <summary>
/// Keeps a copy of a save file before a write changes its layout. A Sega CD's backup RAM is in one of two layouts (the built-in
/// BIOS's or Sega's), and the BIOS that last formatted it decides which: a file written in the other layout would hide the
/// saves in it from the BIOS that wrote them. The host calls <see cref="Loaded"/> with the layout of the file it read (or
/// <see cref="NoFile"/>) and writes through <see cref="Write"/>. When the new data's layout is not the file's, the file is
/// copied to <c>&lt;save&gt;.&lt;layout&gt;.bak</c> first, one copy per layout (<see cref="BackupPath"/>): a change back and
/// forth never replaces the only copy of an earlier layout, because the copy of a layout is only ever replaced by a
/// later file of that same layout.
/// </summary>
public sealed class SaveLayoutGuard
{
    /// <summary>The layout of no file (a save the host has not read, or none on disk).</summary>
    public const int NoFile = -1;

    readonly Func<int, string> _layoutName;
    readonly Dictionary<string, int> _onDisk = new(StringComparer.Ordinal); // per save file: the host may have several open

    /// <param name="layoutName">The name of a layout in a backup's file name (for a Sega CD save: "sega", "beamracer").</param>
    public SaveLayoutGuard(Func<int, string> layoutName) => _layoutName = layoutName;

    /// <summary>The copy kept for <paramref name="layout"/> of the save at <paramref name="path"/>: <c>&lt;path&gt;.&lt;name&gt;.bak</c>.</summary>
    public string BackupPath(string path, int layout) => path + "." + (layout == NoFile ? "unread" : _layoutName(layout)) + ".bak";

    /// <summary>Records the layout of the file the host has just read (<see cref="NoFile"/> when there was none).</summary>
    public void Loaded(string path, int layout)
    {
        lock (_onDisk) _onDisk[path] = layout;
    }

    /// <summary>Writes <paramref name="data"/>, a save of <paramref name="layout"/>, to <paramref name="path"/> (atomically), after
    /// keeping the file on disk as its layout's backup when the layout changes. A failed backup stops the write (the file is
    /// left as it was), so the caller can try again.</summary>
    public void Write(string path, byte[] data, int layout)
    {
        int before;
        lock (_onDisk) before = _onDisk.TryGetValue(path, out var known) ? known : NoFile;
        if (layout != before && File.Exists(path)) File.Copy(path, BackupPath(path, before), overwrite: true);
        SaveSync.WriteAtomic(path, data);
        lock (_onDisk) _onDisk[path] = layout;
    }
}
