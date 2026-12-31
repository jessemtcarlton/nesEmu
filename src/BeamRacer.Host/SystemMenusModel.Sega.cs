using MdCore;
using NesCore.Systems;

namespace NesEmu;

// Sega and NEC settings (Emulation > Master System / Game Gear, Mega Drive / Genesis, 32X, Sega CD, PC Engine / TurboGrafx-16):
// video standard and region, the pads, the Mega Drive's sound, the BIOS files and the Sega CD's RAM cartridge.
public sealed partial class SystemMenusModel
{
    public const string SegaText = "&Master System / Game Gear";

    /// <summary>The Sega 8-bit settings on the host.</summary>
    static void ApplySega(Settings s, EmulatorHost h)
    {
        h.SmsPalSetting = s.SmsVideo switch { "ntsc" => false, "pal" => true, _ => null };
        h.SmsJapanSetting = s.SmsRegion switch { "japan" => true, "export" => false, _ => null };
        h.SmsFmSetting = s.SmsFm;
        h.SmsPhaserSetting = s.SmsPhaser;
    }

    /// <summary>Emulation &gt; Master System / Game Gear: the video standard, the console's region, the FM unit, the Light Phaser and
    /// the family's enhancements. A change re-inserts a running SG-1000, Master System or Game Gear game (the Light Phaser does not).</summary>
    public SettingsMenuItem Sega8()
    {
        void Changed8()
        {
            ApplySega(_settings, _host);
            Changed(_host.SmsActive);
        }
        var video = new List<SettingsMenuItem>();
        foreach (var (key, name) in new[] { ("auto", "&Auto (by the game)"), ("ntsc", "&NTSC (60 Hz)"), ("pal", "&PAL (50 Hz)") })
        {
            var k = key;
            video.Add(new SettingsMenuItem(name, _settings.SmsVideo == k, true, () => { _settings.SmsVideo = k; Changed8(); }, Row: "sms-video"));
        }
        var region = new List<SettingsMenuItem>();
        foreach (var (key, name) in new[] { ("auto", "&Auto (by the game)"), ("japan", "&Japan"), ("export", "&Export (USA, Europe)") })
        {
            var k = key;
            region.Add(new SettingsMenuItem(name, _settings.SmsRegion == k, true, () => { _settings.SmsRegion = k; Changed8(); }, Row: "sms-region"));
        }
        var items = new List<SettingsMenuItem>
        {
            Menu("&Video standard", video, "Auto: PAL (50 Hz) in Europe, else NTSC (60 Hz). Changing it restarts the game."),
            Menu("&Console region", region, "Japanese or export; Auto: by the game's header and file name. Changing it restarts."),
            new("&FM sound unit", _settings.SmsFm, true, () => { _settings.SmsFm = !_settings.SmsFm; Changed8(); },
                Tip: "FM sound unit for Japanese Master Systems. Changing it restarts the game.", Row: "sms-fm"),
            new("&Light Phaser on port 1 (mouse)", _settings.SmsPhaser, true, () =>
            {
                _settings.SmsPhaser = !_settings.SmsPhaser;
                _host.SmsPhaserSetting = _settings.SmsPhaser;
                _settings.Save();
                _ui.RefreshPointer();
            }, Tip: "Light gun games: the mouse aims; left click fires, right click fires off-screen.", Row: "sms-phaser"),
            PortsMenu(ConsoleSystem.MasterSystem),
        };
        items.AddRange(EnhancementItems(EnhancementFamily.Sega8));
        return Menu(SegaText, items);
    }

    // ------------------------------------------------------------------ Mega Drive

    public const string MegaDriveText = "Mega &Drive / Genesis";

    /// <summary>The Mega Drive (and Sega CD) settings on the host.</summary>
    static void ApplyMegaDrive(Settings s, EmulatorHost h)
    {
        h.MdRegionSetting = s.MdRegion switch { "japan" => MdRegion.Japan, "usa" => MdRegion.Usa, "europe" => MdRegion.Europe, _ => null };
        h.MdSixButtonSetting = s.MdSixButton;
        h.MdLowPassSetting = s.MdLowPass;
        h.MdLadderSetting = s.MdLadder;
        h.McdCartRamSetting = s.McdCartRam;
    }

