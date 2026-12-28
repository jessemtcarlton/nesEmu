using NesCore.Display;
using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The main window's menus as data (<see cref="MenuNode"/>). System-specific items carry the families of
/// <see cref="SystemScope"/>, so they show only while one of those systems runs, as in the Windows app's menus.
/// </summary>
static partial class AppMenus
{
    public static List<MenuNode> Build(AppCommands c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var s = c.Session;
        var host = s.Host;
        string? Key(Hotkey h) { string t = s.Map.HotkeyText(h); return t.Length > 0 ? t : null; }
        bool Loaded() => host.IsLoaded;

        var file = new MenuNode { Text = "_File" };
        file.Items.Add(new MenuNode { Text = "_Open game…", Click = () => c.Ui.OpenGameDialog(), Shortcut = () => "Ctrl+O", Description = "Open a game, a disc image or a music file." });
        file.Items.Add(new MenuNode { Text = "Open an Atari computer _cartridge (.rom / .bin)…", Click = () => c.Ui.OpenGameDialog(ConsoleSystem.Atari8Bit) });
        file.Items.Add(new MenuNode { Text = "_Patch", Dynamic = () => PatchItems(c) });
        file.Items.Add(new MenuNode { Text = "_Library…", Click = () => c.Ui.ShowLibrary(), Shortcut = () => "Ctrl+Shift+O", Description = "Your games by system, with favourites, recent games and box art." });
        file.Items.Add(new MenuNode { Text = "_Recent games", Dynamic = () => RecentItems(c) });
        file.Items.Add(new MenuNode { Text = "_Close game", Click = () => c.CloseGame(), Enabled = Loaded, Shortcut = () => Key(Hotkey.CloseGame) });
        file.Items.Add(MenuNode.Separator());
        file.Items.Add(new MenuNode { Text = "_Save state", Click = c.SaveState, Enabled = Loaded, Shortcut = () => Key(Hotkey.SaveState) });
        file.Items.Add(new MenuNode { Text = "L_oad state", Click = c.LoadState, Enabled = Loaded, Shortcut = () => Key(Hotkey.LoadState) });
        var slots = new MenuNode { Text = "State s_lot" };
        for (int i = 0; i < 10; i++)
        {
            int slot = i;
            slots.Items.Add(new MenuNode { Text = "Slot " + slot, Click = () => c.SelectSlot(slot), Checked = () => s.Slot == slot });
        }
        file.Items.Add(slots);
        file.Items.Add(new MenuNode { Text = "Load the _auto state", Click = c.LoadAutoState, Enabled = Loaded, Shortcut = () => Key(Hotkey.LoadAutoState) });
        file.Items.Add(new MenuNode { Text = "Auto state when a game _closes", Checked = () => s.Settings.AutoStateOnClose,
            Click = () => c.Set(x => x.AutoStateOnClose = !x.AutoStateOnClose, (h, x) => h.AutoStateOnClose = x.AutoStateOnClose) });
        file.Items.Add(MenuNode.Separator());
        file.Items.Add(new MenuNode { Text = "Screens_hot", Click = c.Screenshot, Enabled = Loaded, Shortcut = () => Key(Hotkey.Screenshot) });
        file.Items.Add(MenuNode.Separator());
        file.Items.Add(new MenuNode { Text = "E_xit", Click = c.Ui.Exit });

        var emu = new MenuNode { Text = "_Emulation" };
        emu.Items.Add(new MenuNode { Text = "_Pause", Click = c.TogglePause, Checked = () => host.Paused, Shortcut = () => Key(Hotkey.Pause) });
        emu.Items.Add(new MenuNode { Text = "_Frame advance", Click = c.FrameAdvance, Enabled = Loaded, Shortcut = () => Key(Hotkey.FrameAdvance) });
        emu.Items.Add(new MenuNode { Text = "_Reset", Click = c.Reset, Enabled = Loaded, Shortcut = () => Key(Hotkey.Reset) });
        emu.Items.Add(new MenuNode { Text = "Power c_ycle", Click = c.PowerCycle, Enabled = Loaded, Shortcut = () => Key(Hotkey.PowerCycle) });
        emu.Items.Add(MenuNode.Separator());
        emu.Items.Add(new MenuNode { Text = "Fast _forward", Click = c.ToggleFastForward, Checked = () => host.FastForwardLocked, Shortcut = () => Key(Hotkey.ToggleFastForward) });
        emu.Items.Add(new MenuNode { Text = "_Slow motion", Click = c.ToggleSlowMotion, Checked = () => host.SpeedPercent is > 0 and < 100, Shortcut = () => Key(Hotkey.ToggleSlowMotion) });
        var speed = new MenuNode { Text = "Spee_d" };
        foreach (int p in new[] { 25, 50, 75, 100, 150, 200, 300, 0 })
        {
            int pct = p;
            speed.Items.Add(new MenuNode { Text = pct == 0 ? "Unlimited" : pct + "%", Click = () => c.SetSpeed(pct), Checked = () => host.SpeedPercent == pct });
        }
        emu.Items.Add(speed);
        emu.Items.Add(new MenuNode { Text = "Re_wind (hold the rewind key)", Checked = () => s.Settings.RewindEnabled,
            Click = () => c.Set(x => x.RewindEnabled = !x.RewindEnabled, (h, x) => h.RewindEnabled = x.RewindEnabled) });
        emu.Items.Add(RewindMenu(c));
        emu.Items.Add(new MenuNode
        {
            Text = "S_ound",
            Items =
            {
                new MenuNode { Text = "_Stereo", Checked = () => s.Settings.StereoAudio, Click = () => c.Set(x => x.StereoAudio = true, (h, x) => h.StereoAudio = x.StereoAudio),
                    Description = "Game Boy, Super NES and GBA sound with its left and right as the console made them." },
                new MenuNode { Text = "_Mono (one speaker)", Checked = () => !s.Settings.StereoAudio, Click = () => c.Set(x => x.StereoAudio = false, (h, x) => h.StereoAudio = x.StereoAudio),
                    Description = "Left and right mixed to the middle: nothing is lost on a single speaker." },
            },
        });
        emu.Items.Add(new MenuNode { Text = "Run 50 Hz games at 60 Hz", Checked = () => s.Settings.Pal60,
            Click = () => c.Set(x => x.Pal60 = !x.Pal60, (h, x) => h.Pal60 = x.Pal60) });
        emu.Items.Add(MenuNode.Separator());
        emu.Items.Add(Toggle(c, "NES: _remove the sprite limit", SystemScope.Nes, x => x.RemoveSpriteLimit, (x, v) => x.RemoveSpriteLimit = v, (h, x) => h.RemoveSpriteLimit = x.RemoveSpriteLimit));
        emu.Items.Add(Toggle(c, "NES: emulate OAM corruption", SystemScope.Nes, x => x.EmulateOamCorruption, (x, v) => x.EmulateOamCorruption = v, (h, x) => h.EmulateOamCorruption = x.EmulateOamCorruption));
        emu.Items.Add(Toggle(c, "Game Boy: boot intro", SystemScope.GameBoy, x => x.GameBoyBootIntro, (x, v) => x.GameBoyBootIntro = v, (h, x) => h.GbBootIntro = x.GameBoyBootIntro));
        emu.Items.Add(Toggle(c, "Master System: FM sound unit", SystemScope.Sega8, x => x.SmsFm, (x, v) => x.SmsFm = v, (h, x) => h.SmsFmSetting = x.SmsFm));
        emu.Items.Add(Toggle(c, "Master System: Light Phaser", SystemScope.Sega8, x => x.SmsPhaser, (x, v) => x.SmsPhaser = v, (h, x) => { h.SmsPhaserSetting = x.SmsPhaser; c.RefreshPointer(); }));
        emu.Items.Add(Toggle(c, "Mega Drive: six-button pad", SystemScope.MegaDrive, x => x.MdSixButton, (x, v) => x.MdSixButton = v, (h, x) => h.MdSixButtonSetting = x.MdSixButton));
        emu.Items.Add(Toggle(c, "Mega Drive: low-pass filter", SystemScope.MegaDrive, x => x.MdLowPass, (x, v) => x.MdLowPass = v, (h, x) => h.MdLowPassSetting = x.MdLowPass));
        emu.Items.Add(Toggle(c, "PC Engine: six-button pad", SystemScope.PcEngine, x => x.PceSixButton, (x, v) => x.PceSixButton = v, (h, x) => h.PceSixButtonSetting = x.PceSixButton));
        emu.Items.Add(Toggle(c, "PC Engine: multitap", SystemScope.PcEngine, x => x.PceMultitap, (x, v) => x.PceMultitap = v, (h, x) => h.PceMultitapSetting = x.PceMultitap));
        emu.Items.Add(Toggle(c, "Pokémon Mini: rumble", SystemScope.PokemonMini, x => x.PmRumble, (x, v) => x.PmRumble = v, (h, x) => h.PmRumbleSetting = x.PmRumble));
        emu.Items.Add(new MenuNode { Text = "Game & Watch: _artwork folder…", Systems = SystemScope.GameAndWatch, Click = () => c.Ui.ChooseGwArtworkFolder() });
        emu.Items.Add(new MenuNode { Text = "Game & Watch: clear the artwork folder", Systems = SystemScope.GameAndWatch, Enabled = () => c.Session.Settings.GwArtworkFolder.Length > 0, Click = () => c.SetGwArtworkFolder("") });
        emu.Items.Add(Toggle(c, "C64: swap joysticks", [ConsoleSystem.Commodore64], x => x.C64SwapJoysticks, (x, v) => x.C64SwapJoysticks = v, (h, x) => h.C64SwapJoysticksSetting = x.C64SwapJoysticks));
        emu.Items.Add(Toggle(c, "MSX: FM-PAC sound", SystemScope.Msx, x => x.MsxFm, (x, v) => x.MsxFm = v, (h, x) => h.MsxFmSetting = x.MsxFm));
        emu.Items.Add(Toggle(c, "MSX: mouse", SystemScope.Msx, x => x.MsxMouse, (x, v) => x.MsxMouse = v, (h, x) => h.MsxMouseSetting = x.MsxMouse));
        emu.Items.Add(Atari8Menu(c));
        emu.Items.Add(MenuNode.Separator());
        foreach (var (family, name, systems) in new (EnhancementFamily, string, ConsoleSystem[])[]
                 {
                     (EnhancementFamily.Sega8, "Master System / Game Gear", SystemScope.Sega8), (EnhancementFamily.MegaDrive, "Mega Drive", SystemScope.MegaDrive),
                     (EnhancementFamily.PcEngine, "PC Engine", SystemScope.PcEngine), (EnhancementFamily.GameBoy, "Game Boy", SystemScope.GameBoy),
                     (EnhancementFamily.SuperNes, "Super NES", SystemScope.SuperNes), (EnhancementFamily.GameBoyAdvance, "Game Boy Advance", SystemScope.GameBoyAdvance),
                     (EnhancementFamily.Msx, "MSX", SystemScope.Msx), (EnhancementFamily.Atari8, "Atari computers", SystemScope.Atari8),
                 })
            emu.Items.Add(EnhancementMenu(c, family, name, systems));

        var view = new MenuNode { Text = "_View" };
        var filter = new MenuNode { Text = "_Filter" };
        foreach (var (mode, name) in new[] { (FilterMode.Nearest, "Nearest"), (FilterMode.Smooth, "Smooth"), (FilterMode.SharpBilinear, "Sharp bilinear"),
                     (FilterMode.Scanlines, "Scanlines"), (FilterMode.Crt, "CRT") })
        {
            var m = mode;
            filter.Items.Add(new MenuNode { Text = name, Click = () => c.SetDisplay(d => d.Filter = m), Checked = () => s.Settings.Display.Filter == m });
        }
        view.Items.Add(filter);
        // the cable before the screen: any signal goes with any filter (composite with scanlines or CRT)
        var signal = new MenuNode { Text = "_Video signal" };
        foreach (var (mode, name) in new[] { (SignalMode.Rgb, "RGB"), (SignalMode.SVideo, "S-Video"), (SignalMode.Composite, "Composite"), (SignalMode.Rf, "RF") })
        {
            var m = mode;
            signal.Items.Add(new MenuNode { Text = name, Click = () => c.SetDisplay(d => d.Signal = m), Checked = () => s.Settings.Display.Signal == m });
        }
        view.Items.Add(signal);
        var aspect = new MenuNode { Text = "_Aspect" };
        foreach (var (mode, name) in new[] { (AspectMode.Ntsc87, "The console's pixel shape"), (AspectMode.Square, "Square pixels"), (AspectMode.Stretch43, "Stretch to 4:3") })
        {
            var m = mode;
            aspect.Items.Add(new MenuNode { Text = name, Click = () => c.SetDisplay(d => d.Aspect = m), Checked = () => s.Settings.Display.Aspect == m });
        }
        view.Items.Add(aspect);
        view.Items.Add(new MenuNode { Text = "_Integer scaling", Checked = () => s.Settings.Display.IntegerScaling, Click = () => c.SetDisplay(d => d.IntegerScaling = !d.IntegerScaling) });
        var gbPalette = new MenuNode { Text = "Game Boy _colours", Systems = SystemScope.GameBoy };
        foreach (var (pal, name) in new[] { (GameBoyPalette.Greyscale, "Greyscale"), (GameBoyPalette.ClassicGreen, "Classic green") })
        {
            var p = pal;
            gbPalette.Items.Add(new MenuNode { Text = name, Systems = SystemScope.GameBoy, Checked = () => s.Settings.Display.GameBoyPalette == p,
                Click = () => { c.SetDisplay(d => d.GameBoyPalette = p); host.SetGbPalette(p == GameBoyPalette.ClassicGreen); } });
        }
        view.Items.Add(gbPalette);
        view.Items.Add(new MenuNode { Text = "Show _FPS", Checked = () => s.Settings.ShowFps, Click = c.ToggleFps, Description = "The frames per second in the picture's top-left corner." });
        view.Items.Add(OsdMenu(c));
        view.Items.Add(new MenuNode { Text = "_Slowdown indicator", Checked = () => s.Settings.ShowSlowdownIndicator,
            Click = () => c.Set(x => x.ShowSlowdownIndicator = !x.ShowSlowdownIndicator, (h, x) => h.ShowSlowdownIndicator = x.ShowSlowdownIndicator) });

        var input = InputMenu(c);

        var tools = new MenuNode { Text = "_Tools" };
        tools.Items.Add(new MenuNode { Text = "Run a _Lua script…", Click = c.Ui.OpenLuaDialog, Enabled = () => !host.Hardcore });
        tools.Items.Add(new MenuNode { Text = "_Restart the Lua script", Click = c.RestartLua, Enabled = () => c.LuaPath != null && !host.Hardcore });
        tools.Items.Add(new MenuNode { Text = "_Stop the Lua script", Click = c.StopLua, Enabled = () => host.Lua.Running });

        var help = new MenuNode { Text = "_Help" };
        help.Items.Add(new MenuNode { Text = "BeamRacer _help…", Click = () => c.Ui.ShowHelp(""), Shortcut = () => "F1" }); // HelpWindow.cs, offline
        help.Items.Add(new MenuNode { Text = "_About BeamRacer", Click = () => c.Ui.Status($"{NesCore.BuildInfo.Line}, cross-platform preview on {Environment.OSVersion.Platform}, {s.Host.AudioInfo}") });
        return [file, emu, view, input, tools, help];
    }

