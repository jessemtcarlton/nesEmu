namespace NesCore;

public enum MirrorMode { Horizontal, Vertical, SingleScreenA, SingleScreenB, FourScreen }

/// <summary>iNES / NES 2.0 cartridge image.</summary>
public sealed partial class Cartridge
{
    [NonState] public byte[] Prg = Array.Empty<byte>();
    public byte[] Chr = Array.Empty<byte>();
    public bool ChrIsRam;
    public int MapperNumber;
    public int SubMapper;
    public MirrorMode Mirroring;
    public bool HasBattery;
    public int PrgRamSize = 0x2000;
    /// <summary>The battery-backed part of the PRG RAM the NES 2.0 header gives (byte 10, high nibble), in bytes; 0 when none or not NES 2.0.</summary>
    [NonState] public int PrgNvramSize;
    /// <summary>
    /// False when the board has no PRG-RAM at $6000-$7FFF: reads there return open bus and writes are ignored
    /// (BankedMapper / NROM). Cleared for NES 2.0 headers that declare no PRG-RAM and for the iNES 1.0 dumps in
    /// <see cref="NoPrgRamCrc"/>; iNES 1.0 cannot express it, so everything else keeps 8 KB (test ROMs on NROM/CNROM
    /// boards report through $6000). A game database may override it before the mapper runs.
    /// </summary>
    [NonState] public bool HasPrgRam = true;
    public bool IsNes20;
    /// <summary>NES 2.0 header byte 15: default expansion/input device (0 = unspecified, also for iNES 1.0).</summary>
    public byte DefaultInputDevice;
    public string Path = "";
    /// <summary>CRC32 of everything after the 16-byte header (PRG+CHR); identifies the ROM in save states.</summary>
    [NonState] public uint Crc;
    /// <summary>Timing standard (detected from the header, the file name tag, or a small known-PAL table).</summary>
    public Region Region = Region.Ntsc;
    /// <summary>Famicom Disk System: the disk sides in compact (.fds) form; null for normal cartridges. Prg holds the BIOS.</summary>
    [NonState] public byte[][]? FdsSides;
    public bool IsFds => FdsSides != null;
    /// <summary>NSF / NSFe music file loaded as a pseudo-cartridge (mapper <see cref="Nsf.NsfMapper"/>); null for games.</summary>
    [NonState] public global::NesCore.Nsf.NsfFile? Nsf;
    public bool IsNsf => Nsf != null;
    public Mapper Mapper { get; internal set; } = null!;
    /// <summary>Game-database row matching the PRG+CHR CRC32 (null = not in the database or database disabled).</summary>
    [NonState] public GameDbEntry? DbMatch;
    /// <summary>True when <see cref="DbMatch"/> overrode header fields (iNES 1.0 header); false for NES 2.0 headers, which are trusted.</summary>
    [NonState] public bool DbApplied;
    /// <summary>CRC32 of PRG ROM + CHR ROM only (the game-database key).</summary>
    [NonState] public uint PrgChrCrc;

    /// <summary>Overrides region auto-detection (env NES_REGION=pal|ntsc|dendy in the test runner, the frontends' Region setting).</summary>
    public static Region? ForceRegion;

    /// <summary>Name of the patch applied while loading (null = none).</summary>
    [NonState] public string? PatchedWith;
    /// <summary>Set when an automatically found patch could not be applied (the ROM was loaded unpatched).</summary>
    [NonState] public string? PatchWarning;
    /// <summary>The ROM image as loaded (unzipped, patched, header included) - what RetroAchievements hashes. Set by Load.</summary>
    [NonState] public byte[]? Image;

    public static Cartridge Load(Nes nes, string path)
        => Load(nes, File.ReadAllBytes(path), path);

