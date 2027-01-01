using CommodoreCore;
using FmTownsCore;
using MsxCore;
using NesCore.Systems;

namespace NesEmu;

// The home computers' settings (Emulation > Commodore, MSX / MSX2, FM Towns): video standard, machine and region, firmware and the
// user's original ROMs, sound chips and units, joystick ports and mice.
public sealed partial class SystemMenusModel
{
    public const string CommodoreText = "&Commodore (VIC-20 / C64)";
    // each ends with the same sentence (the selftest checks the length)
    public const string CbmVideoTip = "Auto: PAL (50 Hz) in Europe, NTSC (60 Hz) elsewhere. Changing it restarts a running game.";
    public const string CbmFirmwareTip = "BeamRacer's own KERNAL and BASIC, or your originals. Changing it restarts a running game.";
    public const string CbmSidTip = "C64 sound chip: the original 6581 or the later 8580. Changing it restarts a running game.";
    public const string CbmMemoryTip = "VIC-20 RAM expansion. Auto: what the program needs. Changing it restarts a running game.";
    public const string CbmBorderTip = "How much of the border around the picture shows. Changing it restarts a running game.";

    /// <summary>The Commodore settings on the host (the original ROMs are read from the settings when a game starts).</summary>
    static void ApplyCommodore(Settings s, EmulatorHost h)
    {
        h.CbmPalSetting = s.CbmVideo switch { "pal" => true, "ntsc" => false, _ => null };
        h.CbmFirmwareSetting = s.CbmFirmware switch { "builtin" => CbmFirmwareChoice.BuiltIn, "original" => CbmFirmwareChoice.Original, _ => CbmFirmwareChoice.Auto };
        h.C64SidSetting = s.C64Sid == "8580" ? SidModel.Mos8580 : SidModel.Mos6581;
        h.Vic20MemorySetting = s.Vic20Memory switch
        {
            "none" => Vic20Memory.None, "3k" => Vic20Memory.Ram3K, "8k" => Vic20Memory.Ram8K, "16k" => Vic20Memory.Ram16K,
            "24k" => Vic20Memory.Ram24K, "32k" => Vic20Memory.Ram32K, _ => null,
        };
        h.CbmBorderSetting = s.CbmBorder;
        h.C64SwapJoysticksSetting = s.C64SwapJoysticks;
        h.CbmRomsFor = kind => CbmRomFiles.Read(kind == CbmKind.Vic20 ? s.CbmVic20Roms : s.CbmC64Roms, kind, s.Cbm1541Rom);
    }

