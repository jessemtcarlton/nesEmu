using NesCore.Systems;

namespace NesCore.Firmware;

/// <summary>How a platform's firmware files may combine.</summary>
public enum FirmwareCoupling
{
    /// <summary>Each role is chosen on its own: an original for one role runs with the built-in (or no) firmware for another.</summary>
    PerRole,
    /// <summary>The required roles come as one set from one source: all originals, or all built-in (the core needs a consistent set).</summary>
    Set,
}

/// <summary>One part of a platform's firmware (the 32X's master SH-2 boot ROM, the C64's KERNAL, the Sega CD's BIOS).</summary>
/// <param name="Id">Stable id ("master", "kernal", "bios").</param>
/// <param name="Name">For the user ("Master SH-2 boot ROM").</param>
/// <param name="Required">The platform's original firmware is incomplete without it (an optional role: a disk ROM, a font).</param>
/// <param name="Separate">Chosen apart from the platform's set even when the set is <see cref="FirmwareCoupling.Set"/> (the C64's 1541 drive ROM).</param>
public sealed record FirmwareRole(string Id, string Name, bool Required = true, bool Separate = false);

/// <summary>A platform's firmware: its roles and how they combine. <see cref="Systems"/>: the systems whose games run on it.
/// <paramref name="BuiltInOnly"/>: the platform always runs on BeamRacer's own firmware, so named for the library's section (the
/// originals are recognised but not used yet).</summary>
public sealed record FirmwarePlatform(string Key, string Name, ConsoleSystem[] Systems, FirmwareRole[] Roles, FirmwareCoupling Coupling,
    string? PluginId = null, string? BuiltInOnly = null);

/// <summary>A known firmware image: identified by size, CRC32 and SHA-1 (identifiers only: no firmware is part of BeamRacer).</summary>
/// <param name="Variant">Region, model or version ("U", "E", "J", "DMG", "SGB2", "3.0"): Auto picks among them by the game.</param>
public sealed record FirmwareKnown(string Platform, string Role, string Variant, string FileName, int Size, uint Crc, string Sha1);

