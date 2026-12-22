using GbaCore;

namespace NesEmu;

// Super NES, Game Boy Advance, Sega 8-bit, Mega Drive, Virtual Boy and Pokémon Mini settings in the main window (Emulation > Super
// NES, Emulation > Game Boy Advance, Emulation > Master System / Game Gear, Emulation > Mega Drive / Genesis, Emulation > Virtual
// Boy, Emulation > Pokémon Mini), and the messages for games those cores cannot run.
public sealed partial class MainForm
{
    /// <summary>Emulation &gt; Super NES: the video standard. A change re-inserts a running Super NES game.</summary>
    ToolStripMenuItem BuildSnesMenu()
    {
        Host.SnesRegionSetting = ParseSnesRegion(_settings.SnesRegion);
        var menu = new ToolStripMenuItem("&Super NES")
        {
            ToolTipText = "The video standard Super NES games run on. Auto = the one the cartridge was made for (PAL games at 50 Hz).\n"
                + "Changing it power-cycles a running Super NES game.",
        };
        var items = new List<(string Key, ToolStripMenuItem Item)>();
        foreach (var (key, name) in new[] { ("auto", "&Auto (the cartridge's region)"), ("ntsc", "&NTSC (60 Hz)"), ("pal", "&PAL (50 Hz)") })
        {
            var k = key;
            var it = new ToolStripMenuItem(name, null, (_, _) =>
            {
                _settings.SnesRegion = k;
                Host.SnesRegionSetting = ParseSnesRegion(k);
                _settings.Save();
                if (Host.SnesActive && Host.ApplyConsoleSettings()) UpdateSystemUi();
            });
            items.Add((k, it));
            menu.DropDownItems.Add(it);
        }
        menu.DropDownOpening += (_, _) => { foreach (var (k, it) in items) it.Checked = k == _settings.SnesRegion; };
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(BuildAddOnBiosMenu());
        menu.DropDownItems.Add(BuildSlotBMenu());
        AddEnhancementItems(menu, NesCore.Systems.EnhancementFamily.SuperNes); // MainForm.Enhancements.cs
        return menu;
    }

    /// <summary>Emulation &gt; Super NES &gt; Sufami Turbo / Satellaview BIOS: BeamRacer's built-in BIOS cartridges or the user's.</summary>
    ToolStripMenuItem BuildAddOnBiosMenu()
    {
        var bios = new ToolStripMenuItem("Sufami Turbo / Satellaview &BIOS")
        {
            ToolTipText = "The BIOS cartridge Sufami Turbo (.st) and Satellaview (.bs) games run through.\n"
                + "Built-in: BeamRacer's own, which starts the game at once. Original: your copy of the cartridge (the Satellaview's\n"
                + "town and the Sufami Turbo's text font need it). Changing it restarts a running Sufami Turbo or Satellaview game.",
        };
        var choices = new List<(SnesCore.SnesAddOnBiosMode Mode, ToolStripMenuItem Item)>();
        foreach (var (text, mode) in new[] {
            ("&Automatic (the original if found, else built-in)", SnesCore.SnesAddOnBiosMode.Auto),
            ("B&uilt-in (BeamRacer's own)", SnesCore.SnesAddOnBiosMode.BuiltIn),
            ("&Original only", SnesCore.SnesAddOnBiosMode.Original),
            ("From &library (the copy found in the library folders)", SnesCore.SnesAddOnBiosMode.Library) })
        {
            var m = mode;
            var it = new ToolStripMenuItem(text, null, (_, _) =>
            {
                SnesCore.SnesAddOnBios.Mode = m;
                _settings.SnesAddOnBios = (int)m;
                _settings.Save();
                if (Host.SnesActive && Host.Snes.AddOn != SnesCore.SnesAddOn.None && Host.ApplyConsoleSettings()) UpdateSystemUi();
            });
            choices.Add((m, it));
            bios.DropDownItems.Add(it);
        }
        bios.DropDownItems.Add(new ToolStripSeparator());
        bios.DropDownItems.Add(new ToolStripMenuItem("Set the &Sufami Turbo BIOS...", null, (_, _) => LocateAddOnBios(SnesCore.SnesAddOn.SufamiTurbo, false)));
        bios.DropDownItems.Add(new ToolStripMenuItem("Set the BS-&X BIOS...", null, (_, _) => LocateAddOnBios(SnesCore.SnesAddOn.Satellaview, false)));
        bios.DropDownOpening += (_, _) => { foreach (var (m, it) in choices) { it.Checked = m == SnesCore.SnesAddOnBios.Mode; if (m == SnesCore.SnesAddOnBiosMode.Library) MarkLibraryChoice(it, "snes-addon"); } };
        return bios;
    }

