namespace NesCore;

/// <summary>Thrown when an FDS disk is loaded, the BIOS setting is "Original only" and no disksys.rom can be found.</summary>
public sealed class FdsBiosMissingException : Exception
{
    public FdsBiosMissingException(string msg) : base(msg) { }
}

/// <summary>Which Famicom Disk System BIOS runs disk games.</summary>
public enum FdsBiosChoice
{
    /// <summary>The user's disksys.rom when one is found, else the built-in BIOS.</summary>
    Auto,
    /// <summary>Always the built-in (clean-room, MIT) BIOS.</summary>
    BuiltIn,
    /// <summary>Only the user's disksys.rom; disk games do not start without it.</summary>
    Original,
    /// <summary>Only the copy found in the library folders (<see cref="Firmware.FirmwareIndex"/>).</summary>
    Library,
}

/// <summary>
/// Picks the 8 KB Famicom Disk System BIOS: the user's original disksys.rom, or the built-in replacement written for this
/// project from public documentation (src/NesCore/Fds/Bios, see docs/cleanroom/FDSBIOS.md).
/// </summary>
public static class FdsBios
{
    public const uint KnownCrc = 0x5E607DCF;
    public static readonly string[] FileNames = { "disksys.rom", "DISKSYS.ROM", "disksys.bin", "fdsbios.bin", "fds_bios.bin" };

    /// <summary>If set (e.g. by a host after the user picked a file), used as the original BIOS instead of searching.</summary>
    public static byte[]? Override;
    /// <summary>Extra directories to search (host-provided: settings dir, app files dir...).</summary>
    public static readonly List<string> SearchDirs = new();
    /// <summary>The setting: which BIOS <see cref="Find"/> returns. Hosts set it from their settings.</summary>
    public static FdsBiosChoice Choice = FdsBiosChoice.Auto;

    static byte[]? _builtIn;

    /// <summary>The built-in BIOS image (embedded resource, 8 KB). A copy, so a caller can't change the shared one.</summary>
    public static byte[] BuiltIn => (byte[])(_builtIn ??= LoadBuiltIn()).Clone();

    static byte[] LoadBuiltIn()
    {
        using var s = typeof(FdsBios).Assembly.GetManifestResourceStream("NesCore.fdsbios.bin")
            ?? throw new InvalidOperationException("The built-in FDS BIOS is missing from this build.");
        var b = new byte[0x2000];
        s.ReadExactly(b);
        return b;
    }

    /// <summary>True when <paramref name="bios"/> is the built-in BIOS.</summary>
    public static bool IsBuiltIn(byte[]? bios) => bios != null && bios.AsSpan().SequenceEqual(_builtIn ??= LoadBuiltIn());

    /// <summary>
    /// Accepts a raw 8 KB BIOS, or a .nes whose PRG contains the BIOS (the 8 KB chunk with CRC32 5E607DCF,
    /// else the last 8 KB of PRG). Returns null if the data is not a BIOS.
    /// </summary>
    public static byte[]? Extract(byte[] data)
    {
        if (data.Length == 0x2000) return data;
        if (data.Length >= 16 && data[0] == 'N' && data[1] == 'E' && data[2] == 'S' && data[3] == 0x1A)
        {
            int off = 16 + ((data[6] & 4) != 0 ? 512 : 0);
            int prg = Math.Min(data[4] * 0x4000, Math.Max(0, data.Length - off));
            if (prg < 0x2000) return null;
            for (int p = 0; p + 0x2000 <= prg; p += 0x2000)
                if (Cartridge.Crc32Of(data.AsSpan(off + p, 0x2000)) == KnownCrc) return data.AsSpan(off + p, 0x2000).ToArray();
            return data.AsSpan(off + prg - 0x2000, 0x2000).ToArray();
        }
        return null;
    }

    /// <summary>The BIOS to run, following <see cref="Choice"/>: null only for "Original only" with no disksys.rom found.</summary>
    public static byte[]? Find(string? romPath) => Choice switch
    {
        FdsBiosChoice.BuiltIn => BuiltIn,
        FdsBiosChoice.Original => FindFile(romPath),
        FdsBiosChoice.Library => FindLibrary(),
        _ => FindOriginal(romPath) ?? BuiltIn,
    };

    /// <summary>The user's BIOS: a file (<see cref="FindFile"/>), else the library's copy. Null if none.</summary>
    public static byte[]? FindOriginal(string? romPath) => FindFile(romPath) ?? FindLibrary();

    /// <summary>The original found in the library folders (NesCore.Firmware.FirmwareIndex), or null.</summary>
    public static byte[]? FindLibrary() =>
        Firmware.FirmwareIndex.Current.ReadPick("fds", "bios") is { } b ? Extract(b) : null;

    /// <summary>Finds the user's BIOS file: Override, env NES_FDS_BIOS, then SearchDirs, the exe dir and the ROM's dir. Null if none.</summary>
    public static byte[]? FindFile(string? romPath)
    {
        if (Override != null) return Override;
        var env = Environment.GetEnvironmentVariable("NES_FDS_BIOS");
        if (!string.IsNullOrEmpty(env) && File.Exists(env)) { var b = Extract(File.ReadAllBytes(env)); if (b != null) return b; }
        var dirs = new List<string>(SearchDirs) { AppContext.BaseDirectory };
        try { var d = Path.GetDirectoryName(romPath ?? ""); if (!string.IsNullOrEmpty(d)) dirs.Add(d); }
        catch (ArgumentException) { } // a path the OS can't parse: just don't search next to it
        foreach (var dir in dirs)
            foreach (var n in FileNames)
                try
                {
                    var p = Path.Combine(dir, n);
                    if (File.Exists(p)) { var b = Extract(File.ReadAllBytes(p)); if (b != null) return b; }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // unreadable candidate: try the next one
        return null;
    }
}
