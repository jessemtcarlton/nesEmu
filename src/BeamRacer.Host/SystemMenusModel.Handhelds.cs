using GbaCore;
using GbCore;
using NesCore.Systems;
using PmCore;
using SnesCore;

namespace NesEmu;

// Game Boy, Super NES, Game Boy Advance and Pokémon Mini settings (Emulation > Game Boy, Super NES, Game Boy Advance, Pokémon
// Mini): the model or video standard, the BIOS files, the Sufami Turbo's slot B and the rumble motor.
public sealed partial class SystemMenusModel
{
    public const string GameBoyText = "&Game Boy";
    public const string GameBoyTip = "Auto: Game Boy Color for games made for it, else the original. Changing it restarts.";

    /// <summary>The Game Boy model of a settings key.</summary>
    public static GbModel ParseGbModel(string key) => key switch { "dmg" => GbModel.Dmg, "cgb" => GbModel.Cgb, _ => GbModel.Auto };
    static string GbModelKey(GbModel m) => m switch { GbModel.Dmg => "dmg", GbModel.Cgb => "cgb", _ => "auto" };
    static string BootName(string path) => path.Length == 0 ? " (none)" : ": " + Path.GetFileName(path).Replace("&", "&&", StringComparison.Ordinal);

    /// <summary>Emulation &gt; Game Boy: which model runs Game Boy games, the boot intro and the optional boot ROMs, and the
    /// family's enhancements. A change re-inserts a running Game Boy game (the camera and tilt items are the app's own).</summary>
    public SettingsMenuItem GameBoy() => GameBoy(false);

    /// <summary>Emulation &gt; Game Boy with <see cref="SettingsMenuItem.AppItems"/> after the boot ROMs when <paramref name="appItems"/>
    /// (where the Windows app puts its camera and tilt items).</summary>
    public SettingsMenuItem GameBoy(bool appItems)
    {
        var items = new List<SettingsMenuItem>();
        foreach (var (m, name) in new[] { (GbModel.Auto, "&Auto (Game Boy Color for Color games)"), (GbModel.Dmg, "Game &Boy"), (GbModel.Cgb, "Game Boy &Color") })
        {
            var model = m;
            items.Add(new SettingsMenuItem(name, _host.GbModelSetting == model, true, () =>
            {
                _host.GbModelSetting = model; _settings.GameBoyModel = GbModelKey(model); Changed(_host.GbActive);
            }, Row: "gb-model"));
        }
        items.Add(SettingsMenuItem.Separator);
        void NoFiles(bool intro)
        {
            _settings.GameBoyBootRom = _settings.GameBoyColorBootRom = "";
            _host.GbBootRomDmg = _host.GbBootRomCgb = null;
            _settings.GameBoyBootIntro = _host.GbBootIntro = intro;
            Changed(_host.GbActive);
        }
        bool noFiles = _settings.GameBoyBootRom.Length == 0 && _settings.GameBoyColorBootRom.Length == 0;
        items.Add(new SettingsMenuItem("Start games &without a boot ROM", noFiles && !_settings.GameBoyBootIntro, true, () => NoFiles(false), Row: "gb-boot"));
        items.Add(new SettingsMenuItem("Start games with BeamRacer's own boot &intro", noFiles && _settings.GameBoyBootIntro, true, () => NoFiles(true),
            Tip: "A short BeamRacer start-up before each game; a boot ROM chosen below runs instead.", Row: "gb-boot"));
        items.Add(new SettingsMenuItem("Original Game Boy boot ROM" + BootName(_settings.GameBoyBootRom) + "…", Click: () => Run(() => PickBootRom(false)), Row: "gb-boot-dmg"));
        items.Add(new SettingsMenuItem("Original Game Boy Color boot ROM" + BootName(_settings.GameBoyColorBootRom) + "…", Click: () => Run(() => PickBootRom(true)), Row: "gb-boot-cgb"));
        if (appItems) items.Add(SettingsMenuItem.AppItems);
        items.AddRange(EnhancementItems(EnhancementFamily.GameBoy));
        return Menu(GameBoyText, items, GameBoyTip);
    }

    async Task PickBootRom(bool color)
    {
        string? file = await _ui.PickFile(color ? "Game Boy Color boot ROM (2304 bytes)" : "Game Boy boot ROM (256 bytes)",
            Types("Boot ROM", "*.bin", "*.rom", "*.gb", "*.gbc")).ConfigureAwait(true);
        if (file == null) return;
        long size;
        try { size = new FileInfo(file).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _ui.Warn(AppTitle, "Could not read the boot ROM:\n\n" + ex.Message); return; }
        if (size != (color ? 0x900 : 0x100))
        {
            _ui.Warn("BeamRacer - not a boot ROM", $"This file has {size} bytes; a {(color ? "Game Boy Color boot ROM has 2304" : "Game Boy boot ROM has 256")}.");
            return;
        }
        if (color) { _settings.GameBoyColorBootRom = file; _host.GbBootRomCgb = file; }
        else { _settings.GameBoyBootRom = file; _host.GbBootRomDmg = file; }
        Changed(_host.GbActive);
    }

