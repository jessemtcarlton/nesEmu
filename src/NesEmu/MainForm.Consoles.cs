using GbaCore;

namespace NesEmu;

// Super NES, Game Boy Advance, Sega 8-bit and Mega Drive settings in the main window (Emulation > Super NES, Emulation > Game Boy
// Advance, Emulation > Master System / Game Gear, Emulation > Mega Drive / Genesis), and the messages for games those cores cannot run.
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
        return menu;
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
            ("&Original gba_bios.bin only", GbaBiosMode.Original) })
        {
            var m = mode;
            var it = new ToolStripMenuItem(text, null, (_, _) => SetGbaBios(m));
            choices.Add((m, it));
            bios.DropDownItems.Add(it);
        }
        bios.DropDownItems.Add(new ToolStripSeparator());
        bios.DropDownItems.Add(new ToolStripMenuItem("&Set gba_bios.bin...", null, (_, _) => LocateGbaBios(false)));
        bios.DropDownOpening += (_, _) => { foreach (var (m, it) in choices) it.Checked = m == GbaBiosFile.Mode; };
        menu.DropDownItems.Add(bios);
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
            ("&Original files only", MdCore.MarsBiosMode.Original) })
        {
            var m = mode;
            var it = new ToolStripMenuItem(text, null, (_, _) => SetMarsBios(m));
            choices.Add((m, it));
            bios.DropDownItems.Add(it);
        }
        bios.DropDownItems.Add(new ToolStripSeparator());
        bios.DropDownItems.Add(new ToolStripMenuItem("&Set the 32X BIOS files...", null, (_, _) => LocateMarsBios(false)));
        bios.DropDownOpening += (_, _) => { foreach (var (m, it) in choices) it.Checked = m == MdCore.MarsBiosFile.Mode; };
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
