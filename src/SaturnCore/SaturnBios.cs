namespace SaturnCore;

/// <summary>
/// A Saturn BIOS image (the user's own: BeamRacer has none): 512 KB, identified by its CRC32. The known images are those of the
/// public libretro-database System.dat (NesCore.Firmware.FirmwareCatalog, platform "saturn"); the DAT gives no region per file,
/// so none is assumed here: the console's area code comes from the Saturn settings (docs/cleanroom/SATURN.md).
/// </summary>
public sealed class SaturnBios
{
    public const int Size = 512 * 1024;

    public byte[] Image { get; }
    public uint Crc { get; }
    /// <summary>The file name the catalogue knows the image by, or null for an unknown image.</summary>
    public string? KnownName { get; }
    /// <summary>The console and version of a known image ("Saturn 1.01a (U)"), or null.</summary>
    public string? Model { get; }
    /// <summary>The region of a known image: 'J' Japan, 'U' North America (also sold in Europe), or '?'.</summary>
    public char Region { get; }

    SaturnBios(byte[] image, uint crc, string? name)
    {
        Image = image;
        Crc = crc;
        KnownName = name;
        foreach (var (c, model, region) in Models)
            if (c == crc) { Model = model; Region = region; }
        if (Model == null) Region = '?';
    }

    /// <summary>The known images by CRC32, with the console and version the user's set names them by (docs/cleanroom/SATURN.md;
    /// the regions are those names', unverified against the consoles). The European console's image is the same as the
    /// American 1.01a.</summary>
    static readonly (uint Crc, string Model, char Region)[] Models =
    [
        (0x2ABA43C2, "Saturn 1.00 (J)", 'J'),
        (0x224B752C, "Saturn 1.01 (J)", 'J'),
        (0xB3C63C25, "Saturn 1.003 (J)", 'J'),
        (0xF90F0089, "Saturn 1.00a (U)", 'U'),
        (0x4AFCF0FA, "Saturn 1.01a (U, Europe)", 'U'),
        (0x721E1B60, "Hi-Saturn 1.01 (J)", 'J'),
        (0x3408DBF4, "Hi-Saturn 1.02 (J)", 'J'),
        (0x6ABFEFEA, "Hi-Saturn GameNavi 1.03 (J)", 'J'),
        (0xE4D61811, "V-Saturn 1.01 (J)", 'J'),
    ];

    /// <summary>The console and version of a known image's CRC (null for an unknown one) and its region in <paramref name="region"/>.</summary>
    public static string? ModelOf(uint crc, out char region)
    {
        foreach (var (c, model, r) in Models)
            if (c == crc) { region = r; return model; }
        region = '?';
        return null;
    }

    /// <summary>The usual file names (System.dat), looked for in the libretro frontend's system directory.</summary>
    public static readonly IReadOnlyList<string> KnownFileNames =
        ["sega_101.bin", "mpr-17933.bin", "saturn_bios.bin", "sega_100.bin", "sega_100a.bin", "sega1003.bin", "mpr-18100.bin", "hisaturn.bin", "vsaturn.bin", "hisaturn_gamenavi.bin"];

    /// <summary>The catalogue's name of a CRC, or null.</summary>
    public static string? Lookup(uint crc)
    {
        foreach (var k in NesCore.Firmware.FirmwareCatalog.Known)
            if (k.Platform == "saturn" && k.Crc == crc) return k.FileName;
        return null;
    }

    /// <summary>A BIOS from its bytes; a wrong size is an InvalidDataException with a message for the user.</summary>
    public static SaturnBios FromImage(byte[] image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Length != Size) throw new InvalidDataException($"A Saturn BIOS is 512 KB (524288 bytes); this file has {image.Length} bytes.");
        uint crc = RomPatcher.Crc32(image);
        return new SaturnBios(image, crc, Lookup(crc));
    }

    public static SaturnBios FromFile(string path) => FromImage(File.ReadAllBytes(path));
}

/// <summary>
/// Finds the user's Saturn BIOS: the file chosen in the settings (<see cref="Chosen"/>), then the library's BIOS store
/// (NesCore.Firmware.FirmwareIndex, platform "saturn", role "bios"), then a known image in <see cref="SearchDirs"/> or beside
/// the disc; in the store and the folders the image of the disc's region first (1.01 for Japan, 1.01a for North America and
/// Europe, then any of the region, then any known image). The files are read where they are; nothing is copied.
/// </summary>
public static class SaturnBiosFile
{
    /// <summary>The message when no BIOS is found (BeamRacer has none of its own), shown as the other consoles' missing firmware.</summary>
    public const string MissingMessage =
        "A Saturn BIOS is needed: BeamRacer has none of its own. Choose your BIOS file (for example sega_101.bin or mpr-17933.bin) in Settings > Saturn > Set the BIOS file, or put it in a library folder or next to the disc.";

    /// <summary>A file the user chose for every region (null: by region from the library and the folders).</summary>
    public static string? Chosen;
    /// <summary>Extra folders to search (host-provided: the BIOS folder, the settings folder).</summary>
    public static readonly List<string> SearchDirs = [];

    /// <summary>How well a known image suits <paramref name="region"/> ('J', 'U', 'E'; '?' any): 0 the region's usual one, 1 another
    /// of the region, 2 any other known image, 3 an unknown one.</summary>
    public static int Rank(uint crc, char region)
    {
        char want = region == 'E' ? 'U' : region; // the European console's BIOS is the American 1.01a image
        string? model = SaturnBios.ModelOf(crc, out char r);
        if (model == null) return 3;
        if (want == '?') return model is "Saturn 1.01a (U, Europe)" or "Saturn 1.01 (J)" ? 0 : 1;
        if (r != want) return 2;
        return model == (want == 'J' ? "Saturn 1.01 (J)" : "Saturn 1.01a (U, Europe)") ? 0 : 1;
    }

    /// <summary>The BIOS for a disc of <paramref name="region"/> ('J', 'U', 'E'; '?' any), or null when there is none.
    /// <paramref name="discPath"/>: the disc's file (its folder is searched too).</summary>
    public static SaturnBios? Find(char region = '?', string? discPath = null)
    {
        if (Chosen != null)
        {
            try { return SaturnBios.FromFile(Chosen); }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
        }
        foreach (var f in NesCore.Firmware.FirmwareIndex.Current.For("saturn").Where(f => f.Role == "bios").OrderBy(f => Rank(f.Crc, region)))
            if (NesCore.Firmware.FirmwareIndex.Read(f) is { Length: SaturnBios.Size } lib) return SaturnBios.FromImage(lib);
        var dirs = new List<string>(SearchDirs) { AppContext.BaseDirectory };
        try { var d = Path.GetDirectoryName(discPath ?? ""); if (!string.IsNullOrEmpty(d)) dirs.Add(d); }
        catch (ArgumentException) { }
        SaturnBios? best = null;
        int bestRank = 3;
        foreach (var dir in dirs)
        {
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir).Where(f => new FileInfo(f).Length == SaturnBios.Size).Take(64).ToList(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { continue; }
            foreach (var f in files)
            {
                SaturnBios b;
                try { b = SaturnBios.FromFile(f); }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { continue; }
                int rank = Rank(b.Crc, region);
                if (rank >= bestRank) continue; // only images the catalogue knows, the region's first
                best = b;
                bestRank = rank;
                if (rank == 0) return b;
            }
        }
        return best;
    }
}