    // ------------------------------------------------------------------ Super NES

    public const string SnesText = "&Super NES";
    public const string SnesTip = "Auto: the cartridge's own (PAL games at 50 Hz). Changing it restarts a running game.";

    /// <summary>The Super NES video standard of a settings key (true = PAL, null = the cartridge's).</summary>
    public static bool? ParseSnesRegion(string key) => key switch { "ntsc" => false, "pal" => true, _ => null };

    /// <summary>Emulation &gt; Super NES: the video standard, the Sufami Turbo / Satellaview BIOS, the Sufami Turbo's slot B, the
    /// sound interpolation and the family's enhancements. A change re-inserts a running Super NES game.</summary>
    public SettingsMenuItem SuperNes()
    {
        var items = new List<SettingsMenuItem>();
        foreach (var (key, name) in new[] { ("auto", "&Auto (the cartridge's region)"), ("ntsc", "&NTSC (60 Hz)"), ("pal", "&PAL (50 Hz)") })
        {
            var k = key;
            items.Add(new SettingsMenuItem(name, _settings.SnesRegion == k, true, () =>
            {
                _settings.SnesRegion = k;
                _host.SnesRegionSetting = ParseSnesRegion(k);
                Changed(_host.SnesActive);
            }, Row: "snes-region"));
        }
        items.Add(SettingsMenuItem.Separator);
        items.Add(SuperFxTimingMenu());
        items.Add(AddOnBios());
        items.Add(SlotB());
        items.Add(InterpolationMenu(() => _settings.SnesInterpolation, v => _settings.SnesInterpolation = v, "snes-interp"));
        items.Add(PortsMenu(NesCore.Systems.ConsoleSystem.SuperNes));
        items.AddRange(EnhancementItems(EnhancementFamily.SuperNes));
        return Menu(SnesText, items, SnesTip);
    }

    public const string SuperFxTimingText = "Super F&X timing";
    public const string SuperFxTimingTip = "How long Super FX loads and pixel writes take. Changing it restarts a running game.";

    /// <summary>The Super FX timing choices, in the order of <see cref="SnesCore.SuperFxTiming"/>.</summary>
    public static readonly string[] SuperFxTimingNames =
        ["Match &emulators (Mesen, bsnes)", "Match &documentation (Nintendo's manual)"];

    /// <summary>Super NES &gt; Super FX timing: as three other emulators measure, or as the SNES Development Manual gives it
    /// (docs/cleanroom/SNESCORE.md "Super FX timing against other emulators"). A change restarts a running Super FX game.</summary>
    SettingsMenuItem SuperFxTimingMenu()
    {
        var items = new List<SettingsMenuItem>();
        for (int i = 0; i < SuperFxTimingNames.Length; i++)
        {
            var t = (SnesCore.SuperFxTiming)i;
            items.Add(new SettingsMenuItem(SuperFxTimingNames[i], SnesCore.SnesSuperFx.DefaultTiming == t, true, () =>
            {
                SnesCore.SnesSuperFx.DefaultTiming = t;
                _settings.SnesSuperFxTiming = (int)t;
                Changed(_host.SnesActive && _host.Snes.SuperFx != null);
            }, Row: "snes-superfx"));
        }
        return Menu(SuperFxTimingText, items, SuperFxTimingTip);
    }

    /// <summary>Super NES &gt; Sufami Turbo / Satellaview BIOS: BeamRacer's built-in BIOS cartridges or the user's.</summary>
    SettingsMenuItem AddOnBios()
    {
        var items = new List<SettingsMenuItem>();
        void Set(SnesAddOnBiosMode m)
        {
            SnesAddOnBios.Mode = m;
            _settings.SnesAddOnBios = (int)m;
            Changed(_host.SnesActive && _host.Snes.AddOn != SnesAddOn.None);
        }
        foreach (var (text, mode) in new[] {
            ("&Automatic (the original if found, else built-in)", SnesAddOnBiosMode.Auto),
            ("B&uilt-in (BeamRacer's own)", SnesAddOnBiosMode.BuiltIn),
            ("&Original only", SnesAddOnBiosMode.Original) })
        {
            var m = mode;
            items.Add(new SettingsMenuItem(text, SnesAddOnBios.Mode == m, true, () => Set(m), Row: "snes-addon-bios"));
        }
        items.Add(LibraryChoice("From &library (the copy found in the library folders)", SnesAddOnBios.Mode == SnesAddOnBiosMode.Library, "snes-addon", () => Set(SnesAddOnBiosMode.Library), "snes-addon-bios"));
        items.Add(SettingsMenuItem.Separator);
        items.Add(new SettingsMenuItem("Set the &Sufami Turbo BIOS…", Click: () => Run(() => LocateAddOnBios(SnesAddOn.SufamiTurbo, false)), Row: "snes-addon-set-st"));
        items.Add(new SettingsMenuItem("Set the BS-&X BIOS…", Click: () => Run(() => LocateAddOnBios(SnesAddOn.Satellaview, false)), Row: "snes-addon-set-bsx"));
        return Menu("Sufami Turbo / Satellaview &BIOS", items, "Built-in starts at once; the original is needed for the Satellaview town and Sufami font.");
    }

