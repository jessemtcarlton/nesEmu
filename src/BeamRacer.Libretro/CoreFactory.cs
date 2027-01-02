#if LR_NES
using NesCore;
#endif
using NesCore.Systems;

namespace BeamRacer.Libretro;

/// <summary>
/// Makes the BeamRacer core for a game file the way the apps open it (EmulatorHost.System.cs), with the libretro core options
/// in place of the apps' settings. Used by the exported libretro cores and by NesTest's comparison against reference cores, so
/// both run the same thing. Only the families this build was compiled for (LR_* constants) are present.
/// </summary>
public static class CoreFactory
{
    /// <summary>The audio rate the cores are asked for (the frontend resamples).</summary>
    public const int SampleRate = 48000;

#if LR_ATARI
    static readonly Lock AtariLock = new();
#endif

    /// <summary>The system of a game file (a zip is looked into), or null when no family of this build runs it.</summary>
    public static ConsoleSystem? SystemOf(byte[] data, string fileName, CoreFamily? family = null)
    {
        RegisterPlugins();
        ConsoleSystem s;
        if (family?.Id == "gw") s = ConsoleSystem.GameAndWatch; // a headerless .bin: the family says what it is
        else if (family?.Id == "ps1") s = ConsoleSystem.PlayStation; // a disc or PS-X EXE given to the PlayStation core
        else if (family?.Id == "saturn") s = ConsoleSystem.Saturn; // a disc given to the Saturn core
        else if (RomFiles.IsCdName(fileName)) s = ConsoleSystem.SegaCd; // a disc given to the Mega Drive core (or to "all")
        else if (family?.Id == "md" && RomFiles.IsBinName(fileName))
            s = RomFiles.Is32XContent(data) ? ConsoleSystem.Sega32X : ConsoleSystem.MegaDrive;
        else s = RomFiles.Detect(data, fileName);
        return Supported(s) && (family == null || FamilyOf(s) == family) ? s : null;
    }

    /// <summary>The family that runs a system, or null.</summary>
    public static CoreFamily? FamilyOf(ConsoleSystem s)
    {
        if (CoreFamily.All.FirstOrDefault(f => f.Systems.Contains(s)) is { } f) return f;
        return Platforms.Find(s) is { Id: var id } && id.StartsWith("atari.", StringComparison.Ordinal) ? CoreFamily.Find("atari") : null;
    }

    /// <summary>This build has the core for a system.</summary>
    public static bool Supported(ConsoleSystem s) => FamilyOf(s) is { } f && Builds(f.Id);

    /// <summary>This build has the cores of a family (LR_* constants).</summary>
    public static bool Builds(string familyId) => familyId switch
    {
#if LR_NES
        "nes" => true,
#endif
#if LR_GB
        "gb" => true,
#endif
#if LR_SNES
        "snes" => true,
#endif
#if LR_GBA
        "gba" => true,
#endif
#if LR_SMS
        "sms" => true,
#endif
#if LR_MD
        "md" => true,
#endif
#if LR_PCE
        "pce" => true,
#endif
#if LR_VB
        "vb" => true,
#endif
#if LR_PM
        "pm" => true,
#endif
#if LR_GW
        "gw" => true,
#endif
#if LR_CBM
        "cbm" => true,
#endif
#if LR_MSX
        "msx" => true,
#endif
#if LR_ATARI
        "atari" => true,
#endif
#if LR_PS1
        "ps1" => true,
#endif
#if LR_N64
        "n64" => true,
#endif
#if LR_SATURN
        "saturn" => true,
#endif
        _ => false,
    };

    /// <summary>Registers the Atari platforms (built from source, plugin-shaped) once, as the apps do at start-up.</summary>
    public static void RegisterPlugins()
    {
#if LR_ATARI
        lock (AtariLock)
        {
            if (Platforms.Find(AtariCore.Atari2600Platform.Id) != null) return;
            var plugin = new AtariCore.AtariPlugin();
            foreach (var p in plugin.Initialize(null!)) Platforms.Register(p, plugin.Info, null);
        }
#endif
    }