    /// <summary>Emulation &gt; Commodore: the VIC-20's and the C64's settings (video standard, firmware and the user's original ROMs,
    /// the C64's SID and joystick port, the VIC-20's memory expansion, the border).</summary>
    public SettingsMenuItem Commodore()
    {
        void ChangedCbm(bool reload)
        {
            ApplyCommodore(_settings, _host);
            _settings.Save();
            if (!_host.CbmActive) return;
            if (!reload) { lock (_host.EmuLock) if (_host.Cbm is C64 c) c.SwapJoysticks = _settings.C64SwapJoysticks; return; }
            Reinsert();
        }
        List<SettingsMenuItem> Choices<T>(string row, (T Key, string Text)[] choices, Func<T, bool> isSet, Action<T> set)
        {
            var list = new List<SettingsMenuItem>();
            foreach (var (key, text) in choices)
            {
                var k = key;
                list.Add(new SettingsMenuItem(text, isSet(k), true, () => { set(k); ChangedCbm(true); }, Row: row));
            }
            return list;
        }
        var fw = Choices<string>("cbm-firmware", [("auto", "&Automatic (the originals if set, else built-in)"), ("builtin", "&Built-in (BeamRacer's own)"), ("original", "&Original ROMs only")],
            k => _settings.CbmFirmware == k, k => _settings.CbmFirmware = k);
        fw.Add(SettingsMenuItem.Separator);
        fw.Add(new SettingsMenuItem("Set &VIC-20 ROMs (zip or folder)…", Click: () => Run(() => PickCbmRoms(CbmKind.Vic20, () => ChangedCbm(true))), Row: "cbm-roms-vic20"));
        fw.Add(new SettingsMenuItem("Set &C64 ROMs (zip or folder)…", Click: () => Run(() => PickCbmRoms(CbmKind.C64, () => ChangedCbm(true))), Row: "cbm-roms-c64"));
        fw.Add(new SettingsMenuItem("Set &1541 drive ROM (zip or file)…", Click: () => Run(() => PickDriveRom(() => ChangedCbm(true))), Row: "cbm-rom-1541"));
        fw.Add(new SettingsMenuItem("&Forget the original ROMs", Click: () =>
        {
            _settings.CbmVic20Roms = _settings.CbmC64Roms = _settings.Cbm1541Rom = "";
            ChangedCbm(true);
        }, Row: "cbm-forget"));
        return Menu(CommodoreText,
        [
            Menu("&Video standard", Choices<string>("cbm-video", [("auto", "&Auto (by the file name)"), ("ntsc", "&NTSC (60 Hz)"), ("pal", "&PAL (50 Hz)")],
                k => _settings.CbmVideo == k, k => _settings.CbmVideo = k), CbmVideoTip),
            Menu("&Firmware", fw, CbmFirmwareTip),
            Menu("C64 &SID", Choices<string>("cbm-sid", [("6581", "&6581 (original)"), ("8580", "&8580 (later C64s)")],
                k => (_settings.C64Sid == "8580") == (k == "8580"), k => _settings.C64Sid = k), CbmSidTip),
            Menu("VIC-20 &memory", Choices<string>("cbm-memory", [("auto", "&Auto"), ("none", "&None (5 KB)"), ("3k", "&3 KB"), ("8k", "&8 KB"), ("16k", "&16 KB"), ("24k", "&24 KB"), ("32k", "3&2 KB (with BLK5)")],
                k => _settings.Vic20Memory == k, k => _settings.Vic20Memory = k), CbmMemoryTip),
            Menu("&Border", Choices<int>("cbm-border", [(0, "&Normal (as a TV showed it)"), (1, "&Full"), (2, "N&one (the picture only)")],
                k => _settings.CbmBorder == k, k => _settings.CbmBorder = k), CbmBorderTip),
            new SettingsMenuItem("&Joystick in port 1 (C64)", _settings.C64SwapJoysticks, true, () => { _settings.C64SwapJoysticks = !_settings.C64SwapJoysticks; ChangedCbm(false); },
                Tip: "Most C64 games read the joystick in port 2. A few read port 1: turn this on for them.", Row: "cbm-joystick"),
            PortsMenu(ConsoleSystem.Commodore64),
        ]);
    }

    /// <summary>The chosen file, or its folder when it is not a zip (a ROM set is a zip or a folder of files).</summary>
    static string SetSource(string file) =>
        Path.GetExtension(file).Equals(".zip", StringComparison.OrdinalIgnoreCase) ? file : Path.GetDirectoryName(file) ?? file;

    async Task PickCbmRoms(CbmKind kind, Action changed)
    {
        string? file = await _ui.PickFile(kind == CbmKind.Vic20 ? "VIC-20 KERNAL, BASIC and character ROMs (a zip, or one of the files)" : "C64 KERNAL, BASIC and character ROMs (a zip, or one of the files)",
            Types("ROM sets", "*.zip", "*.bin", "*.rom", "*.u*")).ConfigureAwait(true);
        if (file == null) return;
        string src = SetSource(file);
        if (CbmRomFiles.Read(src, kind, null) == null)
        {
            _ui.Warn("Commodore ROMs", "No KERNAL (8 KB), BASIC (8 KB) and character ROM (4 KB) were found there.");
            return;
        }
        if (kind == CbmKind.Vic20) _settings.CbmVic20Roms = src; else _settings.CbmC64Roms = src;
        changed();
    }

    async Task PickDriveRom(Action changed)
    {
        string? file = await _ui.PickFile("1541 drive ROM (16 KB, or a zip with its two 8 KB halves)", Types("ROMs", "*.zip", "*.bin", "*.rom", "*.u*")).ConfigureAwait(true);
        if (file == null) return;
        if (CbmRomFiles.ReadDrive(file) == null)
        {
            _ui.Warn("Commodore ROMs", "That is not a 1541 drive ROM (16 KB, or two 8 KB halves in a zip).");
            return;
        }
        _settings.Cbm1541Rom = file;
        changed();
    }

    // ------------------------------------------------------------------ MSX

    public const string MsxText = "MS&X / MSX2";