    /// <summary>Asks for a Sufami Turbo or BS-X BIOS cartridge image and keeps a copy. <paramref name="required"/>: asked because
    /// "Original only" found none (says so first). True when one was installed.</summary>
    public Task<bool> LocateAddOnBios(SnesAddOn addOn, bool required)
    {
        string name = SnesAddOnBios.Name(addOn);
        return LocateFile(
            required ? $"The Sufami Turbo / Satellaview BIOS is set to \"Original only\", and no {name} BIOS was found.\n\n" +
                       "Select your copy of the BIOS cartridge now? It will be copied to:\n" + EmulatorHost.AddOnBiosPath(addOn) +
                       "\n\nTo use BeamRacer's built-in BIOS instead, choose Emulation > Super NES > Sufami Turbo / Satellaview BIOS > Built-in." : null,
            "BeamRacer - BIOS required", $"Locate the {name} BIOS cartridge", Types("Super NES ROM", "*.sfc", "*.smc", "*.bin"),
            file => { EmulatorHost.InstallAddOnBios(addOn, file); return $"{name} BIOS set: " + EmulatorHost.AddOnBiosPath(addOn); });
    }

    /// <summary>Super NES &gt; Sufami Turbo slot B: the second mini-cartridge games can link with.</summary>
    SettingsMenuItem SlotB()
    {
        string? path = _host.SufamiSlotBPath;
        return Menu("Sufami Turbo slot &B",
        [
            new SettingsMenuItem(path != null ? "In slot B: " + Path.GetFileNameWithoutExtension(path).Replace("&", "&&", StringComparison.Ordinal) : "Slot B is empty", Enabled: false),
            SettingsMenuItem.Separator,
            new SettingsMenuItem("&Choose a game…", Click: () => Run(async () =>
            {
                if (await _ui.PickFile("Sufami Turbo game for slot B", Types("Sufami Turbo", "*.st", "*.zip")).ConfigureAwait(true) is { } file) SetSlotB(file);
            }), Row: "snes-slotb"),
            new SettingsMenuItem("&Empty slot B", false, path != null, () => SetSlotB(null), Row: "snes-slotb-empty"),
        ], "A second Sufami Turbo game, for games that link (SD Gundam Generation). Off in netplay.");
    }

    void SetSlotB(string? path)
    {
        _host.SufamiSlotBPath = path;
        _settings.SufamiSlotB = path ?? "";
        Changed(_host.SnesActive && _host.Snes.AddOn == SnesAddOn.SufamiTurbo);
    }

    // ------------------------------------------------------------------ Game Boy Advance

    public const string GbaText = "Game Boy &Advance";

    /// <summary>Emulation &gt; Game Boy Advance: which BIOS runs the games (the built-in one, or the user's gba_bios.bin), and the
    /// family's enhancements.</summary>
    public SettingsMenuItem GameBoyAdvance()
    {
        var bios = new List<SettingsMenuItem>();
        void Set(GbaBiosMode m)
        {
            GbaBiosFile.Mode = m;
            _settings.GbaBios = (int)m;
            Changed(_host.GbaActive);
        }
        foreach (var (text, mode) in new[] {
            ("&Automatic (gba_bios.bin if found, else built-in)", GbaBiosMode.Auto),
            ("B&uilt-in (BeamRacer's own)", GbaBiosMode.BuiltIn),
            ("&Original gba_bios.bin only", GbaBiosMode.Original) })
        {
            var m = mode;
            bios.Add(new SettingsMenuItem(text, GbaBiosFile.Mode == m, true, () => Set(m), Row: "gba-bios"));
        }
        bios.Add(LibraryChoice("From &library (the copy found in the library folders)", GbaBiosFile.Mode == GbaBiosMode.Library, "gba", () => Set(GbaBiosMode.Library), "gba-bios"));
        bios.Add(SettingsMenuItem.Separator);
        bios.Add(new SettingsMenuItem("&Set gba_bios.bin…", Click: () => Run(() => LocateGbaBios(false)), Row: "gba-bios-set"));
        var items = new List<SettingsMenuItem> { Menu("&BIOS", bios) };
        items.AddRange(EnhancementItems(EnhancementFamily.GameBoyAdvance));
        return Menu(GbaText, items);
    }

