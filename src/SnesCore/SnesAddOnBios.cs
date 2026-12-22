namespace SnesCore;

/// <summary>The Super NES add-ons that run a game through a BIOS cartridge.</summary>
public enum SnesAddOn : byte
{
    /// <summary>A plain cartridge.</summary>
    None,
    /// <summary>The Sufami Turbo adapter with its mini-cartridges (.st).</summary>
    SufamiTurbo,
    /// <summary>The Satellaview BS-X cartridge with a memory pack (.bs).</summary>
    Satellaview,
}

/// <summary>Which BIOS the Sufami Turbo and Satellaview games run on (the host's setting).</summary>
public enum SnesAddOnBiosMode
{
    /// <summary>The user's original BIOS when one is found, else the built-in replacement.</summary>
    Auto,
    /// <summary>Always the built-in replacement.</summary>
    BuiltIn,
    /// <summary>Only the user's original; loading fails without one.</summary>
    Original,
    /// <summary>Only the copy found in the library folders (NesCore.Firmware.FirmwareIndex); loading fails without one.</summary>
    Library,
}

/// <summary>Thrown when <see cref="SnesAddOnBiosMode.Original"/> is chosen and no BIOS file is found. The BIOS is never bundled.</summary>
public sealed class SnesAddOnBiosMissingException(SnesAddOn addOn, string message) : Exception(message)
{
    /// <summary>The add-on whose BIOS is missing.</summary>
    public SnesAddOn AddOn { get; } = addOn;
}

/// <summary>
/// Finds the user's optional original BIOS cartridge images (the Sufami Turbo's and the BS-X's), as <c>GbaBiosFile</c> does for
/// the Game Boy Advance: the host's override, then the host's folders, BeamRacer's folder and the game's folder, by the usual
/// file names. A file counts when its content is that BIOS (its header), with or without a copier header.
/// </summary>
public static class SnesAddOnBios
{
    /// <summary>File names searched for the Sufami Turbo BIOS.</summary>
    public static readonly string[] SufamiNames = ["STBIOS.bin", "stbios.bin", "sufami.bin", "Sufami Turbo (Japan).sfc", "SufamiTurbo.sfc", "sufami_turbo.sfc"];
    /// <summary>File names searched for the BS-X BIOS.</summary>
    public static readonly string[] SatellaviewNames = ["BS-X.bin", "bsx.bin", "BS-X.sfc", "bsx.sfc", "BS-X BIOS.sfc", "BS-X BIOS.smc", "bsx_bios.bin"];

    /// <summary>Images the host set (a file the user picked), used instead of searching.</summary>
    public static byte[]? SufamiOverride, SatellaviewOverride;
    /// <summary>Extra folders to search (the host's BIOS folder).</summary>
    public static readonly List<string> SearchDirs = [];
    /// <summary>The host's setting.</summary>
    public static SnesAddOnBiosMode Mode = SnesAddOnBiosMode.Auto;

    /// <summary>The image without a copier header when it is the add-on's BIOS, else null.</summary>
    public static byte[]? Check(SnesAddOn addOn, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var rom = (data.Length & 0x3FF) == 0x200 ? data.AsSpan(0x200).ToArray() : data;
        return addOn switch
        {
            SnesAddOn.SufamiTurbo when SufamiTurboBoard.IsBios(rom) => rom.Length > SufamiTurboBoard.BiosSize ? rom[..SufamiTurboBoard.BiosSize] : rom,
            SnesAddOn.Satellaview when SatellaviewBoard.IsBios(rom) => rom.Length > SatellaviewBoard.BiosSize ? rom[..SatellaviewBoard.BiosSize] : rom,
            _ => null,
        };
    }

    /// <summary>The user's BIOS for <paramref name="addOn"/>: a file (<see cref="FindFile"/>), else the library's copy; null when none is found.</summary>
    public static byte[]? Find(SnesAddOn addOn, string? romPath) => FindFile(addOn, romPath) ?? FindLibrary(addOn);

    /// <summary>The original found in the library folders (NesCore.Firmware.FirmwareIndex), or null.</summary>
    public static byte[]? FindLibrary(SnesAddOn addOn) =>
        NesCore.Firmware.FirmwareIndex.Current.ReadPick("snes-addon", addOn == SnesAddOn.SufamiTurbo ? "sufami" : "bsx", "J") is { } b ? Check(addOn, b) : null;

    /// <summary>The user's BIOS file for <paramref name="addOn"/>, or null when none is found.</summary>
    public static byte[]? FindFile(SnesAddOn addOn, string? romPath)
    {
        var over = addOn == SnesAddOn.SufamiTurbo ? SufamiOverride : SatellaviewOverride;
        if (over != null) return Check(addOn, over);
        var names = addOn == SnesAddOn.SufamiTurbo ? SufamiNames : SatellaviewNames;
        var dirs = new List<string>(SearchDirs) { AppContext.BaseDirectory };
        try { var d = Path.GetDirectoryName(romPath ?? ""); if (!string.IsNullOrEmpty(d)) dirs.Add(d); }
        catch (ArgumentException) { }
        foreach (var dir in dirs)
            foreach (var n in names)
                try
                {
                    var p = Path.Combine(dir, n);
                    if (!File.Exists(p) || new FileInfo(p).Length > 0x200000) continue;
                    if (Check(addOn, File.ReadAllBytes(p)) is { } b) return b;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
        return null;
    }

    /// <summary>The image a game at <paramref name="romPath"/> runs on under <see cref="Mode"/>: null for the built-in one.
    /// Throws <see cref="SnesAddOnBiosMissingException"/> in Original mode without a file.</summary>
    public static byte[]? ForGame(SnesAddOn addOn, string? romPath) => Mode switch
    {
        SnesAddOnBiosMode.BuiltIn => null,
        SnesAddOnBiosMode.Library => FindLibrary(addOn) ?? throw new SnesAddOnBiosMissingException(addOn,
            $"No {Name(addOn)} BIOS was found in the library folders"),
        SnesAddOnBiosMode.Original => FindFile(addOn, romPath) ?? throw new SnesAddOnBiosMissingException(addOn,
            $"No original {Name(addOn)} BIOS was found (set one in the Super NES menu, or put it next to the game)"),
        _ => Find(addOn, romPath),
    };

    /// <summary>"Sufami Turbo" or "Satellaview".</summary>
    public static string Name(SnesAddOn addOn) => addOn == SnesAddOn.SufamiTurbo ? "Sufami Turbo" : "Satellaview (BS-X)";

    /// <summary>The add-on a Super NES image is for (the copier header removed already), by its content.</summary>
    public static SnesAddOn Detect(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (SufamiTurboBoard.IsGame(rom) || SufamiTurboBoard.IsBios(rom)) return SnesAddOn.SufamiTurbo;
        if (SatellaviewBoard.HeaderOffset(rom) >= 0) return SnesAddOn.Satellaview;
        return SnesAddOn.None;
    }
}
