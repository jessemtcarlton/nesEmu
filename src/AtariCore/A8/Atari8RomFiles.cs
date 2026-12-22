using System.IO.Compression;
using NesCore;

namespace AtariCore;

/// <summary>The user's original Atari 400/800/XL/XE ROMs: an OS (10 KB for the 400/800, 16 KB for the XL / XE) and BASIC
/// (8 KB).</summary>
public sealed record Atari8Roms(byte[]? Os800, byte[]? OsXl, byte[]? Basic)
{
    /// <summary>The OS for <paramref name="model"/>, or null.</summary>
    public byte[]? OsFor(Atari8Model model) => model == Atari8Model.Atari800 ? Os800 : OsXl;
}

/// <summary>
/// Reads the user's original ROMs from a zip, a folder or one file, telling them apart by size only (10 KB: the 400/800 OS,
/// 16 KB: the XL / XE OS, 8 KB: BASIC). Nothing else in them is looked at: they run as black boxes.
/// </summary>
public static class Atari8RomFiles
{
    public static Atari8Roms? Read(string? source)
    {
        if (string.IsNullOrEmpty(source)) return null;
        try
        {
            byte[]? os800 = null, osXl = null, basic = null;
            foreach (var (_, data) in Files(source).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (data.Length == 0x2800) os800 ??= data;
                else if (data.Length == 0x4000) osXl ??= data;
                else if (data.Length == 0x2000) basic ??= data;
            }
            return os800 == null && osXl == null && basic == null ? null : new Atari8Roms(os800, osXl, basic);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The original ROMs the library scan found (NesCore.Firmware.FirmwareIndex, platform "atari8": the "os" role's
    /// 400/800 and XL/XE images, told apart by size, and the "basic" role); null when it found none.</summary>
    public static Atari8Roms? LibraryRoms()
    {
        var lib = NesCore.Firmware.FirmwareIndex.Current;
        byte[]? os800 = null, osXl = null;
        foreach (var f in lib.For("atari8").Where(f => f.Role == "os").OrderByDescending(f => f.Verified)
            .ThenBy(f => f.Variant is "OS-B" or "XL" ? 0 : 1))
        {
            if (NesCore.Firmware.FirmwareIndex.Read(f) is not { } d) continue;
            if (d.Length == 0x2800) os800 ??= d;
            else if (d.Length == 0x4000) osXl ??= d;
        }
        var basic = lib.ReadPick("atari8", "basic");
        if (basic is { Length: not 0x2000 }) basic = null;
        return os800 == null && osXl == null && basic == null ? null : new Atari8Roms(os800, osXl, basic);
    }

    static bool Wanted(long n) => n is 0x2000 or 0x2800 or 0x4000;

    static List<(string Name, byte[] Data)> Files(string source)
    {
        var list = new List<(string, byte[])>();
        if (Directory.Exists(source))
        {
            foreach (var f in Directory.EnumerateFiles(source))
                if (Wanted(new FileInfo(f).Length)) list.Add((Path.GetFileName(f), File.ReadAllBytes(f)));
            return list;
        }
        if (new FileInfo(source).Length > 16 << 20) return list;
        var bytes = File.ReadAllBytes(source);
        if (!NesCore.Systems.RomFiles.IsZip(bytes))
        {
            if (Wanted(bytes.Length)) list.Add((Path.GetFileName(source), bytes));
            return list;
        }
        using var za = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read);
        foreach (var e in za.Entries)
            if (Wanted(e.Length)) list.Add((e.Name, ZipLimits.ReadAll(e, 0x4000)));
        return list;
    }
}
