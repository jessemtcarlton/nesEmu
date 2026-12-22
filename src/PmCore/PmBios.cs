namespace PmCore;

/// <summary>
/// Finds the user's optional original Pokémon Mini BIOS (4 KiB, usually bios.min), as <c>SnesAddOnBios</c> does for the Super
/// NES add-ons: the host's override, then the host's folders, BeamRacer's folder and the game's folder, by the usual file
/// names. A file counts when it is exactly 4096 bytes. Without one, games run on the built-in BIOS (<see cref="PmBuiltInBios"/>).
/// </summary>
public static class PmBios
{
    /// <summary>The BIOS size.</summary>
    public const int Size = 0x1000;

    /// <summary>File names searched for the BIOS.</summary>
    public static readonly string[] Names = ["bios.min", "BIOS.min", "pokemini_bios.min", "pm_bios.min", "Pokemon Mini BIOS.min"];

    /// <summary>An image the host set (a file the user picked), used instead of searching.</summary>
    public static byte[]? Override { get; set; }

    /// <summary>Extra folders to search (the host's BIOS folder).</summary>
    public static readonly List<string> SearchDirs = [];

    /// <summary>The host's setting.</summary>
    public static PmBiosMode Mode { get; set; } = PmBiosMode.Auto;

    /// <summary>The image when it can be the BIOS (4096 bytes), else null.</summary>
    public static byte[]? Check(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data.Length == Size ? data : null;
    }

    /// <summary>The user's BIOS: a file (<see cref="FindFile"/>), else the library's copy; null when none is found.</summary>
    public static byte[]? Find(string? romPath) => FindFile(romPath) ?? FindLibrary();

    /// <summary>The original found in the library folders (NesCore.Firmware.FirmwareIndex), or null.</summary>
    public static byte[]? FindLibrary() => NesCore.Firmware.FirmwareIndex.Current.ReadPick("pm", "bios") is { } b ? Check(b) : null;

    /// <summary>The user's BIOS file, or null when none is found.</summary>
    public static byte[]? FindFile(string? romPath)
    {
        if (Override is { } over) return Check(over);
        var dirs = new List<string>(SearchDirs) { AppContext.BaseDirectory };
        try { var d = Path.GetDirectoryName(romPath ?? ""); if (!string.IsNullOrEmpty(d)) dirs.Add(d); }
        catch (ArgumentException) { }
        foreach (var dir in dirs)
            foreach (var n in Names)
                try
                {
                    var p = Path.Combine(dir, n);
                    if (!File.Exists(p) || new FileInfo(p).Length != Size) continue;
                    if (Check(File.ReadAllBytes(p)) is { } b) return b;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
        return null;
    }

    /// <summary>The image a game at <paramref name="romPath"/> runs on under <see cref="Mode"/>: null for the built-in one.
    /// Throws <see cref="PmBiosMissingException"/> in Original mode without a file.</summary>
    public static byte[]? ForGame(string? romPath) => Mode switch
    {
        PmBiosMode.BuiltIn => null,
        PmBiosMode.Library => FindLibrary() ?? throw new PmBiosMissingException("No Pokémon Mini BIOS was found in the library folders"),
        PmBiosMode.Original => FindFile(romPath) ?? throw new PmBiosMissingException(
            "No original Pokémon Mini BIOS (bios.min) was found (set one in the Pokémon Mini menu, or put it next to the game)"),
        _ => Find(romPath),
    };
}