/// <summary>
/// The firmware BeamRacer can use, and the images it recognises in the library folders (<see cref="FirmwareIndex"/>). Each platform
/// declares its roles (one file, or several that together form the machine's firmware), whether they combine per role or only as a
/// set, and the known images of each role with their variants. The plugin platforms (the Atari 5200, 7800 and Lynx) name
/// their plugin id instead of systems.
/// <para>Hashes: libretro-database <c>dat/System.dat</c> (clrmamepro "System" v1.20.0,
/// https://github.com/libretro/libretro-database), the public list of BIOS files by size, CRC32, MD5 and SHA-1. The Commodore
/// ROMs are not in it: they are recognised by their structure where the core reads them (CommodoreCore.CbmRomFiles), not here.</para>
/// </summary>
public static class FirmwareCatalog
{
    static readonly List<FirmwarePlatform> _platforms =
    [
        new("fds", "Famicom Disk System", [ConsoleSystem.Nes], [new("bios", "Disk System BIOS (disksys.rom)")], FirmwareCoupling.PerRole),
        new("gb", "Game Boy boot ROM", [ConsoleSystem.GameBoy, ConsoleSystem.GameBoyColor],
            [new("dmg", "Game Boy boot ROM", Required: false), new("cgb", "Game Boy Color boot ROM", Required: false)], FirmwareCoupling.PerRole),
        new("gba", "Game Boy Advance", [ConsoleSystem.GameBoyAdvance], [new("bios", "Game Boy Advance BIOS (gba_bios.bin)")], FirmwareCoupling.PerRole),
        new("snes-addon", "Super NES add-ons", [ConsoleSystem.SuperNes],
            [new("sufami", "Sufami Turbo BIOS (STBIOS.bin)", Required: false), new("bsx", "Satellaview BS-X BIOS (BS-X.bin)", Required: false)], FirmwareCoupling.PerRole),
        new("pm", "Pokémon Mini", [ConsoleSystem.PokemonMini], [new("bios", "Pokémon Mini BIOS (bios.min)")], FirmwareCoupling.PerRole),
        new("32x", "32X", [ConsoleSystem.Sega32X],
            [new("m68k", "68000 boot ROM (32X_G_BIOS.BIN)"), new("master", "Master SH-2 boot ROM (32X_M_BIOS.BIN)"), new("slave", "Slave SH-2 boot ROM (32X_S_BIOS.BIN)")],
            FirmwareCoupling.Set),
        new("segacd", "Sega CD / Mega-CD", [ConsoleSystem.SegaCd], [new("bios", "Sega CD BIOS (one per region)")], FirmwareCoupling.PerRole),
        new("pce-cd", "PC Engine CD", [ConsoleSystem.PcEngineCd],
            [new("syscard", "System Card"), new("gexpress", "Game Express card", Required: false)], FirmwareCoupling.PerRole,
            BuiltInOnly: "BeamRacer's own System Card (3.0, with the Super CD-ROM\u00B2 RAM and the Arcade Card)"),
        new("atari.5200", "Atari 5200", [], [new("bios", "Atari 5200 BIOS (5200.rom)")], FirmwareCoupling.PerRole, "atari.5200"),
        new("atari.7800", "Atari 7800", [], [new("bios", "Atari 7800 BIOS")], FirmwareCoupling.PerRole, "atari.7800"),
        new("atari.lynx", "Atari Lynx", [], [new("bios", "Lynx boot ROM (lynxboot.img)")], FirmwareCoupling.PerRole, "atari.lynx"),
        new("atari.jaguar", "Atari Jaguar", [], [new("bios", "Jaguar boot ROM (jagboot.rom)")], FirmwareCoupling.PerRole, "atari.jaguar"),
        new("c64", "Commodore 64", [ConsoleSystem.Commodore64],
            [new("kernal", "KERNAL"), new("basic", "BASIC"), new("chargen", "Character ROM"), new("1541", "1541 drive ROM", Required: false, Separate: true)],
            FirmwareCoupling.Set),
        new("vic20", "VIC-20", [ConsoleSystem.Vic20],
            [new("kernal", "KERNAL"), new("basic", "BASIC"), new("chargen", "Character ROM"), new("1541", "1541 drive ROM", Required: false, Separate: true)],
            FirmwareCoupling.Set),
        new("atari8", "Atari 400/800/XL/XE", [ConsoleSystem.Atari8Bit],
            [new("os", "Operating system (400/800 OS-A or OS-B, or XL/XE OS)"), new("basic", "Atari BASIC", Required: false), new("xegame", "XEGS game", Required: false)],
            FirmwareCoupling.PerRole),
        new("msx", "MSX", [ConsoleSystem.Msx, ConsoleSystem.Msx2],
            [new("main", "Main BIOS"), new("sub", "MSX2 / MSX2+ SUB-ROM", Required: false), new("disk", "Disk ROM", Required: false),
             new("kanji", "Kanji font", Required: false), new("fmpac", "FM-PAC / MSX-MUSIC", Required: false), new("dos2", "MSX-DOS 2", Required: false)],
            FirmwareCoupling.Set),
        new("fmtowns", "FM Towns", [ConsoleSystem.FmTowns],
            [new("sys", "System ROM (FMT_SYS)"), new("dos", "DOS ROM (FMT_DOS)"), new("dic", "Dictionary ROM (FMT_DIC)"), new("font", "Font ROM (FMT_FNT)"),
             new("font20", "20-dot font ROM (FMT_F20)", Required: false)], FirmwareCoupling.Set),
        new("ps1", "PlayStation", [ConsoleSystem.PlayStation], [new("bios", "PlayStation BIOS (one per region)")], FirmwareCoupling.PerRole),
        new("saturn", "Saturn", [ConsoleSystem.Saturn], [new("bios", "Saturn BIOS")], FirmwareCoupling.PerRole),
    ];