    /// <summary>Input: the NES's devices (ports, expansion port, Four Score, auto-select) and the turbo rate, as the Windows app's Input menu.</summary>
    static MenuNode InputMenu(AppCommands c)
    {
        var host = c.Session.Host;
        var s = c.Session.Settings;
        var input = new MenuNode { Text = "_Input" };
        input.Items.Add(new MenuNode { Text = "_Controllers, buttons & hotkeys…", Click = c.Ui.ShowControllers,
            Description = "Which device drives each player, every button and hotkey, live." });
        input.Items.Add(MenuNode.Separator());
        for (int port = 0; port < 2; port++)
        {
            int pt = port;
            var sub = new MenuNode { Text = "Port _" + (port + 1), Systems = SystemScope.Nes };
            for (int d = 0; d < InputSetup.DeviceNames.Length; d++)
            {
                var dev = (NesCore.PortDevice)d;
                sub.Items.Add(new MenuNode
                {
                    Text = InputSetup.DeviceNames[d], Systems = SystemScope.Nes, Click = () => c.SetPortDevice(pt, dev),
                    Checked = () => !host.Nes.InputConfig.FourScore && (pt == 0 ? host.Nes.InputConfig.Port1 : host.Nes.InputConfig.Port2) == dev,
                });
            }
            input.Items.Add(sub);
        }
        var exp = new MenuNode { Text = "_Expansion port (Famicom)", Systems = SystemScope.Nes };
        foreach (var (dev, name) in InputSetup.ExpansionNames)
        {
            var e = dev;
            exp.Items.Add(new MenuNode { Text = name, Systems = SystemScope.Nes, Click = () => c.SetExpansion(e), Checked = () => host.Nes.InputConfig.Expansion == e });
        }
        input.Items.Add(exp);
        input.Items.Add(new MenuNode { Text = "_Four Score (4 players, NES)", Systems = SystemScope.Nes, Checked = () => host.Nes.InputConfig.FourScore, Click = c.ToggleFourScore,
            Description = "Four controllers on the NES through the Four Score adapter." });
        input.Items.Add(new MenuNode { Text = "_Auto-select devices for known games", Systems = SystemScope.Nes, Checked = () => s.AutoDevices,
            Click = () => c.Set(x => x.AutoDevices = !x.AutoDevices), Description = "Plugs in the Zapper, Power Pad or keyboard a game needs when it opens." });
        input.Items.Add(MenuNode.Separator());
        var turbo = new MenuNode { Text = "_Turbo rate" };
        foreach (int hz in InputSetup.TurboRates)
        {
            int r = hz;
            turbo.Items.Add(new MenuNode { Text = r + " presses / second", Checked = () => s.TurboRate == r, Click = () => c.SetTurbo(r) });
        }
        input.Items.Add(turbo);
        return input;
    }

