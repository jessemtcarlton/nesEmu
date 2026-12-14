namespace NesCore;

/// <summary>Thrown when an FDS disk is loaded but no BIOS (disksys.rom) can be found. The BIOS is never bundled.</summary>
public sealed class FdsBiosMissingException : Exception
{
    public FdsBiosMissingException(string msg) : base(msg) { }
}

/// <summary>Locates / validates the user-supplied 8 KB Famicom Disk System BIOS.</summary>
public static class FdsBios
{
    public const uint KnownCrc = 0x5E607DCF;
    public static readonly string[] FileNames = { "disksys.rom", "DISKSYS.ROM", "disksys.bin", "fdsbios.bin", "fds_bios.bin" };

    /// <summary>If set (e.g. by a host after the user picked a file), used instead of searching.</summary>
    public static byte[]? Override;
    /// <summary>Extra directories to search (host-provided: settings dir, app files dir...).</summary>
    public static readonly List<string> SearchDirs = new();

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

    /// <summary>Finds a BIOS: Override, env NES_FDS_BIOS, then SearchDirs, the exe dir and the ROM's dir. Null if none.</summary>
    public static byte[]? Find(string? romPath)
    {
        if (Override != null) return Override;
        var env = Environment.GetEnvironmentVariable("NES_FDS_BIOS");
        if (!string.IsNullOrEmpty(env) && File.Exists(env)) { var b = Extract(File.ReadAllBytes(env)); if (b != null) return b; }
        var dirs = new List<string>(SearchDirs) { AppContext.BaseDirectory };
        try { var d = Path.GetDirectoryName(romPath ?? ""); if (!string.IsNullOrEmpty(d)) dirs.Add(d); } catch { }
        foreach (var dir in dirs)
            foreach (var n in FileNames)
                try
                {
                    var p = Path.Combine(dir, n);
                    if (File.Exists(p)) { var b = Extract(File.ReadAllBytes(p)); if (b != null) return b; }
                }
                catch { }
        return null;
    }
}