    /// <summary>Loads from an in-memory image; <paramref name="fileName"/> (may be a bare name or a path) is used for the region tag and Path.
    /// An explicit <paramref name="patch"/> (IPS/UPS/BPS) is applied to the raw file bytes (throws if it does not fit); without one, a
    /// patch entry inside a zip or a same-named .ips/.ups/.bps next to the ROM (rooted paths only) is applied automatically.</summary>
    public static Cartridge Load(Nes nes, byte[] data, string fileName, byte[]? patch = null, string? patchName = null)
    {
        string origName = fileName;
        bool auto = patch == null;
        if (Systems.RomFiles.IsArchive(data)) // a zip, or a 7z read as one
        {
            byte[]? zp; string? zpn;
            (data, fileName, zp, zpn) = ExtractZip(Systems.RomFiles.AsZip(data), fileName);
            if (patch == null) (patch, patchName) = (zp, zpn);
        }
        if (patch == null && RomPatcher.FindSibling(fileName, origName) is { } sib)
        {
            try { (patch, patchName) = (File.ReadAllBytes(sib), System.IO.Path.GetFileName(sib)); } catch { }
        }
        string? patched = null, warn = null;
        if (patch != null)
        {
            try { data = RomPatcher.Apply(data, patch); patched = patchName ?? "patch"; }
            catch (InvalidDataException ex) when (auto) { warn = (patchName ?? "patch") + ": " + ex.Message; }
        }
        var c = global::NesCore.Nsf.NsfFile.IsNsf(data) ? FromNsf(nes, data) : FdsDisk.LooksLikeDisk(data, fileName) ? FromFds(nes, data, FdsBios.Find(fileName), fileName) : FromBytes(nes, data);
        c.PatchedWith = patched; c.PatchWarning = warn;
        c.Image = data;
        c.Path = fileName;
        if (ForceRegion != null) c.Region = ForceRegion.Value; // a forced region (including NTSC) beats the file-name tag
        else if (c.Region == Region.Ntsc && NameSaysPal(System.IO.Path.GetFileNameWithoutExtension(fileName))) c.Region = Region.Pal;
        return c;
    }

    /// <summary>Picks the first *.nes entry of a zip (else the largest entry) and returns its bytes and name.</summary>
    static (byte[], string, byte[]?, string?) ExtractZip(byte[] zip, string zipName)
    {
        using var za = new System.IO.Compression.ZipArchive(new MemoryStream(zip), System.IO.Compression.ZipArchiveMode.Read);
        System.IO.Compression.ZipArchiveEntry? best = null, patch = null;
        foreach (var e in za.Entries)
        {
            if (e.Length > 0 && RomPatcher.IsPatchName(e.Name)) patch ??= e;
            else if (e.Length > 0 && best == null && (e.Name.EndsWith(".nes", StringComparison.OrdinalIgnoreCase)
                || e.Name.EndsWith(".fds", StringComparison.OrdinalIgnoreCase)
                || e.Name.EndsWith(".nsf", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".nsfe", StringComparison.OrdinalIgnoreCase)
                || e.Name.EndsWith(".unf", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".unif", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".qd", StringComparison.OrdinalIgnoreCase))) best = e;
        }
        if (best == null)
            foreach (var e in za.Entries)
                if (e.Length > 0 && !RomPatcher.IsPatchName(e.Name) && (best == null || e.Length > best.Length)) best = e;
        if (best == null) throw new InvalidDataException("Zip archive contains no files");
        static byte[] Read(System.IO.Compression.ZipArchiveEntry e) => ZipLimits.ReadAll(e, ZipLimits.MaxRomBytes);
        string dir = System.IO.Path.GetDirectoryName(zipName) ?? "";
        return (Read(best), System.IO.Path.Combine(dir, best.Name), patch == null ? null : Read(patch), patch?.Name);
    }

    /// <summary>Builds a Famicom Disk System "cartridge" from an .fds/.qd image and a BIOS (null = throws <see cref="FdsBiosMissingException"/>).</summary>
    public static Cartridge FromFds(Nes nes, byte[] data, byte[]? bios, string? path = null)
    {
        if (bios == null)
            throw new FdsBiosMissingException("FDS BIOS is set to \"Original only\" and the Famicom Disk System BIOS (disksys.rom, 8 KB) was not found.");
        var sides = FdsDisk.ParseSides(data);
        var c = new Cartridge
        {
            Prg = bios, Chr = new byte[0x2000], ChrIsRam = true, MapperNumber = 20, PrgRamSize = 0x8000,
            Mirroring = MirrorMode.Vertical, FdsSides = sides, Path = path ?? "", Region = Region.Ntsc,
        };
        c.Crc = Crc32(FdsDisk.Join(sides, false));
        c.Mapper = Mapper.Create(nes, c);
        return c;
    }