    /// <summary>View &gt; On-screen display: the counters, the input display and its look, as the Windows app's MainForm.Tas.cs.</summary>
    static MenuNode OsdMenu(AppCommands c)
    {
        var s = c.Session;
        string? Key(Hotkey h) { string t = s.Map.HotkeyText(h); return t.Length > 0 ? t : null; }
        var m = new MenuNode { Text = "On-screen _display" };
        foreach (var (item, text, key, desc) in new[]
                 {
                     (NesCore.OsdItems.FrameCounter, "_Frame counter", Hotkey.ToggleFrameCounter, "The frame number of the game or movie."),
                     (NesCore.OsdItems.LagCounter, "_Lag counter (red on a lag frame)", Hotkey.ToggleLagCounter, "Frames in which the game did not read its controllers."),
                     (NesCore.OsdItems.InputDisplay, "_Input display", Hotkey.ToggleInputDisplay, "The buttons held each frame, as text or a controller drawing."),
                     (NesCore.OsdItems.Rerecords, "_Rerecord count", Hotkey.ToggleRerecordCount, "How many times the movie went back to record again."),
                     (NesCore.OsdItems.MovieMode, "_Movie mode (REC / PLAY RO / RW)", Hotkey.ToggleMovieMode, "Whether a movie records, plays read-only or plays read-write."),
                 })
        {
            var i = item;
            var h = key;
            m.Items.Add(new MenuNode { Text = text, Checked = () => (s.Osd & i) != 0, Click = () => c.ToggleOsd(i), Shortcut = () => Key(h), Description = desc });
        }
        var look = new MenuNode { Text = "Input display _look" };
        MenuNode Choice(string text, Func<NesCore.InputDisplayOptions, bool> on, Func<NesCore.InputDisplayOptions, NesCore.InputDisplayOptions> change) =>
            new() { Text = text, Checked = () => on(s.Settings.InputDisplay), Click = () => c.SetInputDisplay(change(s.Settings.InputDisplay)) };
        look.Items.Add(Choice("_Text (button names)", o => o.Mode == NesCore.InputDisplayMode.Text, o => o with { Mode = NesCore.InputDisplayMode.Text }));
        var diagram = Choice("_Diagram (controller drawing)", o => o.Mode == NesCore.InputDisplayMode.Diagram, o => o with { Mode = NesCore.InputDisplayMode.Diagram });
        look.Items.Add(new MenuNode { Text = diagram.Text, Checked = diagram.Checked, Click = diagram.Click, Shortcut = () => Key(Hotkey.ToggleInputDisplayMode) });
        look.Items.Add(MenuNode.Separator());
        var corner = new MenuNode { Text = "_Corner" };
        foreach (var (k, text) in new[] { (NesCore.InputDisplayCorner.TopLeft, "Top _left"), (NesCore.InputDisplayCorner.TopRight, "Top _right"), (NesCore.InputDisplayCorner.BottomLeft, "_Bottom left"), (NesCore.InputDisplayCorner.BottomRight, "Bottom ri_ght") })
        {
            var v = k;
            corner.Items.Add(Choice(text, o => o.Corner == v, o => o with { Corner = v }));
        }
        var size = new MenuNode { Text = "_Size" };
        foreach (var (z, text) in new[] { (NesCore.InputDisplaySize.Small, "_Small"), (NesCore.InputDisplaySize.Medium, "_Medium"), (NesCore.InputDisplaySize.Large, "_Large") })
        {
            var v = z;
            size.Items.Add(Choice(text, o => o.Size == v, o => o with { Size = v }));
        }
        var opacity = new MenuNode { Text = "_Opacity" };
        foreach (int p in new[] { 100, 75, 50, 25 })
        {
            int v = p;
            opacity.Items.Add(Choice(v + "%", o => o.Opacity == v, o => o with { Opacity = v }));
        }
        var players = new MenuNode { Text = "_Players" };
        for (int i = 0; i < 5; i++) // five: the PC Engine's multitap
        {
            int bit = 1 << i;
            players.Items.Add(Choice("Player _" + (i + 1), o => (o.Players & bit) != 0, o => o with { Players = (o.Players ^ bit) == 0 ? o.Players : o.Players ^ bit })); // one stays on
        }
        look.Items.Add(corner);
        look.Items.Add(size);
        look.Items.Add(opacity);
        look.Items.Add(players);
        m.Items.Add(look);
        return m;
    }