    /// <summary>Emulation &gt; Super NES &gt; Sufami Turbo slot B: the second mini-cartridge games can link with.</summary>
    ToolStripMenuItem BuildSlotBMenu()
    {
        Host.SufamiSlotBPath = _settings.SufamiSlotB.Length > 0 ? _settings.SufamiSlotB : null;
        var slot = new ToolStripMenuItem("Sufami Turbo slot &B")
        {
            ToolTipText = "A second Sufami Turbo game in slot B, for games that link with another (SD Gundam Generation, SD Ultra Battle,\n"
                + "Poi Poi Ninja). Slot A is the game you open. Not used in netplay. Changing it restarts a running Sufami Turbo game.",
        };
        var current = new ToolStripMenuItem("(empty)") { Enabled = false };
        var empty = new ToolStripMenuItem("&Empty slot B", null, (_, _) => SetSlotB(null));
        slot.DropDownItems.Add(current);
        slot.DropDownItems.Add(new ToolStripSeparator());
        slot.DropDownItems.Add(new ToolStripMenuItem("&Choose a game...", null, (_, _) =>
        {
            using var dlg = new OpenFileDialog { Title = "Sufami Turbo game for slot B", Filter = "Sufami Turbo (*.st;*.zip)|*.st;*.zip|All files (*.*)|*.*" };
            if (dlg.ShowDialog(this) == DialogResult.OK) SetSlotB(dlg.FileName);
        }));
        slot.DropDownItems.Add(empty);
        slot.DropDownOpening += (_, _) =>
        {
            current.Text = Host.SufamiSlotBPath is { } p ? "In slot B: " + Path.GetFileNameWithoutExtension(p) : "Slot B is empty";
            empty.Enabled = Host.SufamiSlotBPath != null;
        };
        return slot;
    }

    void SetSlotB(string? path)
    {
        Host.SufamiSlotBPath = path;
        _settings.SufamiSlotB = path ?? "";
        _settings.Save();
        if (Host.SnesActive && Host.Snes.AddOn == SnesCore.SnesAddOn.SufamiTurbo && Host.ApplyConsoleSettings()) UpdateSystemUi();
    }