    /// <summary>Emulation &gt; Mega Drive / Genesis: the console's region and the pads (a change re-inserts a running game), the
    /// sound options (applied at once) and the family's enhancements.</summary>
    public SettingsMenuItem MegaDrive()
    {
        void ChangedMd(bool reload)
        {
            ApplyMegaDrive(_settings, _host);
            _settings.Save();
            if (!_host.MdActive) return;
            if (!reload) _host.ApplyMdSound();
            else Reinsert();
        }
        var region = new List<SettingsMenuItem>();
        foreach (var (key, name) in new[] { ("auto", "&Auto (by the game)"), ("usa", "&USA (Genesis, 60 Hz)"), ("japan", "&Japan (60 Hz)"), ("europe", "&Europe (50 Hz)") })
        {
            var k = key;
            region.Add(new SettingsMenuItem(name, _settings.MdRegion == k, true, () => { _settings.MdRegion = k; ChangedMd(true); }, Row: "md-region"));
        }
        var items = new List<SettingsMenuItem>
        {
            Menu("&Console", region, "Auto: the region the game allows, file name first. Changing it restarts the game."),
            new("&Six-button pads", _settings.MdSixButton, true, () => { _settings.MdSixButton = !_settings.MdSixButton; ChangedMd(true); },
                Tip: "Off: three-button pads, for games that misread six-button ones. Changing it restarts.", Row: "md-six"),
            SettingsMenuItem.Separator,
            new("&Low-pass filter (Model 1 sound)", _settings.MdLowPass, true, () => { _settings.MdLowPass = !_settings.MdLowPass; ChangedMd(false); },
                Tip: "The first model's output filter: softer sound, as the console played it. Off: full range.", Row: "md-lowpass"),
            new("&Ladder effect (Model 1 FM)", _settings.MdLadder, true, () => { _settings.MdLadder = !_settings.MdLadder; ChangedMd(false); },
                Tip: "The first model's FM distortion near silence, which some soundtracks' quiet notes rely on.", Row: "md-ladder"),
        };
        items.Add(SettingsMenuItem.Separator);
        items.Add(PortsMenu(ConsoleSystem.MegaDrive));
        items.AddRange(EnhancementItems(EnhancementFamily.MegaDrive));
        return Menu(MegaDriveText, items);
    }

    // ------------------------------------------------------------------ PC Engine

    public const string PcEngineText = "&PC Engine / TurboGrafx-16";

    static void ApplyPcEngine(Settings s, EmulatorHost h)
    {
        h.PceTurboGrafxSetting = s.PceRegion switch { "pce" => false, "tg16" => true, _ => null };
        h.PceMultitapSetting = s.PceMultitap;
        h.PceSixButtonSetting = s.PceSixButton;
    }

    /// <summary>Emulation &gt; PC Engine / TurboGrafx-16: the console (its region bit), the multitap and six-button pads (a change
    /// re-inserts a running game), and the family's enhancements.</summary>
    public SettingsMenuItem PcEngine()
    {
        void ChangedPce()
        {
            ApplyPcEngine(_settings, _host);
            Changed(_host.PceActive);
        }
        var region = new List<SettingsMenuItem>();
        foreach (var (key, name) in new[] { ("auto", "&Auto (by the game)"), ("pce", "&PC Engine (Japan)"), ("tg16", "&TurboGrafx-16 (USA)") })
        {
            var k = key;
            region.Add(new SettingsMenuItem(name, _settings.PceRegion == k, true, () => { _settings.PceRegion = k; ChangedPce(); }, Row: "pce-region"));
        }
        var items = new List<SettingsMenuItem>
        {
            Menu("&Console", region, "Auto: Japanese games on a PC Engine, others on a TurboGrafx-16. Changing it restarts."),
            new("&Multitap (5 players)", _settings.PceMultitap, true, () => { _settings.PceMultitap = !_settings.PceMultitap; ChangedPce(); },
                Tip: "TurboTap / MultiTap with five pads; players 2-5 need it. Changing it restarts the game.", Row: "pce-multitap"),
            new("&Six-button pads", _settings.PceSixButton, true, () => { _settings.PceSixButton = !_settings.PceSixButton; ChangedPce(); },
                Tip: "Avenue Pad 6 pads (buttons III-VI) for the games that use them. Off: two-button pads.", Row: "pce-six"),
            PortsMenu(ConsoleSystem.PcEngine),
        };
        items.AddRange(EnhancementItems(EnhancementFamily.PcEngine));
        return Menu(PcEngineText, items);
    }