    /// <summary>File &gt; Recent games: the last ten games (a patched game by its name), 1-9 as access keys, then Clear the list.</summary>
    static List<MenuNode> RecentItems(AppCommands c)
    {
        var list = new List<MenuNode>();
        int n = 0;
        foreach (var (rom, patch, label, exists) in c.RecentGames())
        {
            string r = rom;
            string? p = patch;
            n++;
            list.Add(new MenuNode
            {
                Text = (n <= 9 ? "_" + n + " " : "") + label.Replace("_", "__", StringComparison.Ordinal) + (exists ? "" : " - missing"),
                Enabled = () => exists, Click = () => c.OpenGame(r, null, p),
                Description = Clip(p == null ? r : Path.GetFileName(r) + " patched with " + Path.GetFileName(p)),
            });
        }
        if (list.Count > 0)
        {
            list.Add(MenuNode.Separator());
            list.Add(new MenuNode { Text = "_Clear the list", Click = c.ClearRecent, Description = "Forgets the recent games; the files stay where they are." });
        }
        return list;
    }

    /// <summary>A path cut to a menu description's length (the start dropped: the file name matters most).</summary>
    static string Clip(string path) => path.Length <= 90 ? path : "…" + path[^89..];

    /// <summary>File &gt; Patch: apply a patch (or open a game with one), remove it, the remembered patches of the running game.</summary>
    static List<MenuNode> PatchItems(AppCommands c)
    {
        var host = c.Session.Host;
        bool loaded = c.CanPatch;
        var list = new List<MenuNode>
        {
            new()
            {
                Text = loaded ? "_Apply a patch…" : "Open a game with a _patch…", Click = () => _ = c.ApplyPatchDialog(),
                Description = loaded ? "Play this game with an IPS, UPS or BPS patch; it keeps its own saves." : "Choose the game, then the patch (IPS, UPS or BPS).",
            },
            new()
            {
                Text = "_Remove the patch" + (host.PatchPath != null ? " (" + Path.GetFileName(host.PatchPath).Replace("_", "__", StringComparison.Ordinal) + ")" : loaded ? " - no patch applied" : " - open a game first"),
                Enabled = () => loaded && host.PatchPath != null, Click = () => _ = c.RemovePatch(),
                Description = "Restarts the game without its patch, with the unpatched game's saves.",
            },
        };
        var known = c.RememberedPatches();
        if (known.Count > 0)
        {
            list.Add(MenuNode.Separator());
            list.Add(new MenuNode { Text = "Remembered patches of this game:", Enabled = () => false });
            foreach (var (g, current, exists) in known)
            {
                string patch = g.Patch;
                list.Add(new MenuNode
                {
                    Text = g.Name.Replace("_", "__", StringComparison.Ordinal) + (exists ? "" : " - patch missing"), Checked = () => current, Enabled = () => exists,
                    Click = () => { if (!current) _ = c.ApplyPatch(patch); }, Description = Clip(patch),
                });
            }
        }
        list.Add(MenuNode.Separator());
        list.Add(new MenuNode { Text = "Tip: drop a patch file on the window to apply it", Enabled = () => false });
        return list;
    }

