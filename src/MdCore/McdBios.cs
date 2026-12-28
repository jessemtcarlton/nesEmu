namespace MdCore;

/// <summary>
/// The Sega CD's boot ROM (the main CPU's 128 KB at 000000h). The built-in one is BeamRacer's own: a vector table, a few words
/// of 68000 code and line-A opcodes whose work is done in C# (<see cref="MegaCd"/>'s HLE BIOS: the boot from the disc and the
/// sub-CPU BIOS calls). A user may give an original ROM instead, which is run as it is and never examined (it then brings its own
/// sub-CPU BIOS, which it copies into program RAM). <see cref="Id"/> is 0 for the built-in ROM, else the file's CRC32, and goes
/// into save states and netplay.
/// </summary>
public sealed class McdBios
{
    /// <summary>The size of an original boot ROM.</summary>
    public const int Size = 0x20000;

    /// <summary>The main CPU's 128 KB.</summary>
    public byte[] Main { get; }
    /// <summary>0 = the built-in ROM; else the CRC32 of the user's file.</summary>
    public uint Id { get; }
    /// <summary>The built-in ROM: line-A opcodes in the BIOS areas are BIOS routines done in C#.</summary>
    public bool Hle => Id == 0;

    McdBios(byte[] main, uint id) { Main = main; Id = id; }

    /// <summary>BeamRacer's own boot ROM.</summary>
    public static readonly McdBios BuiltIn = new(MegaCd.BuildMainRom(), 0);

    /// <summary>A user's original ROM; throws <see cref="InvalidDataException"/> when it is not 128 KB.</summary>
    public static McdBios FromFile(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length != Size) throw new InvalidDataException($"A Sega CD BIOS is {Size / 1024} KB; this file is {rom.Length} bytes.");
        uint id = NesCore.RomPatcher.Crc32(rom);
        return new McdBios((byte[])rom.Clone(), id == 0 ? 1 : id);
    }

    /// <summary>The usual file names of the originals by region (Japan, USA, Europe), searched in that order for the console's
    /// region first.</summary>
    public static readonly string[][] FileNames =
    [
        ["bios_CD_J.bin", "mega-cd_bios_jp.bin", "megacd_jp.bin", "jp_mcd1_9112.bin"],
        ["bios_CD_U.bin", "segacd_bios_us.bin", "segacd_us.bin", "us_scd1_9210.bin"],
        ["bios_CD_E.bin", "mega-cd_bios_eu.bin", "megacd_eu.bin", "eu_mcd1_9210.bin"],
    ];

    /// <summary>The names of the originals as other tools name them (in <see cref="FileNames"/>). A file under one of these is used only
    /// when its bytes are a known Sega CD BIOS (<see cref="NesCore.Firmware.FirmwareCatalog"/>): a wrong 128 KB file with such a name
    /// must not stand in for a verified original, or its CRC would go into save states and netplay as the BIOS.</summary>
    public static readonly string[] CheckedNames = ["jp_mcd1_9112.bin", "us_scd1_9210.bin", "eu_mcd1_9210.bin"];

    internal void PowerOn(MegaCd cd) { if (Hle) cd.HlePowerOn(); else cd.HleDetach(); }
    internal void Attach(MegaCd cd) { if (Hle) cd.HleAttach(); else cd.HleDetach(); }
    internal void DiscChanged(MegaCd cd) { if (Hle) cd.HleDiscChanged(); }
    internal void DriveTick(MegaCd cd) { if (Hle) cd.HleDriveTick(); }
    internal void SectorDecoded(MegaCd cd, int lba) { if (Hle) cd.HleSectorDecoded(lba); }
}

/// <summary>Which boot ROM a Sega CD game runs with.</summary>
public enum McdBiosMode
{
    /// <summary>The user's original for the console's region when found, otherwise the built-in ROM.</summary>
    Auto,
    /// <summary>Always the built-in ROM.</summary>
    BuiltIn,
    /// <summary>Only the user's original; loading fails without it.</summary>
    Original,
    /// <summary>Only a BIOS found in the library folders (NesCore.Firmware.FirmwareIndex), the disc's region first.</summary>
    Library,
}

