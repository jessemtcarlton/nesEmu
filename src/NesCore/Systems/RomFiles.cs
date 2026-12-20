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
    /// <summary>Super NES / Super Famicom cartridges (.smc / .swc / .fig usually carry a 512-byte copier header), Sufami Turbo
    /// mini-cartridges (.st) and Satellaview memory packs (.bs), which run on the Super NES core through their BIOS cartridge.</summary>
    public static readonly string[] SuperNesExtensions = { ".sfc", ".smc", ".swc", ".fig", ".st", ".bs" };
    /// <summary>Game Boy Advance cartridges.</summary>
    public static readonly string[] GameBoyAdvanceExtensions = { ".gba", ".agb" };
    /// <summary>SG-1000 and SC-3000 cartridges.</summary>
    public static readonly string[] Sg1000Extensions = { ".sg", ".sc" };
    /// <summary>Master System and Mark III cartridges.</summary>
    public static readonly string[] MasterSystemExtensions = { ".sms", ".mk3" };
    /// <summary>Game Gear cartridges.</summary>
    public static readonly string[] GameGearExtensions = { ".gg" };
    /// <summary>Virtual Boy game paks.</summary>
    public static readonly string[] VirtualBoyExtensions = { ".vb", ".vboy" };
    /// <summary>Pokémon Mini game files.</summary>
    public static readonly string[] PokemonMiniExtensions = { ".min" };
    /// <summary>Game &amp; Watch program ROM dumps. ".bin" says nothing by itself (<see cref="SystemOfName"/> never answers it): a
    /// .bin is a Game &amp; Watch program by its size and page layout (<see cref="IsGameAndWatchProgram"/>) or its library folder.</summary>
    public static readonly string[] GameAndWatchExtensions = { ".bin" };
    /// <summary>Sizes of the Game &amp; Watch program dumps: the SM-5A's 29 pages of 64 bytes, the SM510's 64 pages.</summary>
    public const int GameAndWatchSm5aSize = 29 * 64, GameAndWatchSm510Size = 4096;

    /// <summary>The extensions of a system's ROMs (zip entries, file dialogs, netplay matching).</summary>
    public static IReadOnlyList<string> Extensions(ConsoleSystem system) => system switch
    {
        ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor => GameBoyExtensions,
        ConsoleSystem.SuperNes => SuperNesExtensions,
        ConsoleSystem.GameBoyAdvance => GameBoyAdvanceExtensions,
        ConsoleSystem.Sg1000 => Sg1000Extensions,
        ConsoleSystem.MasterSystem => MasterSystemExtensions,
        ConsoleSystem.GameGear => GameGearExtensions,
        ConsoleSystem.VirtualBoy => VirtualBoyExtensions,
        ConsoleSystem.PokemonMini => PokemonMiniExtensions,
        ConsoleSystem.GameAndWatch => GameAndWatchExtensions,
        _ => NesExtensions,
    };

    /// <summary>The system a bare file name says (zips: null, look inside with <see cref="Detect(string)"/>); null if unknown.</summary>
    public static ConsoleSystem? SystemOfName(string fileName)
    {
        string ext = Path.GetExtension(fileName);
        if (ext.Equals(".gbc", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.GameBoyColor;
        if (ext.Equals(".gb", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.GameBoy;
        foreach (var e in SuperNesExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.SuperNes;
        foreach (var e in GameBoyAdvanceExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.GameBoyAdvance;
        foreach (var e in Sg1000Extensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Sg1000;
        foreach (var e in MasterSystemExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.MasterSystem;
        foreach (var e in GameGearExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.GameGear;
        foreach (var e in VirtualBoyExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.VirtualBoy;
        foreach (var e in PokemonMiniExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.PokemonMini;
        foreach (var e in NesExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Nes;
        return null;
    }

    /// <summary>True for <see cref="ConsoleSystem.GameBoy"/> and <see cref="ConsoleSystem.GameBoyColor"/> (one core runs both).</summary>
    public static bool IsGameBoy(ConsoleSystem s) => s is ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor;

    /// <summary>True for the SG-1000, Master System and Game Gear (one core runs all three).</summary>
    public static bool IsSega8(ConsoleSystem s) => s is ConsoleSystem.Sg1000 or ConsoleSystem.MasterSystem or ConsoleSystem.GameGear;

    /// <summary>The battery save file extension of a system: ".srm" for the Super NES (the name its other emulators use), ".sav"
    /// for the rest.</summary>
    public static string BatteryExtension(ConsoleSystem s) => s == ConsoleSystem.SuperNes ? ".srm" : ".sav";

    /// <summary>Bytes <see cref="SystemOfContent"/> wants to see (a Super NES header with a copier header in front).</summary>
    public const int ContentProbeBytes = 0x10200;

    /// <summary>
    /// The system a ROM image's bytes say, for files whose name does not: an iNES / fwNES / NSF header, the Game Boy and Game Boy
    /// Advance cartridge headers (their fixed logo bytes), a Super NES internal header whose checksum and complement agree (with
    /// or without a 512-byte copier header), the Sega header ("TMR SEGA" at 7FF0h, 3FF0h or 1FF0h; its region code tells a Game
    /// Gear game from a Master System one, SMS Power "ROM header"). Null when nothing fits. <paramref name="data"/> may be just the first
    /// <see cref="ContentProbeBytes"/> bytes; <paramref name="fileSize"/> is the whole file's.
    /// </summary>
    public static ConsoleSystem? SystemOfContent(ReadOnlySpan<byte> data, long fileSize)
    {
        if (data.Length >= 4 && ((data[0] == 'N' && data[1] == 'E' && data[2] == 'S' && data[3] == 0x1A)
            || (data[0] == 'F' && data[1] == 'D' && data[2] == 'S' && data[3] == 0x1A)
            || (data[0] == 'N' && data[1] == 'E' && data[2] == 'S' && data[3] == 'M')
            || (data[0] == 'N' && data[1] == 'S' && data[2] == 'F' && data[3] == 'E'))) return ConsoleSystem.Nes;
        if (data.Length >= 16 && data[0] == 1 && data[1..15].SequenceEqual("*NINTENDO-HVC*"u8)) return ConsoleSystem.Nes; // raw disk side
        // GBA: the fixed byte 96h at 0B2h and the start of the logo at 004h (GBATEK "GBA Cartridge Header")
        if (data.Length >= 0xC0 && data[0xB2] == 0x96 && data[4] == 0x24 && data[5] == 0xFF && data[6] == 0xAE && data[7] == 0x51)
            return ConsoleSystem.GameBoyAdvance;
        // Game Boy: the logo at 104h
        if (data.Length >= 0x150 && data[0x104] == 0xCE && data[0x105] == 0xED && data[0x106] == 0x66 && data[0x107] == 0x66)
            return (data[0x143] & 0x80) != 0 ? ConsoleSystem.GameBoyColor : ConsoleSystem.GameBoy;
        foreach (int h in (ReadOnlySpan<int>)[0x7FF0, 0x3FF0, 0x1FF0])
            if (data.Length >= h + 16 && data.Slice(h, 8).SequenceEqual("TMR SEGA"u8))
                return (data[h + 15] >> 4) is 5 or 6 or 7 ? ConsoleSystem.GameGear : ConsoleSystem.MasterSystem;
        if (IsGameAndWatchProgram(data, fileSize)) return ConsoleSystem.GameAndWatch;
        int skip = (fileSize & 0x3FF) == 0x200 ? 0x200 : 0;
        foreach (int h in (ReadOnlySpan<int>)[0x7FC0, 0xFFC0])
        {
            int o = skip + h;
            if (data.Length < o + 0x40) continue;
            int complement = data[o + 0x1C] | data[o + 0x1D] << 8, sum = data[o + 0x1E] | data[o + 0x1F] << 8;
            int reset = data[o + 0x3C] | data[o + 0x3D] << 8;
            if ((complement ^ sum) == 0xFFFF && reset >= 0x8000) return ConsoleSystem.SuperNes;
        }
        return null;
    }

    /// <summary>
    /// A Game &amp; Watch program ROM dump, by its size and layout (GwCore, docs/cleanroom/GWCORE.md): 1,856 bytes (SM-5A) or 4,096
    /// (SM510), stored as pages of 64 bytes whose last byte (the page counter's unused 64th state) is the same filler on every
    /// page, with real program bytes elsewhere; an SM510 dump's pages B-F of each of its four fields are empty (filler only).
    /// <paramref name="data"/> may be the start of the file only (<paramref name="fileSize"/> is the whole file's): the pages it
    /// holds whole are checked, at least 5 of them.
    /// </summary>
    public static bool IsGameAndWatchProgram(ReadOnlySpan<byte> data, long fileSize)
    {
        if (fileSize is not (GameAndWatchSm5aSize or GameAndWatchSm510Size)) return false;
        int pages = (int)Math.Min(data.Length, fileSize) / 64;
        if (pages < 5) return false;
        byte filler = data[63];
        bool code = false;
        for (int p = 0; p < pages; p++)
        {
            var page = data.Slice(p * 64, 64);
            if (page[63] != filler) return false;
            bool empty = !page[..63].ContainsAnyExcept((byte)0);
            if (fileSize == GameAndWatchSm510Size && (p & 15) >= 11 && !empty) return false;
            if (!empty && page[..63].ContainsAnyExcept(page[0])) code = true;
        }
        return code;
    }

    /// <summary>The system of a file on disk: by its name, or for a zip by its first known entry; a file in a library folder named
    /// after the Game &amp; Watch ("Nintendo - Game &amp; Watch", <see cref="Library.RomIndex.FolderHint"/>) is a Game &amp; Watch
    /// program. Unknown files are NES (the NES loader reads headerless and odd-named images by their content). Never throws for a
    /// damaged zip (NES then, whose loader reports the problem).</summary>
    public static ConsoleSystem Detect(string path)
    {
        if (SystemOfName(path) is { } s) return s;
        if (InGameAndWatchFolder(path)) return ConsoleSystem.GameAndWatch;
        try
        {
            using var fs = File.OpenRead(path);
            if (!Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var head = new byte[(int)Math.Min(fs.Length, ContentProbeBytes)];
                fs.ReadExactly(head);
                return SystemOfContent(head, fs.Length) ?? ConsoleSystem.Nes;
            }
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
        return SystemOfName(fileName) ?? SystemOfContent(data, data.Length) ?? ConsoleSystem.Nes;
    }

    /// <summary>Zip: the system of the first entry with a known extension, else what the largest entry's content says (NES if
    /// nothing fits).</summary>
    public static ConsoleSystem DetectZip(Stream zip)
    {
        using var za = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        ZipArchiveEntry? largest = null;
        foreach (var e in za.Entries)
        {
            if (e.Length == 0) continue;
            if (SystemOfName(e.Name) is { } s) return s;
            if (!RomPatcher.IsPatchName(e.Name) && (largest == null || e.Length > largest.Length)) largest = e;
        }
        if (largest == null) return ConsoleSystem.Nes;
        using var es = largest.Open();
        var head = new byte[(int)Math.Min(largest.Length, ContentProbeBytes)];
        int n = 0;
        for (int r; n < head.Length && (r = es.Read(head, n, head.Length - n)) > 0;) n += r;
        return SystemOfContent(head.AsSpan(0, n), largest.Length) ?? ConsoleSystem.Nes;
    }

    /// <summary>A .bin or .zip file inside a folder the library knows as the Game &amp; Watch's (any folder of the path, '/' or
    /// '\\' separated).</summary>
    public static bool InGameAndWatchFolder(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string ext = Path.GetExtension(path);
        if (!ext.Equals(".bin", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)) return false;
        var parts = path.Split('/', '\\');
        for (int i = parts.Length - 2; i >= 0; i--)
            if (Library.RomIndex.FolderHint(parts[i]).System is { } s) return s == ConsoleSystem.GameAndWatch;
        return false;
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
