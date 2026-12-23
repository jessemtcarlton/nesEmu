namespace NesCore.Sync;

/// <summary>
/// Keeps a copy of a save file before a write changes its layout. A Sega CD's backup RAM is in one of two layouts (the built-in
/// BIOS's or Sega's), and the BIOS that last formatted it decides which: a file written in the other layout would hide the
/// saves in it from the BIOS that wrote them. The host calls <see cref="Loaded"/> with the layout of the file it read (or
/// <see cref="NoFile"/>) and writes through <see cref="Write"/>. When the new data's layout is not the file's, the file is
/// copied to <c>.bak</c> first: once for each change of layout, so the copy is the file as it was before the latest change.
/// </summary>
public sealed class SaveLayoutGuard
{
    /// <summary>The layout of no file (a save the host has not read, or none on disk).</summary>
    public const int NoFile = -1;

    int _onDisk = NoFile;

    /// <summary>Records the layout of the file the host has just read (<see cref="NoFile"/> when there was none).</summary>
    public void Loaded(int layout) => _onDisk = layout;

    /// <summary>Writes <paramref name="data"/>, a save of <paramref name="layout"/>, to <paramref name="path"/> (atomically), after
    /// keeping the file on disk as <c>.bak</c> when the layout changes.</summary>
    public void Write(string path, byte[] data, int layout)
    {
        if (layout != _onDisk && File.Exists(path)) File.Copy(path, path + ".bak", overwrite: true);
        SaveSync.WriteAtomic(path, data);
        _onDisk = layout;
    }
}
