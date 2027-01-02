using System.IO.Compression;
using NesCore.Media;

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
    /// <summary>Mega Drive / Genesis cartridges named as such (.smd: interleaved Super Magic Drive dumps). A ".bin" is one only by its
    /// content ("SEGA" at 100h, <see cref="IsMegaDriveContent"/>); it is listed last for zip entries and file dialogs.</summary>
    public static readonly string[] MegaDriveExtensions = { ".md", ".gen", ".smd" };
    static readonly string[] MegaDriveFileExtensions = { ".md", ".gen", ".smd", ".bin" };
    /// <summary>32X cartridges (a ".bin" is one by its content: <see cref="Is32XContent"/>).</summary>
    public static readonly string[] Sega32XExtensions = { ".32x" };
    static readonly string[] Sega32XFileExtensions = { ".32x", ".bin" };
    /// <summary>PC Engine / TurboGrafx-16 HuCards.</summary>
    public static readonly string[] PcEngineExtensions = { ".pce" };
    /// <summary>SuperGrafx HuCards.</summary>
    public static readonly string[] SuperGrafxExtensions = { ".sgx" };
    /// <summary>CD images (a cue sheet with its track files, an .iso, or a CHD); which console a disc is for is read from its first data
    /// sector (<see cref="DetectCd"/>).</summary>
    public static readonly string[] CdExtensions = { ".cue", ".ccd", ".iso", ".chd" };

    /// <summary>VIC-20 cartridge ROMs named by their address (.a0 = A000h, .20 = 2000h, ...: the No-Intro set's names).</summary>
    public static readonly string[] Vic20Extensions = { ".a0", ".b0", ".20", ".40", ".60", ".70" };
    /// <summary>Commodore 64 cartridges, programs, tapes and disks; a VIC-20 one by its content or a "VIC-20" in its path.</summary>
    public static readonly string[] Commodore64Extensions = { ".crt", ".prg", ".p00", ".t64", ".tap", ".d64", ".g64", ".nib", ".d71", ".d81" };
    static readonly string[] Vic20FileExtensions = [.. Vic20Extensions, .. Commodore64Extensions];
    /// <summary>FM Towns CD images (.cue / .ccd sheets and their tracks, .iso, .chd) and floppy images (.d88, .d77, .hdm, .xdf).</summary>
    public static readonly string[] FmTownsExtensions = { ".cue", ".ccd", ".iso", ".chd", ".d88", ".d77", ".hdm", ".xdf" };
    /// <summary>PlayStation discs (.cue / .ccd sheets and their tracks, .iso, .chd, a PSP eboot (.pbp), an .m3u of a game's discs)
    /// and programs (.psx: a PS-X EXE started in place of the BIOS shell).</summary>
    public static readonly string[] PlayStationExtensions = { ".cue", ".ccd", ".iso", ".chd", ".pbp", ".m3u", ".psx" };

    /// <summary>Archives a game may be kept in, for every system: a zip, or a 7z (<see cref="SevenZipArchive"/>).</summary>
    public static readonly string[] ArchiveExtensions = { ".zip", ".7z" };

    /// <summary>True for a ".zip" or ".7z" name.</summary>
    public static bool IsArchiveName(string fileName) =>
        fileName != null && (Path.GetExtension(fileName).Equals(".zip", StringComparison.OrdinalIgnoreCase) || SevenZipArchive.IsSevenZipName(fileName));

    /// <summary>Saturn discs (.cue / .ccd sheets and their tracks, .iso, .chd, an .m3u of a game's discs).</summary>
    public static readonly string[] SaturnExtensions = { ".cue", ".ccd", ".iso", ".chd", ".m3u" };

    /// <summary>Nintendo 64 cartridges in any of the three byte orders (.z64 big-endian, .v64 byte-swapped, .n64 little-endian:
    /// the core finds the order by the header's first word, so a name that does not match its order still opens).</summary>
    public static readonly string[] Nintendo64Extensions = { ".z64", ".n64", ".v64" };

    /// <summary>MSX cartridges (.rom; .mx1 / .mx2 name the machine), tapes (.cas) and disks (.dsk). A .rom or .cas is an MSX1
    /// program unless its folder names the MSX2; a .dsk is an MSX2 one unless its folder names the MSX1 (<see cref="RefineMsx"/>).</summary>
    public static readonly string[] MsxExtensions = { ".rom", ".mx1", ".mx2", ".cas", ".dsk" };

    /// <summary>True for the MSX and the MSX2 (one core runs both).</summary>
    public static bool IsMsx(ConsoleSystem s) => s is ConsoleSystem.Msx or ConsoleSystem.Msx2;

    /// <summary>The MSX model a file is for: .mx1 / .mx2 by name, else a path naming "MSX2" (a library folder) makes it an MSX2
    /// one, a path naming the MSX alone an MSX1 one, else .dsk files are MSX2 (most MSX disk games are) and the rest MSX1.</summary>
    public static ConsoleSystem RefineMsx(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".mx2") return ConsoleSystem.Msx2;
        if (ext == ".mx1") return ConsoleSystem.Msx;
        return MsxFolder(path) ?? (ext == ".dsk" ? ConsoleSystem.Msx2 : ConsoleSystem.Msx);
    }

    /// <summary>The MSX model a path's folders name ("MSX2" before "MSX"), or null.</summary>
    static ConsoleSystem? MsxFolder(string path)
    {
        string dir = Path.GetDirectoryName(path.Replace('/', Path.DirectorySeparatorChar)) ?? "";
        if (dir.Contains("MSX2", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Msx2;
        if (dir.Contains("MSX", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Msx;
        return null;
    }

    /// <summary>Atari 400/800/XL/XE disks (.atr, .atx), binary load files (.xex), tapes (.cas) and cartridges with a header
    /// (.car); raw cartridge dumps (.rom, .bin) are the computers' only in a folder named for them.</summary>
    public static readonly string[] Atari8BitExtensions = { ".atr", ".atx", ".xex", ".car" };
    static readonly string[] Atari8BitFileExtensions = [.. Atari8BitExtensions, ".cas", ".rom", ".bin"];

    /// <summary>A generic ".rom" name says MSX, but a plugin platform's header (the 7800's "ATARI7800", the Lynx's "LYNX") says
    /// otherwise: that header wins. Null when the name is not a .rom or no header matches.</summary>
    public static ConsoleSystem? HeaderOverRomName(string name, ReadOnlySpan<byte> head, long size) =>
        Path.GetExtension(name).Equals(".rom", StringComparison.OrdinalIgnoreCase) ? Platforms.Probe(head, name, size, byName: false) : null;

    /// <summary>A .cas tape is the MSX's by its name, the Atari computers' when it starts with the "FUJI" chunk of the Atari .cas
    /// format.</summary>
    public static bool IsAtariCas(string name, ReadOnlySpan<byte> head) =>
        Path.GetExtension(name).Equals(".cas", StringComparison.OrdinalIgnoreCase) && head.Length >= 4 && head[..4].SequenceEqual("FUJI"u8);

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
        ConsoleSystem.VirtualBoy => VirtualBoyExtensions,
        ConsoleSystem.PokemonMini => PokemonMiniExtensions,
        ConsoleSystem.GameAndWatch => GameAndWatchExtensions,
        ConsoleSystem.MegaDrive => MegaDriveFileExtensions,
        ConsoleSystem.Sega32X => Sega32XFileExtensions,
        ConsoleSystem.PcEngine => PcEngineExtensions,
        ConsoleSystem.SuperGrafx => SuperGrafxExtensions,
        ConsoleSystem.SegaCd or ConsoleSystem.PcEngineCd => CdExtensions,
        ConsoleSystem.Vic20 => Vic20FileExtensions,
        ConsoleSystem.Commodore64 => Commodore64Extensions,
        ConsoleSystem.Atari8Bit => Atari8BitFileExtensions,
        ConsoleSystem.FmTowns => FmTownsExtensions,
        ConsoleSystem.PlayStation => PlayStationExtensions,
        ConsoleSystem.Saturn => SaturnExtensions,
        ConsoleSystem.Nintendo64 => Nintendo64Extensions,
        ConsoleSystem.Msx or ConsoleSystem.Msx2 => MsxExtensions,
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
        foreach (var e in VirtualBoyExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.VirtualBoy;
        foreach (var e in PokemonMiniExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.PokemonMini;
        foreach (var e in MegaDriveExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.MegaDrive;
        foreach (var e in Sega32XExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Sega32X;
        foreach (var e in NesExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Nes;
        if (ext.Equals(".pce", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.PcEngine;
        if (ext.Equals(".sgx", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.SuperGrafx;
        // a disc image: the Sega CD by its name (the only disc console wired in; Detect reads the disc to tell)
        foreach (var e in CdExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.SegaCd;
        foreach (var e in Vic20Extensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Vic20;
        foreach (var e in FmTownsExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.FmTowns;
        if (ext.Equals(".psx", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.PlayStation;
        foreach (var e in Nintendo64Extensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Nintendo64;
        foreach (var e in Commodore64Extensions)
            if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return RefineCommodore(fileName, []);
        foreach (var e in Atari8BitExtensions) if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Atari8Bit;
        foreach (var e in MsxExtensions)
            if (ext.Equals(e, StringComparison.OrdinalIgnoreCase)) return RefineMsx(fileName);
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

    /// <summary>Consoles whose picture can be wider than 256 dots and is shown narrowed to the front's 256 with the sharp picture
    /// through the HD path (FrontFrame.CopyNarrow / CopyWide): the Mega Drive family's 320, the PC Engine family's 342 and 512,
    /// the VIC-20's and the C64's with their borders, the MSX2's 512, the FM Towns' 640 x 400 / 480, the Atari computers' 320.</summary>
    public static bool HasWidePicture(ConsoleSystem s) => IsMegaDriveFamily(s) || s == ConsoleSystem.SegaCd || IsPcEngineFamily(s) || IsCommodore(s) || IsMsx(s) || s == ConsoleSystem.FmTowns || s == ConsoleSystem.Atari8Bit
        || s == ConsoleSystem.PlayStation || s == ConsoleSystem.Nintendo64 || s == ConsoleSystem.Saturn;

    /// <summary>A CD image's name (.cue, .ccd, .iso, .chd).</summary>
    public static bool IsCdName(string fileName) => CdImage.IsCdName(fileName);

    /// <summary>The console a disc is for, by its first data sector: "SEGADISCSYSTEM" at its start is a Sega CD disc (the Mega-CD
    /// software manual's disc header), "PC Engine CD-ROM SYSTEM" at 20h of the data track's second sector a PC Engine CD one (as
    /// RetroAchievements' public hashing description finds it), "IPL4" at the start of the data track's first sector an FM Towns
    /// one (the boot sector the FM Towns boot ROM loads; FMTOWNS知識WIKI, IPL), "PLAYSTATION" as the system identifier of the
    /// ISO 9660 volume descriptor in sector 16 a PlayStation one (psx-spx, CDROM file formats), "SEGA SEGASATURN " at the start
    /// of the data track's first sector a Saturn one (the IP's hardware identifier, Sega's disc format standards). Null for a music
    /// CD or anything else.</summary>
    public static ConsoleSystem? DetectCd(CdImage disc)
    {
        ArgumentNullException.ThrowIfNull(disc);
        var t = disc.FirstDataTrack;
        if (t == null) return null;
        Span<byte> s = stackalloc byte[CdImage.UserDataSize];
        bool first = disc.ReadUser(t.Start, s);
        if (first && s[..14].SequenceEqual("SEGADISCSYSTEM"u8)) return ConsoleSystem.SegaCd;
        if (first && s[..16].SequenceEqual("SEGA SEGASATURN "u8)) return ConsoleSystem.Saturn;
        if (first && s[..4].SequenceEqual("IPL4"u8)) return ConsoleSystem.FmTowns;
        if (t.Length > 1 && disc.ReadUser(t.Start + 1, s) && s.Slice(0x20, 23).SequenceEqual("PC Engine CD-ROM SYSTEM"u8)) return ConsoleSystem.PcEngineCd;
        if (t.Length > 16 && disc.ReadUser(t.Start + 16, s) && s.Slice(1, 5).SequenceEqual("CD001"u8) && s.Slice(8, 11).SequenceEqual("PLAYSTATION"u8))
            return ConsoleSystem.PlayStation;
        return null;
    }

    /// <summary>A disc console named by a folder the file is in, for a disc its boot sector does not tell (an FM Towns CD that is
    /// not bootable, started from a Towns OS floppy) or that the library lists without opening it (a disc in a zip): a library set
    /// folder ("Fujitsu - FM Towns", "NEC - PC Engine CD-ROM2", <see cref="Library.RomIndex.FolderHint"/>) or a folder whose name has
    /// "FM Towns", or "PC Engine" / "PC_Engine" / "TurboGrafx" with "CD" in it.</summary>
    static ConsoleSystem? CdFolderSystem(string path) => CdFolderOf(Path.GetFullPath(path));

    /// <summary><see cref="CdFolderSystem"/> for a path as given ('/' or '\\' separated; the library's relative paths).</summary>
    public static ConsoleSystem? CdFolderOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var parts = path.Split('/', '\\');
        for (int i = parts.Length - 2; i >= 0; i--)
        {
            string p = parts[i];
            if (Library.RomIndex.FolderHint(p).System is { } s && s is ConsoleSystem.SegaCd or ConsoleSystem.PcEngineCd or ConsoleSystem.FmTowns or ConsoleSystem.PlayStation or ConsoleSystem.Saturn) return s;
            if (p.Contains("FM Towns", StringComparison.OrdinalIgnoreCase) || p.Contains("FMTowns", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.FmTowns;
            if ((p.Contains("PC Engine", StringComparison.OrdinalIgnoreCase) || p.Contains("PC_Engine", StringComparison.OrdinalIgnoreCase)
                || p.Contains("TurboGrafx", StringComparison.OrdinalIgnoreCase)) && p.Contains("CD", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.PcEngineCd;
        }
        return null;
    }

    /// <summary>The first disc an .m3u lists (a set of a game's discs, as a PlayStation game's), or null for anything else (music
    /// playlists are found before this).</summary>
    static string? DiscListFirst(string path)
    {
        if (!Path.GetExtension(path).Equals(".m3u", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
            foreach (var raw in File.ReadLines(path).Take(Media.MediaSet.MaxImages))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;
                return IsCdName(line) ? Media.MediaSet.PlaylistFile(dir, line, CdExtensions) : null;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }

    /// <summary>The console of a CD image file on disk (or of a zip holding one): by its first data sector, else by its folder; the
    /// Sega CD when it cannot be told (the loader then says what is wrong).</summary>
    public static ConsoleSystem DetectCdFile(string path)
    {
        try
        {
            using var disc = CdImage.Open(path);
            return DetectCd(disc) ?? CdFolderSystem(path) ?? ConsoleSystem.SegaCd;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return ConsoleSystem.SegaCd; }
    }

    /// <summary>The console of a game in a 7z: a disc (a .cue, .ccd, .iso or .chd inside) by its first data sectors
    /// (<see cref="CdImage.SevenZipDiscHead"/>), else by its folder; anything else as the same files in a zip would be. NES for a
    /// damaged or refused archive (its loader then says what is wrong).</summary>
    static ConsoleSystem DetectSevenZip(string path)
    {
        try
        {
            bool disc;
            using (var arc = SevenZipArchive.Open(path)) disc = CdImage.SevenZipDiscEntry(arc) != null;
            if (disc)
            {
                using var head = CdImage.SevenZipDiscHead(path);
                return (head != null ? DetectCd(head) : null) ?? CdFolderSystem(path) ?? ConsoleSystem.SegaCd;
            }
            if (new FileInfo(path).Length > ZipLimits.MaxZipBytes) return ConsoleSystem.Nes;
            var z = DetectZip(new MemoryStream(SevenZipArchive.ToZip(File.ReadAllBytes(path), ZipLimits.MaxZipBytes), false));
            if (IsMsx(z)) return CommodoreFolder(path) ?? MsxFolder(path) ?? z;
            return z is ConsoleSystem.Nes or ConsoleSystem.MegaDrive && CommodoreFolder(path) is { } f ? f : z;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return ConsoleSystem.Nes; }
    }

    /// <summary>True for the PC Engine, the SuperGrafx and the PC Engine CD (one core runs all three).</summary>
    public static bool IsPcEngineFamily(ConsoleSystem s) => s is ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx or ConsoleSystem.PcEngineCd;

    /// <summary>True for the Mega Drive and the 32X (one core runs both: the 32X is the Mega Drive with its add-on).</summary>
    public static bool IsMegaDriveFamily(ConsoleSystem s) => s is ConsoleSystem.MegaDrive or ConsoleSystem.Sega32X;

    /// <summary>A Mega Drive image that is a 32X game: "32X" in the header's system name at 100h (Sega's "SEGA 32X") or the 32X
    /// user header's module name "MARS" at 3C0h (32X Hardware Manual, "Initial Data Load").</summary>
    public static bool Is32XContent(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 0x110 && data.Slice(0x100, 16).IndexOf("32X"u8) >= 0) return true;
        return data.Length >= 0x3C4 && data.Slice(0x3C0, 4).SequenceEqual("MARS"u8);
    }

    /// <summary>The battery save file extension of a system: ".srm" for the Super NES (the name its other emulators use), ".sav"
    /// for the rest.</summary>
    public static string BatteryExtension(ConsoleSystem s) =>
        s == ConsoleSystem.SuperNes ? ".srm" : s == ConsoleSystem.PlayStation ? ".mcr" : Platforms.Find(s)?.Info?.Saves.Extension is { Length: > 1 } x ? x : ".sav";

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
        if (IsNintendo64Content(data)) return ConsoleSystem.Nintendo64;
        if (IsGameAndWatchProgram(data, fileSize)) return ConsoleSystem.GameAndWatch;
        if (IsMegaDriveContent(data, fileSize)) return Is32XContent(data) ? ConsoleSystem.Sega32X : ConsoleSystem.MegaDrive;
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

    /// <summary>A Nintendo 64 cartridge image by the header's first word in any byte order: 80371240h big-endian (.z64),
    /// 37804012h byte-swapped (.v64), 40123780h little-endian (.n64) (n64brew "ROM Header": the PI's domain 1 timing).</summary>
    public static bool IsNintendo64Content(ReadOnlySpan<byte> data) => data.Length >= 0x40
        && (data[..4].SequenceEqual((ReadOnlySpan<byte>)[0x80, 0x37, 0x12, 0x40]) || data[..4].SequenceEqual((ReadOnlySpan<byte>)[0x37, 0x80, 0x40, 0x12])
            || data[..4].SequenceEqual((ReadOnlySpan<byte>)[0x40, 0x12, 0x37, 0x80]));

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
        if (IsMusicPlayerFile(path)) return ConsoleSystem.Music;
        if (CdImage.IsPbpName(path)) return ConsoleSystem.PlayStation; // a PSP eboot: only PlayStation games are packed this way
        if (IsCdName(path)) return DetectCdFile(path);
        if (SevenZipArchive.IsSevenZipName(path)) return DetectSevenZip(path);
        if (DiscListFirst(path) is { } disc) return DetectCdFile(disc); // an .m3u of a game's discs: by its first disc
        var s = SystemOfName(path);
        if (s is { } msx && IsMsx(msx) && CommodoreFolder(path) is { } cbm) return cbm; // a Commodore cartridge named .rom
        if (s is { } tape && IsMsx(tape) && Path.GetExtension(path).ToLowerInvariant() is ".cas" or ".rom")
        {
            try
            {
                using var cs = File.OpenRead(path);
                var ch = new byte[(int)Math.Min(cs.Length, ContentProbeBytes)];
                cs.ReadExactly(ch);
                if (IsAtariCas(path, ch)) return ConsoleSystem.Atari8Bit;
                if (HeaderOverRomName(path, ch, cs.Length) is { } byHeader) return byHeader;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        if (s is { } named && named != ConsoleSystem.MegaDrive && named != ConsoleSystem.Commodore64) return named;
        if (InGameAndWatchFolder(path)) return ConsoleSystem.GameAndWatch;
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
            if (z == ConsoleSystem.SegaCd) { fs.Dispose(); return DetectCdFile(path); } // a disc in a zip: by its data track (CdImage.Zip.cs)
            if (IsMsx(z)) return CommodoreFolder(path) ?? MsxFolder(path) ?? z; // a .rom in a Commodore folder; an MSX2 folder's zips
            // a zip of a raw ROM with a generic extension (.bin) in a folder named for a Commodore machine
            return z is ConsoleSystem.Nes or ConsoleSystem.MegaDrive && CommodoreFolder(path) is { } f ? f : z;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return ConsoleSystem.Nes; }
    }

    /// <summary>A file the music player opens: a rip of a format other than NSF (single NSF files play on the NES core's NSF
    /// player), or an .m3u playlist of music files (Music.MusicPlaylist.IsMusicPlaylist; disc lists stay with their console).</summary>
    public static bool IsMusicPlayerFile(string path) =>
        Music.MusicFormats.IsPlayerName(path)
        || (Path.GetExtension(path).Equals(".m3u", StringComparison.OrdinalIgnoreCase) && Music.MusicPlaylist.IsMusicPlaylist(path));

    static ConsoleSystem? CommodoreFolder(string path)
    {
        string dir = Path.GetFileName(Path.GetDirectoryName(path) ?? "");
        if (dir.Contains("VIC-20", StringComparison.OrdinalIgnoreCase) || dir.Contains("VIC20", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Vic20;
        if (dir.Contains("Commodore - 64", StringComparison.OrdinalIgnoreCase) || dir.Contains("Commodore - Commodore 64", StringComparison.OrdinalIgnoreCase) || dir.Equals("C64", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Commodore64;
        if (dir.Contains("Atari - 8-bit", StringComparison.OrdinalIgnoreCase)) return ConsoleSystem.Atari8Bit;
        return null;
    }

    /// <summary>The message for a music playlist that a load path gets without its folder (the Android load path, which opens a playlist from
    /// its library folder: the playlist's files are that folder's). The shown text says what the user does.</summary>
    public static string PlaylistOpensFromFolder(string playlistName) =>
        $"{playlistName} names music files in its own folder. Open it from that library folder: its files are read from there.";

    /// <summary>A music playlist: a .m3u whose lines name music files (its lines name files in its folder).</summary>
    public static bool IsMusicPlaylist(byte[] data, string fileName) =>
        data.Length <= Music.MusicLimits.MaxPlaylistBytes && Path.GetExtension(fileName).Equals(".m3u", StringComparison.OrdinalIgnoreCase)
        && Music.MusicPlaylist.IsMusicText(Music.MusicPlaylist.Decode(data));

    /// <summary>Refuses a music playlist on a load path that has no folder for its files (a plain document load on Android): the playlist is
    /// opened from its library folder instead. Only that path calls it; the system of a playlist is <see cref="ConsoleSystem.Music"/>.</summary>
    public static void RefuseMusicPlaylist(byte[] data, string fileName)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (IsMusicPlaylist(data, fileName)) throw new InvalidDataException(PlaylistOpensFromFolder(Path.GetFileName(fileName)));
    }

    /// <summary>The system of an image already in memory (a zip is looked into); <paramref name="fileName"/> gives the extension.
    /// A music playlist is <see cref="ConsoleSystem.Music"/> (no libretro core plays it: CoreFactory.SystemOf gives null).</summary>
    public static ConsoleSystem Detect(byte[] data, string fileName)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (Music.MusicFormats.IsPlayerName(fileName)) return ConsoleSystem.Music;
        if (IsMusicPlaylist(data, fileName)) return ConsoleSystem.Music;
        if (IsArchive(data))
        {
            try { return DetectZip(new MemoryStream(data, false)); }
            catch (InvalidDataException) { return ConsoleSystem.Nes; }
        }
        if (IsAtariCas(fileName, data)) return ConsoleSystem.Atari8Bit;
        if (HeaderOverRomName(fileName, data, data.Length) is { } byHeader) return byHeader;
        if (SystemOfName(fileName) is { } s) return s == ConsoleSystem.Commodore64 ? RefineCommodore(fileName, data) : Refine(s, data, data.Length);
        return SystemOfContent(data, data.Length) ?? Platforms.Probe(data, fileName, data.Length) ?? ConsoleSystem.Nes;
    }

    /// <summary>A Mega Drive name on a Master System game (Phantasy Star's Japanese re-release: a Mega Drive cartridge that runs
    /// the console in its Master System mode) is a Master System game; any other name stands.</summary>
    static ConsoleSystem Refine(ConsoleSystem byName, ReadOnlySpan<byte> head, long fileSize) =>
        byName == ConsoleSystem.MegaDrive && IsMegaDriveContent(head, fileSize) && Is32XContent(head) ? ConsoleSystem.Sega32X
        : byName == ConsoleSystem.MegaDrive && !IsMegaDriveContent(head, fileSize) && SystemOfContent(head, fileSize) is { } c && IsSega8(c)
            ? c : byName;

    /// <summary>Zip: the system of the first entry with a known extension, else what the largest entry's content says (NES if
    /// nothing fits).</summary>
    public static ConsoleSystem DetectZip(Stream zip)
    {
        ArgumentNullException.ThrowIfNull(zip);
        if (SevenZipDisc(zip) is { } discIn7z) return discIn7z;
        zip = AsZipStream(zip);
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
                if (IsMsx(s) && Path.GetExtension(e.Name).Equals(".cas", StringComparison.OrdinalIgnoreCase))
                {
                    using var ts = e.Open();
                    var th = new byte[4];
                    int tg = 0;
                    for (int r; tg < th.Length && (r = ts.Read(th, tg, th.Length - tg)) > 0;) tg += r;
                    if (IsAtariCas(e.Name, th.AsSpan(0, tg))) return ConsoleSystem.Atari8Bit;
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

    /// <summary>A zip or a 7z archive (by its first bytes): what <see cref="ExtractRom"/> and <see cref="DetectZip"/> look into.</summary>
    public static bool IsArchive(ReadOnlySpan<byte> data) => IsZip(data) || SevenZipArchive.IsSevenZip(data);

    /// <summary>The bytes of a zip as they are, or a 7z's files as a zip of stored entries (<see cref="SevenZipArchive.ToZip"/>,
    /// at most <see cref="ZipLimits.MaxZipBytes"/> together), for the loaders that open zips.</summary>
    public static byte[] AsZip(byte[] data) =>
        data != null && SevenZipArchive.IsSevenZip(data) ? SevenZipArchive.ToZip(data, ZipLimits.MaxZipBytes) : data!;

    /// <summary>A seekable stream of a zip, or of a 7z turned into one (<see cref="AsZip"/>).</summary>
    static Stream AsZipStream(Stream s)
    {
        if (!Peek7z(s)) return s;
        return new MemoryStream(SevenZipArchive.ToZip(ZipLimits.ReadAll(s, 0, ZipLimits.MaxZipBytes, "The 7z archive"), ZipLimits.MaxZipBytes), false);
    }

    static bool Peek7z(Stream s)
    {
        if (!s.CanSeek) return false;
        long at = s.Position;
        Span<byte> sig = stackalloc byte[6];
        int n = s.ReadAtLeast(sig, 6, throwOnEndOfStream: false);
        s.Position = at;
        return n == 6 && SevenZipArchive.IsSevenZip(sig);
    }

    /// <summary>The Sega CD (the disc path's stand-in, as for a zip holding a .cue) when the stream is a 7z with a disc image
    /// inside; null otherwise (a 7z of a disc is not unpacked into memory).</summary>
    static ConsoleSystem? SevenZipDisc(Stream s)
    {
        if (!Peek7z(s)) return null;
        long at = s.Position;
        try
        {
            using var arc = SevenZipArchive.Open(s, leaveOpen: true);
            return CdImage.SevenZipDiscEntry(arc) != null ? ConsoleSystem.SegaCd : null;
        }
        finally { s.Position = at; }
    }

    /// <summary>
    /// The ROM inside a zip: the first entry with one of <paramref name="extensions"/>, an earlier extension of the list before a
    /// later one (Sonic &amp; Knuckles' zip holds the game's .md and its lock-on part's .bin), else the largest non-patch entry; read with
    /// the <see cref="ZipLimits.MaxRomBytes"/> cap, and the first IPS/UPS/BPS patch entry if there is one. The returned name is the
    /// entry's name in the zip's folder (used for patches next to it and for display).
    /// </summary>
    public static (byte[] Data, string Name, byte[]? Patch, string? PatchName) ExtractRom(byte[] zip, string zipName, IReadOnlyList<string> extensions)
    {
        ArgumentNullException.ThrowIfNull(extensions);
        using var za = new ZipArchive(new MemoryStream(AsZip(zip), false), ZipArchiveMode.Read); // a 7z is read as the same files in a zip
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