    /// <summary>The MSX settings on the host ("library": only the ROMs the library scan found; Auto: yours, else the library's).</summary>
    static void ApplyMsx(Settings s, EmulatorHost h)
    {
        h.MsxModelSetting = s.MsxMachine switch { "msx1" => MsxModel.Msx1, "msx2" => MsxModel.Msx2, _ => null };
        h.MsxRegionSetting = s.MsxRegion switch { "japan" => MsxRegion.Japan, "europe" => MsxRegion.Europe, "usa" => MsxRegion.Usa, _ => null };
        h.MsxPalSetting = s.MsxVideo switch { "50" => true, "60" => false, _ => null };
        h.MsxFirmwareSetting = s.MsxFirmware switch { "builtin" => MsxFirmwareChoice.BuiltIn, "original" or "library" => MsxFirmwareChoice.Original, _ => MsxFirmwareChoice.Auto };
        h.MsxFmSetting = s.MsxFm;
        h.MsxMouseSetting = s.MsxMouse;
        h.MsxRomsFor = () => s.MsxFirmware switch
        {
            "library" => MsxContent.LibraryRoms(),
            "original" => MsxContent.ReadRoms(s.MsxMainRom, s.MsxSubRom, s.MsxDiskRom),
            _ => MsxContent.ReadRoms(s.MsxMainRom, s.MsxSubRom, s.MsxDiskRom) ?? MsxContent.LibraryRoms(),
        };
    }

    /// <summary>Emulation &gt; MSX: the machine (MSX / MSX2), region (keyboard layout), video standard, BIOS and the user's original
    /// ROMs, the FM unit, the MSX2 mouse and the family's enhancements. A change re-inserts a running MSX game.</summary>
    public SettingsMenuItem Msx()
    {
        void ChangedMsx()
        {
            ApplyMsx(_settings, _host);
            Changed(_host.MsxActive);
        }
        List<SettingsMenuItem> Choices(string row, (string Key, string Text)[] choices, Func<string> get, Action<string> set)
        {
            var list = new List<SettingsMenuItem>();
            foreach (var (key, text) in choices)
            {
                var k = key;
                list.Add(new SettingsMenuItem(text, get() == k, true, () => { set(k); ChangedMsx(); }, Row: row));
            }
            return list;
        }
        var fw = Choices("msx-bios", [("auto", "&Automatic (the originals if set, else built-in)"), ("builtin", "&Built-in (BeamRacer's own)"), ("original", "&Original ROMs only")],
            () => _settings.MsxFirmware, k => _settings.MsxFirmware = k);
        fw.Add(LibraryChoice("From &library (the ROMs found in the library folders)", _settings.MsxFirmware == "library", "msx", () => { _settings.MsxFirmware = "library"; ChangedMsx(); }, "msx-bios"));
        fw.Add(SettingsMenuItem.Separator);
        fw.Add(new SettingsMenuItem("Set &main ROM (32 KB)…", Click: () => Run(() => PickMsxRom(0, ChangedMsx)), Row: "msx-rom-main"));
        fw.Add(new SettingsMenuItem("Set MSX2 &SUB-ROM (16 KB)…", Click: () => Run(() => PickMsxRom(1, ChangedMsx)), Row: "msx-rom-sub"));
        fw.Add(new SettingsMenuItem("Set &disk ROM (16 KB)…", Click: () => Run(() => PickMsxRom(2, ChangedMsx)), Row: "msx-rom-disk"));
        fw.Add(new SettingsMenuItem("&Forget the original ROMs", Click: () =>
        {
            _settings.MsxMainRom = _settings.MsxSubRom = _settings.MsxDiskRom = "";
            ChangedMsx();
        }, Row: "msx-forget"));
        var items = new List<SettingsMenuItem>
        {
            Menu("&Machine", Choices("msx-machine", [("auto", "&Auto (by the file)"), ("msx1", "&MSX"), ("msx2", "MSX&2")], () => _settings.MsxMachine, k => _settings.MsxMachine = k),
                "Auto: MSX2 for MSX2 folders and .mx2 games, else MSX. Changing it restarts the game."),
            Menu("&Region", Choices("msx-region", [("auto", "&Auto (by the file name)"), ("japan", "&Japan"), ("europe", "&Europe"), ("usa", "&USA")], () => _settings.MsxRegion, k => _settings.MsxRegion = k),
                "Keyboard layout: Japanese (JIS) or international. Auto goes by the file name."),
            Menu("&Video", Choices("msx-video", [("auto", "&Auto (by the region)"), ("60", "&60 Hz"), ("50", "&50 Hz")], () => _settings.MsxVideo, k => _settings.MsxVideo = k),
                "Auto: 50 Hz for European machines, 60 Hz for others. Changing it restarts the game."),
            Menu("&BIOS", fw, "BeamRacer's own BIOS (no BASIC), or your original MSX ROMs. Changing it restarts the game."),
            new("&FM unit (MSX-MUSIC)", _settings.MsxFm, true, () => { _settings.MsxFm = !_settings.MsxFm; ChangedMsx(); },
                Tip: "YM2413 FM cartridge: many later games play their music on it. Changing it restarts.", Row: "msx-fm"),
            new("M&ouse in port 1 (MSX2)", _settings.MsxMouse, true, () => { _settings.MsxMouse = !_settings.MsxMouse; ChangedMsx(); },
                Tip: "A mouse in joystick port 1, driven by the host mouse while the keyboard is captured.", Row: "msx-mouse"),
        };
        items.AddRange(EnhancementItems(EnhancementFamily.Msx));
        return Menu(MsxText, items);
    }

