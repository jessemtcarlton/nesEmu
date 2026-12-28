using NesCore;
using NesEmu.Controls;
using NesEmu.Viewers;
using System.Globalization;

namespace NesEmu;

public sealed partial class MainForm : Form
{
    public readonly EmulatorHost Host;
    readonly Settings _settings;
    readonly DisplayControl _display;
    readonly MenuStrip _menu = new();
    readonly ToolStripMenuItem _recent = new("Recent &ROMs");
    readonly ToolStripMenuItem _pause = new("Pause");
    readonly ToolStripMenuItem _frameAdvance = new("Frame advance");
    readonly Dictionary<int, ToolStripMenuItem> _speedItems = new();
    readonly Dictionary<int, ToolStripMenuItem> _scaleItems = new();
    readonly Dictionary<int, ToolStripMenuItem> _ffItems = new(), _skipItems = new();
    readonly Dictionary<int, ToolStripMenuItem>[] _portItems = { new(), new() };
    readonly Dictionary<int, ToolStripMenuItem> _expItems = new(), _turboItems = new();
    readonly ToolStripMenuItem _fourScore = new("Four Score (4 players, NES)") { CheckOnClick = true };
    readonly ToolStripMenuItem _autoDevices = new("Choose devices by the game") { CheckOnClick = true };
    readonly ToolStripMenuItem _ffToggle = new("Toggle fast-forward");
    // items whose shortcut text follows the hotkey bindings (RefreshInputTexts)
    readonly ToolStripMenuItem _saveItem = new("&Save state"), _loadItem = new("&Load state"), _resetItem = new("&Reset"), _powerItem = new("Power &cycle"),
        _slowItem = new("Toggle slow motion"), _ffHoldItem = new("") { Enabled = false }, _rewindItem = new("") { CheckOnClick = true },
        _turboMenu = new(""), _micItem = new("") { Enabled = false };
    InputMap _inputMap = InputMap.Defaults();
    readonly System.Windows.Forms.Timer _padHotTimer = new() { Interval = 15 };
    bool _controllersOpen;
    readonly ToolStripMenuItem _integer = new("Integer scaling") { CheckOnClick = true };
    readonly ToolStripMenuItem _showFps = new("Show FPS") { CheckOnClick = true };
    readonly System.Windows.Forms.Timer _titleTimer = new() { Interval = 100 };
    int _repaintPending;

    MemoryViewerForm? _mem;
    PatternViewerForm? _pat;
    NametableViewerForm? _nt;
    StatusForm? _status;
    AudioViewerForm? _audio;
    /// <summary>Player view shown instead of the game picture while an NSF is loaded (see <see cref="UpdateNsfView"/>).</summary>
    readonly NsfPlayerView _nsfView;
    /// <summary>Player view shown while the music player runs (every other rip format and playlists).</summary>
    readonly MusicPlayerView _musicView;
    DebuggerForm? _debugger;
    CpuDebuggerForm? _cpuDebugger;
    CdlForm? _cdl;
    RamSearchForm? _ramSearch;

    /// <summary>The BeamRacer icon (embedded BeamRacer.ico with all its sizes; the exe icon is the same file), or null
    /// when the resource is missing.</summary>
    static Icon? LoadAppIcon()
    {
        using var s = typeof(MainForm).Assembly.GetManifestResourceStream("BeamRacer.ico");
        return s == null ? null : new Icon(s);
    }