    /// <summary>Asks for a Game Boy Advance BIOS file and keeps a copy as gba_bios.bin. <paramref name="required"/>: asked because
    /// "Original only" found none (says so first). True when one was installed.</summary>
    public Task<bool> LocateGbaBios(bool required) => LocateFile(
        required ? "The Game Boy Advance BIOS is set to \"Original gba_bios.bin only\", and gba_bios.bin (16 KB) was not found.\n\n" +
                   "Place gba_bios.bin next to BeamRacer, next to the game, or select it now. It will be copied to:\n" + EmulatorHost.GbaBiosPath +
                   "\n\nTo use BeamRacer's built-in BIOS instead, choose Emulation > Game Boy Advance > BIOS > Built-in.\n\nSelect the BIOS file now?" : null,
        "BeamRacer - Game Boy Advance BIOS required", "Locate the Game Boy Advance BIOS (gba_bios.bin)", Types("GBA BIOS", "*.bin", "*.rom", "*.gba"),
        file => { EmulatorHost.InstallGbaBios(file); return "Game Boy Advance BIOS set: " + EmulatorHost.GbaBiosPath; });

    // ------------------------------------------------------------------ Pokémon Mini

    public const string PmText = "&Pokémon Mini";

    /// <summary>Emulation &gt; Pokémon Mini: which BIOS runs the games (the built-in one, or the user's bios.min), the rumble motor
    /// on the controller, and the shake hotkey's key as a reminder.</summary>
    public SettingsMenuItem PokemonMini()
    {
        var bios = new List<SettingsMenuItem>();
        void Set(PmBiosMode m)
        {
            PmBios.Mode = m;
            _settings.PmBios = (int)m;
            Changed(_host.PmActive);
        }
        foreach (var (text, mode) in new[] {
            ("&Automatic (bios.min if found, else built-in)", PmBiosMode.Auto),
            ("B&uilt-in (BeamRacer's own)", PmBiosMode.BuiltIn),
            ("&Original bios.min only", PmBiosMode.Original) })
        {
            var m = mode;
            bios.Add(new SettingsMenuItem(text, PmBios.Mode == m, true, () => Set(m), Row: "pm-bios"));
        }
        bios.Add(LibraryChoice("From &library (the copy found in the library folders)", PmBios.Mode == PmBiosMode.Library, "pm", () => Set(PmBiosMode.Library), "pm-bios"));
        bios.Add(SettingsMenuItem.Separator);
        bios.Add(new SettingsMenuItem("&Set the BIOS file (bios.min)…", Click: () => Run(() => LocatePmBios(false)), Row: "pm-bios-set"));
        string key = _ui.HotkeyText(Hotkey.PokemonMiniShake);
        return Menu(PmText,
        [
            Menu("&BIOS", bios),
            new SettingsMenuItem("&Rumble on the controller", _settings.PmRumble, true, () =>
            {
                _settings.PmRumble = !_settings.PmRumble;
                _settings.Save();
                _host.PmRumbleSetting = _settings.PmRumble;
            }, Tip: "Rumble-motor games shake player 1's controller (Xbox-compatible and PlayStation).", Row: "pm-rumble"),
            new SettingsMenuItem((key.Length > 0 ? $"Shake (the shock sensor): hold {key}" : "Shake: not bound (Input > Controllers > Hotkeys)").Replace("&", "&&", StringComparison.Ordinal), Enabled: false),
        ]);
    }

    /// <summary>Asks for a Pokémon Mini BIOS file and keeps a copy as bios.min. <paramref name="required"/>: asked because
    /// "Original only" found none (says so first). True when one was installed.</summary>
    public Task<bool> LocatePmBios(bool required) => LocateFile(
        required ? "The Pokémon Mini BIOS is set to \"Original bios.min only\", and bios.min (4 KB) was not found.\n\n" +
                   "Place bios.min next to BeamRacer, next to the game, or select it now. It will be copied to:\n" + EmulatorHost.PmBiosPath +
                   "\n\nTo use BeamRacer's built-in BIOS instead, choose Emulation > Pokémon Mini > BIOS > Built-in.\n\nSelect the BIOS file now?" : null,
        "BeamRacer - Pokémon Mini BIOS required", "Locate the Pokémon Mini BIOS (bios.min)", Types("Pokémon Mini BIOS", "*.min", "*.bin"),
        file => { EmulatorHost.InstallPmBios(file); return "Pokémon Mini BIOS set: " + EmulatorHost.PmBiosPath; });
}