    /// <summary>Emulation &gt; Atari computers: model, video standard and OS, as the Windows app's MainForm.Atari8.cs (choosing the
    /// original ROM files is not in this app yet: a path set in the Windows app applies).</summary>
    static MenuNode Atari8Menu(AppCommands c)
    {
        var s = c.Session.Settings;
        var menu = new MenuNode { Text = "A_tari computers (400 / 800 / XL / XE)", Systems = SystemScope.Atari8 };
        MenuNode Sub(string text, (string Key, string Text)[] choices, Func<string> get, Action<Settings, string> set)
        {
            var sub = new MenuNode { Text = text, Systems = SystemScope.Atari8 };
            foreach (var (key, label) in choices)
            {
                string k = key;
                sub.Items.Add(new MenuNode { Text = label, Systems = SystemScope.Atari8, Checked = () => get() == k, Click = () => c.SetAtari8(x => set(x, k)) });
            }
            return sub;
        }
        menu.Items.Add(Sub("_Model", [("800", "_400 / 800"), ("xl", "_800XL"), ("xe", "_130XE")], () => s.A8Model, (x, v) => x.A8Model = v));
        menu.Items.Add(Sub("_Video standard", [("auto", "_Auto (by the file name)"), ("ntsc", "_NTSC (60 Hz)"), ("pal", "_PAL (50 Hz)")], () => s.A8Video, (x, v) => x.A8Video = v));
        menu.Items.Add(Sub("_Operating system", [("auto", "_Automatic (your originals if set, else the library's, else built-in)"), ("builtin", "_Built-in (BeamRacer's own)"),
            ("library", "From the _library (the ROMs the library scan found)")], () => s.A8Firmware, (x, v) => x.A8Firmware = v));
        return menu;
    }