    /// <summary>Builds the NSF pseudo-cartridge from an .nsf / .nsfe image (PAL timing for PAL-only tunes or a PAL "regn" preference).</summary>
    public static Cartridge FromNsf(Nes nes, byte[] data, string? path = null)
    {
        var nsf = global::NesCore.Nsf.NsfFile.Parse(data);
        var c = new Cartridge
        {
            Prg = nsf.BuildImage().Image, Chr = new byte[0x2000], ChrIsRam = true, MapperNumber = 0, PrgRamSize = 0x2000,
            Mirroring = MirrorMode.Vertical, Path = path ?? "", Region = nsf.PrefersPal ? Region.Pal : Region.Ntsc, Nsf = nsf,
        };
        c.Crc = Crc32(data);
        c.Mapper = Mapper.Create(nes, c);
        return c;
    }

    public static uint Crc32Of(ReadOnlySpan<byte> data) => Crc32(data);

    public static Cartridge FromBytes(Nes nes, byte[] data)
    {
        if (FdsDisk.HasHeader(data)) return FromFds(nes, data, FdsBios.Find(null));
        if (Unif.HasHeader(data)) return Unif.Parse(nes, data);
        if (data.Length < 16 || data[0] != 'N' || data[1] != 'E' || data[2] != 'S' || data[3] != 0x1A)
            throw new InvalidDataException("Not an iNES file");

        var c = new Cartridge();
        byte f6 = data[6], f7 = data[7];
        c.IsNes20 = (f7 & 0x0C) == 0x08 && Nes20SizesPlausible(data);

        int prgSize, chrSize;
        if (c.IsNes20)
        {
            int prgMsb = data[9] & 0x0F, chrMsb = data[9] >> 4;
            // exponent sizes can claim up to 2^63 bytes; Nes20SizesPlausible already checked they fit in the file
            prgSize = (int)(prgMsb == 0x0F ? ExpSize(data[4]) : ((prgMsb << 8) | data[4]) * 0x4000);
            chrSize = (int)(chrMsb == 0x0F ? ExpSize(data[5]) : ((chrMsb << 8) | data[5]) * 0x2000);
            c.MapperNumber = (f6 >> 4) | (f7 & 0xF0) | ((data[8] & 0x0F) << 8);
            c.SubMapper = data[8] >> 4;
            int prgRamShift = data[10] & 0x0F, prgNvShift = data[10] >> 4;
            int ram = (prgRamShift > 0 ? 64 << prgRamShift : 0) + (prgNvShift > 0 ? 64 << prgNvShift : 0);
            c.PrgRamSize = Math.Max(ram, 0x2000);
            c.PrgNvramSize = prgNvShift > 0 ? 64 << prgNvShift : 0;
            c.HasPrgRam = ram > 0;
        }
        else
        {
            prgSize = data[4] * 0x4000;
            if (data[4] == 0 && data.Length > 16 + 0x4000) prgSize = 256 * 0x4000; // multicarts: 0 means 256 x 16KB (4MB); clamped to the file below
            chrSize = data[5] * 0x2000;
            // Old dumps sometimes have garbage ("DiskDude!") in bytes 7-15
            bool dirty = data[12] != 0 || data[13] != 0 || data[14] != 0 || data[15] != 0;
            c.MapperNumber = (f6 >> 4) | (dirty ? 0 : (f7 & 0xF0));
        }

        if (c.IsNes20) c.DefaultInputDevice = (byte)(data[15] & 0x3F);
        c.HasBattery = (f6 & 0x02) != 0;
        c.Mirroring = (f6 & 0x08) != 0 ? MirrorMode.FourScreen : (f6 & 0x01) != 0 ? MirrorMode.Vertical : MirrorMode.Horizontal;

        int offset = 16 + ((f6 & 0x04) != 0 ? 512 : 0);
        if (offset > data.Length) throw new InvalidDataException("The ROM file is truncated (it ends inside the trainer)");
        prgSize = Math.Min(prgSize, Math.Max(0, data.Length - offset));
        c.Prg = new byte[prgSize];
        Array.Copy(data, offset, c.Prg, 0, prgSize);
        offset += prgSize;

        if (chrSize == 0)
        {
            c.ChrIsRam = true;
            int chrRam = 0x2000;
            if (c.IsNes20)
            {
                int shift = data[11] & 0x0F;
                if (shift > 0) chrRam = 64 << shift;
            }
            c.Chr = new byte[chrRam];
        }
        else
        {
            c.Chr = new byte[chrSize];
            Array.Copy(data, offset, c.Chr, 0, Math.Min(chrSize, Math.Max(0, data.Length - offset)));
        }

        c.ParseConsole(data, offset + chrSize);

        // Region: NES 2.0 byte 12 (1 = PAL), iNES byte 9 bit 0, or a few PAL-only homebrew ROMs whose header says nothing.
        // (The "PRG+CHR" CRC32 below identifies ROMs that are cycle-timed for 106.56-cycle PAL scanlines.)
        if (c.IsNes20) { if ((data[12] & 3) == 1) c.Region = Region.Pal; c.TimingDendy = (data[12] & 3) == 3; }
        else if ((data[9] & 1) != 0 && data[12] == 0 && data[13] == 0 && data[14] == 0 && data[15] == 0) c.Region = Region.Pal;
        c.Crc = Crc32(data.AsSpan(16));
        if (KnownPalCrc.Contains(c.Crc)) c.Region = Region.Pal;
        if (!c.IsNes20 && NoPrgRamCrc.Contains(c.Crc)) c.HasPrgRam = false;
        if (MapperFixCrc.TryGetValue(c.Crc, out var fix)) (c.MapperNumber, c.SubMapper) = fix;
        if (MirroringFixCrc.TryGetValue(c.Crc, out var mir)) c.Mirroring = mir;
        if (!c.IsNes20 && c.MapperNumber == 4 && ChipFixCrc.TryGetValue(c.Crc, out int chipSub)) c.SubMapper = chipSub;
        c.ApplyGameDb(nes);

        c.Mapper = Mapper.Create(nes, c);
        return c;
    }