    async Task PickMsxRom(int which, Action changed)
    {
        (string title, int size) = which switch { 0 => ("MSX main ROM (32 KB: BIOS and BASIC)", 0x8000), 1 => ("MSX2 SUB-ROM (16 KB)", 0x4000), _ => ("MSX disk ROM (16 KB)", 0x4000) };
        string? file = await _ui.PickFile(title, Types("ROMs", "*.rom", "*.bin", "*.zip")).ConfigureAwait(true);
        if (file == null) return;
        bool ok;
        try
        {
            var f = new FileInfo(file);
            ok = which == 0 ? MsxContent.ReadRoms(file, null, null) != null
                : f.Length == size || f.Extension.Equals(".zip", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _ui.Warn("MSX ROMs", ex.Message); return; }
        if (!ok)
        {
            _ui.Warn("MSX ROMs", $"That is not a {title}.");
            return;
        }
        switch (which)
        {
            case 0: _settings.MsxMainRom = file; break;
            case 1: _settings.MsxSubRom = file; break;
            default: _settings.MsxDiskRom = file; break;
        }
        changed();
    }

    // ------------------------------------------------------------------ FM Towns

    public const string TownsText = "FM &Towns";

    /// <summary>The FM Towns settings on the host ("library": the ROMs the library scan found).</summary>
    static void ApplyTowns(Settings s, EmulatorHost h)
    {
        h.TownsFirmwareSetting = s.TownsFirmware is "original" or "library" ? TownsFirmwareChoice.Original : TownsFirmwareChoice.Auto;
        h.TownsRomsFor = () => s.TownsFirmware switch
        {
            "library" => TownsRoms.FromLibrary(),
            "original" => TownsRoms.Read(s.TownsRoms),
            _ => TownsRoms.Read(s.TownsRoms) ?? TownsRoms.FromLibrary(),
        };
        h.TownsMouseSetting = s.TownsMouse;
    }

    /// <summary>Emulation &gt; FM Towns: the firmware (the user's original ROMs or the library's) and the mouse in the second pad
    /// port. A firmware change re-inserts a running FM Towns game.</summary>
    public SettingsMenuItem FmTowns()
    {
        void ChangedTowns(bool reload)
        {
            ApplyTowns(_settings, _host);
            Changed(reload && _host.TownsActive);
        }
        var fw = new List<SettingsMenuItem>();
        foreach (var (key, text) in new[] { ("auto", "&Automatic (your ROMs, else the library's)"), ("original", "&Original ROMs only"), ("library", "From the &library") })
        {
            var k = key;
            fw.Add(new SettingsMenuItem(text, _settings.TownsFirmware == k || (k == "auto" && _settings.TownsFirmware == "builtin"), true,
                () => { _settings.TownsFirmware = k; ChangedTowns(true); }, Row: "towns-firmware"));
        }
        fw.Add(SettingsMenuItem.Separator);
        fw.Add(new SettingsMenuItem("Set the FM Towns &ROMs (folder or zip)…", Click: () => Run(async () =>
        {
            string? file = await _ui.PickFile("FM Towns ROMs (a zip, or one of the files: fmt_sys.rom, fmt_dos.rom, fmt_fnt.rom)", Types("ROM sets", "*.zip", "*.rom")).ConfigureAwait(true);
            if (file == null) return;
            string src = SetSource(file);
            if (TownsRoms.Read(src) == null)
            {
                _ui.Warn("FM Towns ROMs", "No system ROM (fmt_sys.rom, 256 KB), OS ROM (fmt_dos.rom, 512 KB) and font ROM (fmt_fnt.rom, 256 KB) were found there.");
                return;
            }
            _settings.TownsRoms = src;
            ChangedTowns(true);
        }), Row: "towns-roms"));
        fw.Add(new SettingsMenuItem("&Forget the ROMs", Click: () => { _settings.TownsRoms = ""; ChangedTowns(true); }, Row: "towns-forget"));
        return Menu(TownsText,
        [
            Menu("&Firmware", fw, "Fujitsu's ROMs from your files or the library. BeamRacer has no boot ROM of its own yet."),
            new SettingsMenuItem("&Mouse in pad port 2", _settings.TownsMouse, true, () => { _settings.TownsMouse = !_settings.TownsMouse; ChangedTowns(false); },
                Tip: "The Towns mouse in pad port 2: it follows your mouse while the keyboard is captured.", Row: "towns-mouse"),
        ]);
    }

    // ------------------------------------------------------------------ Atari computers

    public const string Atari8Text = "A&tari computers (400 / 800 / XL / XE)";

    /// <summary>The Atari computer settings on the host (the original ROMs are read from the settings when a game starts).</summary>
    static void ApplyAtari8(Settings s, EmulatorHost h)
    {
        h.A8ModelSetting = s.A8Model switch { "800" => AtariCore.Atari8Model.Atari800, "xe" => AtariCore.Atari8Model.Xe, _ => AtariCore.Atari8Model.Xl };
        h.A8PalSetting = s.A8Video switch { "pal" => true, "ntsc" => false, _ => null };
        h.A8PreferOriginal = s.A8Firmware != "builtin";
        string fw = s.A8Firmware;
        h.A8Roms = () => fw == "library" ? AtariCore.Atari8RomFiles.LibraryRoms() : AtariCore.Atari8RomFiles.Read(s.A8Roms) ?? AtariCore.Atari8RomFiles.LibraryRoms();
    }

    /// <summary>Emulation &gt; Atari computers: the model, the video standard, the operating system and the user's original ROMs,
    /// and the family's enhancements. A change re-inserts a running Atari computer game.</summary>
    public SettingsMenuItem Atari8()
    {
        void ChangedA8()
        {
            ApplyAtari8(_settings, _host);
            Changed(_host.A8Active);
        }
        List<SettingsMenuItem> Choices(string row, (string Key, string Text)[] choices, Func<string> get, Action<string> set)
        {
            var list = new List<SettingsMenuItem>();
            foreach (var (key, text) in choices)
            {
                var k = key;
                list.Add(new SettingsMenuItem(text, get() == k, true, () => { set(k); ChangedA8(); }, Row: row));
            }
            return list;
        }
        var fw = Choices("a8-os", [("auto", "&Automatic (your originals if set, else the library's, else built-in)"), ("builtin", "&Built-in (BeamRacer's own)"),
            ("library", "From the &library (the ROMs the library scan found)")], () => _settings.A8Firmware, k => _settings.A8Firmware = k);
        fw.Add(SettingsMenuItem.Separator);
        fw.Add(new SettingsMenuItem("Set the original &ROMs (zip, folder or file)…", Click: () => Run(async () =>
        {
            string? file = await _ui.PickFile("Atari OS (10 KB for the 400/800, 16 KB for the XL/XE) and BASIC (8 KB) ROMs: a zip, or one of the files",
                Types("ROMs", "*.zip", "*.rom", "*.bin")).ConfigureAwait(true);
            if (file == null) return;
            string src = SetSource(file);
            if (AtariCore.Atari8RomFiles.Read(src) == null)
            {
                _ui.Warn("Atari ROMs", "No OS ROM (10 KB or 16 KB) or BASIC ROM (8 KB) was found there.");
                return;
            }
            _settings.A8Roms = src;
            ChangedA8();
        }), Row: "a8-roms"));
        fw.Add(new SettingsMenuItem("&Forget the original ROMs", Click: () => { _settings.A8Roms = ""; ChangedA8(); }, Row: "a8-forget"));
        var items = new List<SettingsMenuItem>
        {
            Menu("&Model", Choices("a8-model", [("800", "&400 / 800"), ("xl", "&800XL"), ("xe", "&130XE")], () => _settings.A8Model, k => _settings.A8Model = k),
                "400 / 800 (48 KB), 800XL (64 KB) or 130XE (128 KB). Changing it restarts the game."),
            Menu("&Video standard", Choices("a8-video", [("auto", "&Auto (by the file name)"), ("ntsc", "&NTSC (60 Hz)"), ("pal", "&PAL (50 Hz)")], () => _settings.A8Video, k => _settings.A8Video = k),
                "Auto: PAL (50 Hz) in Europe, else NTSC (60 Hz). Changing it restarts the game."),
            Menu("&Operating system", fw, "BeamRacer's own OS (no BASIC), or Atari's original OS and BASIC from your files."),
            PortsMenu(ConsoleSystem.Atari8Bit),
        };
        items.AddRange(EnhancementItems(EnhancementFamily.Atari8));
        return Menu(Atari8Text, items);
    }

    // ------------------------------------------------------------------ at start

    /// <summary>
    /// Every setting of these menus on the host, before the first game (the Windows window does it as it builds each menu):
    /// run-ahead, the NES revisions and region, the Game Boy model and boot ROMs, the Super NES video standard and slot B, the
    /// Sega, Mega Drive, PC Engine, Commodore, MSX and FM Towns choices (the original ROMs are read from <paramref name="s"/>
    /// when a game starts), the Atari computers' model, video and OS, the Virtual Boy and 3-D glasses views, the Pokémon Mini rumble,
    /// the plugin platforms' settings and every family's enhancements.
    /// The firmware modes are <see cref="HostStartup.ApplyFirmwareChoices"/>'s.
    /// </summary>
    public static void ApplySettings(Settings s, EmulatorHost h)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(h);
        h.RunAhead = s.RunAhead = Math.Clamp(s.RunAhead, 0, 4);
        h.CpuRevisionSetting = NesCore.ConsoleRevisions.ParseCpu(s.CpuRevision);
        h.PpuRevisionSetting = NesCore.ConsoleRevisions.ParsePpu(s.PpuRevision);
        h.UseSuggestedRevisions = s.UseSuggestedRevisions;
        h.RegionSetting = NesCore.ConsoleRevisions.ParseRegion(s.ConsoleRegion);
        h.GbModelSetting = ParseGbModel(s.GameBoyModel);
        h.GbBootRomDmg = s.GameBoyBootRom.Length == 0 ? null : s.GameBoyBootRom;
        h.GbBootRomCgb = s.GameBoyColorBootRom.Length == 0 ? null : s.GameBoyColorBootRom;
        h.GbBootIntro = s.GameBoyBootIntro;
        h.SnesRegionSetting = ParseSnesRegion(s.SnesRegion);
        h.SufamiSlotBPath = s.SufamiSlotB.Length > 0 ? s.SufamiSlotB : null;
        ApplySega(s, h);
        h.SetVbDisplayMode(ParseVbDisplay(s.VbDisplay));
        h.SetGlassesView(ParseGlassesView(s.GlassesView));
        h.PmRumbleSetting = s.PmRumble;
        ApplyMegaDrive(s, h);
        ApplyPcEngine(s, h);
        ApplyCommodore(s, h);
        ApplyMsx(s, h);
        ApplyTowns(s, h);
        ApplyPs1(s, h); // SystemMenusModel.PlayStation.cs
        ApplyN64(s, h); // SystemMenusModel.Nintendo64.cs
        ApplySaturn(s, h); // SystemMenusModel.Saturn.cs
        ApplyPorts(s, h); // SystemMenusModel.Ports.cs
        ApplyAtari8(s, h);
        h.PlatformSettings = s.PlatformSettings;
        LoadEnhancements(s, h);
    }

    /// <summary>Every family's enhancements (Settings.Enhancements) as the host's set.</summary>
    public static void LoadEnhancements(Settings s, EmulatorHost h)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(h);
        var set = EnhancementSet.Empty;
        foreach (var f in EnhancementSet.All)
            set = set.With(f, Enhancements.Parse(s.Enhancements.GetValueOrDefault(EnhancementSet.Key(f))));
        h.EnhancementSettings = set;
    }
}