    // libretro-database dat/System.dat v1.20.0 (see the class comment): name, size, CRC32, SHA-1, copied as listed there
    static readonly List<FirmwareKnown> _known =
    [
        new("fds", "bios", "", "disksys.rom", 8192, 0x5E607DCF, "57fe1bdee955bb48d357e463ccbf129496930b62"),
        new("gb", "dmg", "DMG", "dmg_boot.bin", 256, 0x59C8598E, "4ed31ec6b0b175bb109c0eb5fd3d193da823339f"),
        new("gb", "dmg", "DMG0", "dmg0_rom.bin", 256, 0xC2F5CC97, "8bd501e31921e9601788316dbd3ce9833a97bcbc"),
        new("gb", "dmg", "SGB", "sgb_boot.bin", 256, 0xEC8A83B9, "aa2f50a77dfb4823da96ba99309085a3c6278515"),
        new("gb", "dmg", "SGB2", "sgb2_boot.bin", 256, 0x53D0DD63, "93407ea10d2f30ab96a314d8eca44fe160aea734"),
        new("gb", "cgb", "CGB", "cgb_boot.bin", 2304, 0x41884E46, "1293d68bf9643bc4f36954c1e80e38f39864528d"),
        new("gb", "cgb", "CGB0", "cgb0_boot.bin", 2304, 0xE8EF5318, "df5a0d2d49de38fbd31cc2aab8e62c8550e655c0"),
        new("gb", "cgb", "AGB", "cgb_agb_boot.bin", 2304, 0xE082C15A, "4ed1d95c9c682a78698f235ce9e9bb3b62bccf9f"),
        new("gba", "bios", "", "gba_bios.bin", 16384, 0x81977335, "300c20df6731a33952ded8c436f7f186d25d3492"),
        new("snes-addon", "bsx", "J", "BS-X.bin", 1048576, 0xF51F07A0, "604556b2e62860af18db5a77f2956ebc75450020"),
        new("snes-addon", "bsx", "En", "BS-X (En).bin", 1048576, 0x347E1C4E, "f3cdff70de5d0f5c52ca3a8f46588b863d48b8ec"),
        new("snes-addon", "sufami", "", "STBIOS.bin", 262144, 0x9B4CA911, "ef86ea192eed03d5c413fdbbfd46043be1d7a127"),
        new("pm", "bios", "", "bios.min", 4096, 0xAED3C14D, "daad4113713ed776fbd47727762bca81ba74915f"),
        new("32x", "m68k", "", "32X_G_BIOS.BIN", 256, 0x5C12EAE8, "dbebd76a448447cb6e524ac3cb0fd19fc065d944"),
        new("32x", "master", "", "32X_M_BIOS.BIN", 2048, 0xDD9C46B8, "1e5b0b2441a4979b6966d942b20cc76c413b8c5e"),
        new("32x", "slave", "", "32X_S_BIOS.BIN", 1024, 0xBFDA1FE5, "4103668c1bbd66c5e24558e73d4f3f92061a109a"),
        new("segacd", "bios", "U", "bios_CD_U.bin", 131072, 0xC6D10268, "f4f315adcef9b8feb0364c21ab7f0eaf5457f3ed"),
        new("segacd", "bios", "E", "bios_CD_E.bin", 131072, 0x529AC15A, "f891e0ea651e2232af0c5c4cb46a0cae2ee8f356"),
        new("segacd", "bios", "J", "bios_CD_J.bin", 131072, 0x9D2DA8F2, "4846f448160059a7da0215a5df12ca160f26dd69"),
        new("pce-cd", "syscard", "1.0", "syscard1.pce", 262144, 0x3F9F95A4, "a39a66da7de6ba94ab84d04eef7afeec7d4ee66a"),
        new("pce-cd", "syscard", "2.0", "syscard2.pce", 262144, 0x283B74E0, "88da02e2503f7c32810f5d93a34849d470742b6d"),
        new("pce-cd", "syscard", "3.0", "syscard3.pce", 262144, 0x6D9A73EF, "79f5ff55dd10187c7fd7b8daab0b3ffbd1f56a2c"),
        new("pce-cd", "syscard", "2.0 U", "syscard2u.pce", 262144, 0xFF2A5EC3, "2bea3dac98f84b2f2f469fa77ea720b8770d598d"),
        new("pce-cd", "syscard", "3.0 U", "syscard3u.pce", 262144, 0x2B5B75FE, "d02611d99921986147c753df14c7349b31d71950"),
        new("pce-cd", "gexpress", "", "gexpress.pce", 32768, 0x51A12D90, "014881a959e045e00f4db8f52955200865d40280"),
        new("atari.5200", "bios", "", "5200.rom", 2048, 0x4248D3E3, "6ad7a1e8c9fad486fbec9498cb48bf5bc3adc530"),
        new("atari.7800", "bios", "U", "7800 BIOS (U).rom", 4096, 0x5D13730C, "d9d134bb6b36907c615a594cc7688f7bfcef5b43"),
        new("atari.7800", "bios", "E", "7800 BIOS (E).rom", 16384, 0xD5B61170, "5a140136a16d1d83e4ff32a19409ca376a8df874"),
        new("atari.lynx", "bios", "", "lynxboot.img", 512, 0x0D973C9D, "e4ed47fae31693e016b081c6bda48da5b70d7ccb"),
        new("atari.jaguar", "bios", "", "jagboot.rom", 131072, 0xFB731AAA, "f8991b0c385f4e5002fa2a7e2f5e61e8c5213356"),
        new("atari8", "os", "OS-A", "ATARIOSA.ROM", 10240, 0x72B3FED4, "6dd53356159a129ed12367beb3b24a771d41adb0"),
        new("atari8", "os", "OS-B", "ATARIOSB.ROM", 10240, 0x0E86D61D, "db1031585968cfc6ec2ecda5c9a5a52f61444a3b"),
        new("atari8", "os", "XL", "ATARIXL.ROM", 16384, 0x1F9CD270, "ae4f523ba08b6fd59f3cae515a2b2410bbd98f55"),
        new("atari8", "os", "1200XL", "BB01R4_OS.ROM", 16384, 0x1EAF4002, "decde89fbae90adb591ad2fc553d35f49030c129"),
        new("atari8", "basic", "", "ATARIBAS.ROM", 8192, 0x7D684184, "3693c9cb9bf3b41bae1150f7a8264992468fc8c0"),
        new("atari8", "xegame", "", "XEGAME.ROM", 8192, 0xBDCA01FB, "a107db7f16a1129cf9d933c9cf4f013b068c9e82"),
        new("msx", "main", "MSX", "MSX.ROM", 32768, 0x94EE12F3, "409e82adac40f6bdd18eb6c84e8b2fbdc7fb5498"),
        new("msx", "main", "MSX2", "MSX2.ROM", 32768, 0x6CDAF3A5, "6103b39f1e38d1aa2d84b1c3219c44f1abb5436e"),
        new("msx", "main", "MSX2+", "MSX2P.ROM", 32768, 0x00870134, "e2fbd56e42da637609d23ae9df9efd1b4241b18a"),
        new("msx", "sub", "MSX2", "MSX2EXT.ROM", 16384, 0x66237ECF, "5c1f9c7fb655e43d38e5dd1fcc6b942b2ff68b02"),
        new("msx", "sub", "MSX2+", "MSX2PEXT.ROM", 16384, 0xB8BA44D3, "fe0254cbfc11405b79e7c86c7769bd6322b04995"),
        new("msx", "disk", "", "DISK.ROM", 16384, 0x721F61DF, "032cb1c1c75b9a191fa1230978971698d9d2a17f"),
        new("msx", "kanji", "", "KANJI.ROM", 131072, 0xC9651B32, "84a645becec0a25d3ab7a909cde1b242699a8662"),
        new("msx", "fmpac", "", "FMPAC.ROM", 65536, 0x0E84505D, "9d789166e3caf28e4742fe933d962e99618c633d"),
        new("msx", "dos2", "", "MSXDOS2.ROM", 65536, 0x1C430991, "c36c9e0f96738a340381e23b4f97245388801a46"),
        new("fmtowns", "sys", "", "FMT_SYS.ROM", 262144, 0xAFE4EBCF, "4cd51de4fca9bd7a3d91d09ad636fa6b47a41df5"),
        new("fmtowns", "dos", "", "FMT_DOS.ROM", 524288, 0x112872EE, "57fd146478226f7f215caf63154c763a6d52165e"),
        new("fmtowns", "dic", "", "FMT_DIC.ROM", 524288, 0x82D1DAA2, "7564020dba71deee27184824b84dbbbb7c72aa4e"),
        new("fmtowns", "font", "", "FMT_FNT.ROM", 262144, 0xDD6FD544, "a216482ea3162f348fcf77fea78e0b2e4288091a"),
        new("fmtowns", "font20", "", "FMT_F20.ROM", 524288, 0x9F55A20C, "1920711cb66340bb741a760de187de2f76040b8c"),
        // the PlayStation BIOS images by their sizes and hashes as measured from the user's own files (docs/cleanroom/PS1.md);
        // the region tag is the console's (U NTSC-U, E PAL, J NTSC-J)
        new("ps1", "bios", "U", "scph1001.bin", 524288, 0x37157331, "10155d8d6e6e832d6ea66db9bc098321fb5e8ebf"),
        new("ps1", "bios", "U", "scph101.bin", 524288, 0x171BDCEC, "dcffe16bd90a723499ad46c641424981338d8378"),
        new("ps1", "bios", "U", "scph7001.bin", 524288, 0x502224B6, "14df4f6c1e367ce097c11deae21566b4fe5647a9"),
        new("ps1", "bios", "U", "scph7003.bin", 524288, 0x8D8CB7E4, "0555c6fae8906f3f09baf5988f00e55f88e9f30b"),
        new("ps1", "bios", "E", "dtlh3002.bin", 524288, 0x1E26792F, "b6a11579caef3875504fcf3831b8e3922746df2c"),
        new("ps1", "bios", "E", "scph5502.bin", 524288, 0x4D9E7C86, "f8de9325fc36fcfa4b29124d291c9251094f2e54"),
        new("ps1", "bios", "E", "scph7502.bin", 524288, 0x318178BF, "8d5de56a79954f29e9006929ba3fed9b6a418c1d"),
        new("ps1", "bios", "J", "scph5000.bin", 524288, 0x8C93A399, "e340db2696274dda5fdc25e434a914db71e8b02b"),
        new("ps1", "bios", "J", "scph5500.bin", 524288, 0xFF3EEB8C, "b05def971d8ec59f346f2d9ac21fb742e3eb6917"),
        new("ps1", "bios", "J", "scph7000.bin", 524288, 0xEC541CD0, "77b10118d21ac7ffa9b35f9c4fd814da240eb3e9"),
        // the Saturn BIOS images as System.dat lists them ("Sega - Saturn"); it gives no region per file, so the variant is left
        // empty (sega_100.bin and saturn_bios.bin are the same image; the two 2 MB mpr-188xx / mpr-193xx files are cartridge
        // ROMs, not BIOSes, and are left out)
        new("saturn", "bios", "", "sega_101.bin", 524288, 0x224B752C, "df94c5b4d47eb3cc404d88b33a8fda237eaf4720"),
        new("saturn", "bios", "", "mpr-17933.bin", 524288, 0x4AFCF0FA, "faa8ea183a6d7bbe5d4e03bb1332519800d3fbc3"),
        new("saturn", "bios", "", "sega_100.bin", 524288, 0x2ABA43C2, "2b8cb4f87580683eb4d760e4ed210813d667f0a2"),
        new("saturn", "bios", "", "sega_100a.bin", 524288, 0xF90F0089, "3bb41feb82838ab9a35601ac666de5aacfd17a58"),
        new("saturn", "bios", "", "sega1003.bin", 524288, 0xB3C63C25, "7b23b53d62de0f29a23e423d0fe751dfb469c2fa"),
        new("saturn", "bios", "", "mpr-18100.bin", 524288, 0x3408DBF4, "8a22710e09ce75f39625894366cafe503ed1942d"),
        new("saturn", "bios", "", "hisaturn.bin", 524288, 0x721E1B60, "49d8493008fa715ca0c94d99817a5439d6f2c796"),
        new("saturn", "bios", "", "vsaturn.bin", 524288, 0xE4D61811, "4154e11959f3d5639b11d7902b3a393a99fb5776"),
        // not in System.dat: the Hi-Saturn GameNavi 1.03 image, hashed from a user's own file (docs/cleanroom/SATURN.md)
        new("saturn", "bios", "", "hisaturn_gamenavi.bin", 524288, 0x6ABFEFEA, "8c031bf9908fd0142fdd10a9cdd79389f8a3f2fc"),
    ];

