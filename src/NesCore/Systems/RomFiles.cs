using System.IO.Compression;

namespace NesCore.Systems;

/// <summary>
/// Which system a game file is for, from its name or, for a zip, the names of its entries (the hosts pick the core with it,
/// the library lists and tags files with it), and the zip entry extraction that every core's loader shares.
/// </summary>
public static class RomFiles
{
    /// <summary>NES-family files: cartridges, disks and music (zips are looked into separately).</summary>
    public static readonly string[] NesExtensions = { ".nes", ".unf", ".unif", ".fds", ".qd", ".nsf", ".nsfe" };
    /// <summary>Game Boy (.gb, also the Super Game Boy enhanced ones) and Game Boy Color (.gbc) cartridges.</summary>
    public static readonly string[] GameBoyExtensions = { ".gb", ".gbc" };

    /// <summary>The system a bare file name says (zips: null, look inside with <see cref="Detect(string)"/>); null if unknown.</summary>
    public static ConsoleSystem? SystemOfName(string fileName)
    {
        string ext = Path.GetExtension(fileName);
        if (ext.Equals(".gbc", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.GameBoyColor;
        if (ext.Equals(".gb", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.GameBoy;
        foreach (var e in NesExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Nes;
        return null;
    }

    /// <summary>True for <see cref="ConsoleSystem.GameBoy"/> and <see cref="ConsoleSystem.GameBoyColor"/> (one core runs both).</summary>
    public static bool IsGameBoy(ConsoleSystem s) => s is ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor;

    /// <summary>The system of a file on disk: by its name, or for a zip by its first known entry. Unknown files are NES (the
    /// NES loader reads headerless and odd-named images by their content). Never throws for a damaged zip (NES then, whose
    /// loader reports the problem).</summary>
    public static ConsoleSystem Detect(string path)
    {
        if (SystemOfName(path) is { } s) return s;
        if (!Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Nes;
        try
        {
            using var fs = File.OpenRead(path);
            return DetectZip(fs);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return ConsoleSystem.Nes; }
    }

    /// <summary>The system of an image already in memory (a zip is looked into); <paramref name="fileName"/> gives the extension.</summary>
    public static ConsoleSystem Detect(byte[] data, string fileName)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (IsZip(data))
        {
            try { return DetectZip(new MemoryStream(data, false)); }
            catch (InvalidDataException) { return ConsoleSystem.Nes; }
        }
        return SystemOfName(fileName) ?? ConsoleSystem.Nes;
    }

    /// <summary>Zip: the system of the first entry with a known extension (NES if none).</summary>
    public static ConsoleSystem DetectZip(Stream zip)
    {
        using var za = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        foreach (var e in za.Entries)
            if (e.Length > 0 && SystemOfName(e.Name) is { } s) return s;
        return ConsoleSystem.Nes;
    }

    public static bool IsZip(ReadOnlySpan<byte> data) => data.Length >= 4 && data[0] == 'P' && data[1] == 'K' && data[2] == 3 && data[3] == 4;

    /// <summary>
    /// The ROM inside a zip: the first entry with one of <paramref name="extensions"/> (else the largest non-patch entry), read with
    /// the <see cref="ZipLimits.MaxRomBytes"/> cap, and the first IPS/UPS/BPS patch entry if there is one. The returned name is the
    /// entry's name in the zip's folder (used for patches next to it and for display).
    /// </summary>
    public static (byte[] Data, string Name, byte[]? Patch, string? PatchName) ExtractRom(byte[] zip, string zipName, IReadOnlyList<string> extensions)
    {
        ArgumentNullException.ThrowIfNull(extensions);
        using var za = new ZipArchive(new MemoryStream(zip, false), ZipArchiveMode.Read);
        ZipArchiveEntry? best = null, patch = null;
        foreach (var e in za.Entries)
        {
            if (e.Length == 0) continue;
            if (RomPatcher.IsPatchName(e.Name)) patch ??= e;
            else if (best == null && extensions.Any(x => e.Name.EndsWith(x, StringComparison.OrdinalIgnoreCase))) best = e;
        }
        if (best == null)
            foreach (var e in za.Entries)
                if (e.Length > 0 && !RomPatcher.IsPatchName(e.Name) && (best == null || e.Length > best.Length)) best = e;
        if (best == null) throw new InvalidDataException("Zip archive contains no files");
        string dir = Path.GetDirectoryName(zipName) ?? "";
        return (ZipLimits.ReadAll(best, ZipLimits.MaxRomBytes), Path.Combine(dir, best.Name),
            patch == null ? null : ZipLimits.ReadAll(patch, ZipLimits.MaxRomBytes), patch?.Name);
    }
}