    /// <summary>
    /// The optional enhancements a family's core options ask for (<see cref="Enhancements"/>): "beamracer_&lt;family&gt;_sprite_limit"
    /// off removes the sprite limit, "beamracer_&lt;family&gt;_colour" on turns on LCD colour correction,
    /// "beamracer_snes_mode7_hires" / "beamracer_gba_rotation_hires" (2x-4x) draw the rotated layers at a higher resolution and
    /// "beamracer_snes_mode7_smooth" blends the Mode 7 matrix between lines. All change only the picture. The overclock is not
    /// offered as a core option: it changes how a game runs, and a libretro core cannot tell when the frontend is in
    /// RetroAchievements hardcore mode, where BeamRacer refuses it.
    /// </summary>
    public static void ApplyEnhancements(IConsoleCore core, string family, Func<string, string> option)
    {
        ArgumentNullException.ThrowIfNull(option);
        ApplySoundOptions(family, option);
        if (core is not IEnhancedCore ec) return;
        string hires = option(family == "gba" ? "beamracer_gba_rotation_hires" : $"beamracer_{family}_mode7_hires");
        int scale = hires is { Length: 2 } && hires[1] == 'x' ? Enhancements.ClampHiRes(hires[0] - '0') : 0;
        ec.Enhancements = new Enhancements(option($"beamracer_{family}_sprite_limit") == "off", 0, option($"beamracer_{family}_colour") == "on",
            scale, option($"beamracer_{family}_mode7_smooth") == "on");
        ec.OverclockBlocked = true;
    }

    /// <summary>
    /// The output-only sound options: "beamracer_snes_interpolation" and "beamracer_ps1_interpolation" (gaussian, cubic, sinc,
    /// linear: NesCore.Audio.SampleInterpolation), how the S-DSP's and the SPU's voices read between samples for what is heard.
    /// They leave the emulated state alone, so they are offered even though the core cannot tell hardcore mode.
    /// </summary>
    static void ApplySoundOptions(string family, Func<string, string> option)
    {
        if (family == "snes") SnesCore.SnesDsp.DefaultInterpolation = NesCore.Audio.SampleInterpolator.FromKey(option("beamracer_snes_interpolation"));
#if LR_PS1
        if (family == "ps1") Ps1Core.Spu.DefaultInterpolation = NesCore.Audio.SampleInterpolator.FromKey(option("beamracer_ps1_interpolation"));
#endif
    }