    public MainForm(EmulatorHost host, Settings settings)
    {
        Host = host;
        _settings = settings;
        Text = "BeamRacer";
        if (LoadAppIcon() is { } icon) Icon = icon;
        PaletteUi.ApplySettings(settings);
        KeyPreview = true;
        InitInput();
        AllowDrop = true;

        _display = new DisplayControl(host) { Dock = DockStyle.Fill, Options = settings.Display, ShowFps = settings.ShowFps };
        Controls.Add(_display);
        host.NsfRepeatMode = (NesCore.Nsf.NsfRepeat)Math.Clamp(settings.NsfRepeat, 0, 2);
        _nsfView = new NsfPlayerView(host, TogglePause, () => ShowAudio(), t => _statusLabel.Text = t) { Dock = DockStyle.Fill, Visible = false };
        Controls.Add(_nsfView);
        _musicView = new MusicPlayerView(host, TogglePause, t => _statusLabel.Text = t) { Dock = DockStyle.Fill, Visible = false };
        Controls.Add(_musicView);
        BuildMenu();
        InitTas();
        InitAchievements();
        Controls.Add(_menu);
        InitStatusBar();
        MenuHints.Attach(_menu, new MenuHints.StatusLine
        {
            Shown = () => _statusBar.Visible,
            Get = () => _statusLabel.Text ?? "",
            Set = t => _statusLabel.Text = t,
            Font = () => _statusLabel.Font,
            // the label takes the bar's width once the fields beside it are hidden, less its padding and a margin
            Room = () => _statusBar.ClientSize.Width - _statusLabel.Padding.Horizontal - 16,
            OtherFields = SetOtherStatusFields,
        }); // descriptions in the status line, not over the menu
        MainMenuStrip = _menu;
        foreach (ToolStripMenuItem top in _menu.Items) top.DropDownOpening += (_, _) => RefreshHardcoreMarks(); // a menu opens with the right labels
        _menu.Dock = DockStyle.Top;
        _display.BringToFront();
        Theme.Apply(this);
        this.AutoScale96();

        ApplyScale(settings.Scale);
        MinimumSize = this.Px(new Size(300, 300));
        // Scale "Nx" is N physical pixels per NES pixel (sharp at any DPI). After a move to a monitor with another DPI, Windows
        // rescales the window: fit it to the scale again (the menu and status bar height change with the DPI).
        DpiChanged += (_, _) => BeginInvokeSafe(() => { MinimumSize = this.Px(new Size(300, 300)); if (!_fullscreen) ApplyScale(_settings.Scale); });
        host.SpeedPercent = settings.Speed;
        UpdateSpeedChecks();

        host.FrameReady += OnFrameReady;
        InitMovieNetplayUi();
        host.Error += msg => BeginInvokeSafe(() =>
        {
            UpdatePauseText();
            if (Program.SelfTestMode) { Program.ReportSelfTestFailure("host error: " + msg); return; } // a selftest run never waits on a dialog
            MessageBox.Show(this, msg, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error);
        });

        DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Copy; };
        DragDrop += (_, e) =>
        {
            // deferred: dialogs shown inside the OLE drop would block the Explorer window the files came from
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0) BeginInvokeSafe(() => OpenDropped(files));
        };
        Load += (_, _) => InitRenderer();
        _titleTimer.Tick += (_, _) => UpdateTitle();
        _titleTimer.Start();
        InitLuaCanvases(); // MainForm.Lua.cs
        FormClosing += (_, _) =>
        {
            _settings.NsfRepeat = (int)Host.NsfRepeatMode;
            if (Host.RecordingVideo) Host.StopVideo(); // completes the file before the window goes
            CloseVr(); // MainForm.Vr.cs
            Host.SaveExitState(); // the "on close" auto state, before the exit sync (EmulatorHost.Close.cs)
            _settings.Save();
            _titleTimer.Stop();
            SyncOnExit();
        };
        Deactivate += (_, _) => { };
    }

    /// <summary>Selftest: opens the drop-down of the menu bar's item at <paramref name="index"/> (skipping hidden items)
    /// so its rendering can be captured.</summary>
    internal ToolStripDropDown OpenMenuForShot(int index)
    {
        var item = (ToolStripMenuItem)_menu.Items.Cast<ToolStripItem>().Where(i => i.Available).ElementAt(index);
        item.ShowDropDown();
        return item.DropDown;
    }

    void BeginInvokeSafe(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(a); } catch (InvalidOperationException) { }
    }

    void OnFrameReady()
    {
        if (Interlocked.Exchange(ref _repaintPending, 1) != 0) return;
        BeginInvokeSafe(() => { Interlocked.Exchange(ref _repaintPending, 0); _display.Invalidate(); });
    }

    // ------------------------------------------------------------------ menu
    void BuildMenu()
    {
        var file = new ToolStripMenuItem("&File");
        var open = new ToolStripMenuItem("&Open ROM…", null, (_, _) => OpenDialog()) { ShortcutKeys = Keys.Control | Keys.O };
        file.DropDownItems.Add(open);
        file.DropDownItems.Add(_patchMenu);
        RebuildPatchMenu();
        file.DropDownItems.Add(new ToolStripMenuItem("&Library…", null, (_, _) => ShowLibrary()) { ShortcutKeys = Keys.Control | Keys.Shift | Keys.O });
        file.DropDownItems.Add(_recent);
        BuildCloseGameItems(file, file.DropDownItems.Count); // Close game, Auto states (MainForm.CloseGame.cs)
        file.DropDownItems.Add(new ToolStripSeparator());
        _saveItem.Click += (_, _) => DoSaveState();
        _loadItem.Click += (_, _) => DoLoadState();
        file.DropDownItems.Add(_saveItem);
        file.DropDownItems.Add(_loadItem);
        MarkHardcoreOff(_loadItem);
        file.DropDownItems.Add(_autoMenu);
        var slotMenu = new ToolStripMenuItem("S&tate Slot");
        for (int i = 0; i < 10; i++)
        {
            int sl = i;
            var it = new ToolStripMenuItem($"Slot {i}", null, (_, _) => SelectSlot(sl));
            _slotItems[i] = it;
            slotMenu.DropDownItems.Add(it);
        }
        slotMenu.DropDownOpening += (_, _) => RefreshSlotThumbnails(); // MainForm.Sync.cs
        file.DropDownItems.Add(slotMenu);
        var battery = BatteryMenu.Build(this, Host, t => _statusLabel.Text = t);
        AddSyncMenu(battery); // sync folder items (MainForm.Sync.cs)
        file.DropDownItems.Add(battery);
        file.DropDownItems.Add(BuildMovieMenu());
        file.DropDownItems.Add(new ToolStripSeparator());
        AddScreenshotMenu(file);
        AddVideoMenu(file); // MainForm.Video.cs
        file.DropDownItems.Add(new ToolStripMenuItem("E&xit", null, (_, _) => Close()));
        file.DropDownOpening += (_, _) => { RebuildRecent(); RebuildPatchMenu(); };

        var emu = new ToolStripMenuItem("&Emulation");
        _pause.Click += (_, _) => TogglePause();
        emu.DropDownItems.Add(_pause);
        _resetItem.Click += (_, _) => Host.Reset();
        _powerItem.Click += (_, _) => Host.PowerCycle();
        emu.DropDownItems.Add(_resetItem);
        emu.DropDownItems.Add(_powerItem);
        _frameAdvance.Click += (_, _) => FrameAdvancePressed(true);
        emu.DropDownItems.Add(_frameAdvance);
        MarkHardcoreOff(_frameAdvance);
        _frameRewindItem = new ToolStripMenuItem("Frame re&wind (step back one frame)", null, (_, _) => FrameRewindPressed(true));
        emu.DropDownItems.Add(_frameRewindItem);
        MarkHardcoreOff(_frameRewindItem);
        emu.DropDownItems.Add(new ToolStripSeparator());
        var speed = new ToolStripMenuItem("&Speed");
        foreach (var (pct, name) in new[] { (25, "25% (slow motion)"), (50, "50% (slow motion)"), (75, "75% (slow motion)"), (100, "100%"), (200, "200%"), (0, "Unlimited") })
        {
            var it = new ToolStripMenuItem(name);
            int p = pct;
            it.Click += (_, _) => SetSpeed(p);
            _speedItems[pct] = it;
            if (pct is 25 or 50 or 75) MarkHardcoreOff(it); // below 100%: hardcore mode refuses it (SetSpeed)
            speed.DropDownItems.Add(it);
        }
        speed.DropDownItems.Add(new ToolStripSeparator());
        var ffSpeed = new ToolStripMenuItem("Fast-forward speed");
        foreach (var (pct, name) in new[] { (200, "2x"), (300, "3x"), (400, "4x"), (800, "8x"), (0, "Unlimited") })
        {
            int p = pct;
            var it = new ToolStripMenuItem(name, null, (_, _) => { Host.FastForwardPercent = _settings.FastForwardSpeed = p; UpdateSpeedChecks(); });
            _ffItems[pct] = it;
            ffSpeed.DropDownItems.Add(it);
        }
        speed.DropDownItems.Add(ffSpeed);
        var skip = new ToolStripMenuItem("Frameskip");
        foreach (var fs in new[] { -1, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 })
        {
            int f = fs;
            var it = new ToolStripMenuItem(fs < 0 ? "Auto" : fs.ToString(CultureInfo.InvariantCulture), null, (_, _) => { Host.FrameSkip = _settings.FrameSkip = f; UpdateSpeedChecks(); });
            _skipItems[fs] = it;
            skip.DropDownItems.Add(it);
        }
        speed.DropDownItems.Add(skip);
        _ffToggle.Click += (_, _) => ToggleFastForward();
        speed.DropDownItems.Add(_ffToggle);
        speed.DropDownItems.Add(_ffHoldItem);
        speed.DropDownItems.Add(new ToolStripSeparator());
        var pitch = new ToolStripMenuItem("Pitch-corrected audio at non-1x speed") { CheckOnClick = true, Checked = _settings.PitchCorrectAudio, ToolTipText = "On: fast-forward / slow motion keep the original pitch (time-stretched). Off: muted." };
        Host.PitchCorrectAudio = _settings.PitchCorrectAudio;
        pitch.Click += (_, _) => Host.PitchCorrectAudio = _settings.PitchCorrectAudio = pitch.Checked;
        speed.DropDownItems.Add(pitch);
        speed.DropDownItems.Add(BuildPal60Item(speed)); // MainForm.Pal60.cs
        _slowItem.Click += (_, _) => ToggleSlowMo();
        MarkHardcoreOff(_slowItem);
        speed.DropDownItems.Add(_slowItem);
        speed.DropDownItems.Add(new ToolStripSeparator());
        speed.DropDownItems.Add(NesOnly(BuildReduceSlowdownMenu()));
        Host.FastForwardPercent = _settings.FastForwardSpeed;
        Host.FrameSkip = _settings.FrameSkip;
        emu.DropDownItems.Add(speed);
        emu.DropDownItems.Add(BuildRunAheadMenu());
        _rewindItem.Checked = _settings.RewindEnabled;
        Host.RewindEnabled = _settings.RewindEnabled;
        _rewindItem.Click += (_, _) => { Host.RewindEnabled = _settings.RewindEnabled = _rewindItem.Checked; };
        MarkHardcoreOff(_rewindItem);
        emu.DropDownItems.Add(_rewindItem);
        var rewindSettings = BuildRewindMenu(); // MainForm.Rewind.cs
        MarkHardcoreOff(rewindSettings);
        emu.DropDownItems.Add(rewindSettings);
        emu.DropDownItems.Add(BuildSoundMenu());
        var vsDip = PaletteUi.BuildVsItem(this, () => Host.Nes.Vs);
        emu.DropDownItems.Add(NesOnly(BuildConsoleMenu()));
        LoadEnhancementSettings(); // the other consoles' enhancements, before their menus (MainForm.Enhancements.cs)
        // each system's settings: only the running system's while a game is loaded, all of them without one (MainForm.SystemMenus.cs)
        emu.DropDownItems.Add(NesOnly(vsDip));
        emu.DropDownItems.Add(ForSystems(BuildGameBoyMenu(), NesCore.Systems.SystemScope.GameBoy)); // MainForm.GameBoy.cs
        emu.DropDownItems.Add(ForSystems(BuildSnesMenu(), NesCore.Systems.SystemScope.SuperNes)); // MainForm.Consoles.cs
        emu.DropDownItems.Add(ForSystems(BuildGbaMenu(), NesCore.Systems.SystemScope.GameBoyAdvance));
        emu.DropDownItems.Add(ForSystems(BuildSegaMenu(), NesCore.Systems.SystemScope.Sega8));
        emu.DropDownItems.Add(ForSystems(BuildVbMenu(), NesCore.Systems.SystemScope.VirtualBoy));
        emu.DropDownItems.Add(ForSystems(BuildGlassesMenu(), NesCore.Systems.SystemScope.Glasses)); // MainForm.Vr.cs
        emu.DropDownItems.Add(ForSystems(BuildPmMenu(), NesCore.Systems.SystemScope.PokemonMini));
        emu.DropDownItems.Add(ForSystems(BuildGwMenu(), NesCore.Systems.SystemScope.GameAndWatch)); // MainForm.GameAndWatch.cs
        emu.DropDownItems.Add(ForSystems(BuildMegaDriveMenu(), NesCore.Systems.SystemScope.MegaDrive));
        emu.DropDownItems.Add(ForSystems(BuildPcEngineMenu(), NesCore.Systems.SystemScope.PcEngine));
        emu.DropDownItems.Add(ForSystems(Build32XMenu(), NesCore.Systems.SystemScope.Sega32X)); // MainForm.Consoles.cs
        emu.DropDownItems.Add(ForSystems(BuildSegaCdMenu(), NesCore.Systems.SystemScope.SegaCd)); // MainForm.SegaCd.cs
        emu.DropDownItems.Add(ForSystems(BuildCommodoreMenu(), NesCore.Systems.SystemScope.Commodore));
        emu.DropDownItems.Add(ForSystems(BuildMsxMenu(), NesCore.Systems.SystemScope.Msx)); // MainForm.Msx.cs
        emu.DropDownItems.Add(ForSystems(BuildTownsMenu(), NesCore.Systems.ConsoleSystem.FmTowns)); // MainForm.FmTowns.cs
        emu.DropDownItems.Add(ForSystems(BuildAtari8Menu(), NesCore.Systems.SystemScope.Atari8)); // MainForm.Atari8.cs
        emu.DropDownItems.Add(ForSystemsWhere(BuildPlatformsMenu(), r => r == null ? NesCore.Systems.Platforms.Plugins.Count > 0 : NesCore.Systems.Platforms.IsPlugin(r.Value))); // plugin platforms (MainForm.Plugins.cs)
        emu.DropDownOpening += (_, _) => { vsDip.Enabled = Host.Nes.Vs != null; vsDip.Text = "Vs. System &DIP switches…" + (vsDip.Enabled ? "" : " - Vs. System games only"); UpdatePauseText(); };

        var view = new ToolStripMenuItem("&View");
        var scale = new ToolStripMenuItem("&Scale");
        for (int s = 1; s <= 5; s++)
        {
            int sc = s;
            var it = new ToolStripMenuItem($"{s}x", null, (_, _) => ApplyScale(sc));
            _scaleItems[s] = it;
            scale.DropDownItems.Add(it);
        }
        view.DropDownItems.Add(scale);
        _integer.Checked = _settings.IntegerScaling;
        _integer.Click += (_, _) => UpdateDisplay(o => o.IntegerScaling = _integer.Checked);
        _showFps.Checked = _settings.ShowFps;
        _showFps.Click += (_, _) => { _display.ShowFps = _showFps.Checked; _settings.ShowFps = _showFps.Checked; _display.Invalidate(); };
        view.DropDownItems.Add(_integer);
        view.DropDownItems.Add(_showFps);
        view.DropDownItems.Add(BuildOsdMenu());
        BuildDisplayMenu(view);
        view.DropDownItems.Add(NesOnly(PaletteUi.BuildMenu(this, _settings)));
        var noLimit = new ToolStripMenuItem("Remove sprite &limit (less flicker)") { CheckOnClick = true, Checked = _settings.RemoveSpriteLimit };
        Host.RemoveSpriteLimit = _settings.RemoveSpriteLimit;
        noLimit.Click += (_, _) => { Host.RemoveSpriteLimit = _settings.RemoveSpriteLimit = noLimit.Checked; };
        view.DropDownItems.Add(NesOnly(noLimit));
        var oamCorrupt = new ToolStripMenuItem("Emulate &OAM corruption (hardware-accurate sprite glitches)") { CheckOnClick = true, Checked = _settings.EmulateOamCorruption };
        Host.EmulateOamCorruption = _settings.EmulateOamCorruption;
        oamCorrupt.Click += (_, _) => { Host.EmulateOamCorruption = _settings.EmulateOamCorruption = oamCorrupt.Checked; };
        view.DropDownItems.Add(NesOnly(oamCorrupt));
        view.DropDownItems.Add(NesOnly(BuildHdPackMenu())); // MainForm.HdPack.cs
        BuildVrMenu(view); // MainForm.Vr.cs

        var tools = new ToolStripMenuItem("&Tools");
        tools.DropDownItems.Add(BuildAchievementsMenu());
        tools.DropDownItems.Add(new ToolStripSeparator());
        var cheats = new ToolStripMenuItem("&Cheats…", null, (_, _) => { if (HardcoreBlocked("Cheats")) return; using var f = new CheatsForm(Host); f.ShowDialog(this); });
        cheats.ToolTipText = "Game Genie and RAM codes for this game.";
        var ram = new ToolStripMenuItem("&RAM Search…", null, (_, _) => { if (!HardcoreBlocked("RAM search")) ShowRamSearch(); }) { ShortcutKeys = Keys.Control | Keys.F };
        ram.ToolTipText = "Find the memory address of a value (lives, time).";
        var lua = new ToolStripMenuItem("&Lua Script Window…", null, (_, _) => { if (!HardcoreBlocked("Lua scripting")) ShowLua(); }) { ShortcutKeys = Keys.Control | Keys.L };
        lua.ToolTipText = "Write and run Lua scripts.";
        _tasItem = new ToolStripMenuItem("&TAS Editor…", null, (_, _) => { if (!HardcoreBlocked("The TAS editor")) ShowTasEditor(); });
        _tasItem.ToolTipText = "Edit a movie frame by frame.";
        MarkHardcoreOff(cheats, ram, lua, _tasItem);
        tools.DropDownItems.Add(NesOnly(cheats));
        tools.DropDownItems.Add(ram);
        tools.DropDownItems.Add(lua); // every system (LuaHost.Systems.cs)
        tools.DropDownItems.Add(NesOnly(_tasItem));
        tools.DropDownItems.Add(BuildChipStudioItem()); // MainForm.ChipStudio.cs

        var dbg = new ToolStripMenuItem("&Debug");
        var debugger = new ToolStripMenuItem("&Debugger…", null, (_, _) => { if (!HardcoreBlocked("The debugger")) { if (Host.NesActive || !Host.IsLoaded) ShowDebugger(); else ShowCpuDebugger(); } }) { ShortcutKeys = Keys.Control | Keys.D };
        debugger.ToolTipText = "Step through the game's code; breakpoints and watches.";
        var cdl = new ToolStripMenuItem("&Code/Data Logger…", null, (_, _) => { if (!HardcoreBlocked("The code/data logger")) ShowCdl(); });
        cdl.ToolTipText = "Log which ROM bytes run as code and which are read as data.";
        var memory = new ToolStripMenuItem("&Memory Viewer", null, (_, _) => { if (!HardcoreBlocked("The memory viewer")) ShowMemory(); });
        memory.ToolTipText = "View and edit the console's memory.";
        MarkHardcoreOff(debugger, cdl, memory);
        dbg.DropDownItems.Add(ForSystemsWhere(debugger, running => running == null || NesCore.Systems.SystemScope.Shows(NesCore.Systems.SystemScope.Nes, running) || Host.Core is NesCore.Inspect.Cpu.ICpuDebugger));
        dbg.DropDownItems.Add(NesOnly(cdl));
        dbg.DropDownItems.Add(NesOnly(new ToolStripSeparator())); // NES-only items above: no leading separator elsewhere
        // the viewers that work on any system: each shows when the running core implements the interfaces it reads (NesCore.Inspect)
        dbg.DropDownItems.Add(ForSystemsWhere(memory, r => r == null || Host.Core != null));
        dbg.DropDownItems.Add(ForSystemsWhere(new ToolStripMenuItem("&Pattern Tables && Sprites", null, (_, _) => ShowPatterns()) { ToolTipText = "Tiles, palettes and sprites." }, r => r == null || Host.Core is NesCore.Inspect.ISpriteInspector and NesCore.Inspect.ITileInspector and NesCore.Inspect.IPaletteInspector));
        dbg.DropDownItems.Add(ForSystemsWhere(new ToolStripMenuItem("&Nametable (Background) Viewer", null, (_, _) => ShowNametables()) { ToolTipText = "The background maps and the scroll position." }, r => r == null || Host.Core is NesCore.Inspect.ILayerInspector));
        dbg.DropDownItems.Add(NesOnly(new ToolStripMenuItem("CPU / PPU &Status", null, (_, _) => ShowStatus()) { ToolTipText = "CPU registers and PPU state, updated live." }));
        dbg.DropDownItems.Add(ForSystemsWhere(new ToolStripMenuItem("&Audio Viewer", null, (_, _) => ShowAudio()) { ToolTipText = "Each sound channel's wave; mute or solo channels." }, r => r == null || Host.Core is NesCore.Inspect.ISoundInspector));
        dbg.DropDownItems.Add(BuildChipDebuggerItem()); // MainForm.ChipStudio.cs
        dbg.DropDownItems.AddRange(BuildIdeDebugItems()); // MainForm.IdeDebug.cs: the IDE and GDB servers, strict hardware mode

        var input = new ToolStripMenuItem("&Input");
        input.DropDownItems.Add(new ToolStripMenuItem("&Controllers, buttons && hotkeys…", null, (_, _) => ShowControllers()));
        input.DropDownItems.Add(new ToolStripSeparator());
        var devNames = new[] { "Controller", "Zapper (mouse: left = shoot, right = shoot off-screen)", "Arkanoid paddle (mouse X, left click = button)", "Power Pad side A (keys 1-4 / Q-R / A-F)", "Power Pad side B (keys 1-4 / Q-R / A-F)" };
        for (int port = 0; port < 2; port++)
        {
            var sub = new ToolStripMenuItem("Port " + (port + 1));
            for (int d = 0; d < devNames.Length; d++)
            {
                int pt = port, dv = d;
                var it = new ToolStripMenuItem(devNames[d], null, (_, _) => { var c = Host.Nes.InputConfig; if (pt == 0) c.Port1 = (PortDevice)dv; else c.Port2 = (PortDevice)dv; c.FourScore = false; SetInputConfig(c, true); });
                _portItems[port][d] = it;
                sub.DropDownItems.Add(it);
            }
            input.DropDownItems.Add(NesOnly(sub));
        }
        var exp = new ToolStripMenuItem("Expansion port (Famicom)");
        foreach (var (e, name) in new[] { (0, "None"), (1, "Famicom 4-player adapter (players 3/4)"), (2, "Arkanoid paddle (Famicom)"), (3, "Family BASIC keyboard and Data Recorder") })
        {
            int ev = e;
            var it = new ToolStripMenuItem(name, null, (_, _) => { var c = Host.Nes.InputConfig; c.Expansion = (ExpansionDevice)ev; SetInputConfig(c, true); });
            _expItems[e] = it;
            exp.DropDownItems.Add(it);
        }
        input.DropDownItems.Add(NesOnly(exp));
        _fourScore.Click += (_, _) => { var c = Host.Nes.InputConfig; c.FourScore = _fourScore.Checked; SetInputConfig(c, true); };
        input.DropDownItems.Add(NesOnly(_fourScore));
        _autoDevices.Click += (_, _) => { _settings.AutoDevices = _autoDevices.Checked; _settings.Save(); };
        _autoDevices.Checked = _settings.AutoDevices;
        input.DropDownItems.Add(NesOnly(_autoDevices));
        input.DropDownItems.AddRange(BuildFamilyBasicItems()); // keyboard mode, Tape (MainForm.FamilyBasic.cs)
        input.DropDownOpening += (_, _) => RefreshKeyboardModeItem();
        input.DropDownItems.Add(new ToolStripSeparator());
        var turbo = _turboMenu;
        foreach (int hz in new[] { 30, 20, 15, 10 })
        {
            int r = hz;
            var it = new ToolStripMenuItem(hz + " presses / second", null, (_, _) => SetTurbo(r));
            _turboItems[hz] = it;
            turbo.DropDownItems.Add(it);
        }
        input.DropDownItems.Add(turbo);
        input.DropDownItems.Add(BuildAutoMenu());
        input.DropDownItems.Add(NesOnly(_micItem));
        SetTurbo(_settings.TurboRate);
        if (_settings.ZapperPort != 0 && _settings.Port1 == 0 && _settings.Port2 == 0)
        {
            if (_settings.ZapperPort == 1) _settings.Port1 = (int)PortDevice.Zapper; else _settings.Port2 = (int)PortDevice.Zapper;
            _settings.ZapperPort = 0;
        }
        _manualConfig = new InputConfig
        {
            Port1 = (PortDevice)_settings.Port1, Port2 = (PortDevice)_settings.Port2,
            Expansion = (ExpansionDevice)_settings.Expansion, FourScore = _settings.FourScore,
        };
        SetInputConfig(_manualConfig, false);

        var disk = new ToolStripMenuItem("&Disk");
        BuildDiskMenu(disk);
        disk.DropDownOpening += (_, _) => BuildDiskMenu(disk);
        var help = new ToolStripMenuItem("&Help");
        help.DropDownItems.Add(BuildHelpItem()); // MainForm.Help.cs
        help.DropDownItems.Add(new ToolStripSeparator());
        help.DropDownItems.Add(new ToolStripMenuItem("&Licences…", null, (_, _) => { using var f = new LicencesForm(); f.ShowDialog(this); }));
        help.DropDownItems.Add(new ToolStripMenuItem("&Plugins…", null, (_, _) => ShowPlugins())); // MainForm.Plugins.cs
        help.DropDownItems.Add(new ToolStripSeparator());
        help.DropDownItems.Add(new ToolStripMenuItem("&About BeamRacer…", null, (_, _) => { using var f = new AboutForm(); f.ShowDialog(this); }));
        BuildKeyboardMenu(input); // MainForm.Keyboard.cs
        _menu.Items.AddRange(new ToolStripItem[] { file, emu, NesOnly(disk), _mediaMenu, view, input, tools, BuildNetplayMenu(), dbg, help });
        RefreshInputTexts();
    }

    // ------------------------------------------------------------------ save states
    int _slot;
    readonly ToolStripMenuItem[] _slotItems = new ToolStripMenuItem[10];
    readonly StatusStrip _statusBar = new();
    readonly ToolStripStatusLabel _statusLabel = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripStatusLabel _slotLabel = new();

    /// <summary>The status line's text (selftest).</summary>
    internal string StatusText => _statusLabel.Text ?? "";

    /// <summary>Whether each field beside the status line is shown (selftest): keyboard, recording, info, patch, slot.</summary>
    internal bool[] StatusFieldsVisible() => new[] { _kbLabel.Visible, _recLabel.Visible, _infoLabel.Visible, _patchLabel.Visible, _slotLabel.Visible };

    void InitStatusBar()
    {
        _statusBar.Items.AddRange(new ToolStripItem[] { _statusLabel, _kbLabel, _recLabel, _infoLabel, _patchLabel, _slotLabel }); // _kbLabel: MainForm.Keyboard.cs
        _statusBar.SizingGrip = false;
        // a HUD: mono fields with room for the renderer's slanted separator before each one
        foreach (ToolStripItem it in _statusBar.Items) it.Padding = new Padding(10, 0, 2, 0);
        _statusLabel.ForeColor = Theme.Ink;
        _slotLabel.ForeColor = Theme.Dim;
        Controls.Add(_statusBar);
        UpdateSlotUi();
    }

    // the fields that share the status line: a menu description that fits takes the line and hides them (MenuHints)
    bool[]? _otherFieldsShown;

    /// <summary>A menu description holds the status line: the other fields are hidden until it goes.</summary>
    bool HintHoldsStatusLine => _otherFieldsShown != null;

    void SetOtherStatusFields(bool shown)
    {
        ToolStripItem[] fields = { _kbLabel, _recLabel, _infoLabel, _patchLabel, _slotLabel };
        if (!shown)
        {
            _otherFieldsShown = fields.Select(f => f.Visible).ToArray();
            foreach (var f in fields) f.Visible = false;
        }
        else if (_otherFieldsShown is { } saved)
        {
            for (int i = 0; i < fields.Length; i++) fields[i].Visible = saved[i];
            _otherFieldsShown = null;
        }
    }

    void UpdateSlotUi()
    {
        _slotLabel.Text = "State slot " + _slot + SlotHint();
        for (int i = 0; i < 10; i++) _slotItems[i].Checked = i == _slot;
    }

    void SelectSlot(int s)
    {
        _slot = s;
        UpdateSlotUi();
        _statusLabel.Text = "Selected state slot " + s + (Host.HasState(s) ? " (used)" : " (empty)");
    }

    void DoSaveState()
    {
        if (!Host.IsLoaded) return;
        try { Host.SaveState(_slot); _statusLabel.Text = "Saved state to slot " + _slot; SyncInBackground(Host.RomName); }
        catch (Exception ex) { _statusLabel.Text = "Save state failed: " + ex.Message; }
    }

    void DoLoadState()
    {
        if (!Host.IsLoaded) return;
        try { Host.LoadState(_slot); _statusLabel.Text = "Loaded state from slot " + _slot; _display.Invalidate(); }
        catch (FileNotFoundException) { _statusLabel.Text = "Slot " + _slot + " is empty"; }
        catch (Exception ex) { _statusLabel.Text = "Load state failed: " + ex.Message; }
    }

    void UpdateSpeedChecks()
    {
        foreach (var (p, it) in _speedItems) it.Checked = p == Host.SpeedPercent;
        foreach (var (p, it) in _ffItems) it.Checked = p == Host.FastForwardPercent;
        foreach (var (p, it) in _skipItems) it.Checked = p == Host.FrameSkip;
        _ffToggle.Checked = Host.FastForwardLocked;
    }

    int _slowMoPct = 50;

    void SetSpeed(int pct)
    {
        if (pct is > 0 and < 100 && HardcoreBlocked("Slow motion")) return;
        if (pct is > 0 and < 100) _slowMoPct = pct;
        Host.SpeedPercent = _settings.Speed = pct;
        UpdateSpeedChecks();
    }

    /// <summary>Backslash: toggles between normal speed and the last chosen slow-motion speed (50% by default).</summary>
    void ToggleSlowMo()
    {
        if (Host.SpeedPercent is > 0 and < 100) { SetSpeed(100); _statusLabel.Text = "Normal speed"; return; }
        if (HardcoreBlocked("Slow motion")) return; // says so in the status line; the refusal stays there
        SetSpeed(_slowMoPct);
        _statusLabel.Text = "Speed " + Host.SpeedPercent + "%";
    }

    void ToggleFastForward()
    {
        Host.FastForwardLocked = !Host.FastForwardLocked;
        UpdateSpeedChecks();
        _statusLabel.Text = Host.FastForwardLocked ? "Fast-forward on" : "Fast-forward off";
    }

    InputConfig _manualConfig;

    void SetTurbo(int hz)
    {
        _settings.TurboRate = hz;
        Host.Sampler.TurboPeriod = Math.Max(2, 60 / hz);
        foreach (var (r, it) in _turboItems) it.Checked = r == hz;
    }

    /// <summary>Plugs in devices. <paramref name="persist"/> = the user chose this in the menu (remembered); auto-selected configs are not saved.</summary>
    void SetInputConfig(InputConfig c, bool persist)
    {
        if (persist)
        {
            _manualConfig = c;
            _settings.Port1 = (int)c.Port1; _settings.Port2 = (int)c.Port2; _settings.Expansion = (int)c.Expansion; _settings.FourScore = c.FourScore;
            _settings.Save();
        }
        Host.SetInputConfig(c);
        bool Is(PortDevice d) => !c.FourScore && (c.Port1 == d || c.Port2 == d);
        RefreshPointerDevice(); // the Zapper (or a Master System game's Light Phaser): MainForm.Consoles.cs
        _display.PaddleActive = Is(PortDevice.Arkanoid) || c.Expansion == ExpansionDevice.ArkanoidFamicom;
        for (int p = 0; p < 2; p++)
            foreach (var (d, it) in _portItems[p]) it.Checked = !c.FourScore && (int)(p == 0 ? c.Port1 : c.Port2) == d;
        foreach (var (e, it) in _expItems) it.Checked = (int)c.Expansion == e;
        _fourScore.Checked = c.FourScore;
        if (c.Expansion != ExpansionDevice.FamilyBasicKeyboard && Host.Input.KeyboardMode) SetKeyboardMode(false);
    }

    /// <summary>After a ROM load: auto-select devices from the header / known titles, else the user's own configuration.</summary>
    void AutoSelectDevices()
    {
        var cart = Host.Nes.Cart;
        if (cart == null) return;
        var c = _settings.AutoDevices ? InputDb.Suggest(cart) : null;
        SetInputConfig(c ?? _manualConfig, false);
        if (c != null) _statusLabel.Text = "Input devices: " + c.Value;
        if (c?.Expansion == ExpansionDevice.FamilyBasicKeyboard)
            _statusLabel.Text = "Family BASIC keyboard plugged in: " + _inputMap.HotkeyText(Hotkey.ToggleFamilyKeyboard) + " (Input > Family BASIC keyboard mode) types on it";
    }

    void UpdatePauseText() => _pause.Text = Host.Paused ? "Resume" : "Pause";

    void TogglePause()
    {
        Host.SetPausedSynced(!Host.Paused);
        UpdatePauseText();
        _display.Invalidate();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (Host.KeyboardCapture && Host.HasKeyboard) return HandleCapturedKey(ref msg, keyData); // MainForm.Keyboard.cs
        if (msg.Msg is 0x100 or 0x104 && HandleKeyboardModeKey(keyData)) return true; // typing on the Family BASIC keyboard
        if (HandleDisplayKey(keyData)) return true;
        if (msg.Msg is 0x100 or 0x104 && HandleHotkeyKey(keyData)) return true; // WM_KEYDOWN / WM_SYSKEYDOWN
        if (msg.Msg is 0x100 or 0x104 && HandlePlatformShortcut(keyData)) return true; // a plugin platform's command (MainForm.Plugins.cs)
        if (msg.Msg is 0x100 or 0x104 && HardcoreShortcutRefused(keyData)) return true; // the menu item is off: say why, as its menu does
        return base.ProcessCmdKey(ref msg, keyData);
    }

    void RebuildRecent()
    {
        _recent.DropDownItems.Clear();
        int n = 0;
        foreach (var item in _settings.RecentFiles.ToList())
        {
            var (p, patch) = NesCore.Library.PatchedGame.DecodeRecent(item);
            bool exists = File.Exists(p) && (patch == null || File.Exists(patch));
            string label = patch == null ? Path.GetFileName(p) : _settings.DisplayName(p, patch);
            var it = new ToolStripMenuItem((++n <= 9 ? "&" + n + " " : "") + label.Replace("&", "&&") + (exists ? "" : " (missing)"))
                { ToolTipText = patch == null ? p : p + "\npatched with " + patch, Enabled = exists };
            it.Click += (_, _) => OpenRom(p, patch);
            _recent.DropDownItems.Add(it);
        }
        if (_recent.DropDownItems.Count > 0)
        {
            _recent.DropDownItems.Add(new ToolStripSeparator());
            _recent.DropDownItems.Add(new ToolStripMenuItem("&Clear list", null, (_, _) => { _settings.RecentFiles.Clear(); _settings.Save(); }));
        }
        _recent.Enabled = _recent.DropDownItems.Count > 0;
    }

    public void ApplyScale(int s)
    {
        s = Math.Clamp(s, 1, 5);
        _settings.Scale = s;
        foreach (var (k, it) in _scaleItems) it.Checked = k == s;
        if (WindowState == FormWindowState.Normal)
            ClientSize = ScaledClientSize(s);
    }

    // ------------------------------------------------------------------ ROMs
    void OpenDialog()
    {
        using var dlg = new OpenFileDialog { Filter = WithPluginExtensions("Games (*.nes;*.unf;*.unif;*.fds;*.qd;*.nsf;*.nsfe;*.gb;*.gbc;*.sfc;*.smc;*.swc;*.fig;*.st;*.bs;*.gba;*.agb;*.sms;*.mk3;*.gg;*.sg;*.sc;*.md;*.gen;*.smd;*.bin;*.32x;*.cue;*.iso;*.chd;*.vb;*.vboy;*.min;*.pce;*.sgx;*.crt;*.prg;*.p00;*.t64;*.tap;*.d64;*.g64;*.nib;*.d71;*.d81;*.a0;*.b0;*.20;*.40;*.60;*.70;*.ccd;*.d88;*.d77;*.hdm;*.xdf;*.atr;*.atx;*.xex;*.cas;*.car;*.gbs;*.vgm;*.vgz;*.spc;*.sid;*.hes;*.kss;*.sap;*.gsf;*.minigsf;*.zip)|*.nes;*.unf;*.unif;*.fds;*.qd;*.nsf;*.nsfe;*.gb;*.gbc;*.sfc;*.smc;*.swc;*.fig;*.st;*.bs;*.gba;*.agb;*.sms;*.mk3;*.gg;*.sg;*.sc;*.md;*.gen;*.smd;*.bin;*.32x;*.cue;*.iso;*.chd;*.vb;*.vboy;*.min;*.pce;*.sgx;*.crt;*.prg;*.p00;*.t64;*.tap;*.d64;*.g64;*.nib;*.d71;*.d81;*.a0;*.b0;*.20;*.40;*.60;*.70;*.ccd;*.d88;*.d77;*.hdm;*.xdf;*.atr;*.atx;*.xex;*.cas;*.car;*.gbs;*.vgm;*.vgz;*.spc;*.sid;*.hes;*.kss;*.sap;*.gsf;*.minigsf;*.zip|NES / Famicom Disk System (*.nes;*.unf;*.unif;*.fds;*.qd)|*.nes;*.unf;*.unif;*.fds;*.qd|Game Boy / Game Boy Color (*.gb;*.gbc)|*.gb;*.gbc|Super NES, Sufami Turbo, Satellaview (*.sfc;*.smc;*.swc;*.fig;*.st;*.bs)|*.sfc;*.smc;*.swc;*.fig;*.st;*.bs|Game Boy Advance (*.gba;*.agb)|*.gba;*.agb|Master System / Game Gear / SG-1000 (*.sms;*.mk3;*.gg;*.sg;*.sc)|*.sms;*.mk3;*.gg;*.sg;*.sc|Mega Drive / Genesis (*.md;*.gen;*.smd;*.bin)|*.md;*.gen;*.smd;*.bin|32X (*.32x)|*.32x|Virtual Boy (*.vb;*.vboy)|*.vb;*.vboy|Pokémon Mini (*.min)|*.min|Game & Watch program (*.bin)|*.bin|PC Engine / TurboGrafx-16 / SuperGrafx (*.pce;*.sgx)|*.pce;*.sgx|Commodore VIC-20 / 64 (*.crt;*.prg;*.p00;*.t64;*.tap;*.d64;*.g64;*.nib;*.d71;*.d81;*.a0;*.b0;*.20;*.40;*.60;*.70)|*.crt;*.prg;*.p00;*.t64;*.tap;*.d64;*.g64;*.nib;*.d71;*.d81;*.a0;*.b0;*.20;*.40;*.60;*.70|Sega CD / Mega-CD (*.cue;*.iso;*.chd)|*.cue;*.iso;*.chd|FM Towns CD and floppy images (*.cue;*.ccd;*.iso;*.chd;*.d88;*.d77;*.hdm;*.xdf)|*.cue;*.ccd;*.iso;*.chd;*.d88;*.d77;*.hdm;*.xdf|Atari 400 / 800 / XL / XE (*.atr;*.atx;*.xex;*.cas;*.car;*.rom;*.bin)|*.atr;*.atx;*.xex;*.cas;*.car;*.rom;*.bin|Music (NSF, GBS, VGM, SPC, SID, HES, KSS, SAP, GSF) and playlists (*.nsf;*.nsfe;*.gbs;*.vgm;*.vgz;*.spc;*.sid;*.hes;*.kss;*.sap;*.gsf;*.minigsf;*.m3u)|*.nsf;*.nsfe;*.gbs;*.vgm;*.vgz;*.spc;*.sid;*.hes;*.kss;*.sap;*.gsf;*.minigsf;*.m3u|All files (*.*)|*.*"), Title = "Open ROM" };
        // the Game & Watch filter (the 11th) says what a .bin is: its dumps carry no header (other .bin files go by their content)
        // the Atari computers' filter (the 16th) likewise says a raw cartridge dump (.rom, .bin) is theirs
        const int GameAndWatchFilter = 11, Atari8Filter = 16;
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            bool raw = dlg.FileName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) || dlg.FileName.EndsWith(".rom", StringComparison.OrdinalIgnoreCase);
            OpenRom(dlg.FileName, null, dlg.FilterIndex == GameAndWatchFilter && dlg.FileName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)
                ? NesCore.Systems.ConsoleSystem.GameAndWatch
                : dlg.FilterIndex == Atari8Filter && raw ? NesCore.Systems.ConsoleSystem.Atari8Bit : null);
        }
    }

    /// <summary>Opens a game (<paramref name="asSystem"/>: the console to run it on instead of the one its file says).</summary>
    public bool OpenRom(string path, string? patchPath = null, NesCore.Systems.ConsoleSystem? asSystem = null)
    {
        SyncGameBeforeLoad(EmulatorHost.RomNameFor(path, patchPath)); // newest battery save / states from the sync folder (MainForm.Sync.cs)
        try
        {
            try { Host.LoadRom(path, patchPath, asSystem); }
            catch (NesCore.FdsBiosMissingException)
            {
                if (!LocateBios(true)) return false;
                Host.LoadRom(path, patchPath, asSystem);
            }
            catch (GbaCore.GbaBiosMissingException)
            {
                if (!LocateGbaBios(true)) return false; // MainForm.Consoles.cs
                Host.LoadRom(path, patchPath, asSystem);
            }
            catch (SnesCore.SnesAddOnBiosMissingException ex)
            {
                if (!LocateAddOnBios(ex.AddOn, true)) return false; // MainForm.Consoles.cs
                Host.LoadRom(path, patchPath, asSystem);
            }
            catch (PmCore.PmBiosMissingException)
            {
                if (!LocatePmBios(true)) return false; // MainForm.Consoles.cs
                Host.LoadRom(path, patchPath, asSystem);
            }
            catch (MdCore.MarsBiosMissingException)
            {
                if (!LocateMarsBios(true)) return false; // MainForm.Consoles.cs
                Host.LoadRom(path, patchPath);
            }
            catch (MdCore.McdBiosMissingException ex)
            {
                if (!LocateMcdBios(true, ex.Message)) return false; // MainForm.SegaCd.cs
                Host.LoadRom(path, patchPath);
            }
            _statusLabel.Text = Host.PatchStatus ?? "";
        }
        catch (InvalidDataException ex) when (patchPath != null)
        {
            Warn($"The patch \"{Path.GetFileName(patchPath)}\" could not be applied to \"{Path.GetFileName(path)}\":\n\n{ex.Message}\n\n" +
                "Patches are made for one exact ROM version (region, revision, with or without the 16-byte header); check the patch's readme." +
                (Host.IsLoaded ? "\n\nThe current game keeps running unchanged." : ""), "BeamRacer - patch does not fit");
            return false;
        }
        catch (SnesCore.SnesUnsupportedChipException ex)
        {
            // a clear refusal instead of a black screen: the message names the chip
            Warn("This Super NES game cannot run in BeamRacer yet.\n\n" + ex.Message + ".", "BeamRacer - enhancement chip not supported");
            return false;
        }
        catch (GbaCore.GbaUnsupportedCartException ex)
        {
            Warn("This Game Boy Advance cartridge cannot run in BeamRacer.\n\n" + ex.Message, "BeamRacer");
            return false;
        }
        catch (NotSupportedException ex)
        {
            MessageBox.Show(this, "This ROM uses an unsupported mapper.\n\n" + ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        catch (Exception ex)
        {
            if (ex is FileNotFoundException or DirectoryNotFoundException) { _settings.RemoveRecent(path, patchPath); _settings.Save(); }
            MessageBox.Show(this, $"Could not load \"{Path.GetFileName(path)}\"{(patchPath != null ? " with the patch \"" + Path.GetFileName(patchPath) + "\"" : "")}:\n\n{ex.Message}", "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        SyncInBackground(null); // the previous game's battery save was flushed by the load
        _settings.AddRecent(path, patchPath);
        if (patchPath != null) _settings.RememberPatched(path, patchPath, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        else LibraryForm.RecordPlayed(_settings, path);
        _settings.Save();
        RefreshGameName();
        AutoSelectDevices();
        UpdateSystemUi(); // MainForm.GameBoy.cs: NES-only menus and windows, the window size for the console's picture
        UpdateNsfView();
        UpdatePauseText();
        UpdateTitle();
        _display.Invalidate();
        OfferResume(); // "Resume where you left off" (MainForm.CloseGame.cs)
        return true;
    }

    /// <summary>Switches between the game picture, the NSF player view and the music player view after a load.</summary>
    void UpdateNsfView()
    {
        var p = Host.Nsf;
        bool nsf = p != null, music = Host.MusicActive;
        if (nsf) { _nsfView.Bind(p!); _musicView.Visible = false; ShowPlayer(_nsfView); }
        else if (music) { _musicView.Bind(); _nsfView.Visible = false; ShowPlayer(_musicView); }
        else if (_nsfView.Visible || _musicView.Visible)
        {
            _nsfView.Visible = false;
            _musicView.Visible = false;
            _display.Visible = true;
            _display.BringToFront();
            if (WindowState == FormWindowState.Normal && !_fullscreen) ApplyScale(_settings.Scale);
        }
    }

    void ShowPlayer(Control view)
    {
        view.Visible = true;
        view.BringToFront();
        _display.Visible = false;
        // the player needs more room than a 1x/2x game window
        var min = this.Px(new Size(720, 520));
        if (WindowState == FormWindowState.Normal && !_fullscreen && (ClientSize.Width < min.Width || ClientSize.Height < min.Height))
            ClientSize = new Size(Math.Max(ClientSize.Width, min.Width), Math.Max(ClientSize.Height, min.Height));
    }

    /// <summary>The music player view (selftest).</summary>
    internal MusicPlayerView MusicView => _musicView;

    /// <summary>The NSF player view (selftest).</summary>
    internal NsfPlayerView NsfView => _nsfView;

    /// <summary>Asks the user for the FDS BIOS (disksys.rom, or a .nes containing it) and copies it into the settings dir.</summary>
    bool LocateBios(bool explain)
    {
        if (explain && MessageBox.Show(this,
                "FDS BIOS is set to \"Original disksys.rom only\", and disksys.rom (8 KB) was not found.\n\n" +
                "Place disksys.rom next to BeamRacer.exe, next to the game, or select it now. It will be copied to:\n" + EmulatorHost.BiosPath +
                "\n\nTo use BeamRacer's built-in BIOS instead, choose Disk > FDS BIOS > Built-in.\n\nSelect the BIOS file now?",
                "BeamRacer - FDS BIOS required", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return false;
        using var dlg = new OpenFileDialog { Title = "Locate FDS BIOS (disksys.rom)", Filter = "FDS BIOS (*.rom;*.bin;*.nes)|*.rom;*.bin;*.nes|All files (*.*)|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return false;
        try { EmulatorHost.InstallBios(dlg.FileName); return true; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error); return false; }
    }

    void BuildDiskMenu(ToolStripMenuItem disk)
    {
        disk.DropDownItems.Clear();
        int sides = Host.DiskSides, cur = Host.DiskSide;
        disk.DropDownItems.Add(new ToolStripMenuItem("&Eject disk", null, (_, _) => Host.EjectDisk()) { Enabled = sides > 0, Checked = sides > 0 && cur == -1 });
        for (int i = 0; i < sides; i++)
        {
            int s = i;
            disk.DropDownItems.Add(new ToolStripMenuItem($"Insert disk {(s / 2) + 1} side {(char)('A' + (s & 1))}", null, (_, _) => Host.InsertDisk(s)) { Checked = cur == s });
        }
        disk.DropDownItems.Add(new ToolStripMenuItem("&Switch side / next disk", null, (_, _) => Host.NextDiskSide()) { ShortcutKeyDisplayString = _inputMap.HotkeyText(Hotkey.SwitchDiskSide), Enabled = sides > 0 });
        disk.DropDownItems.Add(new ToolStripSeparator());
        var bios = new ToolStripMenuItem("FDS &BIOS");
        foreach (var (text, choice) in new[] {
            ("&Automatic (disksys.rom if found, else built-in)", FdsBiosChoice.Auto),
            ("B&uilt-in (BeamRacer's own)", FdsBiosChoice.BuiltIn),
            ("&Original disksys.rom only", FdsBiosChoice.Original),
            ("From &library (the copy found in the library folders)", FdsBiosChoice.Library) })
        {
            var it = new ToolStripMenuItem(text, null, (_, _) => SetFdsBios(choice)) { Checked = FdsBios.Choice == choice };
            if (choice == FdsBiosChoice.Library) MarkLibraryChoice(it, "fds"); // MainForm.Firmware.cs
            bios.DropDownItems.Add(it);
        }
        bios.DropDownItems.Add(new ToolStripSeparator());
        bios.DropDownItems.Add(new ToolStripMenuItem("&Set disksys.rom…", null, (_, _) => LocateBios(false)));
        disk.DropDownItems.Add(bios);
    }

    /// <summary>Chooses the FDS BIOS; it applies from the next disk game loaded (or reset with a reload).</summary>
    void SetFdsBios(FdsBiosChoice choice)
    {
        FdsBios.Choice = choice;
        _settings.FdsBios = (int)choice;
        _settings.Save();
    }

    void UpdateTitle()
    {
        string t = "BeamRacer";
        if (Host.IsLoaded)
        {
            t += " - " + (_gameName.Length > 0 ? _gameName : Host.RomName);
            if (Host.Paused) t += " [paused]"; else t += $" [{Host.Fps:0.0} fps{(Host.RateText is { Length: > 0 } rt ? ", " + rt : "")}]";
            if (Host.Hardcore) t += " [RetroAchievements hardcore]";
            if (Host.IsRewinding) t += " [rewinding]";
        }
        if (Text != t) Text = t;
        UpdateInfo();
        UpdateRecLabel(); // MainForm.Video.cs
        CheckGlassesSize(); // MainForm.Vr.cs
        FeedVrDisplay();
        if (Host.IsRewinding) _statusLabel.Text = "Rewinding…";
        else if (_statusLabel.Text == "Rewinding…") _statusLabel.Text = "";
    }

    // ------------------------------------------------------------------ debug windows
    T Show<T>(ref T? field, Func<T> make, Point offset) where T : ViewerForm
    {
        if (field == null || field.IsDisposed)
        {
            var f = make();
            f.Location = new Point(Left + this.Px(offset.X), Top + this.Px(offset.Y));
            var captured = f;
            f.FormClosed += (_, _) => { };
            field = f;
            f.Owner = this;
            f.Show();
        }
        else
        {
            if (field.WindowState == FormWindowState.Minimized) field.WindowState = FormWindowState.Normal;
            field.Activate();
        }
        return field;
    }

    public MemoryViewerForm ShowMemory() => Show(ref _mem, () => new MemoryViewerForm(Host), new Point(40, 40));
    public PatternViewerForm ShowPatterns() => Show(ref _pat, () => new PatternViewerForm(Host), new Point(60, 60));
    public NametableViewerForm ShowNametables() => Show(ref _nt, () => new NametableViewerForm(Host), new Point(80, 80));
    public StatusForm ShowStatus() => Show(ref _status, () => new StatusForm(Host), new Point(100, 100));
    public AudioViewerForm ShowAudio() => Show(ref _audio, () => new AudioViewerForm(Host), new Point(120, 120));
    public DebuggerForm ShowDebugger() => NetBlocked() ? _debugger! : Show(ref _debugger, () => new DebuggerForm(Host), new Point(30, 30));
    public CpuDebuggerForm ShowCpuDebugger() => NetBlocked() ? _cpuDebugger! : Show(ref _cpuDebugger, () => new CpuDebuggerForm(Host), new Point(30, 30));
    public CdlForm ShowCdl() => NetBlocked() ? _cdl! : Show(ref _cdl, () => new CdlForm(Host), new Point(50, 50));
    public RamSearchForm ShowRamSearch() => Show(ref _ramSearch, () => new RamSearchForm(Host), new Point(70, 70));

    public IEnumerable<ViewerForm> OpenViewers => new ViewerForm?[] { _mem, _pat, _nt, _status, _audio, _debugger, _cpuDebugger, _cdl, _ramSearch }.Where(v => v != null && !v.IsDisposed)!;
}
