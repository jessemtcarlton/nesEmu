namespace MdCore;

/// <summary>
/// The 32X's three boot ROMs: the 68000's 256-byte vector ROM and the master's and slave's SH-2 programs. The built-in set is
/// BeamRacer's own (src/MdCore/MarsBoot/*.s, assembled by <c>NesTest marsboot build</c> into MarsBios.Data.cs); a user may
/// give the console's original ROMs instead, which are run as they are and never examined. <see cref="Id"/> is 0 for the
/// built-in set, else the CRC32 of the three files in that order, and goes into save states and netplay so both sides run the
/// same programs.
/// </summary>
public sealed class MarsBios
{
    /// <summary>File sizes of the originals: the 68000 vector ROM, the master SH-2's and the slave SH-2's.</summary>
    public const int VectorSize = 256, MasterSize = 2048, SlaveSize = 1024;

    public byte[] Vectors { get; }
    public byte[] Master { get; }
    public byte[] Slave { get; }
    /// <summary>0 = the built-in programs; else the CRC32 of the user's three files.</summary>
    public uint Id { get; }

    MarsBios(byte[] vectors, byte[] master, byte[] slave, uint id)
    {
        Vectors = vectors; Master = master; Slave = slave; Id = id;
    }

    /// <summary>BeamRacer's own boot programs.</summary>
    public static readonly MarsBios BuiltIn = new(MarsBiosData.Vectors, MarsBiosData.Master, MarsBiosData.Slave, 0);

    /// <summary>The user's original ROMs; throws <see cref="InvalidDataException"/> when a file has the wrong size.</summary>
    public static MarsBios FromFiles(byte[] vectors, byte[] master, byte[] slave)
    {
        ArgumentNullException.ThrowIfNull(vectors);
        ArgumentNullException.ThrowIfNull(master);
        ArgumentNullException.ThrowIfNull(slave);
        if (vectors.Length != VectorSize) throw new InvalidDataException($"The 32X 68000 BIOS must be {VectorSize} bytes.");
        if (master.Length != MasterSize) throw new InvalidDataException($"The 32X master SH-2 BIOS must be {MasterSize} bytes.");
        if (slave.Length != SlaveSize) throw new InvalidDataException($"The 32X slave SH-2 BIOS must be {SlaveSize} bytes.");
        uint crc = 0xFFFFFFFF;
        foreach (var part in new[] { vectors, master, slave })
            foreach (byte b in part)
            {
                crc ^= b;
                for (int k = 0; k < 8; k++) crc = (crc >> 1) ^ (0xEDB88320 & (uint)-(int)(crc & 1));
            }
        uint id = ~crc;
        return new MarsBios((byte[])vectors.Clone(), (byte[])master.Clone(), (byte[])slave.Clone(), id == 0 ? 1 : id);
    }

    /// <summary>The usual file names of the originals, in the order <see cref="FromFiles"/> takes them.</summary>
    public static readonly string[] FileNames = ["32X_G_BIOS.BIN", "32X_M_BIOS.BIN", "32X_S_BIOS.BIN"];
}

/// <summary>Which 32X boot ROMs a 32X game runs with.</summary>
public enum MarsBiosMode
{
    /// <summary>The user's copies of the originals when all three are found, otherwise the built-in programs.</summary>
    Auto,
    /// <summary>Always the built-in programs.</summary>
    BuiltIn,
    /// <summary>Only the user's copies; loading fails without them.</summary>
    Original,
    /// <summary>Only the set found in the library folders (NesCore.Firmware.FirmwareIndex: all three, never mixed with built-in parts).</summary>
    Library,
}

/// <summary>Thrown when <see cref="MarsBiosMode.Original"/> is chosen and the three files are not found. They are never bundled.</summary>
public sealed class MarsBiosMissingException : Exception
{
    public MarsBiosMissingException(string message) : base(message) { }
}

/// <summary>Locates the optional user-supplied 32X boot ROMs (<see cref="MarsBios.FileNames"/>, all three in one folder), as
/// <c>GbaBiosFile</c> does for the Game Boy Advance.</summary>
public static class MarsBiosFile
{
    /// <summary>If set (a host that read the user's files), used instead of searching.</summary>
    public static MarsBios? Override;
    /// <summary>Extra directories to search (host-provided: the BIOS folder, the settings folder).</summary>
    public static readonly List<string> SearchDirs = [];
    /// <summary>The host's setting.</summary>
    public static MarsBiosMode Mode = MarsBiosMode.Auto;

    /// <summary>The user's set: files (<see cref="FindFile"/>), else the library's; null when neither has all three.</summary>
    public static MarsBios? Find(string? romPath) => FindFile(romPath) ?? FindLibrary();

    /// <summary>The library's set (all three roles: the 32X's firmware is a set, NesCore.Firmware.FirmwareCoupling.Set), or null.</summary>
    public static MarsBios? FindLibrary()
    {
        var lib = NesCore.Firmware.FirmwareIndex.Current;
        if (lib.ReadPick("32x", "m68k") is not { } v || lib.ReadPick("32x", "master") is not { } m || lib.ReadPick("32x", "slave") is not { } s) return null;
        try { return MarsBios.FromFiles(v, m, s); }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>The three files from <see cref="Override"/>, <see cref="SearchDirs"/>, BeamRacer's folder or the game's folder;
    /// null when no folder has all three with the right sizes.</summary>
    public static MarsBios? FindFile(string? romPath)
    {
        if (Override != null) return Override;
        var dirs = new List<string>(SearchDirs) { AppContext.BaseDirectory };
        try { var d = Path.GetDirectoryName(romPath ?? ""); if (!string.IsNullOrEmpty(d)) dirs.Add(d); }
        catch (ArgumentException) { }
        foreach (var dir in dirs)
            try
            {
                var parts = new byte[3][];
                bool all = true;
                for (int i = 0; i < 3 && all; i++)
                {
                    var p = Path.Combine(dir, MarsBios.FileNames[i]);
                    if (!File.Exists(p)) { all = false; break; }
                    if (new FileInfo(p).Length > 4096) { all = false; break; }
                    parts[i] = File.ReadAllBytes(p);
                }
                if (all) return MarsBios.FromFiles(parts[0], parts[1], parts[2]);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidDataException) { }
        return null;
    }

    /// <summary>The boot ROMs to run a game at <paramref name="romPath"/> with under <see cref="Mode"/>. Throws
    /// <see cref="MarsBiosMissingException"/> in Original mode without the files.</summary>
    public static MarsBios ForGame(string? romPath) => Mode switch
    {
        MarsBiosMode.BuiltIn => MarsBios.BuiltIn,
        MarsBiosMode.Original => FindFile(romPath) ?? throw new MarsBiosMissingException("The 32X BIOS files (32X_G_BIOS.BIN, 32X_M_BIOS.BIN, 32X_S_BIOS.BIN) were not found"),
        MarsBiosMode.Library => FindLibrary() ?? throw new MarsBiosMissingException("The library folders do not hold all three 32X BIOS files"),
        _ => Find(romPath) ?? MarsBios.BuiltIn,
    };
}