    // ------------------------------------------------------------------ 32X

    public const string Mars32XText = "&32X";

    /// <summary>Emulation &gt; 32X: which boot ROMs run the games (BeamRacer's own, or the user's three files). The 32X's other
    /// settings are the Mega Drive's.</summary>
    public SettingsMenuItem Sega32X()
    {
        var bios = new List<SettingsMenuItem>();
        void Set(MarsBiosMode m)
        {
            MarsBiosFile.Mode = m;
            _settings.MarsBios = (int)m;
            Changed(_host.RunningSystem == ConsoleSystem.Sega32X);
        }
        foreach (var (text, mode) in new[] {
            ("&Automatic (the original files if found, else built-in)", MarsBiosMode.Auto),
            ("B&uilt-in (BeamRacer's own)", MarsBiosMode.BuiltIn),
            ("&Original files only", MarsBiosMode.Original) })
        {
            var m = mode;
            bios.Add(new SettingsMenuItem(text, MarsBiosFile.Mode == m, true, () => Set(m), Row: "32x-bios"));
        }
        bios.Add(LibraryChoice("From &library (all three files found in the library folders)", MarsBiosFile.Mode == MarsBiosMode.Library, "32x", () => Set(MarsBiosMode.Library), "32x-bios"));
        bios.Add(SettingsMenuItem.Separator);
        bios.Add(new SettingsMenuItem("&Set the 32X BIOS files…", Click: () => Run(() => LocateMarsBios(false)), Row: "32x-bios-set"));
        return Menu(Mars32XText, [Menu("&BIOS", bios)]);
    }

    /// <summary>Asks for the 32X BIOS files and keeps copies in the settings folder. <paramref name="required"/>: asked because
    /// "Original files only" found none (says so first). True when all three are there afterwards.</summary>
    public async Task<bool> LocateMarsBios(bool required)
    {
        if (required && !await _ui.Ask("BeamRacer - 32X BIOS required",
                "The 32X BIOS is set to \"Original files only\", and the three files (32X_G_BIOS.BIN, 32X_M_BIOS.BIN, 32X_S_BIOS.BIN) were not found.\n\n" +
                "Place them next to BeamRacer, next to the game, or select them now. They will be copied to:\n" + EmulatorHost.DataDir +
                "\n\nTo use BeamRacer's built-in BIOS instead, choose Emulation > 32X > BIOS > Built-in.\n\nSelect the BIOS files now?").ConfigureAwait(true))
            return false;
        var files = await _ui.PickFiles("Locate the 32X BIOS files (select all three)", Types("32X BIOS", "*.bin", "*.rom")).ConfigureAwait(true);
        if (files == null || files.Count == 0) return false;
        try
        {
            bool all = EmulatorHost.InstallMarsBios(files);
            _ui.Status(all ? "32X BIOS set: " + EmulatorHost.DataDir : "32X BIOS: some of the three files are still missing");
            return all;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _ui.Warn(AppTitle, ex.Message);
            return false;
        }
    }

    // ------------------------------------------------------------------ Sega CD