/// <summary>Thrown when <see cref="McdBiosMode.Original"/> is chosen and no original is found. Originals are never bundled.</summary>
public sealed class McdBiosMissingException : Exception
{
    public McdBiosMissingException(string message) : base(message) { }
}

/// <summary>Locates the optional user-supplied Sega CD boot ROM (<see cref="McdBios.FileNames"/>), as <see cref="MarsBiosFile"/>
/// does for the 32X.</summary>
public static class McdBiosFile
{
    /// <summary>If set (a host that read the user's file), used instead of searching.</summary>
    public static McdBios? Override;
    /// <summary>Extra directories to search (host-provided: the BIOS folder, the settings folder).</summary>
    public static readonly List<string> SearchDirs = [];
    /// <summary>The host's setting.</summary>
    public static McdBiosMode Mode = McdBiosMode.Auto;

    /// <summary>An original for <paramref name="region"/> (or, failing that, another region's): a file, else the library's; null
    /// when none is found.</summary>
    public static McdBios? Find(string? discPath, MdRegion region) => FindFile(discPath, region) ?? FindLibrary(region);

    /// <summary>The library's BIOS for the disc's region (J, U or E), else another region's; null when none.</summary>
    public static McdBios? FindLibrary(MdRegion region)
    {
        string[] prefer = region switch { MdRegion.Japan => ["J", "U", "E"], MdRegion.Usa => ["U", "E", "J"], _ => ["E", "U", "J"] };
        if (NesCore.Firmware.FirmwareIndex.Current.ReadPick("segacd", "bios", prefer) is not { } b) return null;
        try { return McdBios.FromFile(b); }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>A file for <paramref name="region"/> (or another region's) from <see cref="Override"/>, <see cref="SearchDirs"/>,
    /// BeamRacer's folder or the disc's folder; null when none is found.</summary>
    public static McdBios? FindFile(string? discPath, MdRegion region)
    {
        if (Override != null) return Override;
        var dirs = new List<string>(SearchDirs) { AppContext.BaseDirectory };
        try { var d = Path.GetDirectoryName(discPath ?? ""); if (!string.IsNullOrEmpty(d)) dirs.Add(d); }
        catch (ArgumentException) { }
        int first = region switch { MdRegion.Japan => 0, MdRegion.Usa => 1, _ => 2 };
        foreach (int r in new[] { first, (first + 1) % 3, (first + 2) % 3 })
            foreach (var dir in dirs)
                foreach (var name in McdBios.FileNames[r])
                    try
                    {
                        var p = Path.Combine(dir, name);
                        if (!File.Exists(p) || new FileInfo(p).Length != McdBios.Size) continue;
                        var rom = File.ReadAllBytes(p);
                        if (McdBios.CheckedNames.Contains(name, StringComparer.OrdinalIgnoreCase) && !IsKnownBios(rom)) continue;
                        return McdBios.FromFile(rom);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    catch (ArgumentException) { }
                    catch (InvalidDataException) { }
        return null;
    }

    /// <summary>True when the bytes are one of the catalogued Sega CD BIOS images (by size and CRC32, as the library scan checks them).</summary>
    static bool IsKnownBios(byte[] rom) =>
        NesCore.Firmware.FirmwareCatalog.Match(rom.Length, NesCore.RomPatcher.Crc32(rom)).Exists(k => k.Platform == "segacd" && k.Role == "bios");

    /// <summary>The boot ROM to run a disc with under <see cref="Mode"/>. Throws <see cref="McdBiosMissingException"/> in
    /// Original mode without a file.</summary>
    public static McdBios ForGame(string? discPath, MdRegion region) => Mode switch
    {
        McdBiosMode.BuiltIn => McdBios.BuiltIn,
        McdBiosMode.Original => FindFile(discPath, region) ?? throw new McdBiosMissingException("No Sega CD BIOS (bios_CD_U.bin, bios_CD_E.bin or bios_CD_J.bin) was found"),
        McdBiosMode.Library => FindLibrary(region) ?? throw new McdBiosMissingException("No Sega CD BIOS was found in the library folders"),
        _ => Find(discPath, region) ?? McdBios.BuiltIn,
    };
}
