using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The main window: the menus (built from <see cref="AppMenus"/> and scoped to the running system), the game picture
/// (<see cref="GameView"/>) and a status line. Keys go to the host's key state (the emulation thread reads them) and to the
/// hotkeys; controller hotkeys are polled by a timer, as in the Windows app.
/// </summary>
sealed class MainWindow : Window, IAppUi
{
    readonly AppSession _session;
    readonly AppCommands _commands;
    readonly GameView _view;
    readonly MusicPlayerPanel _music;
    readonly NsfPlayerPanel _nsf;
    /// <summary>The display's vblank clock for Sync: lock to display refresh (Windows; Platform/VBlankPresenter.cs).</summary>
    readonly VBlankPresenter? _vblank = VBlankPresenter.Supported ? new() : null;

    /// <summary>The game view (selftest).</summary>
    internal GameView View => _view;
    internal MusicPlayerPanel Music => _music;
    internal NsfPlayerPanel NsfPanel => _nsf;

    /// <summary>The selftest: one step of the window's timer.</summary>
    internal void TestTick() => Tick();
    readonly Menu _menu = new();
    readonly TextBlock _status = new() { Margin = new Avalonia.Thickness(8, 2), FontSize = 12 };
    /// <summary>"● REC 1:23" while recording (magenta; amber once frames were dropped), as the Windows app's status bar.</summary>
    readonly TextBlock _camera = new() { Text = GbSensorsModel.InUseText, Margin = new Avalonia.Thickness(8, 2), FontSize = 12, IsVisible = false,
        Foreground = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromUInt32(NesCore.Branding.Theme.Amber)) };
    readonly TextBlock _rec = new() { Margin = new Avalonia.Thickness(8, 2), FontSize = 12, IsVisible = false };
    /// <summary>"KEYBOARD" while a computer's keyboard is captured, the Family BASIC keyboard mode hint while it is on.</summary>
    readonly TextBlock _kb = new() { Margin = new Avalonia.Thickness(8, 2), FontSize = 12, IsVisible = false,
        Foreground = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromUInt32(NesCore.Branding.Theme.Cyan)) };
    readonly DockPanel _statusBar = new();
    bool _fullscreen;
    WindowState _beforeFullscreen;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    readonly List<MenuNode> _menus;
    readonly string? _startupGame;
    ConsoleSystem? _shownFor;
    bool _shownLoaded;
    long _titleAt;

    public MainWindow(AppSession session, string? startupGame)
    {
        _session = session;
        _startupGame = startupGame;
        _commands = new AppCommands(session, this);
        if (!session.Settings.NoSave) _commands.InitAchievements(); // a test run has no network session (its selftest uses a stand-in)
        _commands.HookNetplay();
        _commands.ApplySensors(); // the Game Boy camera and tilt settings
        PropertyChanged += (_, e) => // the webcam goes off while the window is minimised (the setting)
        {
            if (e.Property == WindowStateProperty && WindowState == WindowState.Minimized && session.Settings.GameBoySensors.ReleaseCameraWhenMinimised) session.Host.ReleaseCamera();
        };
        // the host's notices (a zip cut by its limits, a movie saved, hardware the core does not emulate) go to the status line,
        // as the Windows app shows them; Status posts to the UI thread, so the emulation thread may raise them
        session.Host.Notice += Status;
        session.Host.Error += Status;
        MenuBuilder.Hint += MenuHint;
        Closed += (_, _) => { session.Host.Notice -= Status; session.Host.Error -= Status; MenuBuilder.Hint -= MenuHint; _library?.Close(); }; // the library is not owned, so it is closed here // the host outlives this window
        // a game or a patch dropped on the window (MainForm.Patch.cs's rule: AppCommands.OpenDropped)
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            var files = e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
            if (files is { Count: > 0 }) _ = _commands.OpenDropped(files);
        });
        _view = new GameView(session);
        _commands.NetplayGameChanged += _view.InvalidateVisual;
        Title = "BeamRacer (cross-platform preview)";
        Width = 800;
        Height = 720;
        Background = Avalonia.Media.Brushes.Black;
        _menus = AppMenus.Build(_commands);
        foreach (var n in _menus) _menu.Items.Add(MenuBuilder.Make(n, Running));
        var dock = new DockPanel();
        DockPanel.SetDock(_menu, Dock.Top);
        var statusBar = _statusBar;
        DockPanel.SetDock(_rec, Dock.Right);
        statusBar.Children.Add(_rec);
        ToolTip.SetTip(_camera, GbSensorsModel.InUseTip);
        DockPanel.SetDock(_camera, Dock.Right);
        statusBar.Children.Add(_camera);
        DockPanel.SetDock(_kb, Dock.Right);
        statusBar.Children.Add(_kb);
        statusBar.Children.Add(_status);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        dock.Children.Add(_menu);
        dock.Children.Add(statusBar);
        // the music player shows instead of the picture while it runs (MusicPlayerPanel.cs)
        _music = new MusicPlayerPanel(session.Host, this, _commands.TogglePause) { IsVisible = false };
        _nsf = new NsfPlayerPanel(session.Host, this, _commands.TogglePause) { IsVisible = false };
        var middle = new Panel();
        middle.Children.Add(_view);
        if (_view.Surface is { } surface) middle.Children.Add(surface); // the Direct3D 11 view's native window over it (Windows)
        _view.RendererChanged += Status;
        middle.Children.Add(_music);
        middle.Children.Add(_nsf);
        dock.Children.Add(middle);
        Content = dock;

        // tunnel: keys reach the emulator before the menu or focus navigation can take them
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(TextInputEvent, OnTextInput, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
        _view.PointerPressed += (_, e) => { Mouse(e.GetCurrentPoint(_view).Properties, true); _view.PointerDown(e); };
        _view.PointerReleased += (_, e) => { Mouse(e.GetCurrentPoint(_view).Properties, false); _view.PointerUp(e); };
        _view.PointerMoved += (_, e) =>
        {
            _view.PointerMove(e);
            if (_fullscreen) _menu.IsVisible = e.GetPosition(this).Y < 24 || _menu.IsOpen; // fullscreen: the menu at the top edge
        };
        _view.PointerExited += (_, _) => session.Host.Pointer.Leave();
        _commands.PointerChanged += _view.UpdateCursor;
        Activated += (_, _) => session.Platform.KeyBoard.WindowActive = true;
        Deactivated += (_, _) => session.Platform.KeyBoard.WindowActive = false;
        _timer.Tick += (_, _) => Tick();
        Opened += (_, _) =>
        {
            _timer.Start();
            _view.Focus();
            if (_startupGame != null) _commands.OpenGame(_startupGame);
            else if (session.Settings.Library.ShowOnStartup && session.Settings.Library.EffectiveFolder != null) ShowLibrary(); // as the Windows app at start
            // the IDE servers and strict mode the settings ask for (IdeToolsModel, as the Windows app); an IDE's launch opens the game here
            session.Host.DebugLaunch = path => Dispatcher.UIThread.Invoke(() => _commands.OpenGame(path)) ? null : "BeamRacer could not open " + path;
            session.Host.DebugServerChanged += DebugServerChanged;
            session.Host.LuaBreak += LuaBreak; // a script's emu.breakexecution
            if (IdeToolsModel.StartFromSettings(session.Host, session.Settings) is { } ideError) Status(ideError);
        };
        Closing += (_, _) =>
        {
            _timer.Stop();
            session.Host.DebugServerChanged -= DebugServerChanged;
            session.Host.LuaBreak -= LuaBreak;
            session.Host.DebugLaunch = null;
            if (session.Host.Presenter == _vblank) session.Host.Presenter = null;
            _vblank?.Dispose();
            _view.ShutdownD3D(); // before the window goes: the emulation thread presents into its native window
            _commands.CloseVr();
            session.Host.SaveExitState(); // the "on close" auto state, as the Windows app writes it at exit
            BatterySyncModel.OnExit(session.Host, session.Settings); // the save sync folder, as the Windows app syncs at exit
        };
    }

    ConsoleSystem? Running() => _session.Host.IsLoaded ? _session.Host.RunningSystem : null;

    readonly Dictionary<NesCore.Scripting.LuaCanvas, LuaCanvasWindow> _canvases = [];

    void DebugServerChanged() => Status(_session.Host.DebugServerStatus ?? "Debug server off");
    void LuaBreak() => Dispatcher.UIThread.Post(() => ShowTool(ToolWindow.Debugger));

    /// <summary>Open canvas windows of the running script (the selftest).</summary>
    internal IEnumerable<LuaCanvasWindow> CanvasWindows => _canvases.Values;

    /// <summary>Canvas windows follow the script's canvases (gui.createcanvas): opened when created, drawn when the script publishes
    /// a new picture, closed when the script closes them or stops (as the Windows app's MainForm.Lua.cs).</summary>
    internal void SyncLuaCanvases()
    {
        var list = _session.Host.Lua.Canvases;
        if (list.Length == 0 && _canvases.Count == 0) return;
        foreach (var c in list)
        {
            if (c.Closed || _canvases.ContainsKey(c)) continue;
            var w = new LuaCanvasWindow(c);
            if (c.LocationX != int.MinValue) w.Position = new Avalonia.PixelPoint(c.LocationX, c.LocationY);
            else w.Position = new Avalonia.PixelPoint(Position.X + (int)Bounds.Width + 8, Position.Y + 30 * _canvases.Count);
            _canvases[c] = w;
            w.Show(this);
        }
        foreach (var (c, w) in _canvases.ToList())
        {
            if (c.Closed || Array.IndexOf(list, c) < 0) { _canvases.Remove(c); w.CloseFromScript(); continue; }
            w.Pump();
        }
    }

    void Tick()
    {
        var host = _session.Host;
        SyncLuaCanvases();
        bool nsf = host.Nsf != null, music = host.MusicActive && !nsf;
        if (_music.IsVisible != music || _nsf.IsVisible != nsf) { _music.IsVisible = music; _nsf.IsVisible = nsf; _view.IsVisible = !music && !nsf; }
        _view.SyncSurface(); // the Direct3D view's window shows while a game's picture does (GameView.D3D.cs)
        // controller hotkeys (polled: they have no key events)
        UInt128 fired = _controllersOpen ? 0 : host.Input.PollPadHotkeys(); // the Controllers window reads the pads itself
        for (int h = 0; fired != 0; h++, fired >>= 1) if ((fired & 1) != 0) _commands.RunHotkey((Hotkey)h);
        // the menus follow the running system (an item of another system is hidden)
        var running = Running();
        if (running != _shownFor || host.IsLoaded != _shownLoaded)
        {
            _shownFor = running;
            _shownLoaded = host.IsLoaded;
            _commands.KeyboardGameChanged();
            foreach (var item in _menu.Items.OfType<MenuItem>()) MenuBuilder.Refresh(item, running);
            _view.InvalidateVisual();
        }
        host.PumpAchievementNotifications();
        UpdateRec(host);
        _commands.RepeatTick(); // frame advance / rewind held
        string kb = KeyboardMenuModel.Indicator(host, _session.Map);
        if (_kb.Text != kb) { _kb.Text = kb; _kb.IsVisible = kb.Length > 0; ToolTip.SetTip(_kb, kb == KeyboardMenuModel.IndicatorText ? KeyboardMenuModel.IndicatorTip(_session.Map) : null); }
        if (_camera.IsVisible != host.CameraInUse) _camera.IsVisible = host.CameraInUse;
        if (host.IsLoaded && host.Paused && _view.HudLive) _view.InvalidateVisual(); // counters and popups change while paused too
        long now = Environment.TickCount64;
        if (now >= _titleAt)
        {
            _titleAt = now + 500;
            FollowDisplay(host);
            _commands.FeedVrDisplay();
            Title = host.IsLoaded
                ? $"BeamRacer (preview) - {host.RomName} [{ConsoleSystems.Name(host.RunningSystem)}, {host.Fps:0.0} fps{(host.Paused ? ", paused" : "")}]"
                : "BeamRacer (cross-platform preview)";
        }
    }

    /// <summary>Sync: lock to display refresh hands the host the window's vblank clock; any other choice takes it away again (the
    /// host then paces by its timer, as before).</summary>
    void FollowDisplay(EmulatorHost host)
    {
        if (_view.D3DPresenter is { } d3d)
        {
            // the Direct3D view presents every frame and waits on its swap chain, whatever the sync choice (as the Windows app)
            _view.FollowD3D(WindowState == WindowState.Minimized);
            if (host.Presenter != d3d) host.Presenter = d3d;
            return;
        }
        if (_vblank == null) return;
        bool want = host.Sync == EmulatorHost.SyncMode.Display;
        if (want) _vblank.Follow(this);
        IFramePresenter? p = want ? _vblank : null;
        if (host.Presenter != p) host.Presenter = p;
    }

    /// <summary>The selftest: the clock the host paces by (null: its timer).</summary>
    internal IFramePresenter? HostPresenter => _session.Host.Presenter;
    internal void TestFollowDisplay() => FollowDisplay(_session.Host);

    void UpdateRec(EmulatorHost host)
    {
        string t = host.VideoRecText();
        if (t.Length == 0) { _rec.IsVisible = false; return; }
        if (_rec.Text != t) _rec.Text = t;
        bool dropped = host.Video?.DroppedFrames > 0;
        _rec.Foreground = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromUInt32(dropped ? NesCore.Branding.Theme.Amber : NesCore.Branding.Theme.Magenta));
        ToolTip.SetTip(_rec, "Recording to " + Path.GetFileName(host.VideoPath) + "." + (dropped ? " Frames were dropped: try a smaller size or Raw pixels." : ""));
        _rec.IsVisible = true;
    }

    /// <summary>The selftest: the REC field's text ("" when hidden).</summary>
    internal string RecText => _rec.IsVisible ? _rec.Text ?? "" : "";

    void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var keys = _session.Platform.KeyBoard;
        int vk = AvaloniaKeys.ToVk(e.Key, e.PhysicalKey), hid = AvaloniaKeys.ToHid(e.PhysicalKey);
        bool repeat = vk > 0 && keys.Down(vk); // the system's key repeat: a hotkey fires once per press
        keys.Set(vk, hid, true);
        if (_menu.IsOpen) return;
        var host = _session.Host;
        // keyboard capture (as the Windows app's HandleCapturedKey): every key is the machine's, only the capture key gives them
        // back; in symbolic mode a character key is left to become text (OnTextInput)
        if (host.KeyboardCapture && host.HasKeyboard)
        {
            if (!repeat && vk > 0) _commands.CapturedKey(MatchHotkey(vk, e.KeyModifiers));
            bool character = host.Keyboard.Symbolic && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt)) == 0 && NesCore.KeyboardInput.IsCharacterKey(hid);
            if (!character) e.Handled = true;
            return;
        }
        // the Family BASIC keyboard mode: every key types, only its toggle runs
        if (host.Input.KeyboardMode && _commands.KeyboardModeKey(repeat || vk <= 0 ? -1 : MatchHotkey(vk, e.KeyModifiers))) { e.Handled = true; return; }
        if (!repeat && vk > 0 && MatchHotkey(vk, e.KeyModifiers) is int h and >= 0) { _commands.RunHotkey((Hotkey)h); e.Handled = true; return; }
        if (!repeat && e.Key == Key.F1 && e.KeyModifiers == KeyModifiers.None) { ShowHelp(ContextHelp.TopicFor(this)); e.Handled = true; return; } // as the Windows app: a hotkey bound to F1 wins
        // the menu shortcuts that are not hotkeys (the Windows app's ShortcutKeys)
        if (!repeat && e.Key == Key.O && e.KeyModifiers == KeyModifiers.Control) { OpenGameDialog(); e.Handled = true; return; }
        if (!repeat && e.Key == Key.O && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift)) { ShowLibrary(); e.Handled = true; return; }
        if (!repeat && e.Key == Key.D && e.KeyModifiers == KeyModifiers.Control && _session.Host.IsLoaded) { ShowTool(ToolWindow.Debugger); e.Handled = true; return; }
        if (!repeat && e.Key == Key.L && e.KeyModifiers == KeyModifiers.Control) { ShowTool(ToolWindow.Lua); e.Handled = true; return; }
        if (!repeat && e.Key == Key.OemComma && e.KeyModifiers == KeyModifiers.Control) { ShowSettings(null); e.Handled = true; return; }
        // a game's keys must not move the focus or open the menu (Alt, F10, arrows, Tab)
        if (_session.Host.IsLoaded) e.Handled = true;
    }

    /// <summary>Symbolic typing while the keyboard is captured: the characters typed are typed on the machine.</summary>
    void OnTextInput(object? sender, TextInputEventArgs e)
    {
        var host = _session.Host;
        if (!host.KeyboardCapture || !host.HasKeyboard || !host.Keyboard.Symbolic || string.IsNullOrEmpty(e.Text)) return;
        foreach (char ch in e.Text) if (!char.IsControl(ch)) host.Keyboard.TypeChar(ch);
        e.Handled = true;
    }

    void OnKeyUp(object? sender, KeyEventArgs e)
    {
        _session.Platform.KeyBoard.Set(AvaloniaKeys.ToVk(e.Key, e.PhysicalKey), AvaloniaKeys.ToHid(e.PhysicalKey), false);
        if (_session.Host.IsLoaded && !_menu.IsOpen) e.Handled = true;
    }

    /// <summary>The hotkey bound to a key with exactly these modifiers (-1 = none); a modifier bound on its own counts without
    /// its own modifier flag, as the Windows app matches it.</summary>
    int MatchHotkey(int vk, KeyModifiers km)
    {
        int mods = (km.HasFlag(KeyModifiers.Shift) ? NesEmu.Bind.ModShift : 0) | (km.HasFlag(KeyModifiers.Control) ? NesEmu.Bind.ModCtrl : 0) | (km.HasFlag(KeyModifiers.Alt) ? NesEmu.Bind.ModAlt : 0);
        int own = vk switch { Vk.LShift or Vk.RShift => NesEmu.Bind.ModShift, Vk.LControl or Vk.RControl => NesEmu.Bind.ModCtrl, Vk.LMenu or Vk.RMenu => NesEmu.Bind.ModAlt, _ => 0 };
        var ic = _session.Host.Nes.InputConfig;
        bool powerPad = ic.Port1 is NesCore.PortDevice.PowerPadA or NesCore.PortDevice.PowerPadB || ic.Port2 is NesCore.PortDevice.PowerPadA or NesCore.PortDevice.PowerPadB;
        return _session.Host.Input.Resolver.MatchKey(vk, mods & ~own, own == 0 && powerPad);
    }

    void Mouse(Avalonia.Input.PointerPointProperties p, bool down)
    {
        var keys = _session.Platform.KeyBoard;
        if (down)
        {
            if (p.IsLeftButtonPressed) keys.SetMouse(Vk.LButton, true);
            if (p.IsRightButtonPressed) keys.SetMouse(Vk.RButton, true);
            if (p.IsMiddleButtonPressed) keys.SetMouse(Vk.MButton, true);
        }
        else
        {
            if (!p.IsLeftButtonPressed) keys.SetMouse(Vk.LButton, false);
            if (!p.IsRightButtonPressed) keys.SetMouse(Vk.RButton, false);
            if (!p.IsMiddleButtonPressed) keys.SetMouse(Vk.MButton, false);
        }
    }

    // ------------------------------------------------------------------ IAppUi

    public async void OpenGameDialog(ConsoleSystem? asSystem = null)
    {
        try
        {
            var types = asSystem == ConsoleSystem.Atari8Bit
                ? [new FilePickerFileType("Atari computer cartridge (*.rom, *.bin, *.zip)") { Patterns = ["*.rom", "*.bin", "*.zip"] }, FilePickerFileTypes.All]
                : GameFileTypes.All().Select(t => new FilePickerFileType(t.Name) { Patterns = t.Patterns }).ToList();
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = asSystem == ConsoleSystem.Atari8Bit ? "Open an Atari computer cartridge" : "Open game",
                AllowMultiple = false,
                FileTypeFilter = types,
            }).ConfigureAwait(true);
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) _commands.OpenGame(path, asSystem);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status("Open game: " + e.Message);
        }
    }

    public async void ChooseGwArtworkFolder()
    {
        try
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Folder with Game & Watch .mgw files (read only)", AllowMultiple = false }).ConfigureAwait(true);
            if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path) _commands.SetGwArtworkFolder(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status("Artwork folder: " + e.Message);
        }
    }

    public async void OpenLuaDialog()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Run a Lua script",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Lua script (*.lua)") { Patterns = ["*.lua"] }, FilePickerFileTypes.All],
            }).ConfigureAwait(true);
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) _commands.RunLua(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status("Lua script: " + e.Message);
        }
    }

    LibraryWindow? _library;

    /// <summary>One library window: brought to the front when it is open.</summary>
    bool _controllersOpen;

    /// <summary>Emulation &gt; Game Boy &gt; Tilt controls: modal; OK keeps the keys, stick and strengths.</summary>
    public async void ShowTiltControls() => await new TiltControlsWindow(_commands.Sensors, _session.Settings).ShowDialog(this).ConfigureAwait(true);

    SettingsWindow? _settingsWindow;

    /// <summary>File &gt; Settings… (Ctrl+,), the Emulation menu's system settings item, View &gt; Picture settings… and the items that
    /// moved into the window: one window, not modal (the game and the hotkeys keep running), brought to the front at the page
    /// asked for when it is open.</summary>
    public void ShowSettings(string? pageId)
    {
        if (_settingsWindow != null) { if (pageId != null) _settingsWindow.Select(pageId); _settingsWindow.Activate(); return; }
        var running = Running();
        var model = new SettingsModel(_session.Settings, _session.Host, new SettingsApp(_commands), SettingApps.Avalonia);
        _settingsWindow = new SettingsWindow(model, running, pageId ?? AppMenus.SystemPageId(running), Status) { HardcoreQuestion = _commands.ConfirmHardcore };
        ContextHelp.Attach(_settingsWindow, ShowHelp); // F1: the shown page's topic
        _settingsWindow.Closed += (_, _) => { _settingsWindow = null; foreach (var item in _menu.Items.OfType<MenuItem>()) MenuBuilder.Refresh(item, Running()); };
        _settingsWindow.Show(this);
    }

    /// <summary>The open Settings window (selftest), or null.</summary>
    internal SettingsWindow? OpenSettings => _settingsWindow;

    /// <summary>Input &gt; Controllers: modal; OK applies the bindings, devices and auto-select choice.</summary>
    public async void ShowControllers()
    {
        if (_controllersOpen) return;
        var h = _session.Host;
        var kb = h.Core.Input.Keyboard;
        var dlg = new ControllersWindow(_session.Platform.Pads, _session.Map, h.Nes.InputConfig, _session.Settings.AutoDevices, ConsoleSystems.InputFamily(h.RunningSystem),
            kb, kb != null && _session.Settings.KeyboardMaps.TryGetValue(EmulatorHost.SystemIdOf(h.RunningSystem), out var kt) ? NesCore.KeyboardBindings.Parse(kt) : null);
        _controllersOpen = true;
        try
        {
            await dlg.ShowDialog(this);
            if (dlg.Accepted) { _commands.ApplyKeyboard(dlg.KeyboardBindings); _commands.ApplyControllers(dlg.Map, dlg.Config, dlg.AutoDevices); }
        }
        finally { _controllersOpen = false; }
    }

    MemoryCardsWindow? _cards;

    /// <summary>File &gt; Memory cards: one modeless window (brought to the front when it is open).</summary>
    public void ShowMemoryCards()
    {
        if (_cards != null) { _cards.Activate(); return; }
        _cards = new MemoryCardsWindow(_session, this);
        _cards.Closed += (_, _) => _cards = null;
        _cards.Show(this);
    }

    BarcodeWindow? _barcode;

    /// <summary>Input &gt; Datach barcode: one modeless window (brought to the front when it is open).</summary>
    public void ShowBarcode()
    {
        if (!_session.Host.HasBarcodeReader) { Status("This game has no barcode reader (only Datach games do)"); return; }
        if (_barcode != null) { _barcode.Activate(); return; }
        _barcode = new BarcodeWindow(_session);
        _barcode.Closed += (_, _) => _barcode = null;
        _barcode.Show(this);
    }

    AchievementsWindow? _ra;

    public async void ShowRaLogin()
    {
        var s = _session.Host.Achievements;
        if (s == null || s.IsLoggedIn) return;
        var dlg = new RaLoginWindow(s, _session.Settings.RaUser);
        if (await dlg.ShowDialog<bool>(_ra ?? (Window)this).ConfigureAwait(true)) _commands.RaLoggedIn();
    }

    public void ShowAchievements()
    {
        var s = _session.Host.Achievements;
        if (s == null || _session.RaBadges == null || _session.RaAvatars == null) { Status("RetroAchievements is not available in this window"); return; }
        if (_ra != null) { _ra.Activate(); return; }
        _ra = new AchievementsWindow(s, _session.RaBadges, _session.RaAvatars, ShowRaLogin, _commands.RaLogout, _commands.RaSwitchUser);
        void Changed() => _ra?.RefreshLists();
        _commands.AchievementsChanged += Changed;
        _ra.Closed += (_, _) => { _commands.AchievementsChanged -= Changed; _ra = null; };
        _ra.Show(this);
    }

    public Task<bool> OpenUrl(string url) => Launcher.LaunchUriAsync(new Uri(url));

    public async void ShowNetplay(bool host)
    {
        var h = _session.Host;
        if (host && !h.IsLoaded) { await Dialogs.Tell(this, "BeamRacer", "Load a ROM first.").ConfigureAwait(true); return; }
        if (h.NetplayActive) { Status("A netplay session is running"); return; }
        var w = new NetplayWindow(_commands, host, host && _session.Settings.NetplayRomSending && !h.EphemeralGame);
        await w.ShowDialog<bool>(this).ConfigureAwait(true);
    }

    NetplayStatsWindow? _npStats;
    readonly Dictionary<ToolWindow, Window> _tools = [];

    public async void ShowTool(ToolWindow tool)
    {
        var h = _session.Host;
        if (ToolWindows.HardcoreName(tool) is { } feature && h.HardcoreBlocks(feature)) return;
        if (!ToolWindows.Offered(tool, h)) { Status(tool == ToolWindow.Tas && h.MusicMode ? TasProject.NotForMusic + "." : "Load a game the window can show first."); return; }
        if (_tools.TryGetValue(tool, out var open)) { open.Activate(); return; }
        if (tool is ToolWindow.Tas or ToolWindow.Debugger or ToolWindow.Cdl or ToolWindow.Strict && h.Netplay != null) { Status((ToolWindows.HardcoreName(tool) ?? "The tool") + " is off during netplay."); return; }
        var w = ToolWindows.Create(tool, _session, this);
        if (tool == ToolWindow.Cheats) { await w.ShowDialog(this).ConfigureAwait(true); return; }
        _tools[tool] = w;
        w.Closed += (_, _) => _tools.Remove(tool);
        w.Show(this);
    }

    public void ShowNetplayStats()
    {
        if (_npStats != null) { _npStats.Activate(); return; }
        _npStats = new NetplayStatsWindow(_session.Host);
        _npStats.Closed += (_, _) => _npStats = null;
        _npStats.Show(this);
    }

    public async Task<string?> PickFolder(string title)
    {
        try
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false }).ConfigureAwait(true);
            return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status(title + ": " + e.Message);
            return null;
        }
    }

    public void ShowLibrary(bool systemsIfMany = false)
    {
        if (_library != null) _library.Activate();
        else
        {
            _library = new LibraryWindow(_session, _commands);
            _library.Closed += (_, _) => _library = null;
            double k = DesktopScaling; // centred on this window (CenterOwner needs an owner)
            _library.WindowStartupLocation = WindowStartupLocation.Manual;
            _library.Position = new Avalonia.PixelPoint(Position.X + (int)((Bounds.Width - _library.Width) * k / 2), Math.Max(0, Position.Y + (int)((Bounds.Height - _library.Height) * k / 2)));
            _library.Show(); // not owned: the game window can come in front of it, and it has its own taskbar button
        }
        if (systemsIfMany) _library.ShowSystemsIfMany();
    }

    HelpWindow? _help;

    /// <summary>One help window: shown again (at the target) when it is open.</summary>
    public async Task<string?> ClipboardText() => Clipboard is { } cb ? await cb.TryGetTextAsync().ConfigureAwait(true) : null;

    public bool IsFullscreen => _fullscreen;

    public string HdrStatus => _view.HdrStatus;
    public string RendererName => _view.RendererName;

    /// <summary>The Direct3D 11 view was turned on or off, or an HDR choice changed: the view follows at once.</summary>
    public void RendererSettingsChanged()
    {
        if (_session.Settings.Direct3DView) _view.RetryD3D(); // turned on again: a failed start is tried once more
        _view.SyncSurface();
        _view.ApplyHdrSettings();
        FollowDisplay(_session.Host);
        _view.InvalidateVisual();
    }

    VrSettingsWindow? _vrSettings;

    /// <summary>Settings &gt; VR &gt; VR settings: one window, raised when open.</summary>
    public void ShowVrSettings()
    {
        if (_vrSettings != null) { _vrSettings.Activate(); return; }
        _vrSettings = new VrSettingsWindow(_session.Settings, _commands.VrSettingsChanged);
        _vrSettings.Closed += (_, _) => _vrSettings = null;
        _vrSettings.Show(this);
    }

    /// <summary>View &gt; Fullscreen (and its hotkey), as the Windows app: the menu and status bar go, the menu comes back while the
    /// mouse is at the top edge.</summary>
    public void ToggleFullscreen()
    {
        _fullscreen = !_fullscreen;
        if (_fullscreen) { _beforeFullscreen = WindowState; WindowState = WindowState.FullScreen; }
        else WindowState = _beforeFullscreen == WindowState.FullScreen ? WindowState.Normal : _beforeFullscreen;
        _menu.IsVisible = !_fullscreen;
        _statusBar.IsVisible = !_fullscreen;
        _view.InvalidateVisual();
    }

    InfoWindowBase? _licences, _plugins;

    /// <summary>Help &gt; Licences… and Plugins…: one window each, raised when open.</summary>
    public void ShowInfo(InfoWindow window)
    {
        ref var w = ref window == InfoWindow.Licences ? ref _licences : ref _plugins;
        if (w != null) { w.Activate(); return; }
        var made = window == InfoWindow.Licences ? (InfoWindowBase)new LicencesWindow() : new PluginsWindow(_session.Settings);
        made.Closed += (_, _) => { if (window == InfoWindow.Licences) _licences = null; else _plugins = null; };
        w = made;
        made.Show(this);
    }

    public void ShowHelp(string target)
    {
        if (_help == null)
        {
            _help = new HelpWindow(target);
            _help.Closed += (_, _) => _help = null;
            _help.Show(this);
        }
        else
        {
            if (target.Length > 0) _help.Navigate(target);
            _help.Activate();
        }
    }

    public void Exit() => Close();

    string _statusText = "";

    public void Status(string text) => Dispatcher.UIThread.Post(() => _status.Text = _statusText = text);

    /// <summary>A menu item's description in the status line while the pointer is on it; the last message comes back after.</summary>
    void MenuHint(string? text) => _status.Text = text ?? _statusText;

    public void Warn(string title, string text) => _ = Dialogs.Tell(this, title, text);

    public void OpenFolder(string path) => _ = Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path));

    public async Task<string?> RenderMovie(NesCore.Movie movie, string path, string movieName)
    {
        var w = new VideoRenderWindow(_session.Host, movie, path, movieName, _session.Settings.Video.Clone(), _session.View);
        await w.ShowDialog(this).ConfigureAwait(true);
        Status(w.Result);
        return w.Error;
    }

    public Task<bool> Ask(string title, string text) => Dialogs.Ask(this, title, text, "Yes");

    public async Task<string?> PickFile(string title, IReadOnlyList<(string Name, string[] Patterns)> types, string? folder)
    {
        try
        {
            var start = folder != null && Directory.Exists(folder) ? await StorageProvider.TryGetFolderFromPathAsync(folder).ConfigureAwait(true) : null;
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                SuggestedStartLocation = start,
                FileTypeFilter = types.Select(t => new FilePickerFileType(t.Name) { Patterns = t.Patterns }).ToList(),
            }).ConfigureAwait(true);
            return files.Count > 0 ? files[0].TryGetLocalPath() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status(title + ": " + e.Message);
            return null;
        }
    }

    public async Task<string?> PickSaveFile(string title, (string Name, string[] Patterns) type, string suggestedName)
    {
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                SuggestedFileName = suggestedName,
                DefaultExtension = type.Patterns[0].TrimStart('*', '.'),
                FileTypeChoices = [new FilePickerFileType(type.Name) { Patterns = type.Patterns }],
            }).ConfigureAwait(true);
            return file?.TryGetLocalPath();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Status(title + ": " + e.Message);
            return null;
        }
    }
}