    /// <summary>
    /// Looks up the PRG+CHR CRC32 in <see cref="GameDb"/>. A valid NES 2.0 header is trusted (the match is only recorded); for iNES 1.0
    /// headers the database supplies mapper, submapper, mirroring, battery, PRG-RAM presence/size (when known), CHR-RAM size and region.
    /// A mapper we do not implement, or a PRG size that does not match the file, leaves the header alone.
    /// </summary>
    void ApplyGameDb(Nes nes)
    {
        if (!GameDb.Enabled) return;
        var crc = new Crc32State();
        crc.Append(Prg);
        if (!ChrIsRam) crc.Append(Chr);
        PrgChrCrc = crc.Value;
        var e = GameDb.Find(PrgChrCrc);
        if (e == null || e.PrgKb * 1024 != Prg.Length) return;
        DbMatch = e;
        if (IsNes20) return;
        int mapper = MapperNumber, sub = SubMapper;
        MapperNumber = e.Mapper; SubMapper = e.SubMapper;
        if (e.Mapper != 0 && !MapperSupported(nes, this)) { MapperNumber = mapper; SubMapper = sub; return; }
        DbApplied = true;
        // Boards whose mapper sets mirroring by register keep the header value as the power-on state (only four-screen is taken):
        // Mesen powers MMC3 up vertical whatever the DB says, and Shadowgate (TKROM, header V, DB H) depends on it.
        if (!RegisterMirroring.Contains(e.Mapper) || e.Mirroring == '4')
            Mirroring = e.Mirroring switch { 'h' => MirrorMode.Horizontal, 'v' => MirrorMode.Vertical, '4' => MirrorMode.FourScreen, _ => Mirroring };
        // 'c': the board has no four-screen RAM and the mapper sets mirroring; old dumps of mapper 78.1 / 154 carts (Uchuusen - Cosmo
        // Carrier, Devil Man) set the four-screen header bit to tell them apart, which would give the PPU four nametables.
        if (e.Mirroring == 'c' && Mirroring == MirrorMode.FourScreen) Mirroring = MirrorMode.Horizontal;
        HasBattery |= e.Battery;
        if (e.PrgRamKnown)
        {
            HasPrgRam = e.HasPrgRam;
            int ram = (e.PrgRamKb + e.PrgNvRamKb) * 1024;
            if (ram > PrgRamSize) PrgRamSize = ram;
        }
        if (ChrIsRam && e.ChrRamKb > 0 && e.ChrRamKb * 1024 != Chr.Length) Chr = new byte[e.ChrRamKb * 1024];
        if (e.Region is { } r && r != Region && ForceRegion == null) Region = r;
    }