    public const string SegaCdText = "Sega &CD";
    static readonly (string Region, int Index)[] McdRegions = [("USA (Sega CD)", 1), ("Europe (Mega-CD)", 2), ("Japan (Mega-CD)", 0)];
    static readonly int[] McdCartSizes = [0, 8, 32, 128, 512];

    /// <summary>Emulation &gt; Sega CD: the BIOS (BeamRacer's own or the user's file for each region) and the RAM cartridge. The
    /// region and the pads are the Mega Drive's settings.</summary>
    public SettingsMenuItem SegaCd()
    {
        bool running = _host.RunningSystem == ConsoleSystem.SegaCd;
        var bios = new List<SettingsMenuItem>();
        void Set(McdBiosMode m)
        {
            McdBiosFile.Mode = m;
            _settings.McdBios = (int)m;
            Changed(running);
        }
        foreach (var (text, mode) in new[] {
            ("&Automatic (the original for the disc's region if found, else built-in)", McdBiosMode.Auto),
            ("B&uilt-in (BeamRacer's own)", McdBiosMode.BuiltIn),
            ("&Original files only", McdBiosMode.Original) })
        {
            var m = mode;
            bios.Add(new SettingsMenuItem(text, McdBiosFile.Mode == m, true, () => Set(m), Row: "scd-bios"));
        }
        bios.Add(LibraryChoice("From &library (the disc's region first)", McdBiosFile.Mode == McdBiosMode.Library, "segacd", () => Set(McdBiosMode.Library), "scd-bios"));
        bios.Add(SettingsMenuItem.Separator);
        foreach (var (region, index) in McdRegions)
        {
            int r = index;
            bios.Add(new SettingsMenuItem($"Set the {region} BIOS…", Click: () => Run(() => LocateMcdBios(false, null, r)), Row: "scd-bios-set-" + r.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        var cart = new List<SettingsMenuItem>();
        foreach (int kb in McdCartSizes)
        {
            int k = kb;
            cart.Add(new SettingsMenuItem(k == 0 ? "&None" : $"{k} KB", _settings.McdCartRam == k, true, () =>
            {
                _settings.McdCartRam = k;
                _host.McdCartRamSetting = k;
                Changed(running);
            }, Row: "scd-ram"));
        }
        return Menu(SegaCdText, [Menu("&BIOS", bios), Menu("&RAM cartridge", cart)]);
    }

    /// <summary>Asks for a Sega CD BIOS file (128 KB) and keeps a copy in the settings folder under the region's usual name
    /// (<paramref name="region"/>: 0 Japan, 1 USA, 2 Europe; -1 = USA). <paramref name="required"/>: asked because "Original files
    /// only" found none (<paramref name="why"/> says so first). True when one was installed.</summary>
    public Task<bool> LocateMcdBios(bool required, string? why, int region = -1)
    {
        int r = region < 0 ? 1 : region;
        return LocateFile(
            required ? (why ?? "No Sega CD BIOS was found.") + "\n\nThe Sega CD BIOS is set to \"Original files only\". Place the file (bios_CD_U.bin, bios_CD_E.bin or " +
                       "bios_CD_J.bin) next to BeamRacer, next to the disc, or select it now. It will be copied to:\n" + EmulatorHost.DataDir +
                       "\n\nTo use BeamRacer's built-in BIOS instead, choose Emulation > Sega CD > BIOS > Built-in.\n\nSelect a USA BIOS file now?" : null,
            "BeamRacer - Sega CD BIOS required", "Locate the Sega CD / Mega-CD BIOS (128 KB)", Types("Sega CD BIOS", "*.bin", "*.rom"),
            file =>
            {
                var data = File.ReadAllBytes(file);
                _ = McdBios.FromFile(data); // checks the size
                Directory.CreateDirectory(EmulatorHost.DataDir);
                string dest = Path.Combine(EmulatorHost.DataDir, McdBios.FileNames[r][0]);
                File.WriteAllBytes(dest, data);
                return "Sega CD BIOS set: " + dest;
            });
    }
}