    /// <summary>
    /// Loads a game: <paramref name="data"/> is the file's bytes (a zip is opened), <paramref name="fileName"/> its name (the
    /// extension and the region tags count), <paramref name="option"/> the value of a core option (its default when not set),
    /// <paramref name="firmware"/> a file of the frontend's system directory by name, or null; <paramref name="path"/> the file's path when the
    /// frontend gave one (a Sega CD disc is opened from it, with the tracks its cue sheet names). Throws
    /// <see cref="InvalidDataException"/> or <see cref="NotSupportedException"/> for a game the core cannot run.
    /// </summary>
    public static IConsoleCore Load(ConsoleSystem system, byte[] data, string fileName, Func<string, string> option, Func<string, byte[]?> firmware, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(option);
        ArgumentNullException.ThrowIfNull(firmware);
        RegisterPlugins();
        if (!Supported(system)) throw new NotSupportedException($"This core does not run {ConsoleSystems.Name(system)} games");
        string family = FamilyOf(system)!.Id;
#if LR_SNES || LR_GBA || LR_SMS || LR_MD || LR_PCE || LR_VB || LR_PM || LR_GW
        RomImage Image() => RomImage.Read(data, fileName, RomFiles.Extensions(system), stripCopierHeader: system == ConsoleSystem.SuperNes);
#endif
        switch (family)
        {
#if LR_NES
            case "nes":
            {
                Cartridge.ForceRegion = option("beamracer_nes_region") switch { "ntsc" => Region.Ntsc, "pal" => Region.Pal, "dendy" => Region.Dendy, _ => null };
                FdsBios.Choice = option("beamracer_fds_bios") switch { "builtin" => FdsBiosChoice.BuiltIn, "original" => FdsBiosChoice.Original, _ => FdsBiosChoice.Auto };
                FdsBios.Override = firmware("disksys.rom") is { } fds ? FdsBios.Extract(fds) : null;
                var nes = new Nes();
                nes.LoadCartridge(Cartridge.Load(nes, data, fileName));
                nes.Ppu.RemoveSpriteLimit = option("beamracer_nes_sprite_limit") == "off";
                return Ready(nes);
            }
#endif
#if LR_GB
            case "gb":
            {
                var file = GbCore.GbRomFile.Read(data, fileName);
                var gb = new GbCore.GameBoy
                {
                    RequestedModel = option("beamracer_gb_model") switch { "dmg" => GbCore.GbModel.Dmg, "cgb" => GbCore.GbModel.Cgb, _ => GbCore.GbModel.Auto },
                };
                gb.Load(file.Image, null);
                return Ready(gb);
            }
#endif
#if LR_SNES
            case "snes":
            {
                var snes = new SnesCore.Snes { RegionOverride = option("beamracer_snes_region") switch { "ntsc" => false, "pal" => true, _ => null } };
                snes.MsuMedia = path == null ? null : SnesCore.SnesMsuMedia.ForPath(path); // the MSU-1 files beside a game given by its path
                snes.Load(Image().Image);
                if (snes.MsuMedia?.Refusal is { } refusal) Frontend.Log(2, refusal); // an MSU-1 file too big to read: the frontend's log
                return Ready(snes);
            }
#endif
#if LR_GBA
            case "gba":
            {
                var gba = new GbaCore.Gba();
                gba.Load(Image().Image, Bios(option("beamracer_gba_bios"), firmware("gba_bios.bin"), "gba_bios.bin"));
                return Ready(gba);
            }
#endif
#if LR_SMS
            case "sms":
            {
                var sms = new SmsCore.Sms
                {
                    PalOverride = option("beamracer_sms_region") switch { "ntsc" => false, "pal" => true, _ => null },
                    FmUnit = option("beamracer_sms_fm") != "off",
                };
                sms.Load(Image().Image, SmsCore.SegaInput.ModelOf(system), fileName);
                return Ready(sms);
            }
#endif
#if LR_MD
            case "md":
            {
                var md = new MdCore.Md
                {
                    RegionOverride = option("beamracer_md_region") switch
                    {
                        "usa" => MdCore.MdRegion.Usa, "japan" => MdCore.MdRegion.Japan, "europe" => MdCore.MdRegion.Europe, _ => null,
                    },
                };
                // a 32X game is told by its name (.32x); a .bin is placed by its content (SystemOf)
                string name = system == ConsoleSystem.Sega32X ? Path.ChangeExtension(fileName, ".32x") : fileName;
                if (system == ConsoleSystem.SegaCd)
                {
                    if (path == null) throw new NotSupportedException("A Sega CD disc is opened from its file: the frontend must give its path");
                    MdCore.McdBiosFile.Mode = option("beamracer_mcd_bios") switch { "builtin" => MdCore.McdBiosMode.BuiltIn, "original" => MdCore.McdBiosMode.Original, _ => MdCore.McdBiosMode.Auto };
                    MdCore.McdBiosFile.Override = null;
                    foreach (var n in new[] { "bios_CD_U.bin", "bios_CD_E.bin", "bios_CD_J.bin" })
                        if (MdCore.McdBiosFile.Override == null && firmware(n) is { Length: MdCore.McdBios.Size } b) MdCore.McdBiosFile.Override = MdCore.McdBios.FromFile(b);
#pragma warning disable CA2000 // the disc passes to the core, which closes it (or the catch below does)
                    var disc = NesCore.Media.CdImage.Open(path);
                    try { md.LoadDiscs([disc], [(Path.GetFileNameWithoutExtension(fileName), fileName)], 0, path); }
                    catch { disc.Dispose(); throw; }
#pragma warning restore CA2000
                }
                else                 md.Load(MdCore.MdCartridge.Normalize(Image().Image), name);
                md.SixButton[0] = md.SixButton[1] = option("beamracer_md_six_button") != "off";
                return Ready(md);
            }
#endif
#if LR_PCE
            case "pce":
            {
                var pce = new PceCore.Pce { TurboGrafxOverride = option("beamracer_pce_console") switch { "pce" => false, "tg16" => true, _ => null } };
                pce.Load(PceCore.PceCartridge.Normalize(Image().Image), system == ConsoleSystem.SuperGrafx, fileName);
                pce.Multitap = option("beamracer_pce_multitap") == "on";
                Array.Fill(pce.SixButton, option("beamracer_pce_six_button") == "on");
                return Ready(pce);
            }
#endif
#if LR_VB
            case "vb":
            {
                var vb = new VbCore.Vb
                {
                    DisplayMode = option("beamracer_vb_view") switch
                    {
                        "left" => NesCore.Display.StereoView.LeftEye, "side-by-side" => NesCore.Display.StereoView.SideBySide,
                        "cross-eye" => NesCore.Display.StereoView.CrossEye, _ => NesCore.Display.StereoView.Anaglyph,
                    },
                };
                vb.Load(Image().Image);
                return Ready(vb);
            }
#endif
#if LR_PM
            case "pm":
            {
                var pm = new PmCore.Pm { OriginalBios = Bios(option("beamracer_pm_bios"), firmware("bios.min"), "bios.min") };
                pm.Load(Image().Image);
                return Ready(pm);
            }
#endif
#if LR_GW
            case "gw":
            {
                // the unit's artwork from the user's .mgw package (beside the game, else in the system directory), when
                // BeamRacer has a map for the game; else the segment grid (NesCore.GameAndWatch.GwArtwork)
                var image = Image().Image;
                string? dir = path == null ? null : Path.GetDirectoryName(path);
                var art = NesCore.GameAndWatch.GwArtwork.Find(NesCore.Cartridge.Crc32Of(image), GwCore.GwInputLayout.Buttons, name =>
                {
                    string? beside = dir == null ? null : Path.Combine(dir, name);
                    if (beside != null && File.Exists(beside)) return (File.OpenRead(beside), beside);
                    return firmware(name) is { } bytes ? (new MemoryStream(bytes), name) : null;
                }, out _);
                var gw = new GwCore.Gw();
                gw.Load(image, art);
                return Ready(gw);
            }
#endif
#if LR_CBM
            case "cbm":
            {
                var machine = option("beamracer_cbm_machine");
                if (machine == "c64") system = ConsoleSystem.Commodore64;
                else if (machine == "vic20") system = ConsoleSystem.Vic20;
                var content = CommodoreCore.CbmContent.Open(data, fileName);
                bool pal = option("beamracer_cbm_video") switch { "pal" => true, "ntsc" => false, _ => CommodoreCore.CbmContent.IsPalName(fileName) };
                CommodoreCore.CbmMachine m = system == ConsoleSystem.Vic20
                    ? new CommodoreCore.Vic20(pal)
                    : new CommodoreCore.C64(pal, option("beamracer_c64_sid") == "8580" ? CommodoreCore.SidModel.Mos8580 : CommodoreCore.SidModel.Mos6581);
                m.FirmwareChoice = CommodoreCore.CbmFirmwareChoice.BuiltIn;
                m.SampleRate = SampleRate;
                content.LoadInto(m);
                return Ready(m);
            }
#endif
#if LR_MSX
            case "msx":
            {
                var content = MsxCore.MsxContent.Open(data, fileName);
                var (region, pal) = MsxCore.MsxContent.RegionOf(fileName);
                var model = option("beamracer_msx_model") switch
                {
                    "msx1" => MsxCore.MsxModel.Msx1, "msx2" => MsxCore.MsxModel.Msx2,
                    _ => system == ConsoleSystem.Msx2 ? MsxCore.MsxModel.Msx2 : MsxCore.MsxModel.Msx1,
                };
                var m = new MsxCore.Msx(model, region, pal, option("beamracer_msx_fm") != "off")
                {
                    FirmwareChoice = option("beamracer_msx_bios") switch { "builtin" => MsxCore.MsxFirmwareChoice.BuiltIn, "original" => MsxCore.MsxFirmwareChoice.Original, _ => MsxCore.MsxFirmwareChoice.Auto },
                    SampleRate = SampleRate,
                };
                var main = firmware(model == MsxCore.MsxModel.Msx2 ? "MSX2.ROM" : "MSX.ROM");
                m.SetOriginals(main == null ? null : new MsxCore.MsxRoms(main, model == MsxCore.MsxModel.Msx2 ? firmware("MSX2EXT.ROM") : null, firmware("DISK.ROM")));
                content.LoadInto(m);
                return Ready(m);
            }
#endif
#if LR_ATARI
            case "atari":
            {
                var entry = Platforms.Find(system)!;
                var core = new PluginConsoleCore(entry) { SampleRate = SampleRate };
                byte[]? bios = null;
                foreach (var spec in entry.Platform!.Info.Bios) bios ??= firmware(spec.FileName);
                var image = RomFiles.IsArchive(data) ? RomFiles.ExtractRom(data, fileName, entry.Extensions).Data : data;
                core.Load(image, fileName, PluginSettings.Defaults(entry), bios, SampleRate);
                return core;
            }
#endif
#if LR_PS1
            case "ps1":
            {
                // the BIOS from the frontend's system directory (the disc's region first, else any known one), or BeamRacer's built-in one
                var known = new List<Ps1Core.Ps1Bios>();
                foreach (var n in Ps1Core.Ps1Bios.KnownFileNames)
                    if (firmware(n) is { Length: Ps1Core.Ps1Bios.Size } b) known.Add(Ps1Core.Ps1Bios.FromImage(b));
                var ps = new Ps1Core.Playstation
                {
                    FastBoot = option("beamracer_ps1_fast_boot") == "on",
                    PadsStartAnalog = option("beamracer_ps1_analog") == "on",
                    BiosFor = option("beamracer_ps1_bios") == "built-in"
                        ? r => Ps1Core.Ps1BuiltInBios.For(r == '?' ? 'U' : r)
                        : r => known.FirstOrDefault(b => b.Region == r || r == '?') ?? (r == '?' ? null : known.FirstOrDefault()),
                    SampleRate = SampleRate,
                    // the picture enhancements: only the picture changes (allowed in hardcore, not part of netplay or replays)
                    PreciseGeometry = option("beamracer_ps1_precise") == "on",
                    PerspectiveCorrect = option("beamracer_ps1_perspective") == "on",
                    SubpixelRaster = option("beamracer_ps1_subpixel") == "on",
                    RenderScale = option("beamracer_ps1_scale") is { Length: 2 } sc && sc[1] == 'x' && sc[0] is >= '1' and <= '8' ? sc[0] - '0' : 1,
                    TrueColour = option("beamracer_ps1_true_colour") == "on",
                    Widescreen = option("beamracer_ps1_widescreen") == "on",
                    TextureFilter = option("beamracer_ps1_filter") == "on",
                    Sharp2D = option("beamracer_ps1_sharp_2d") != "off",
                };
                if (fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".psx", StringComparison.OrdinalIgnoreCase))
                {
                    ps.LoadExe(RomFiles.IsArchive(data) ? RomFiles.ExtractRom(data, fileName, [".exe", ".psx"]).Data : data);
                    return ps;
                }
                if (path == null) throw new NotSupportedException("A PlayStation disc is opened from its file: the frontend must give its path");
#pragma warning disable CA2000 // the discs pass to the core, which closes them (or the catch below does)
                var discs = new List<NesCore.Media.CdImage>();
                var names = new List<(string Name, string File)>();
                try
                {
                    var files = new List<string>();
                    if (fileName.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase))
                    {
                        string dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
                        foreach (var raw in File.ReadLines(path).Take(NesCore.Media.MediaSet.MaxImages))
                            if (raw.Trim() is { Length: > 0 } line && !line.StartsWith('#')) files.Add(NesCore.Media.MediaSet.PlaylistFile(dir, line, RomFiles.CdExtensions));
                    }
                    else files.Add(path);
                    if (NesCore.Media.CdImage.IsPbpName(fileName))
                    {
                        // a PSP eboot: all of its discs (CdImage.Pbp.cs)
                        var all = NesCore.Media.CdImage.OpenPbp(path);
                        for (int i = 0; i < all.Count; i++) { discs.Add(all[i]); names.Add(($"{Path.GetFileNameWithoutExtension(path)} (Disc {i + 1})", Path.GetFileName(path))); }
                        files.Clear();
                    }
                    foreach (var p in files)
                    {
                        discs.Add(NesCore.Media.CdImage.Open(p));
                        names.Add((Path.GetFileNameWithoutExtension(p), Path.GetFileName(p)));
                    }
                    ps.LoadDiscs(discs, names, 0);
                }
                catch { foreach (var d in discs) d.Dispose(); throw; }
#pragma warning restore CA2000
                return ps;
            }
#endif
#if LR_N64
            case "n64":
            {
                var n = new N64Core.Nintendo64
                {
                    SaveOverride = option("beamracer_n64_save_type") switch
                    {
                        "eeprom4k" => N64Core.N64SaveType.Eeprom4K, "eeprom16k" => N64Core.N64SaveType.Eeprom16K, "sram" => N64Core.N64SaveType.Sram,
                        "flash" => N64Core.N64SaveType.FlashRam, _ => N64Core.N64SaveType.Auto,
                    },
                    ExpansionPak = option("beamracer_n64_expansion") != "off",
                    SampleRate = SampleRate,
                };
                for (int p = 0; p < 4; p++)
                    n.Paks[p] = option($"beamracer_n64_pak{p + 1}") switch
                    {
                        "controller" => N64Core.N64Pak.ControllerPak, "rumble" => N64Core.N64Pak.RumblePak, "none" => N64Core.N64Pak.None,
                        _ => p == 0 ? N64Core.N64Pak.ControllerPak : N64Core.N64Pak.None,
                    };
                n.LoadRom(RomFiles.IsArchive(data) ? RomFiles.ExtractRom(data, fileName, RomFiles.Nintendo64Extensions).Data : data);
                return n;
            }
#endif
#if LR_SATURN
            case "saturn":
            {
                // the BIOS from the frontend's system directory: the disc's region's first (SaturnBiosFile.Rank), else any known one
                var known = new List<SaturnCore.SaturnBios>();
                foreach (var n in SaturnCore.SaturnBios.KnownFileNames)
                    if (firmware(n) is { Length: SaturnCore.SaturnBios.Size } b) known.Add(SaturnCore.SaturnBios.FromImage(b));
                if (path == null) throw new NotSupportedException("A Saturn disc is opened from its file: the frontend must give its path");
#pragma warning disable CA2000 // the discs pass to the core, which closes them (or the catch below does)
                var discs = new List<NesCore.Media.CdImage>();
                var names = new List<(string Name, string File)>();
                try
                {
                    var files = new List<string>();
                    if (fileName.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase))
                    {
                        string dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
                        foreach (var raw in File.ReadLines(path).Take(NesCore.Media.MediaSet.MaxImages))
                            if (raw.Trim() is { Length: > 0 } line && !line.StartsWith('#')) files.Add(NesCore.Media.MediaSet.PlaylistFile(dir, line, RomFiles.CdExtensions));
                    }
                    else files.Add(path);
                    foreach (var p in files)
                    {
                        discs.Add(NesCore.Media.CdImage.Open(p));
                        names.Add((Path.GetFileNameWithoutExtension(p), Path.GetFileName(p)));
                    }
                    char region = SaturnCore.SaturnRegion.For(option("beamracer_saturn_region"), discs[0]);
                    var sat = new SaturnCore.Saturn
                    {
                        AreaCode = SaturnCore.SaturnRegion.AreaCode(region),
                        BiosProvider = () => known.OrderBy(b => SaturnCore.SaturnBiosFile.Rank(b.Crc, region)).FirstOrDefault(),
                        ClockAtPowerOn = option("beamracer_saturn_clock") == "off" ? null : DateTime.Now,
                        SampleRate = SampleRate,
                    };
                    sat.LoadDiscs(discs, names, 0);
                    return sat;
                }
                catch { foreach (var d in discs) d.Dispose(); throw; }
#pragma warning restore CA2000
            }
#endif
            default:
                throw new NotSupportedException($"This core does not run {ConsoleSystems.Name(system)} games");
        }
    }

#if LR_NES || LR_GB || LR_SNES || LR_GBA || LR_SMS || LR_MD || LR_PCE || LR_VB || LR_PM || LR_GW || LR_CBM || LR_MSX
    static IConsoleCore Ready(IConsoleCore core)
    {
        core.SampleRate = SampleRate;
        return core;
    }
#endif

#if LR_GBA || LR_PM
    /// <summary>The BIOS an Auto / Built-in / Original option asks for: null = the core's built-in one.</summary>
    static byte[]? Bios(string choice, byte[]? user, string name) => choice switch
    {
        "builtin" => null,
        "original" => user ?? throw new InvalidDataException($"The original BIOS was chosen but {name} is not in the system directory"),
        _ => user,
    };
#endif
}
