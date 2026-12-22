using System.IO.Compression;
using NesCore;

namespace CommodoreCore;

/// <summary>
/// Reads the user's original ROMs from a zip (the No-Intro [BIOS] sets: one zip per machine) or a folder, telling the chips
/// apart by size and by where their hardware vectors point (the last six bytes of the KERNAL and of the drive's upper ROM point
/// into E000h-FFFFh; the BASIC's do not). Nothing else in them is looked at: they run as black boxes.
/// </summary>
public static class CbmRomFiles
{
    /// <summary>The ROMs at <paramref name="source"/> (a zip or a folder; "" / null = none) for a machine, with the 1541 ROM from
    /// <paramref name="driveSource"/> when given; null when the three computer ROMs are not all there.</summary>
    public static CbmRoms? Read(string? source, CbmKind kind, string? driveSource)
    {
        if (string.IsNullOrEmpty(source)) return null;
        try
        {
            var files = Files(source);
            byte[]? kernal = null, basic = null, chargen = null;
            foreach (var (_, data) in files.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            {
                if (data.Length == 0x1000) chargen ??= data;
                else if (data.Length == 0x2000)
                {
                    if (PointsHigh(data)) kernal ??= data;
                    else basic ??= data;
                }
                else if (data.Length == 0x4000 && kind == CbmKind.C64 && PointsHigh(data))
                {
                    basic ??= data[..0x2000];
                    kernal ??= data[0x2000..];
                }
            }
            // a VIC-20 set holds the NTSC or the PAL KERNAL (each zip one); one of each kind is all a machine needs
            if (kernal == null || basic == null || chargen == null) return null;
            return new CbmRoms(kernal, basic, chargen, string.IsNullOrEmpty(driveSource) ? null : ReadDrive(driveSource));
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The 1541's 16 KB ROM: one 16 KB file, or the two 8 KB halves (C000h and E000h) of a zip or folder.</summary>
    public static byte[]? ReadDrive(string source)
    {
        if (string.IsNullOrEmpty(source)) return null;
        try
        {
            var files = Files(source);
            if (files.FirstOrDefault(f => f.Data.Length == 0x4000 && PointsHigh(f.Data)) is { Data: { } whole }) return whole;
            var halves = files.Where(f => f.Data.Length == 0x2000).ToList();
            var high = halves.FirstOrDefault(f => PointsHigh(f.Data)).Data;
            var low = halves.FirstOrDefault(f => !PointsHigh(f.Data)).Data;
            if (high == null || low == null) return null;
            return [.. low, .. high];
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The reset, NMI and IRQ vectors (the last six bytes) all point into E000h-FFFFh.</summary>
    static bool PointsHigh(byte[] rom)
    {
        int n = rom.Length;
        for (int i = n - 6; i < n; i += 2)
            if ((rom[i] | rom[i + 1] << 8) < 0xE000) return false;
        return true;
    }

    static List<(string Name, byte[] Data)> Files(string source)
    {
        var list = new List<(string, byte[])>();
        if (Directory.Exists(source))
        {
            foreach (var f in Directory.EnumerateFiles(source))
            {
                var fi = new FileInfo(f);
                if (fi.Length is 0x1000 or 0x2000 or 0x4000) list.Add((fi.Name, File.ReadAllBytes(f)));
            }
            return list;
        }
        var bytes = File.ReadAllBytes(source);
        if (!NesCore.Systems.RomFiles.IsZip(bytes))
        {
            // one file: the others of its set are next to it
            string dir = Path.GetDirectoryName(Path.GetFullPath(source)) ?? ".";
            if (bytes.Length == 0x4000) { list.Add((Path.GetFileName(source), bytes)); return list; }
            return Files(dir);
        }
        using var za = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read);
        foreach (var e in za.Entries)
            if (e.Length is 0x1000 or 0x2000 or 0x4000) list.Add((e.Name, ZipLimits.ReadAll(e, 0x4000)));
        return list;
    }
}