    static readonly object _gate = new();
    static HashSet<long>? _sizes;

    public static IReadOnlyList<FirmwarePlatform> Platforms { get { lock (_gate) return _platforms.ToArray(); } }

    public static IReadOnlyList<FirmwareKnown> Known { get { lock (_gate) return _known.ToArray(); } }

    public static FirmwarePlatform? Platform(string key)
    {
        lock (_gate) return _platforms.Find(p => p.Key == key);
    }

    /// <summary>The firmware platforms of a game's system (the Game Boy's for GB and GBC; the plugin's for a plugin platform).</summary>
    public static List<FirmwarePlatform> ForSystem(ConsoleSystem system)
    {
        string? plugin = NesCore.Systems.Platforms.Find(system)?.Id;
        lock (_gate) return _platforms.FindAll(p => Array.IndexOf(p.Systems, system) >= 0 || (plugin != null && p.PluginId == plugin));
    }

    /// <summary>True when a file of this size may be firmware (what the library scan hashes).</summary>
    public static bool IsCandidateSize(long size)
    {
        lock (_gate) return (_sizes ??= _known.Select(k => (long)k.Size).ToHashSet()).Contains(size);
    }

    /// <summary>The known images with this size and CRC32 (normally one; a few files are listed under two names).</summary>
    public static List<FirmwareKnown> Match(long size, uint crc)
    {
        lock (_gate) return _known.FindAll(k => k.Size == size && k.Crc == crc);
    }