    /// <summary>Mappers with software-controlled H/V or single-screen mirroring.</summary>
    static readonly HashSet<int> RegisterMirroring = new()
    {
        1, 4, 5, 7, 9, 10, 16, 18, 19, 21, 22, 23, 24, 25, 26, 32, 33, 48, 64, 65, 67, 68, 69, 85, 90, 91, 118, 119, 158, 159, 209, 211,
    };

    static bool MapperSupported(Nes nes, Cartridge c)
    {
        try { return MapperRegistry.Create(nes, c) != null; }
        catch { return false; }
    }

    /// <summary>
    /// PRG+CHR CRC32 of iNES 1.0 dumps whose board has no PRG-RAM and whose code reads stray pointers into $6000-$7FFF,
    /// so it must see open bus there (real carts): Castlevania, Ghosts'n Goblins, Rambo (UNROM),
    /// Ninja Gaiden (SLROM), Ninja Gaiden II, Whomp'Em, Super Spy Hunter (TLROM), Super Donkey Kong 2 (pirate MMC3).
    /// </summary>
    static readonly HashSet<uint> NoPrgRamCrc = new()
    {
        0xB668C7FC, 0xB4E4879E, 0xA342A5FD, 0x7C4A72D8, 0xB780521C, 0x6FD5A271, 0xAB41445E, 0x6FB28AF7,
    };

    /// <summary>Rejects garbage headers (translation hacks, "DiskDude!") whose byte 7 happens to look like NES 2.0: PRG+CHR sizes must fit in the file.</summary>
    static bool Nes20SizesPlausible(byte[] data)
    {
        int prgMsb = data[9] & 0x0F, chrMsb = data[9] >> 4;
        long prg = prgMsb == 0x0F ? ExpSize(data[4]) : ((long)((prgMsb << 8) | data[4])) * 0x4000;
        long chr = chrMsb == 0x0F ? ExpSize(data[5]) : ((long)((chrMsb << 8) | data[5])) * 0x2000;
        return prg >= 0 && chr >= 0 && 16 + prg + chr <= data.Length + 0x4000;
    }

