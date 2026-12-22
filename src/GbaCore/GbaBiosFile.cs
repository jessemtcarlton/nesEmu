namespace GbaCore;

/// <summary>Which BIOS a Game Boy Advance game runs with.</summary>
public enum GbaBiosMode
{
    /// <summary>The user's copy of Nintendo's BIOS when one is found, otherwise the built-in replacement.</summary>
    Auto,
    /// <summary>Always the built-in replacement.</summary>
    BuiltIn,
    /// <summary>Only the user's copy; loading fails without one.</summary>
    Original,
    /// <summary>Only the copy found in the library folders (NesCore.Firmware.FirmwareIndex); loading fails without one.</summary>
    Library,
}

/// <summary>Thrown when <see cref="GbaBiosMode.Original"/> is chosen and no BIOS file is found. The BIOS is never bundled.</summary>
public sealed class GbaBiosMissingException : Exception
{
    public GbaBiosMissingException(string message) : base(message) { }
}

/// <summary>Locates the optional user-supplied 16 KiB GBA BIOS (gba_bios.bin), as <c>FdsBios</c> does for the Disk System.</summary>
public static class GbaBiosFile
{
    public static readonly string[] FileNames = ["gba_bios.bin", "GBA_BIOS.bin", "GBA_BIOS.BIN", "gba.bin", "bios.gba"];

    /// <summary>If set (e.g. by a host after the user picked a file), used instead of searching.</summary>
    public static byte[]? Override;
    /// <summary>Extra directories to search (host-provided: settings dir, app files dir...).</summary>
    public static readonly List<string> SearchDirs = [];
    /// <summary>The host's setting.</summary>
    public static GbaBiosMode Mode = GbaBiosMode.Auto;

    /// <summary>The data if it is a BIOS image (16 KiB), else null.</summary>
    public static byte[]? Check(byte[] data) => data.Length == GbaBios.Size ? data : null;

    /// <summary>The user's BIOS: a file (<see cref="FindFile"/>), else the library's copy. Null if none.</summary>
    public static byte[]? Find(string? romPath) => FindFile(romPath) ?? FindLibrary();

    /// <summary>The original found in the library folders (NesCore.Firmware.FirmwareIndex), or null.</summary>
    public static byte[]? FindLibrary() => NesCore.Firmware.FirmwareIndex.Current.ReadPick("gba", "bios") is { } b ? Check(b) : null;

    /// <summary>Finds a BIOS file: <see cref="Override"/>, env GBA_BIOS, then <see cref="SearchDirs"/>, the exe dir and the ROM's
    /// dir. Null if none.</summary>
    public static byte[]? FindFile(string? romPath)
    {
        if (Override != null) return Override;
        var env = Environment.GetEnvironmentVariable("GBA_BIOS");
        if (!string.IsNullOrEmpty(env))
            try { if (File.Exists(env) && Check(File.ReadAllBytes(env)) is { } b) return b; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        var dirs = new List<string>(SearchDirs) { AppContext.BaseDirectory };
        try { var d = Path.GetDirectoryName(romPath ?? ""); if (!string.IsNullOrEmpty(d)) dirs.Add(d); }
        catch (ArgumentException) { }
        foreach (var dir in dirs)
            foreach (var n in FileNames)
                try
                {
                    var p = Path.Combine(dir, n);
                    if (File.Exists(p) && Check(File.ReadAllBytes(p)) is { } b) return b;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
        return null;
    }

    /// <summary>The image to run a game at <paramref name="romPath"/> with under <see cref="Mode"/>: null for the built-in
    /// replacement. Throws <see cref="GbaBiosMissingException"/> in Original mode without a file.</summary>
    public static byte[]? ForGame(string? romPath) => Mode switch
    {
        GbaBiosMode.BuiltIn => null,
        GbaBiosMode.Original => FindFile(romPath) ?? throw new GbaBiosMissingException("No Game Boy Advance BIOS (gba_bios.bin) was found"),
        GbaBiosMode.Library => FindLibrary() ?? throw new GbaBiosMissingException("No Game Boy Advance BIOS was found in the library folders"),
        _ => Find(romPath),
    };
}
