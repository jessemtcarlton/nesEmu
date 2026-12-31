namespace Ps1Core;

/// <summary>
/// Finds the user's PlayStation BIOS for a region: the file chosen in the settings (<see cref="Chosen"/>), then the library's
/// BIOS store (NesCore.Firmware.FirmwareIndex, role "ps1" / "bios", by region), then a known image in <see cref="SearchDirs"/>
/// or beside the disc; or BeamRacer's built-in BIOS when <see cref="UseBuiltIn"/>. The files are read where they are; nothing is
/// copied.
/// </summary>
public static class Ps1BiosFile
{
    /// <summary>The message when no BIOS is found for a disc (BeamRacer has none of its own): the apps show it as they show the
    /// FM Towns' missing firmware.</summary>
    public const string MissingMessage =
        "A PlayStation BIOS is needed. Choose your BIOS file (for example SCPH1001.BIN) in Settings > PlayStation > Set the BIOS file, or put it in a library folder or next to the disc. Or choose BeamRacer's built-in BIOS in Settings > PlayStation > BIOS (fewer games run on it).";

    /// <summary>BeamRacer's built-in BIOS (<see cref="Ps1BuiltInBios"/>) in place of the user's (the setting "BIOS: BeamRacer's
    /// built-in").</summary>
    public static bool UseBuiltIn;
    /// <summary>A file the user chose for every region (null: by region from the library).</summary>
    public static string? Chosen;
    /// <summary>Extra folders to search (host-provided: the BIOS folder, the settings folder).</summary>
    public static readonly List<string> SearchDirs = [];

    /// <summary>The BIOS for <paramref name="region"/> ('U', 'E', 'J'; '?' any), another region's when that one is missing,
    /// or null when there is none. <paramref name="discPath"/>: the disc's file (its folder is searched too).</summary>
    public static Ps1Bios? Find(char region, string? discPath = null)
    {
        if (UseBuiltIn) return Ps1BuiltInBios.For(region == '?' ? 'U' : region);
        if (Chosen != null)
        {
            try { return Ps1Bios.FromFile(Chosen); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
        }
        string[] prefer = region switch { 'J' => ["J", "U", "E"], 'E' => ["E", "U", "J"], _ => ["U", "E", "J"] };
        if (NesCore.Firmware.FirmwareIndex.Current.ReadPick("ps1", "bios", prefer) is { Length: Ps1Bios.Size } lib)
        {
            var b = Ps1Bios.FromImage(lib);
            if (region == '?' || b.Region == region) return b;
            var other = FindFile(region, discPath);
            return other is { } o && o.Region == region ? o : b;
        }
        return FindFile(region, discPath);
    }

    /// <summary>A known BIOS image in the search folders or beside the disc, the region's first; null when none.</summary>
    public static Ps1Bios? FindFile(char region, string? discPath)
    {
        var dirs = new List<string>(SearchDirs) { AppContext.BaseDirectory };
        try { var d = Path.GetDirectoryName(discPath ?? ""); if (!string.IsNullOrEmpty(d)) dirs.Add(d); }
        catch (ArgumentException) { }
        Ps1Bios? any = null;
        foreach (var dir in dirs)
        {
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir).Where(f => new FileInfo(f).Length == Ps1Bios.Size).Take(64).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { continue; }
            foreach (var f in files)
            {
                Ps1Bios b;
                try { b = Ps1Bios.FromFile(f); }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { continue; }
                if (Ps1Bios.Lookup(b.Crc) == null) continue; // only images the catalogue knows
                if (region == '?' || b.Region == region) return b;
                any ??= b;
            }
        }
        return any;
    }
}