    /// <summary>
    /// CRC32 (file after the header) -&gt; real mapper and submapper for iNES 1.0 dumps whose header names the wrong board and that the
    /// game database (MAME's software list) does not cover: re-releases (Virtual Console), Vs. System sets, translations, multicarts.
    /// </summary>
    static readonly Dictionary<uint, (int Mapper, int Sub)> MapperFixCrc = new()
    {
        [0x5CAA3E61u] = (144, 0), // Death Race (header says 11; the board is mapper 144)
        [0x6C4A9735u] = (7, 0),   // WWF WrestleMania (E) (header says 1; it is AxROM like the US release)
        // StarTropics on the Virtual Console and a music-fix patch of the US cart: header says plain MMC3 (4); the game is MMC6 (HKROM),
        // whose 1 KB RAM protection it relies on
        [0xE7B34C02u] = (4, 1),   // Startropics (U) (VC)
        [0xF6A64735u] = (4, 1),   // Startropics (E) (VC)
        [0xFCEDB11Au] = (4, 1),   // Startropics (U) musicfix
        [0x33751782u] = (4, 1),   // Startropics II - Zoda's Revenge (JE) (VC)
        [0x7F7AB2E2u] = (25, 1),  // Gradius II (J) (VC): header says 9 (MMC2); the cart is VRC4b (A1/A0), mapper 25.1
        [0x6C039D11u] = (68, 1),  // Nantettatte!! Baseball + Ko-Game Set '91 Kaimakuban (J): header says 0; Sunsoft-4 with the
        [0xA5275B36u] = (68, 1),  //   Ko-Game sub-cartridge ROM appended (mapper 68.1), also OB All Star Hen
        [0xFFBEF374u] = (2, 0),   // Vs. Castlevania: header says 99 (Vs. CHR switch); the board is UNROM-style PRG banking with CHR-RAM
        [0x52C501D0u] = (206, 0), // Vs. TKO Boxing: header says 151 (Vs. VRC1); the board is a Namco 108 (mapper 206)
        [0x866F145Cu] = (206, 0), //   Vs. TKO Boxing [a1]
        [0x12012CD9u] = (206, 0), // Vs. Super Xevious: header says 2; the board is a Namco 108 (mapper 206)
        [0x0ACFC590u] = (235, 0), // 260-in-1 (4 MB multicart): header says 7; the board is mapper 235
        [0x97267E45u] = (210, 2), // Wagyan Land 2 (J) English translations: header says 19 (N163); the cart is Namco 340 (210.2)
        [0x7431D203u] = (210, 2),
        [0x1696354Cu] = (210, 2), // Dream Master (J) English translation: header says 19; the cart is Namco 340 (210.2)
        [0x71C8243Bu] = (210, 1), // Heisei Tensai Bakabon (J) English translation: header says 19; the cart is Namco 175 (210.1)
        [0x22BD0F66u] = (140, 0), // Bio Senshi Dan (J) English translation 1.5 [hM66]: header says 66, but the patched game only runs on
        [0x561EF54Au] = (140, 0), //   the original Jaleco JF-11 board (mapper 140); also the [o1] overdump
        [0xA24C6E22u] = (23, 2),  // Parodius da! (J) English translation: header 23 without submapper; the cart is VRC4e (A2/A3), 23.2
        [0x2E27E0AFu] = (227, 0), // Bio Hazard (No-Bug) (Unl): header says 4; runs only as mapper 227 (blank screen as MMC3)
        [0x07B7EDA9u] = (227, 0), // Xiao Ao Jiang Wu (Ch) (Wxn): header says 4; runs only as mapper 227 (blank screen as MMC3)
        [0x3CBCFC54u] = (5, 0),   // Demo Boy 2 (Unl): header says 0; the demo drives MMC5 registers (garbage as NROM)
        [0x6175B9A0u] = (235, 0), // 150-in-1 [p1]: header says 43; the menu runs as mapper 235
        [0x9BBF3E5Du] = (15, 0),  // 168-in-1 [p1]: header says 169 (not implemented); the menu runs as mapper 15
        [0x6C71FEAEu] = (45, 0),  // Kunio 8-in-1 [p1]: header says 44; the games run as mapper 45
        [0x1A71FD06u] = (1, 0),   // Kujaku Ou (J) English translation 1.1: header says 129 (not implemented); the cart is MMC1
        [0x58152B42u] = (79, 0),  // Pipe 5 (Sachen): header says 142; runs as NINA-03/06 (mapper 79)
        [0x0751D47Du] = (4, 0),   // Panda Adventure (AbabSoft): header says 44; runs as plain MMC3
        [0x8F6CC85Au] = (4, 0),   // 4-in-1 (KT-220B) [p1]: header says 176; runs as plain MMC3
        [0x8442B86Cu] = (87, 0),  // Urusei Yatsura - Lum no Wedding Bell (J) [a1]: header says 101 (not implemented); runs as mapper 87
        // Waixing dumps whose header names the scrambled boards (245 / 249, not implemented) but whose data is already plain MMC3
        [0x0E3B1D39u] = (4, 0),   // Duo Bao Xiao Ying Hao - Guang Ming yu An Hei Chuan Shuo (Ch) [a1]
        [0x352B93D6u] = (4, 0),   // Shui Hu Zhuan (Ch) [a1]
        [0x663F3912u] = (4, 0),   // Di Guo Shi Dai (Age of Empires) (ES-1070) (Ch)
        [0x2C3AD058u] = (4, 0),   // Shen Mi Jin San Jiao (Hyrule Fantasy) (ES-1018) (Ch)
    };