    /// <summary>Asks for a Sufami Turbo or BS-X BIOS cartridge image and keeps a copy. <paramref name="required"/>: asked because
    /// "Original only" found none. True when one was installed.</summary>
    bool LocateAddOnBios(SnesCore.SnesAddOn addOn, bool required)
    {
        string name = SnesCore.SnesAddOnBios.Name(addOn);
        if (required && MessageBox.Show(this,
                $"The Sufami Turbo / Satellaview BIOS is set to \"Original only\", and no {name} BIOS was found.\n\n" +
                "Select your copy of the BIOS cartridge now? It will be copied to:\n" + EmulatorHost.AddOnBiosPath(addOn) +
                "\n\nTo use BeamRacer's built-in BIOS instead, choose Emulation > Super NES > Sufami Turbo / Satellaview BIOS > Built-in.",
                "BeamRacer - BIOS required", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return false;
        using var dlg = new OpenFileDialog { Title = $"Locate the {name} BIOS cartridge", Filter = "Super NES ROM (*.sfc;*.smc;*.bin)|*.sfc;*.smc;*.bin|All files (*.*)|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return false;
        try
        {
            EmulatorHost.InstallAddOnBios(addOn, dlg.FileName);
            _statusLabel.Text = $"{name} BIOS set: " + EmulatorHost.AddOnBiosPath(addOn);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    static bool? ParseSnesRegion(string key) => key switch { "ntsc" => false, "pal" => true, _ => null };

    /// <summary>Emulation &gt; Master System / Game Gear: the video standard, the console's region and the FM unit. A change
    /// re-inserts a running SG-1000, Master System or Game Gear game.</summary>
    ToolStripMenuItem BuildSegaMenu()
    {
        ApplySegaSettings();
        var menu = new ToolStripMenuItem("&Master System / Game Gear");
        var video = new ToolStripMenuItem("&Video standard")
        {
            ToolTipText = "Auto = PAL (50 Hz) for European releases, NTSC (60 Hz) for the others. The Game Gear always runs at 60 Hz.\n"
                + "Changing it power-cycles a running game.",
        };
        var region = new ToolStripMenuItem("&Console region")
        {
            ToolTipText = "Japanese consoles (Mark III, Japanese Master System) or export ones. Some games show other text or music by region.\n"
                + "Auto = by the game's header and file name. Changing it power-cycles a running game.",
        };
        var items = new List<(Func<bool> Is, ToolStripMenuItem Item)>();
        void Choice(ToolStripMenuItem parent, string text, Func<bool> isSet, Action set)
        {
            var it = new ToolStripMenuItem(text, null, (_, _) => { set(); SegaSettingChanged(); });
            items.Add((isSet, it));
            parent.DropDownItems.Add(it);
        }
        foreach (var (key, name) in new[] { ("auto", "&Auto (by the game)"), ("ntsc", "&NTSC (60 Hz)"), ("pal", "&PAL (50 Hz)") })
        {
            var k = key;
            Choice(video, name, () => _settings.SmsVideo == k, () => _settings.SmsVideo = k);
        }
        foreach (var (key, name) in new[] { ("auto", "&Auto (by the game)"), ("japan", "&Japan"), ("export", "&Export (USA, Europe)") })
        {
            var k = key;
            Choice(region, name, () => _settings.SmsRegion == k, () => _settings.SmsRegion = k);
        }
        menu.DropDownItems.Add(video);
        menu.DropDownItems.Add(region);
        var fm = new ToolStripMenuItem("&FM sound unit", null, (_, _) => { _settings.SmsFm = !_settings.SmsFm; SegaSettingChanged(); })
        {
            ToolTipText = "The FM sound unit of Japanese Master Systems: games that support it play FM music. Changing it power-cycles a running game.",
        };
        menu.DropDownItems.Add(fm);
        var phaser = new ToolStripMenuItem("&Light Phaser on port 1 (mouse)", null, (_, _) =>
        {
            _settings.SmsPhaser = !_settings.SmsPhaser;
            Host.SmsPhaserSetting = _settings.SmsPhaser;
            _settings.Save();
            RefreshPointerDevice();
        })
        {
            ToolTipText = "Master System light gun games: aim with the mouse, left click fires, right click fires off-screen.",
        };
        menu.DropDownItems.Add(phaser);
        menu.DropDownOpening += (_, _) =>
        {
            foreach (var (isSet, it) in items) it.Checked = isSet();
            fm.Checked = _settings.SmsFm;
            phaser.Checked = _settings.SmsPhaser;
        };
        AddEnhancementItems(menu, NesCore.Systems.EnhancementFamily.Sega8); // MainForm.Enhancements.cs
        return menu;
    }

    void ApplySegaSettings()
    {
        Host.SmsPalSetting = _settings.SmsVideo switch { "ntsc" => false, "pal" => true, _ => null };
        Host.SmsJapanSetting = _settings.SmsRegion switch { "japan" => true, "export" => false, _ => null };
        Host.SmsFmSetting = _settings.SmsFm;
        Host.SmsPhaserSetting = _settings.SmsPhaser;
    }

    /// <summary>The mouse aims a light gun: the NES Zapper when the NES's input setup has one, the Light Phaser in a Master System
    /// game when it is plugged in (Emulation &gt; Master System / Game Gear).</summary>
    void RefreshPointerDevice()
    {
        var c = Host.Nes.InputConfig;
        bool nesZapper = !c.FourScore && (c.Port1 == NesCore.PortDevice.Zapper || c.Port2 == NesCore.PortDevice.Zapper);
        bool want = Host.SmsActive ? _settings.SmsPhaser && Host.RunningSystem != NesCore.Systems.ConsoleSystem.GameGear : nesZapper;
        if (_display.ZapperActive != want) _display.ZapperActive = want;
    }

    void SegaSettingChanged()
    {
        ApplySegaSettings();
        _settings.Save();
        if (Host.SmsActive && Host.ApplyConsoleSettings()) UpdateSystemUi();
    }

    /// <summary>The Virtual Boy display modes: settings key, menu text.</summary>
    static readonly (NesCore.Display.StereoView Mode, string Key, string Name)[] VbModes =
    [
        (NesCore.Display.StereoView.Anaglyph, "anaglyph", "&Anaglyph (red / cyan glasses)"),
        (NesCore.Display.StereoView.LeftEye, "left", "&Left eye only (red on black)"),
        (NesCore.Display.StereoView.SideBySide, "sidebyside", "&Side by side (parallel viewing)"),
        (NesCore.Display.StereoView.CrossEye, "crosseye", "&Cross-eye (crossed viewing)"),
    ];

    /// <summary>The display mode of a settings key ("anaglyph" for anything else).</summary>
    internal static NesCore.Display.StereoView ParseVbDisplay(string? key)
    {
        foreach (var (mode, k, _) in VbModes) if (k == key) return mode;
        return NesCore.Display.StereoView.Anaglyph;
    }

    /// <summary>Emulation &gt; Virtual Boy: how the two eyes' pictures are shown. Takes effect at once (no restart); the window
    /// resizes for the two-picture modes' double width.</summary>
    ToolStripMenuItem BuildVbMenu()
    {
        Host.SetVbDisplayMode(ParseVbDisplay(_settings.VbDisplay));
        var menu = new ToolStripMenuItem("&Virtual Boy");
        var display = new ToolStripMenuItem("&Display")
        {
            ToolTipText = "The Virtual Boy shows each eye its own picture. Anaglyph mixes them for red / cyan glasses; the side-by-side\n"
                + "modes show both pictures (twice as wide) for parallel or crossed-eye viewing.",
        };
        var items = new List<(NesCore.Display.StereoView Mode, ToolStripMenuItem Item)>();
        foreach (var (mode, key, name) in VbModes)
        {
            var (m, k) = (mode, key);
            var it = new ToolStripMenuItem(name, null, (_, _) =>
            {
                _settings.VbDisplay = k;
                _settings.Save();
                Host.SetVbDisplayMode(m);
                if (Host.VbActive) UpdateSystemUi(); // the picture's width changes with the two-picture modes
            });
            items.Add((m, it));
            display.DropDownItems.Add(it);
        }
        menu.DropDownItems.Add(display);
        menu.DropDownOpening += (_, _) => { foreach (var (m, it) in items) it.Checked = Host.VbDisplayModeSetting == m; };
        return menu;
    }

    /// <summary>Emulation &gt; Pokémon Mini: which BIOS runs the games (the built-in one, or the user's bios.min), the rumble motor
    /// on the controller, and the shake hotkey's key as a reminder.</summary>
    ToolStripMenuItem BuildPmMenu()
    {
        Host.PmRumbleSetting = _settings.PmRumble;
        var menu = new ToolStripMenuItem("&Pokémon Mini");
        var bios = new ToolStripMenuItem("&BIOS");
        var choices = new List<(PmCore.PmBiosMode Mode, ToolStripMenuItem Item)>();
        foreach (var (text, mode) in new[] {
            ("&Automatic (bios.min if found, else built-in)", PmCore.PmBiosMode.Auto),
            ("B&uilt-in (BeamRacer's own)", PmCore.PmBiosMode.BuiltIn),
            ("&Original bios.min only", PmCore.PmBiosMode.Original),
            ("From &library (the copy found in the library folders)", PmCore.PmBiosMode.Library) })
        {
            var m = mode;
            var it = new ToolStripMenuItem(text, null, (_, _) => SetPmBios(m));
            choices.Add((m, it));
            bios.DropDownItems.Add(it);
        }
        bios.DropDownItems.Add(new ToolStripSeparator());
        bios.DropDownItems.Add(new ToolStripMenuItem("&Set the BIOS file (bios.min)...", null, (_, _) => LocatePmBios(false)));
        bios.DropDownOpening += (_, _) => { foreach (var (m, it) in choices) { it.Checked = m == PmCore.PmBios.Mode; if (m == PmCore.PmBiosMode.Library) MarkLibraryChoice(it, "pm"); } };
        menu.DropDownItems.Add(bios);
        var rumble = new ToolStripMenuItem("&Rumble on the controller")
        {
            ToolTipText = "Games with a rumble motor shake player 1's controller (Xbox-compatible and PlayStation controllers).",
        };
        rumble.Click += (_, _) =>
        {
            _settings.PmRumble = !_settings.PmRumble;
            _settings.Save();
            Host.PmRumbleSetting = _settings.PmRumble;
        };
        menu.DropDownItems.Add(rumble);
        var shake = new ToolStripMenuItem("Shake: hold the hotkey") { Enabled = false };
        menu.DropDownItems.Add(shake);
        menu.DropDownOpening += (_, _) =>
        {
            rumble.Checked = _settings.PmRumble;
            string key = _inputMap.HotkeyText(Hotkey.PokemonMiniShake);
            shake.Text = key.Length > 0 ? $"Shake (the shock sensor): hold {key}" : "Shake: not bound (Input > Controllers > Hotkeys)";
        };
        return menu;
    }

    /// <summary>Chooses the Pokémon Mini BIOS; a running Pokémon Mini game restarts with it.</summary>
    void SetPmBios(PmCore.PmBiosMode mode)
    {
        PmCore.PmBios.Mode = mode;
        _settings.PmBios = (int)mode;
        _settings.Save();
        if (Host.PmActive && Host.ApplyConsoleSettings()) UpdateSystemUi();
    }

    /// <summary>Asks for a Pokémon Mini BIOS file and keeps a copy as bios.min. <paramref name="required"/>: asked because
    /// "Original only" found none (says so first). True when one was installed.</summary>
    bool LocatePmBios(bool required)
    {
        if (required && MessageBox.Show(this,
                "The Pokémon Mini BIOS is set to \"Original bios.min only\", and bios.min (4 KB) was not found.\n\n" +
                "Place bios.min next to BeamRacer.exe, next to the game, or select it now. It will be copied to:\n" + EmulatorHost.PmBiosPath +
                "\n\nTo use BeamRacer's built-in BIOS instead, choose Emulation > Pokémon Mini > BIOS > Built-in.\n\nSelect the BIOS file now?",
                "BeamRacer - Pokémon Mini BIOS required", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return false;
        using var dlg = new OpenFileDialog { Title = "Locate the Pokémon Mini BIOS (bios.min)", Filter = "Pokémon Mini BIOS (*.min;*.bin)|*.min;*.bin|All files (*.*)|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return false;
        try
        {
            EmulatorHost.InstallPmBios(dlg.FileName);
            _statusLabel.Text = "Pokémon Mini BIOS set: " + EmulatorHost.PmBiosPath;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    /// <summary>Emulation &gt; Mega Drive / Genesis: the console's region and the pads (a change re-inserts a running game), and the
    /// sound options (applied at once).</summary>
    ToolStripMenuItem BuildMegaDriveMenu()
    {
        ApplyMegaDriveSettings();
        var menu = new ToolStripMenuItem("Mega &Drive / Genesis");
        var region = new ToolStripMenuItem("&Console")
        {
            ToolTipText = "Which console the game finds itself on. Auto = the one the game's header allows, preferring the region in\n"
                + "its file name, then USA, Japan, Europe (so region-locked games start). Europe runs at 50 Hz. Changing it power-cycles a running game.",
        };
        var items = new List<(string Key, ToolStripMenuItem Item)>();
        foreach (var (key, name) in new[] { ("auto", "&Auto (by the game)"), ("usa", "&USA (Genesis, 60 Hz)"), ("japan", "&Japan (60 Hz)"), ("europe", "&Europe (50 Hz)") })
        {
            var k = key;
            var it = new ToolStripMenuItem(name, null, (_, _) => { _settings.MdRegion = k; MegaDriveSettingChanged(true); });
            items.Add((k, it));
            region.DropDownItems.Add(it);
        }
        menu.DropDownItems.Add(region);
        var six = new ToolStripMenuItem("&Six-button pads", null, (_, _) => { _settings.MdSixButton = !_settings.MdSixButton; MegaDriveSettingChanged(true); })
        {
            ToolTipText = "Off: three-button pads, for the few older games that misread a six-button pad. Changing it power-cycles a running game.",
        };
        var lowPass = new ToolStripMenuItem("&Low-pass filter (Model 1 sound)", null, (_, _) => { _settings.MdLowPass = !_settings.MdLowPass; MegaDriveSettingChanged(false); })
        {
            ToolTipText = "The first model's output filter: a softer sound, as the console played it. Off: the chips' full range.",
        };
        var ladder = new ToolStripMenuItem("&Ladder effect (Model 1 FM)", null, (_, _) => { _settings.MdLadder = !_settings.MdLadder; MegaDriveSettingChanged(false); })
        {
            ToolTipText = "The first model's FM output distortion near silence, which quiet notes in some soundtracks rely on.",
        };
        menu.DropDownItems.Add(six);
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(lowPass);
        menu.DropDownItems.Add(ladder);
        menu.DropDownOpening += (_, _) =>
        {
            foreach (var (k, it) in items) it.Checked = _settings.MdRegion == k;
            six.Checked = _settings.MdSixButton;
            lowPass.Checked = _settings.MdLowPass;
            ladder.Checked = _settings.MdLadder;
        };
        AddEnhancementItems(menu, NesCore.Systems.EnhancementFamily.MegaDrive); // MainForm.Enhancements.cs
        return menu;
    }

    void ApplyMegaDriveSettings()
    {
        Host.MdRegionSetting = _settings.MdRegion switch
        {
            "japan" => MdCore.MdRegion.Japan, "usa" => MdCore.MdRegion.Usa, "europe" => MdCore.MdRegion.Europe, _ => null,
        };
        Host.MdSixButtonSetting = _settings.MdSixButton;
        Host.MdLowPassSetting = _settings.MdLowPass;
        Host.MdLadderSetting = _settings.MdLadder;
        Host.McdCartRamSetting = _settings.McdCartRam;
    }

    void MegaDriveSettingChanged(bool reload)
    {
        ApplyMegaDriveSettings();
        _settings.Save();
        if (!Host.MdActive) return;
        if (!reload) Host.ApplyMdSound();
        else if (Host.ApplyConsoleSettings()) UpdateSystemUi();
    }

    /// <summary>Emulation &gt; PC Engine / TurboGrafx-16: the console (its region bit), the multitap and six-button pads (a change
    /// re-inserts a running game).</summary>
    ToolStripMenuItem BuildPcEngineMenu()
    {
        ApplyPcEngineSettings();
        var menu = new ToolStripMenuItem("&PC Engine / TurboGrafx-16");
        var region = new ToolStripMenuItem("&Console")
        {
            ToolTipText = "Which console the game finds itself on. Auto = a \"(Japan)\" game on a PC Engine, others on a TurboGrafx-16\n"
                + "(a few games refuse the other one). Changing it power-cycles a running game.",
        };
        var items = new List<(string Key, ToolStripMenuItem Item)>();
        foreach (var (key, name) in new[] { ("auto", "&Auto (by the game)"), ("pce", "&PC Engine (Japan)"), ("tg16", "&TurboGrafx-16 (USA)") })
        {
            var k = key;
            var it = new ToolStripMenuItem(name, null, (_, _) => { _settings.PceRegion = k; PcEngineSettingChanged(); });
            items.Add((k, it));
            region.DropDownItems.Add(it);
        }
        menu.DropDownItems.Add(region);
        var tap = new ToolStripMenuItem("&Multitap (5 players)", null, (_, _) => { _settings.PceMultitap = !_settings.PceMultitap; PcEngineSettingChanged(); })
        {
            ToolTipText = "A TurboTap / MultiTap with five pads (players 2-5 answer only with it). Changing it power-cycles a running game.",
        };
        var six = new ToolStripMenuItem("&Six-button pads", null, (_, _) => { _settings.PceSixButton = !_settings.PceSixButton; PcEngineSettingChanged(); })
        {
            ToolTipText = "Avenue Pad 6 pads (buttons III-VI, for the games that use them). Off: two-button pads, which every game reads.\n"
                + "Changing it power-cycles a running game.",
        };
        menu.DropDownItems.Add(tap);
        menu.DropDownItems.Add(six);
        menu.DropDownOpening += (_, _) =>
        {
            foreach (var (k, it) in items) it.Checked = _settings.PceRegion == k;
            tap.Checked = _settings.PceMultitap;
            six.Checked = _settings.PceSixButton;
        };
        AddEnhancementItems(menu, NesCore.Systems.EnhancementFamily.PcEngine); // MainForm.Enhancements.cs
        return menu;
    }

    void ApplyPcEngineSettings()
    {
        Host.PceTurboGrafxSetting = _settings.PceRegion switch { "pce" => false, "tg16" => true, _ => null };
        Host.PceMultitapSetting = _settings.PceMultitap;
        Host.PceSixButtonSetting = _settings.PceSixButton;
    }

    void PcEngineSettingChanged()
    {
        ApplyPcEngineSettings();
        _settings.Save();
        if (Host.PceActive && Host.ApplyConsoleSettings()) UpdateSystemUi();
    }

    /// <summary>Emulation &gt; Game Boy Advance: which BIOS runs the games (the built-in one, or the user's gba_bios.bin).</summary>
    ToolStripMenuItem BuildGbaMenu()
    {
        var menu = new ToolStripMenuItem("Game Boy &Advance");
        var bios = new ToolStripMenuItem("&BIOS");
        var choices = new List<(GbaBiosMode Mode, ToolStripMenuItem Item)>();
        foreach (var (text, mode) in new[] {
            ("&Automatic (gba_bios.bin if found, else built-in)", GbaBiosMode.Auto),
            ("B&uilt-in (BeamRacer's own)", GbaBiosMode.BuiltIn),
            ("&Original gba_bios.bin only", GbaBiosMode.Original),
            ("From &library (the copy found in the library folders)", GbaBiosMode.Library) })
        {
            var m = mode;
            var it = new ToolStripMenuItem(text, null, (_, _) => SetGbaBios(m));
            choices.Add((m, it));
            bios.DropDownItems.Add(it);
        }
        bios.DropDownItems.Add(new ToolStripSeparator());
        bios.DropDownItems.Add(new ToolStripMenuItem("&Set gba_bios.bin...", null, (_, _) => LocateGbaBios(false)));
        bios.DropDownOpening += (_, _) => { foreach (var (m, it) in choices) { it.Checked = m == GbaBiosFile.Mode; if (m == GbaBiosMode.Library) MarkLibraryChoice(it, "gba"); } };
        menu.DropDownItems.Add(bios);
        AddEnhancementItems(menu, NesCore.Systems.EnhancementFamily.GameBoyAdvance); // MainForm.Enhancements.cs
        return menu;
    }

    /// <summary>Emulation &gt; 32X: which boot ROMs run the games (BeamRacer's own, or the user's three files). The 32X's other
    /// settings are the Mega Drive's.</summary>
    ToolStripMenuItem Build32XMenu()
    {
        var menu = new ToolStripMenuItem("&32X");
        var bios = new ToolStripMenuItem("&BIOS");
        var choices = new List<(MdCore.MarsBiosMode Mode, ToolStripMenuItem Item)>();
        foreach (var (text, mode) in new[] {
            ("&Automatic (the original files if found, else built-in)", MdCore.MarsBiosMode.Auto),
            ("B&uilt-in (BeamRacer's own)", MdCore.MarsBiosMode.BuiltIn),
            ("&Original files only", MdCore.MarsBiosMode.Original),
            ("From &library (all three files found in the library folders)", MdCore.MarsBiosMode.Library) })
        {
            var m = mode;
            var it = new ToolStripMenuItem(text, null, (_, _) => SetMarsBios(m));
            choices.Add((m, it));
            bios.DropDownItems.Add(it);
        }
        bios.DropDownItems.Add(new ToolStripSeparator());
        bios.DropDownItems.Add(new ToolStripMenuItem("&Set the 32X BIOS files...", null, (_, _) => LocateMarsBios(false)));
        bios.DropDownOpening += (_, _) => { foreach (var (m, it) in choices) { it.Checked = m == MdCore.MarsBiosFile.Mode; if (m == MdCore.MarsBiosMode.Library) MarkLibraryChoice(it, "32x"); } };
        menu.DropDownItems.Add(bios);
        return menu;
    }

    /// <summary>Chooses the 32X boot ROMs; a running 32X game restarts with them.</summary>
    void SetMarsBios(MdCore.MarsBiosMode mode)
    {
        MdCore.MarsBiosFile.Mode = mode;
        _settings.MarsBios = (int)mode;
        _settings.Save();
        if (Host.RunningSystem == NesCore.Systems.ConsoleSystem.Sega32X && Host.ApplyConsoleSettings()) UpdateSystemUi();
    }

    /// <summary>Asks for the 32X BIOS files and keeps copies in the settings folder. <paramref name="required"/>: asked because
    /// "Original files only" found none (says so first). True when all three are there afterwards.</summary>
    bool LocateMarsBios(bool required)
    {
        if (required && MessageBox.Show(this,
                "The 32X BIOS is set to \"Original files only\", and the three files (32X_G_BIOS.BIN, 32X_M_BIOS.BIN, 32X_S_BIOS.BIN) were not found.\n\n" +
                "Place them next to BeamRacer.exe, next to the game, or select them now. They will be copied to:\n" + EmulatorHost.DataDir +
                "\n\nTo use BeamRacer's built-in BIOS instead, choose Emulation > 32X > BIOS > Built-in.\n\nSelect the BIOS files now?",
                "BeamRacer - 32X BIOS required", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return false;
        using var dlg = new OpenFileDialog { Title = "Locate the 32X BIOS files (select all three)", Multiselect = true, Filter = "32X BIOS (*.bin;*.rom)|*.bin;*.rom|All files (*.*)|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return false;
        try
        {
            bool all = EmulatorHost.InstallMarsBios(dlg.FileNames);
            _statusLabel.Text = all ? "32X BIOS set: " + EmulatorHost.DataDir : "32X BIOS: some of the three files are still missing";
            return all;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    /// <summary>Chooses the GBA BIOS; a running GBA game restarts with it.</summary>
    void SetGbaBios(GbaBiosMode mode)
    {
        GbaBiosFile.Mode = mode;
        _settings.GbaBios = (int)mode;
        _settings.Save();
        if (Host.GbaActive && Host.ApplyConsoleSettings()) UpdateSystemUi();
    }

    /// <summary>Asks for a Game Boy Advance BIOS file and keeps a copy as gba_bios.bin. <paramref name="required"/>: asked because
    /// "Original only" found none (says so first). True when one was installed.</summary>
    bool LocateGbaBios(bool required)
    {
        if (required && MessageBox.Show(this,
                "The Game Boy Advance BIOS is set to \"Original gba_bios.bin only\", and gba_bios.bin (16 KB) was not found.\n\n" +
                "Place gba_bios.bin next to BeamRacer.exe, next to the game, or select it now. It will be copied to:\n" + EmulatorHost.GbaBiosPath +
                "\n\nTo use BeamRacer's built-in BIOS instead, choose Emulation > Game Boy Advance > BIOS > Built-in.\n\nSelect the BIOS file now?",
                "BeamRacer - Game Boy Advance BIOS required", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return false;
        using var dlg = new OpenFileDialog { Title = "Locate the Game Boy Advance BIOS (gba_bios.bin)", Filter = "GBA BIOS (*.bin;*.rom;*.gba)|*.bin;*.rom;*.gba|All files (*.*)|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return false;
        try
        {
            EmulatorHost.InstallGbaBios(dlg.FileName);
            _statusLabel.Text = "Game Boy Advance BIOS set: " + EmulatorHost.GbaBiosPath;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }
}
