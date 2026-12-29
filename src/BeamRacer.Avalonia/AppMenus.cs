using NesCore.Achievements;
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
        file.Items.Add(BatteryMenu(c)); // AppMenus.Battery.cs
        file.Items.Add(AutoStatesMenu(c)); // AppMenus.Extras.cs
        file.Items.Add(MenuNode.Separator());
        file.Items.Add(new MenuNode { Text = "Screens_hot", Click = c.Screenshot, Enabled = Loaded, Shortcut = () => Key(Hotkey.Screenshot) });
        file.Items.Add(ScreenshotsFolderItem(c));
        file.Items.Add(MovieMenu(c));
        file.Items.Add(MenuNode.Separator());
        VideoItems(c, file); // AppMenus.Video.cs
        file.Items.Add(MenuNode.Separator());
        file.Items.Add(new MenuNode { Text = "E_xit", Click = c.Ui.Exit });

        var emu = new MenuNode { Text = "_Emulation" };
        emu.Items.Add(new MenuNode { Text = "_Pause", Click = c.TogglePause, Checked = () => host.Paused, Shortcut = () => Key(Hotkey.Pause) });
        emu.Items.Add(new MenuNode { Text = "_Frame advance", Click = c.FrameAdvance, Enabled = Loaded, Shortcut = () => Key(Hotkey.FrameAdvance) });
        emu.Items.Add(FrameRewindItem(c));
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
        speed.Items.Add(MenuNode.Separator());
        foreach (var n in SpeedExtras(c)) speed.Items.Add(n);
        emu.Items.Add(speed);
        emu.Items.Add(RunAheadMenu(c));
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
        emu.Items.Add(Toggle(c, "NES: emulate OAM corruption", SystemScope.Nes, x => x.EmulateOamCorruption, (x, v) => x.EmulateOamCorruption = v, (h, x) => h.EmulateOamCorruption = x.EmulateOamCorruption));
        emu.Items.Add(FdsBiosMenu(c)); // the Windows app has it in its Disk menu, which shows without a game too
        foreach (var n in SystemMenus(c)) emu.Items.Add(n); // AppMenus.Systems.cs: one submenu per system, as the Windows app
        emu.Items.Add(GameBoySensorsMenu(c));
        emu.Items.Add(new MenuNode { Text = "Game & Watch: _artwork folder…", Systems = SystemScope.GameAndWatch, Click = () => c.Ui.ChooseGwArtworkFolder() });
        emu.Items.Add(new MenuNode { Text = "Game & Watch: clear the artwork folder", Systems = SystemScope.GameAndWatch, Enabled = () => c.Session.Settings.GwArtworkFolder.Length > 0, Click = () => c.SetGwArtworkFolder("") });
        emu.Items.Add(Atari8Menu(c));
        emu.Items.Add(EnhancementMenu(c, EnhancementFamily.Atari8, "Atari computers", SystemScope.Atari8));

        var view = new MenuNode { Text = "_View" };
        view.Items.Add(FullscreenItem(c));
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
        view.Items.Add(LayersMenu(c)); // AppMenus.Layers.cs: the layer switches and the sprite limit
        view.Items.Add(new MenuNode { Text = "_Integer scaling", Checked = () => s.Settings.Display.IntegerScaling, Click = () => c.SetDisplay(d => d.IntegerScaling = !d.IntegerScaling) });
        var gbPalette = new MenuNode { Text = "Game Boy _colours", Systems = SystemScope.GameBoy };
        foreach (var (pal, name) in new[] { (GameBoyPalette.Greyscale, "Greyscale"), (GameBoyPalette.ClassicGreen, "Classic green") })
        {
            var p = pal;
            gbPalette.Items.Add(new MenuNode { Text = name, Systems = SystemScope.GameBoy, Checked = () => s.Settings.Display.GameBoyPalette == p,
                Click = () => { c.SetDisplay(d => d.GameBoyPalette = p); host.SetGbPalette(p == GameBoyPalette.ClassicGreen); } });
        }
        view.Items.Add(gbPalette);
        view.Items.Add(TvFrameMenu(c));
        view.Items.Add(new MenuNode { Text = DisplaySettingsModel.MenuText.Replace('&', '_'), Click = c.Ui.ShowDisplaySettings, Description = DisplaySettingsModel.MenuDescription });
        var renderer = new MenuNode { Text = "_Renderer" };
        renderer.Items.Add(new MenuNode { Text = "_GPU shaders (Skia, preview)", Checked = () => s.Settings.SkiaShaders, Click = () => c.SetRenderer(true),
            Description = "The Windows app's filter shaders, run by Skia on the GPU (the CPU filters without one)." });
        renderer.Items.Add(new MenuNode { Text = "_CPU filters", Checked = () => !s.Settings.SkiaShaders, Click = () => c.SetRenderer(false),
            Description = "The CPU filters, scaled by the window." });
        renderer.Items.Add(MenuNode.Separator());
        foreach (var (mode, name) in EmulatorHost.SyncChoices)
        {
            var m = mode;
            renderer.Items.Add(new MenuNode { Text = name, Checked = () => host.Sync == m, Click = () => c.SetSync(m),
                Enabled = () => m != EmulatorHost.SyncMode.Display || VBlankPresenter.Supported, DisabledReason = () => " - no display clock on this system yet" });
        }
        view.Items.Add(renderer);
        view.Items.Add(new MenuNode { Text = "Show _FPS", Checked = () => s.Settings.ShowFps, Click = c.ToggleFps, Description = "The frames per second in the picture's top-left corner." });
        view.Items.Add(OsdMenu(c));
        view.Items.Add(HdPackMenu(c));
        view.Items.Add(new MenuNode { Text = "_Slowdown indicator", Checked = () => s.Settings.ShowSlowdownIndicator,
            Click = () => c.Set(x => x.ShowSlowdownIndicator = !x.ShowSlowdownIndicator, (h, x) => h.ShowSlowdownIndicator = x.ShowSlowdownIndicator) });

        var input = InputMenu(c);

        var tools = new MenuNode { Text = "_Tools" };
        tools.Items.Add(new MenuNode
        {
            Text = "_Lua Script Window…", Click = () => c.Ui.ShowTool(ToolWindow.Lua), Shortcut = () => "Ctrl+L", Enabled = () => !host.Hardcore,
            DisabledReason = () => " - off in hardcore mode", Description = LuaScriptModel.MenuTip,
        });
        tools.Items.Add(new MenuNode { Text = "Run a _Lua script…", Click = c.Ui.OpenLuaDialog, Enabled = () => !host.Hardcore });
        tools.Items.Add(new MenuNode { Text = "_Restart the Lua script", Click = c.RestartLua, Enabled = () => c.LuaPath != null && !host.Hardcore });
        tools.Items.Add(new MenuNode { Text = "_Stop the Lua script", Click = c.StopLua, Enabled = () => host.Lua.Running });
        tools.Items.Add(MenuNode.Separator());
        foreach (var item in CheatTools(c)) tools.Items.Add(item); // AppMenus.Tools.cs
        tools.Items.Add(MenuNode.Separator());
        tools.Items.Add(AchievementsMenu(c));

        var help = new MenuNode { Text = "_Help" };
        help.Items.Add(new MenuNode { Text = "BeamRacer _help…", Click = () => c.Ui.ShowHelp(""), Shortcut = () => "F1" }); // HelpWindow.cs, offline
        foreach (var n in HelpExtras(c)) help.Items.Add(n);
        help.Items.Add(new MenuNode { Text = "_About BeamRacer", Click = () => c.Ui.Status($"{NesCore.BuildInfo.Line}, cross-platform preview on {Environment.OSVersion.Platform}, {s.Host.AudioInfo}") });
        return [file, emu, MediaMenu(c), view, input, tools, DebugMenu(c), NetplayMenu(c), help];
    }

    /// <summary>View &gt; TV frame: the styles, the glass, and the handheld games' own frame (shell colour, backlight), as the
    /// Windows app's; the frame is drawn with the CRT filter (and the handhelds' with scanlines or a video signal).</summary>
    static MenuNode TvFrameMenu(AppCommands c)
    {
        var s = c.Session.Settings;
        var tv = new MenuNode { Text = "_TV frame" };
        foreach (var style in Enum.GetValues<TvFrameStyle>())
        {
            var st = style;
            if (st == TvFrameStyle.HandheldBrick) tv.Items.Add(MenuNode.Separator()); // the handhelds can frame a home console too
            tv.Items.Add(new MenuNode { Text = TvFrame.Name(st), Checked = () => s.Display.TvFrame == st, Click = () => c.SetDisplay(d => d.TvFrame = st) });
        }
        tv.Items.Add(MenuNode.Separator());
        tv.Items.Add(new MenuNode { Text = "_Glass over the picture (off = pure pixels)", Checked = () => s.Display.TvGlass, Click = () => c.SetDisplay(d => d.TvGlass = !d.TvGlass) });
        var handheld = new MenuNode { Text = "_Handheld games (Game Boy, Color, Advance)", Systems = SystemScope.GameBoyHandhelds };
        foreach (var choice in Enum.GetValues<HandheldFrameChoice>())
        {
            var ch = choice;
            handheld.Items.Add(new MenuNode { Text = SystemFrames.ChoiceNames[(int)ch], Systems = SystemScope.GameBoyHandhelds, Checked = () => s.Display.HandheldFrame == ch, Click = () => c.SetDisplay(d => d.HandheldFrame = ch) });
        }
        handheld.Items.Add(MenuNode.Separator());
        var shell = new MenuNode { Text = "_Shell colour (pocket and wide)", Systems = SystemScope.GameBoyHandhelds };
        foreach (var colour in Enum.GetValues<HandheldShell>())
        {
            var sh = colour;
            shell.Items.Add(new MenuNode { Text = SystemFrames.ShellNames[(int)sh], Systems = SystemScope.GameBoyHandhelds, Checked = () => s.Display.HandheldShell == sh, Click = () => c.SetDisplay(d => d.HandheldShell = sh) });
        }
        handheld.Items.Add(shell);
        handheld.Items.Add(new MenuNode { Text = "_Backlit screen (pocket and wide handhelds)", Systems = SystemScope.GameBoyHandhelds, Checked = () => s.Display.HandheldBacklight, Click = () => c.SetDisplay(d => d.HandheldBacklight = !d.HandheldBacklight) });
        tv.Items.Add(handheld);
        return tv;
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
        input.Items.Add(new MenuNode { Text = "Datach _barcode…", Systems = SystemScope.Nes, Click = c.Ui.ShowBarcode, Enabled = () => host.HasBarcodeReader,
            DisabledReason = () => "Only Datach games have a barcode reader.",
            Description = "Type or pick a barcode number and swipe it through the Datach reader." });
        foreach (var n in FamilyBasicItems(c)) input.Items.Add(n); // AppMenus.Keyboard.cs
        foreach (var n in KeyboardMenuItems(c)) input.Items.Add(n);
        input.Items.Add(MenuNode.Separator());
        var turbo = new MenuNode { Text = "_Turbo rate" };
        foreach (int hz in InputSetup.TurboRates)
        {
            int r = hz;
            turbo.Items.Add(new MenuNode { Text = r + " presses / second", Checked = () => s.TurboRate == r, Click = () => c.SetTurbo(r) });
        }
        input.Items.Add(turbo);
        input.Items.Add(AutofireMenu(c));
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
    /// <summary>Tools &gt; RetroAchievements, as the Windows app's (popups show in the game window; no Windows notifications).</summary>
    static MenuNode AchievementsMenu(AppCommands c)
    {
        var h = c.Session.Host;
        bool On() => h.Achievements?.IsLoggedIn == true;
        const string Off = " - RetroAchievements is not available";
        var ra = new MenuNode { Text = "Retro_Achievements", LiveText = () => On() ? "Retro_Achievements: " + h.Achievements!.User!.Replace("_", "__", StringComparison.Ordinal) : "Retro_Achievements" };
        ra.Items.Add(new MenuNode { Text = "Not logged in", LiveText = () => AchievementTexts.UserLine(h.Achievements).Replace("_", "__", StringComparison.Ordinal), Enabled = () => false });
        ra.Items.Add(new MenuNode { Text = "_Log in…", LiveText = () => On() ? "_Log out" : "_Log in…", Click = c.RaLogInOut, Enabled = () => h.Achievements != null,
            Description = "Log in to RetroAchievements, or log out (the saved login is forgotten)." });
        ra.Items.Add(new MenuNode { Text = "_Switch user…", Click = c.RaSwitchUser, Enabled = On, DisabledReason = () => " - not logged in",
            Description = "Log out and log in as someone else." });
        ra.Items.Add(new MenuNode { Text = "Your _profile on RetroAchievements.org", Click = () => c.RaOpen(h.Achievements?.ProfileUrl), Enabled = On, DisabledReason = () => " - not logged in" });
        ra.Items.Add(new MenuNode { Text = "_Game page on RetroAchievements.org", Click = () => c.RaOpen(RaLinks.Game(h.Achievements?.GameId ?? 0)),
            Enabled = () => (h.Achievements?.GameId ?? 0) != 0, DisabledReason = () => " - no game with achievements is running" });
        ra.Items.Add(MenuNode.Separator());
        ra.Items.Add(new MenuNode { Text = "_Hardcore mode", Checked = () => c.Session.Settings.RaHardcore, Click = c.RaToggleHardcore, Enabled = () => h.Achievements != null, DisabledReason = () => Off,
            Description = "Unlocks count as hardcore; loading states, rewind, cheats and the debugger are off." });
        var notify = new MenuNode { Text = AchievementToasts.MenuText.Replace('&', '_') };
        for (int i = 0; i < AchievementToasts.Choices.Length; i++)
        {
            int mode = i;
            notify.Items.Add(new MenuNode { Text = AchievementToasts.Choices[i].Replace('&', '_'), Checked = () => c.Toasts.Mode == mode, Click = () => c.RaSetNotify(mode),
                Enabled = () => AchievementToasts.Offered || mode == NesEmu.Settings.RaNotifyInGame, DisabledReason = () => " - " + AchievementToasts.NotWindows,
                Description = mode == 0 ? AchievementToasts.WindowsTip : null });
        }
        notify.Items.Add(MenuNode.Separator());
        notify.Items.Add(new MenuNode { Text = AchievementToasts.UnregisterText.Replace('&', '_'), Click = c.RaRemoveToastRegistration, Enabled = AchievementToasts.IsRegistered,
            DisabledReason = () => " - " + (AchievementToasts.Offered ? AchievementToasts.NothingRegistered : AchievementToasts.NotWindows), Description = AchievementToasts.UnregisterTip });
        ra.Items.Add(notify);
        ra.Items.Add(MenuNode.Separator());
        ra.Items.Add(new MenuNode { Text = "_Achievements & leaderboards…", Click = c.Ui.ShowAchievements, Enabled = () => h.Achievements != null, DisabledReason = () => Off,
            Description = "This game's achievements and leaderboards, and your RetroAchievements login." });
        return ra;
    }

    /// <summary>Emulation &gt; Game Boy: camera and tilt, as the Windows app's Game Boy menu (the shared GbSensorsModel's texts).</summary>
    static MenuNode GameBoySensorsMenu(AppCommands c)
    {
        var p = c.Session.Settings.GameBoySensors;
        static string U(string t) => t.Replace('&', '_');
        var m = new MenuNode { Text = "Game Boy: camera and _tilt", Systems = SystemScope.GameBoy };
        var camera = new MenuNode { Text = U(GbSensorsModel.CameraMenu), Systems = SystemScope.GameBoy, Description = GbSensorsModel.CameraTip };
        camera.Items.Add(new MenuNode { Text = U(GbSensorsModel.WebcamItem), Checked = () => p.CameraSource == "camera", Click = () => c.SetCameraSource("camera"),
            Enabled = () => OperatingSystem.IsWindows(), DisabledReason = () => " - " + GbSensorsModel.NoWebcamHere });
        camera.Items.Add(new MenuNode { Text = "_Picture file…", Label = () => U(c.Sensors.PictureItem), Checked = () => p.CameraSource == "image", Click = c.PickCameraImage });
        camera.Items.Add(new MenuNode { Text = U(GbSensorsModel.PatternItem), Checked = () => p.CameraSource == "pattern", Click = () => c.SetCameraSource("pattern") });
        camera.Items.Add(MenuNode.Separator());
        camera.Items.Add(new MenuNode
        {
            Text = "Webcam _device", LiveText = () => U(GbSensorsModel.DevicesText(GbSensorsModel.Webcams())),
            Dynamic = () =>
            {
                var list = GbSensorsModel.Webcams();
                return list.Count < 2 ? [] : list.Select(d => new MenuNode { Text = d.Name.Replace("_", "__", StringComparison.Ordinal), Checked = () => c.Sensors.IsDevice(d, list), Click = () => c.SetCameraDevice(d.Id) });
            },
        });
        camera.Items.Add(new MenuNode { Text = U(GbSensorsModel.MirrorItem), Checked = () => p.CameraMirror, Click = c.ToggleCameraMirror });
        camera.Items.Add(new MenuNode { Text = U(GbSensorsModel.ReleaseItem), Checked = () => p.ReleaseCameraWhenMinimised, Click = c.ToggleCameraRelease });
        m.Items.Add(camera);
        m.Items.Add(new MenuNode { Text = U(GbSensorsModel.TiltItem), Systems = SystemScope.GameBoy, Click = c.Ui.ShowTiltControls, Description = GbSensorsModel.TiltTip });
        m.Items.Add(new MenuNode { Text = U(GbSensorsModel.MotionItem), Systems = SystemScope.GameBoy, Checked = () => p.TiltControllerMotion, Click = c.ToggleTiltMotion, Description = GbSensorsModel.MotionTip });
        m.Items.Add(new MenuNode { Text = U(GbSensorsModel.LevelItem), Systems = SystemScope.GameBoy, Click = () => c.Session.Host.PadMotion.RequestLevel(), Description = "Hold the controller the way you want to play, then choose this." });
        return m;
    }

    /// <summary>View > HD pack (NES, Super NES, Game Boy), on the shared HdPackModel as the Windows app's: use packs, a pack chosen
    /// for this game, forget it, the active pack's line, the HdPacks folder, Record HD pack and its scale.</summary>
    static MenuNode HdPackMenu(AppCommands c)
    {
        var h = c.Session.Host;
        var s = c.Session.Settings;
        static string U(string t) => t.Replace('&', '_');
        var m = new MenuNode { Text = U(HdPackModel.MenuText), Systems = HdPackModel.Scope, Description = "Replacement graphics for the game's tiles (HD packs)." };
        m.Items.Add(new MenuNode { Text = U(HdPackModel.UseText), Checked = () => s.UseHdPacks, Click = () => c.Ui.Status(HdPackModel.SetUse(h, s, !s.UseHdPacks)), Description = HdPackModel.UseTip });
        m.Items.Add(new MenuNode
        {
            Text = U(HdPackModel.LoadText), Enabled = () => h.IsLoaded, DisabledReason = () => " - open a game first", Description = HdPackModel.LoadTip,
            Click = async () =>
            {
                if (await c.Ui.PickFile(HdPackModel.PickTitle, [HdPackModel.PickType, ("All files", ["*.*"])], null).ConfigureAwait(true) is { } picked)
                    c.Ui.Status(HdPackModel.Choose(h, s, picked));
            },
        });
        m.Items.Add(new MenuNode { Text = U(HdPackModel.ForgetText), Enabled = () => HdPackModel.HasChoice(h, s), Click = () => c.Ui.Status(HdPackModel.Forget(h, s)) });
        m.Items.Add(MenuNode.Separator());
        m.Items.Add(new MenuNode { Text = "No HD pack active", LiveText = () => HdPackModel.Info(h), Enabled = () => false });
        m.Items.Add(new MenuNode { Text = U(HdPackModel.FolderText), Click = () => { if (HdPackModel.EnsureFolder() is { } dir) c.Ui.OpenFolder(dir); }, Description = "Show the folder HD packs are looked for in first." });
        m.Items.Add(MenuNode.Separator());
        m.Items.Add(new MenuNode
        {
            Text = U(HdPackModel.RecordText), LiveText = () => U(HdPackModel.RecordLabel(h)), Enabled = () => h.HdRecordSupported,
            DisabledReason = () => " - open a game first", Description = HdPackModel.RecordTip,
            Click = () => c.Ui.Status(HdPackModel.ToggleRecord(h, s)),
        });
        var scale = new MenuNode { Text = U(HdPackModel.ScaleText), Enabled = () => !h.RecordingHdPack, Description = HdPackModel.ScaleTip };
        foreach (int k in HdPackModel.RecordScales)
            scale.Items.Add(new MenuNode { Text = $"{k}x", Checked = () => s.HdRecordScale == k, Click = () => c.Ui.Status(HdPackModel.SetRecordScale(s, k)) });
        m.Items.Add(scale);
        return m;
    }

    /// <summary>Media: the running game's drives (MediaMenuModel, shared with the Windows app's Media and Disk menus), and the
    /// Famicom Disk System's sides first, which the Windows app has in its NES Disk menu. Shown while the game has either.</summary>
    static MenuNode MediaMenu(AppCommands c)
    {
        var h = c.Session.Host;
        // the model's & before an access key becomes Avalonia's _ (a name's own _ doubled, its doubled & single)
        static string U(string t) => t.Replace("_", "__", StringComparison.Ordinal).Replace("&&", "\0", StringComparison.Ordinal).Replace('&', '_').Replace("\0", "&", StringComparison.Ordinal);
        static MenuNode Node(MediaMenuItem it)
        {
            if (it.IsSeparator) return MenuNode.Separator();
            bool on = it.Checked, enabled = it.Enabled;
            var n = new MenuNode { Text = U(it.Text), Click = it.Click, Checked = on ? () => true : null, Enabled = () => enabled };
            if (it.Items != null) foreach (var sub in it.Items) n.Items.Add(Node(sub));
            return n;
        }
        async void Revert(int slot)
        {
            if (MediaMenuModel.RevertRefusal(h) is { } no) { c.Ui.Status(no); return; }
            if (MediaMenuModel.RevertQuestion(h, slot) is { } q && await c.Ui.Ask(MediaMenuModel.RevertTitle, q).ConfigureAwait(true)) c.Ui.Status(MediaMenuModel.Revert(h, slot));
        }
        IEnumerable<MenuNode> Items()
        {
            var list = new List<MenuNode>();
            if (h.DiskSides > 0)
            {
                foreach (var it in MediaMenuModel.Fds(h)) list.Add(Node(it));
                list[^1] = new MenuNode { Text = list[^1].Text, Click = list[^1].Click, Enabled = list[^1].Enabled, Shortcut = () => c.Session.Map.HotkeyText(Hotkey.SwitchDiskSide) is { Length: > 0 } k ? k : null };
                list.Add(MenuNode.Separator());
                list.Add(FdsBiosMenu(c));
            }
            var bay = MediaMenuModel.Bay(h, c.Ui.Status, Revert);
            if (list.Count > 0 && bay.Count > 0) list.Add(MenuNode.Separator());
            list.AddRange(bay.Select(Node));
            return list;
        }
        return new MenuNode
        {
            Text = "_Media", Dynamic = Items, FillOnOpen = true, Visible = () => h.MediaBay != null || h.DiskSides > 0, Description = MediaMenuModel.MenuTip,
        };
    }

    /// <summary>Netplay, as the Windows app's menu.</summary>
    static MenuNode NetplayMenu(AppCommands c)
    {
        var h = c.Session.Host;
        var m = new MenuNode { Text = "_Netplay" };
        m.Items.Add(new MenuNode { Text = "_Host game…", Click = () => c.Ui.ShowNetplay(true), Enabled = () => !h.NetplayActive && h.IsLoaded,
            DisabledReason = () => h.NetplayActive ? " - a session is running" : " - open a game first",
            Description = "Play this game with others over the network; you are player 1." });
        m.Items.Add(new MenuNode { Text = "_Join game…", Click = () => c.Ui.ShowNetplay(false), Enabled = () => !h.NetplayActive, DisabledReason = () => " - a session is running",
            Description = "Join a game someone hosts; your copy is found in the library or recent games." });
        m.Items.Add(new MenuNode { Text = "_Disconnect", Click = c.DisconnectNetplay, Enabled = () => h.NetplayActive, DisabledReason = () => " - not in netplay" });
        m.Items.Add(MenuNode.Separator());
        var speed = new MenuNode { Text = "Session s_peed", Description = "Every player runs at this speed (the music keeps its pitch); only the host sets it." };
        foreach (int pct in NetplayDialog.SessionSpeeds)
        {
            int p = pct;
            speed.Items.Add(new MenuNode { Text = p + "%", Click = () => c.SetSessionSpeed(p), Checked = () => h.Netplay?.SpeedPercent == p,
                Enabled = () => NetplayDialog.SessionSpeedBlock(h.Netplay, p).Length == 0, DisabledReason = () => NetplayDialog.SessionSpeedBlock(h.Netplay, p) });
        }
        m.Items.Add(speed);
        m.Items.Add(new MenuNode { Text = "_Statistics…", Click = c.Ui.ShowNetplayStats, Description = "Ping, input delay, rollbacks and sync of the running session." });
        m.Items.Add(MenuNode.Separator());
        m.Items.Add(new MenuNode { Text = "Allow sending _games to players (host)", Checked = () => c.Session.Settings.NetplayRomSending, Click = c.ToggleNetplayRomSending,
            Description = "Offer the game to players who lack it; you confirm each time that you may share it." });
        m.Items.Add(new MenuNode { Text = "Game _names from No-Intro DATs…", Click = c.ChooseNetplayDatFolder,
            Description = "A folder of No-Intro .dat files: netplay names games by them." });
        return m;
    }

    static string? MenuKey(AppCommands c, Hotkey h) { string t = c.Session.Map.HotkeyText(h); return t.Length > 0 ? t : null; }

    /// <summary>File &gt; Movie, as the Windows app's (no TAS editor or .bk2 export yet).</summary>
    static MenuNode MovieMenu(AppCommands c)
    {
        var h = c.Session.Host;
        string Why() => !h.IsLoaded ? " - open a game first" : h.Netplay != null ? " - not during netplay" : "";
        var m = new MenuNode { Text = "_Movie" };
        m.Items.Add(new MenuNode { Text = "Record from _power on…", Click = () => c.RecordMovie(true), Enabled = () => c.CanUseMovies, DisabledReason = Why,
            Description = "Record your input from a fresh power on, to a BeamRacer movie (.nesmov)." });
        m.Items.Add(new MenuNode { Text = "Record from _now…", Click = () => c.RecordMovie(false), Enabled = () => c.CanUseMovies, DisabledReason = Why,
            Description = "Record your input from the current moment (the movie starts with a save state)." });
        m.Items.Add(new MenuNode { Text = "_Play (.nesmov / FCEUX .fm2 / BizHawk .bk2)…", Click = c.PlayMovie, Enabled = () => c.CanUseMovies, DisabledReason = Why,
            Description = "Play a recorded movie: the game follows its input frame by frame." });
        m.Items.Add(new MenuNode { Text = "Play from s_tart", Click = c.PlayMovieFromStart, Enabled = () => h.Movies.Movie != null && h.Netplay == null,
            DisabledReason = () => h.Netplay != null ? " - not during netplay" : " - no movie recorded or played yet", Shortcut = () => MenuKey(c, Hotkey.PlayMovieFromStart),
            Description = "Play the last movie again from its first frame." });
        m.Items.Add(new MenuNode { Text = "_Stop", Click = c.StopMovie, Enabled = () => h.Movies.Active, DisabledReason = () => " - no movie is playing or recording" });
        m.Items.Add(new MenuNode { Text = "_Read-only (playback never records over the movie)", Checked = () => h.Movies.ReadOnly, Click = c.ToggleMovieReadOnly,
            Shortcut = () => MenuKey(c, Hotkey.ToggleReadOnly) });
        m.Items.Add(MenuNode.Separator());
        m.Items.Add(new MenuNode { Text = "_Export last movie as FCEUX .fm2…", Click = c.ExportFm2, Enabled = () => h.Movies.Movie != null && !h.Movies.Active,
            DisabledReason = () => h.Movies.Active ? " - stop the movie first" : " - no movie recorded yet" });
        return m;
    }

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
        void Change(Enhancements e) => SetEnhancements(c, family, e);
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

    /// <summary>Saves and applies a family's enhancement set.</summary>
    static void SetEnhancements(AppCommands c, EnhancementFamily family, Enhancements e) => c.Set(x =>
    {
        string text = e.ToText();
        if (text.Length == 0) x.Enhancements.Remove(EnhancementSet.Key(family));
        else x.Enhancements[EnhancementSet.Key(family)] = text;
    }, (h, _) => h.EnhancementSettings = h.EnhancementSettings.With(family, e));

    static MenuNode Toggle(AppCommands c, string text, ConsoleSystem[] systems, Func<Settings, bool> get, Action<Settings, bool> set, Action<EmulatorHost, Settings> apply) =>
        new() { Text = text, Systems = systems, Checked = () => get(c.Session.Settings), Click = () => c.Set(x => set(x, !get(x)), apply) };
}