    /// <summary>Adds a known image (tests with synthetic firmware; a platform plugin with its own firmware). Its platform must be
    /// declared (<see cref="Declare"/>).</summary>
    public static void Register(FirmwareKnown known)
    {
        ArgumentNullException.ThrowIfNull(known);
        lock (_gate)
        {
            if (!_platforms.Exists(p => p.Key == known.Platform)) throw new ArgumentException("Unknown firmware platform " + known.Platform);
            _known.RemoveAll(k => k.Platform == known.Platform && k.Sha1 == known.Sha1);
            _known.Add(known);
            _sizes = null;
        }
    }

    /// <summary>Declares a platform (or replaces one with the same key).</summary>
    public static void Declare(FirmwarePlatform platform)
    {
        ArgumentNullException.ThrowIfNull(platform);
        lock (_gate)
        {
            _platforms.RemoveAll(p => p.Key == platform.Key);
            _platforms.Add(platform);
        }
    }

    /// <summary>Removes an image <see cref="Register"/> added (tests).</summary>
    public static void Unregister(FirmwareKnown known)
    {
        lock (_gate) { _known.Remove(known); _sizes = null; }
    }

    /// <summary>Removes a platform <see cref="Declare"/> added, and its known images (tests).</summary>
    public static void Undeclare(string platformKey)
    {
        lock (_gate)
        {
            _platforms.RemoveAll(p => p.Key == platformKey);
            _known.RemoveAll(k => k.Platform == platformKey);
            _sizes = null;
        }
    }
}