    /// <summary>Emulation &gt; "&lt;system&gt;: enhancements": the family's sprite limit, overclock and colour correction, as the Windows
    /// app's MainForm.Enhancements.cs (the same settings, Settings.Enhancements; the host applies them, EnhancementGate).</summary>
    static MenuNode EnhancementMenu(AppCommands c, EnhancementFamily family, string name, ConsoleSystem[] systems)
    {
        var host = c.Session.Host;
        var offered = EnhancementSet.OfferedBy(family);
        Enhancements Now() => host.EnhancementSettings[family];
        void Change(Enhancements e) => c.Set(x =>
        {
            string text = e.ToText();
            if (text.Length == 0) x.Enhancements.Remove(EnhancementSet.Key(family));
            else x.Enhancements[EnhancementSet.Key(family)] = text;
        }, (h, _) => h.EnhancementSettings = h.EnhancementSettings.With(family, e));
        var menu = new MenuNode { Text = name + ": enhancements", Systems = systems };
        if ((offered & EnhancementKinds.NoSpriteLimit) != 0)
            menu.Items.Add(new MenuNode { Text = "Remove sprite _limit (less flicker)", Systems = systems, Checked = () => Now().NoSpriteLimit,
                Enabled = () => !host.NetplayActive && !host.Movies.Active, Click = () => Change(Now() with { NoSpriteLimit = !Now().NoSpriteLimit }) });
        var oc = new MenuNode { Text = "_Overclock CPU (reduce slowdown; off in hardcore mode)", Systems = systems };
        foreach (int p in Enhancements.OverclockSteps)
        {
            int percent = p;
            oc.Items.Add(new MenuNode { Text = percent == 0 ? "Off (the real console)" : $"+{percent}% CPU time", Systems = systems, Checked = () => Now().Overclock == percent,
                Enabled = () => !host.NetplayActive && !host.Movies.Active && !host.Hardcore, Click = () => Change(Now() with { Overclock = percent }) });
        }
        menu.Items.Add(oc);
        if ((offered & EnhancementKinds.ColourCorrection) != 0)
            menu.Items.Add(new MenuNode { Text = "_Colour correction (LCD colours)", Systems = systems, Checked = () => Now().ColourCorrection,
                Click = () => Change(Now() with { ColourCorrection = !Now().ColourCorrection }) });
        return menu;
    }

    static MenuNode Toggle(AppCommands c, string text, ConsoleSystem[] systems, Func<Settings, bool> get, Action<Settings, bool> set, Action<EmulatorHost, Settings> apply) =>
        new() { Text = text, Systems = systems, Checked = () => get(c.Session.Settings), Click = () => c.Set(x => set(x, !get(x)), apply) };
}
