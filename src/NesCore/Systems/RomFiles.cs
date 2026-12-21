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
    /// <summary>Super NES / Super Famicom cartridges (.smc / .swc / .fig usually carry a 512-byte copier header).</summary>
    public static readonly string[] SuperNesExtensions = { ".sfc", ".smc", ".swc", ".fig" };
    /// <summary>Game Boy Advance cartridges.</summary>
    public static readonly string[] GameBoyAdvanceExtensions = { ".gba", ".agb" };
    /// <summary>SG-1000 and SC-3000 cartridges.</summary>
    public static readonly string[] Sg1000Extensions = { ".sg", ".sc" };
    /// <summary>Master System and Mark III cartridges.</summary>
    public static readonly string[] MasterSystemExtensions = { ".sms", ".mk3" };
    /// <summary>Game Gear cartridges.</summary>
    public static readonly string[] GameGearExtensions = { ".gg" };
    /// <summary>Mega Drive / Genesis cartridges named as such (.smd: interleaved Super Magic Drive dumps). A ".bin" is one only by its
    /// content ("SEGA" at 100h, <see cref="IsMegaDriveContent"/>); it is listed last for zip entries and file dialogs.</summary>
    public static readonly string[] MegaDriveExtensions = { ".md", ".gen", ".smd" };
    static readonly string[] MegaDriveFileExtensions = { ".md", ".gen", ".smd", ".bin" };
    /// <summary>VIC-20 cartridge ROMs named by their address (.a0 = A000h, .20 = 2000h, ...: the No-Intro set's names).</summary>
    public static readonly string[] Vic20Extensions = { ".a0", ".b0", ".20", ".40", ".60", ".70" };
    /// <summary>Commodore 64 cartridges, programs, tapes and disks; a VIC-20 one by its content or a "VIC-20" in its path.</summary>
    public static readonly string[] Commodore64Extensions = { ".crt", ".prg", ".p00", ".t64", ".tap", ".d64", ".g64", ".nib", ".d71", ".d81" };
    static readonly string[] Vic20FileExtensions = [.. Vic20Extensions, .. Commodore64Extensions];

    /// <summary>True for the VIC-20 and the C64 (one core library runs both).</summary>
    public static bool IsCommodore(ConsoleSystem s) => s is ConsoleSystem.Vic20 or ConsoleSystem.Commodore64;

    /// <summary>A Commodore file the C64's extensions name, told apart by its content: a VIC-20 .crt header, a program loading at
    /// a VIC-20 BASIC start (0401h, 1001h, 1201h), or a path that names the VIC-20.</summary>
    public static ConsoleSystem RefineCommodore(string name, ReadOnlySpan<byte> head)
    {
        if (name.Contains("VIC-20", StringComparison.OrdinalIgnoreCase) || name.Contains("VIC20", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Vic20;
        string ext = Path.GetExtension(name).ToLowerInvariant();
        if (ext == ".crt" && head.Length >= 16 && head[..16].SequenceEqual("VIC20 CARTRIDGE "u8)) return ConsoleSystem.Vic20;
        if (ext == ".prg" && head.Length >= 2 && (head[0] | head[1] << 8) is 0x0401 or 0x1001 or 0x1201) return ConsoleSystem.Vic20;
        return ConsoleSystem.Commodore64;
    }

    /// <summary>The extensions of a system's ROMs (zip entries, file dialogs, netplay matching).</summary>
    public static IReadOnlyList<string> Extensions(ConsoleSystem system) => system switch
    {
        ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor => GameBoyExtensions,
        ConsoleSystem.SuperNes => SuperNesExtensions,
        ConsoleSystem.GameBoyAdvance => GameBoyAdvanceExtensions,
        ConsoleSystem.Sg1000 => Sg1000Extensions,
        ConsoleSystem.MasterSystem => MasterSystemExtensions,
        ConsoleSystem.GameGear => GameGearExtensions,
        ConsoleSystem.MegaDrive => MegaDriveFileExtensions,
        ConsoleSystem.Vic20 => Vic20FileExtensions,
        ConsoleSystem.Commodore64 => Commodore64Extensions,
        _ when Platforms.Find(system) is { IsBuiltIn: false } p => p.Extensions,
        _ => NesExtensions,
    };

    /// <summary>True for a ".bin" name: a Mega Drive game when its content says so, else nothing this app runs.</summary>
    public static bool IsBinName(string fileName) => Path.GetExtension(fileName).Equals(".bin", StringComparison.OrdinalIgnoreCase);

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
        foreach (var e in MegaDriveExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.MegaDrive;
        foreach (var e in NesExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Nes;
        foreach (var e in Vic20Extensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Vic20;
        foreach (var e in Commodore64Extensions)
            if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return RefineCommodore(fileName, []);
        if (Platforms.SystemOfName(fileName) is { } plugin) return plugin; // a plugin platform's own extension (docs/PLUGINS.md)
        return null;
    }

    /// <summary>True for <see cref="ConsoleSystem.GameBoy"/> and <see cref="ConsoleSystem.GameBoyColor"/> (one core runs both).</summary>
    public static bool IsGameBoy(ConsoleSystem s) => s is ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor;

    /// <summary>True for the SG-1000, Master System and Game Gear (one core runs all three).</summary>
    public static bool IsSega8(ConsoleSystem s) => s is ConsoleSystem.Sg1000 or ConsoleSystem.MasterSystem or ConsoleSystem.GameGear;

    /// <summary>A Mega Drive image by its content: "SEGA" at 100h (101h on a few early games), or an .smd file (a 512-byte header
    /// with AAh BBh at 8, then 16 KB blocks of odd bytes then even bytes) whose first block holds it. <paramref name="data"/> may be
    /// just the start of the file.</summary>
    public static bool IsMegaDriveContent(ReadOnlySpan<byte> data, long fileSize)
    {
        static bool Sega(ReadOnlySpan<byte> d, int at) => d.Length >= at + 4 && d[at] == 'S' && d[at + 1] == 'E' && d[at + 2] == 'G' && d[at + 3] == 'A';
        if (Sega(data, 0x100) || Sega(data, 0x101)) return true;
        if (data.Length >= 0x104 && data[0x100] == 'E' && data[0x101] == 'S' && data[0x102] == 'A' && data[0x103] == 'G') return true; // byte-swapped
        if (fileSize % 0x4000 == 512 && data.Length >= 512 + 0x4000 && data[8] == 0xAA && data[9] == 0xBB)
        {
            // de-interleave the bytes 100h-105h of the first block: even byte i is at 2000h + i / 2, odd byte i at i / 2
            Span<byte> h = stackalloc byte[6];
            for (int i = 0; i < 6; i++) { int a = 0x100 + i; h[i] = data[512 + ((a & 1) != 0 ? a >> 1 : 0x2000 + (a >> 1))]; }
            return Sega(h[..4], 0) || Sega(h, 1);
        }
        // behind a 512-byte copier header
        return fileSize % 0x4000 == 512 && (Sega(data, 0x300) || Sega(data, 0x301));
    }

    /// <summary>The battery save file extension of a system: ".srm" for the Super NES (the name its other emulators use), ".sav"
    /// for the rest.</summary>
    public static string BatteryExtension(ConsoleSystem s) =>
        s == ConsoleSystem.SuperNes ? ".srm" : Platforms.Find(s)?.Info?.Saves.Extension is { Length: > 1 } x ? x : ".sav";

    /// <summary>Bytes <see cref="SystemOfContent"/> wants to see (a Super NES header with a copier header in front).</summary>
    public const int ContentProbeBytes = 0x10200;

    /// <summary>
    /// The system a ROM image's bytes say, for files whose name does not: an iNES / fwNES / NSF header, the Game Boy and Game Boy
    /// Advance cartridge headers (their fixed logo bytes), a Super NES internal header whose checksum and complement agree (with
    /// or without a 512-byte copier header), the Sega header ("TMR SEGA" at 7FF0h, 3FF0h or 1FF0h; its region code tells a Game
    /// Gear game from a Master System one, SMS Power "ROM header"), the Mega Drive header ("SEGA" at 100h, also in an .smd file). Null when nothing fits. <paramref name="data"/> may be just the first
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
        if (IsMegaDriveContent(data, fileSize)) return ConsoleSystem.MegaDrive;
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

    /// <summary>The system of a file on disk: by its name, or for a zip by its first known entry. Unknown files are NES (the
    /// NES loader reads headerless and odd-named images by their content). Never throws for a damaged zip (NES then, whose
    /// loader reports the problem).</summary>
    public static ConsoleSystem Detect(string path)
    {
        var s = SystemOfName(path);
        if (s is { } named && named != ConsoleSystem.MegaDrive && named != ConsoleSystem.Commodore64) return named;
        try
        {
            using var fs = File.OpenRead(path);
            if (s == ConsoleSystem.Commodore64)
            {
                var ch = new byte[(int)Math.Min(fs.Length, 64)];
                fs.ReadExactly(ch);
                return RefineCommodore(path, ch);
            }
            if (s == ConsoleSystem.MegaDrive)
            {
                var md = new byte[(int)Math.Min(fs.Length, ContentProbeBytes)];
                fs.ReadExactly(md);
                return Refine(ConsoleSystem.MegaDrive, md, fs.Length);
            }
            if (!Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var head = new byte[(int)Math.Min(fs.Length, ContentProbeBytes)];
                fs.ReadExactly(head);
                return SystemOfContent(head, fs.Length) ?? Platforms.Probe(head, path, fs.Length) ?? ConsoleSystem.Nes;
            }
            var z = DetectZip(fs);
            // a zip of a raw ROM with a generic extension (.bin) in a folder named for a Commodore machine
            return z is ConsoleSystem.Nes or ConsoleSystem.MegaDrive && CommodoreFolder(path) is { } f ? f : z;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return ConsoleSystem.Nes; }
    }

    static ConsoleSystem? CommodoreFolder(string path)
    {
        string dir = Path.GetFileName(Path.GetDirectoryName(path) ?? "");
        if (dir.Contains("VIC-20", StringComparison.OrdinalIgnoreCase) || dir.Contains("VIC20", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Vic20;
        if (dir.Contains("Commodore - 64", StringComparison.OrdinalIgnoreCase) || dir.Equals("C64", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Commodore64;
        return null;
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
        if (SystemOfName(fileName) is { } s) return s == ConsoleSystem.Commodore64 ? RefineCommodore(fileName, data) : Refine(s, data, data.Length);
        return SystemOfContent(data, data.Length) ?? Platforms.Probe(data, fileName, data.Length) ?? ConsoleSystem.Nes;
    }

    /// <summary>A Mega Drive name on a Master System game (Phantasy Star's Japanese re-release: a Mega Drive cartridge that runs
    /// the console in its Master System mode) is a Master System game; any other name stands.</summary>
    static ConsoleSystem Refine(ConsoleSystem byName, ReadOnlySpan<byte> head, long fileSize) =>
        byName == ConsoleSystem.MegaDrive && !IsMegaDriveContent(head, fileSize) && SystemOfContent(head, fileSize) is { } c && IsSega8(c)
            ? c : byName;

    /// <summary>Zip: the system of the first entry with a known extension, else what the largest entry's content says (NES if
    /// nothing fits).</summary>
    public static ConsoleSystem DetectZip(Stream zip)
    {
        using var za = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
        ZipArchiveEntry? largest = null;
        foreach (var e in za.Entries)
        {
            if (e.Length == 0) continue;
            if (SystemOfName(e.Name) is { } s)
            {
                if (s == ConsoleSystem.Commodore64)
                {
                    using var cs = e.Open();
                    var ch = new byte[(int)Math.Min(e.Length, 64)];
                    int cg = 0;
                    for (int r; cg < ch.Length && (r = cs.Read(ch, cg, ch.Length - cg)) > 0;) cg += r;
                    return RefineCommodore(e.FullName, ch.AsSpan(0, cg));
                }
                if (s != ConsoleSystem.MegaDrive) return s;
                using var ms = e.Open();
                var mh = new byte[(int)Math.Min(e.Length, ContentProbeBytes)];
                int got = 0;
                for (int r; got < mh.Length && (r = ms.Read(mh, got, mh.Length - got)) > 0;) got += r;
                return Refine(s, mh.AsSpan(0, got), e.Length);
            }
            if (!RomPatcher.IsPatchName(e.Name) && (largest == null || e.Length > largest.Length)) largest = e;
        }
        if (largest == null) return ConsoleSystem.Nes;
        using var es = largest.Open();
        var head = new byte[(int)Math.Min(largest.Length, ContentProbeBytes)];
        int n = 0;
        for (int r; n < head.Length && (r = es.Read(head, n, head.Length - n)) > 0;) n += r;
        return SystemOfContent(head.AsSpan(0, n), largest.Length) ?? Platforms.Probe(head.AsSpan(0, n), largest.Name, largest.Length) ?? ConsoleSystem.Nes;
    }

    public static bool IsZip(ReadOnlySpan<byte> data) => data.Length >= 4 && data[0] == 'P' && data[1] == 'K' && data[2] == 3 && data[3] == 4;

    /// <summary>
    /// The ROM inside a zip: the first entry with one of <paramref name="extensions"/>, an earlier extension of the list before a
    /// later one (Sonic &amp; Knuckles' zip holds the game's .md and its lock-on part's .bin), else the largest non-patch entry; read with
    /// the <see cref="ZipLimits.MaxRomBytes"/> cap, and the first IPS/UPS/BPS patch entry if there is one. The returned name is the
    /// entry's name in the zip's folder (used for patches next to it and for display).
    /// </summary>
    public static (byte[] Data, string Name, byte[]? Patch, string? PatchName) ExtractRom(byte[] zip, string zipName, IReadOnlyList<string> extensions)
    {
        ArgumentNullException.ThrowIfNull(extensions);
        using var za = new ZipArchive(new MemoryStream(zip, false), ZipArchiveMode.Read);
        ZipArchiveEntry? best = null, patch = null;
        int bestRank = int.MaxValue;
        foreach (var e in za.Entries)
        {
            if (e.Length == 0) continue;
            if (RomPatcher.IsPatchName(e.Name)) { patch ??= e; continue; }
            for (int i = 0; i < extensions.Count && i < bestRank; i++)
                if (e.Name.EndsWith(extensions[i], StringComparison.OrdinalIgnoreCase)) { best = e; bestRank = i; break; }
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