    /// <summary>CRC32 (file after the header) -&gt; fixed mirroring for iNES 1.0 dumps whose header has the wrong H/V bit.</summary>
    static readonly Dictionary<uint, MirrorMode> MirroringFixCrc = new()
    {
        [0xB382AEA4u] = MirrorMode.Vertical, // Bomberman II (J) [hM02] (UNROM hack): header says horizontal; the playfield needs vertical
        [0x637134E8u] = MirrorMode.Vertical, // Fighting Hero (Unl) (mapper 193): header says horizontal; backgrounds need vertical
    };

    /// <summary>
    /// CRC32 (file after the header) -&gt; NES 2.0 mapper 4 submapper, for test ROMs written for one MMC3 chip whose iNES 1.0 header
    /// cannot say which (the same ROM fails on the other chips, as on hardware). puNES identifies blargg's MMC3 tests the same way, by
    /// hash in its database; the game database (MAME's list) does not list them. Also one pirate game that needs the old IRQ counter.
    /// </summary>
    static readonly Dictionary<uint, int> ChipFixCrc = new()
    {
        [0x633AFE6Fu] = 4, // blargg mmc3_test_2/rom_singles/6-MMC3_alt.nes: MMC3A (old IRQ behaviour)
        [0xF312D1DEu] = 4, // blargg mmc3_irq_tests/5.MMC3_rev_A.nes: MMC3A
        [0xA512BDF6u] = 1, // blargg mmc3_test/6-MMC6.nes: MMC6 (StarTropics board)
        [0x97B6CB19u] = 4, // Aladdin (SuperGame) (Mapper 4) (pirate MMC3 clone): needs the old IRQ counter (grey screen with the new one)
    };

    static readonly HashSet<uint> KnownPalCrc = new()
    {
        0xD84AD16CU, // high-hopes.nes (PAL demo)
        0x573DFDFAU, // Retrocoders - Years Behind (PAL music demo; testroms/other)
    };

    static bool NameSaysPal(string n)
    {
        n = n.ToLowerInvariant();
        // GoodNES country codes of 50 Hz markets: (E) Europe, (G) Germany, (F) France, (S) Spain, (I) Italy, (Sw) Sweden, (A) Australia
        return n.Contains("(e)") || n.Contains("(g)") || n.Contains("(f)") || n.Contains("(s)") || n.Contains("(i)") || n.Contains("(sw)")
            || n.Contains("(a)") || n.Contains("(europe)") || n.Contains("(pal)") || n.EndsWith("_pal", StringComparison.Ordinal) || n.Contains("[pal]");
    }

    static uint Crc32(ReadOnlySpan<byte> data)
    {
        var s = new Crc32State();
        s.Append(data);
        return s.Value;
    }

    static readonly uint[] CrcTable = MakeCrcTable();
    static uint[] MakeCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int i = 0; i < 8; i++) c = (c & 1) != 0 ? (c >> 1) ^ 0xEDB88320u : c >> 1;
            t[n] = c;
        }
        return t;
    }

    struct Crc32State
    {
        uint _crc;
        public Crc32State() { _crc = 0xFFFFFFFF; }
        public void Append(ReadOnlySpan<byte> data)
        {
            uint crc = _crc;
            foreach (byte b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            _crc = crc;
        }
        public readonly uint Value => ~_crc;
    }

    /// <summary>NES 2.0 exponent-multiplier size: 2^E x (2M+1) bytes, E up to 63, so computed in long (-1 = does not fit).</summary>
    static long ExpSize(byte b) => b >> 2 >= 40 ? -1 : (1L << (b >> 2)) * ((b & 3) * 2 + 1);
}
