using NesCore.Display;
using NesEmu.Controls;

namespace NesEmu;

/// <summary>View menu display options, fullscreen and screenshots.</summary>
public sealed partial class MainForm
{
    readonly Dictionary<AspectMode, ToolStripMenuItem> _aspectItems = new();
    readonly Dictionary<FilterMode, ToolStripMenuItem> _filterItems = new();
    readonly Dictionary<TvFrameStyle, ToolStripMenuItem> _tvFrameItems = new();
    readonly Dictionary<HandheldFrameChoice, ToolStripMenuItem> _handheldItems = new();
    readonly Dictionary<HandheldShell, ToolStripMenuItem> _shellItems = new();
    readonly ToolStripMenuItem _backlightItem = new("&Backlit screen (pocket and wide handhelds)");
    readonly Dictionary<PictureRotation, ToolStripMenuItem> _rotationItems = new();
    readonly ToolStripMenuItem _verticalTubeItem = new("Monitor on its &side (scanlines and phosphor mask run down the screen)");
    readonly ToolStripMenuItem _ntscMergeItem = new("Blend alternate fields (as seen on a CRT)");
    readonly Dictionary<SignalMode, ToolStripMenuItem> _signalItems = new();
    readonly ToolStripMenuItem _curvatureItem = new("CRT: curved screen (Direct3D)");
    readonly ToolStripMenuItem _tvGlassItem = new("&Glass over the picture (off = pure pixels)");
    readonly ToolStripMenuItem _rendD3d = new("&Direct3D 11 (GPU shaders, vsync)"), _rendGdi = new("&GDI (CPU)");
    readonly Dictionary<EmulatorHost.SyncMode, ToolStripMenuItem> _syncItems = new();
    readonly ToolStripMenuItem _hdrStatus = new("") { Enabled = false };
    readonly ToolStripMenuItem _hdrAuto = new("HDR displays: &scRGB output that looks exactly like SDR (no Windows Auto HDR)");
    readonly ToolStripMenuItem _hdrSdr = new("HDR displays: always 8-bit SDR output (Windows Auto HDR may apply)");
    readonly ToolStripMenuItem _hdrBrightness = new("HDR &brightness");
    readonly Dictionary<int, ToolStripMenuItem> _hdrNitsItems = new();
    readonly ToolStripMenuItem _fullscreenItem = new("&Fullscreen");
    readonly ToolStripMenuItem _shotItem = new("Sc&reenshot"), _shotFItem = new("Screenshot (&filtered)");
    bool _fullscreen;
    FormBorderStyle _savedBorder;
    FormWindowState _savedState;
    Rectangle _savedBounds;

    void BuildDisplayMenu(ToolStripMenuItem view)
    {
        view.DropDownItems.Add(new ToolStripSeparator());
        var aspect = new ToolStripMenuItem("&Aspect ratio");
        foreach (var (m, name) in new[] { (AspectMode.Square, "Square pixels (1:1)"), (AspectMode.Ntsc87, "NTSC pixel aspect (8:7)"), (AspectMode.Stretch43, "4:3 stretch") })
        {
            var mode = m;
            var it = new ToolStripMenuItem(name, null, (_, _) => UpdateDisplay(o => o.Aspect = mode));
            _aspectItems[m] = it;
            aspect.DropDownItems.Add(it);
        }
        var filter = new ToolStripMenuItem("&Filter");
        foreach (var (m, name) in new[] { (FilterMode.Nearest, "Nearest (sharp)"), (FilterMode.SharpBilinear, "Sharp bilinear (clean, even pixels)"), (FilterMode.Smooth, "Smooth (bilinear)"), (FilterMode.Scanlines, "Scanlines"),
                                          (FilterMode.Crt, "CRT (scanlines + bloom + phosphor mask)") })
        {
            var mode = m;
            var it = new ToolStripMenuItem(name, null, (_, _) => UpdateDisplay(o => o.Filter = mode));
            _filterItems[m] = it;
            filter.DropDownItems.Add(it);
        }
        filter.DropDownItems.Add(new ToolStripSeparator());
        _curvatureItem.Click += (_, _) => UpdateDisplay(o => o.CrtCurvature = !o.CrtCurvature);
        filter.DropDownItems.Add(_curvatureItem);
        // the cable before the screen: any signal goes with any filter (composite with scanlines or CRT)
        var signal = new ToolStripMenuItem("Video &signal") { ToolTipText = "The cable between the console and the TV, drawn by any filter." };
        foreach (var (m, name) in new[] { (SignalMode.Rgb, "RGB (the console's pixels)"), (SignalMode.SVideo, "S-Video (soft colour)"),
                                          (SignalMode.Composite, "Composite (colour bleed, artifacts, dot crawl)"), (SignalMode.Rf, "RF (composite with aerial noise)") })
        {
            var mode = m;
            var it = new ToolStripMenuItem(name, null, (_, _) => UpdateDisplay(o => o.Signal = mode));
            _signalItems[m] = it;
            signal.DropDownItems.Add(it);
        }
        signal.DropDownItems.Add(new ToolStripSeparator());
        _ntscMergeItem.Click += (_, _) => UpdateDisplay(o => o.NtscMergeFields = !o.NtscMergeFields);
        signal.DropDownItems.Add(_ntscMergeItem);
        // a TV frame goes with any filter; the CRT filter's phosphor mask follows the set's era
        var tvFrame = new ToolStripMenuItem("&TV frame");
        foreach (var style in Enum.GetValues<TvFrameStyle>())
        {
            var st = style;
            if (st == TvFrameStyle.HandheldBrick) tvFrame.DropDownItems.Add(new ToolStripSeparator()); // the handhelds can frame a home console too
            var it = new ToolStripMenuItem(TvFrame.Name(st), null, (_, _) => UpdateDisplay(o => o.TvFrame = st));
            _tvFrameItems[st] = it;
            tvFrame.DropDownItems.Add(it);
        }
        tvFrame.DropDownItems.Add(new ToolStripSeparator());
        _tvGlassItem.Click += (_, _) => UpdateDisplay(o => o.TvGlass = !o.TvGlass);
        tvFrame.DropDownItems.Add(_tvGlassItem);
        // handheld systems' games have their own frame setting (SystemFrames.For): by default the matching handheld
        var handheld = new ToolStripMenuItem("&Handheld games (Game Boy, Color, Advance)");
        foreach (var choice in Enum.GetValues<HandheldFrameChoice>())
        {
            var ch = choice;
            var it = new ToolStripMenuItem(SystemFrames.ChoiceNames[(int)ch], null, (_, _) => UpdateDisplay(o => o.HandheldFrame = ch));
            _handheldItems[ch] = it;
            handheld.DropDownItems.Add(it);
        }
        handheld.DropDownItems.Add(new ToolStripSeparator());
        var shellMenu = new ToolStripMenuItem("&Shell colour (pocket and wide)");
        foreach (var shell in Enum.GetValues<HandheldShell>())
        {
            var sh = shell;
            var it = new ToolStripMenuItem(SystemFrames.ShellNames[(int)sh], null, (_, _) => UpdateDisplay(o => o.HandheldShell = sh));
            _shellItems[sh] = it;
            shellMenu.DropDownItems.Add(it);
        }
        handheld.DropDownItems.Add(shellMenu);
        _backlightItem.Click += (_, _) => UpdateDisplay(o => o.HandheldBacklight = !o.HandheldBacklight);
        handheld.DropDownItems.Add(_backlightItem);
        tvFrame.DropDownItems.Add(ForSystems(handheld, NesCore.Systems.SystemScope.GameBoyHandhelds)); // MainForm.SystemMenus.cs
        // a game made for a vertical arcade monitor (tate) is turned upright; the emulated tube can stand on its side too
        var rotation = new ToolStripMenuItem("&Rotation");
        foreach (var (r, name) in new[] { (PictureRotation.None, "&None"), (PictureRotation.Cw90, "&90\u00b0 clockwise (vertical arcade games)"),
                                          (PictureRotation.Cw180, "&180\u00b0 (upside down)"), (PictureRotation.Cw270, "&270\u00b0 clockwise (90\u00b0 anticlockwise)") })
        {
            var turn = r;
            var it = new ToolStripMenuItem(name, null, (_, _) => UpdateDisplay(o => o.Rotation = turn));
            _rotationItems[r] = it;
            rotation.DropDownItems.Add(it);
        }
        rotation.DropDownItems.Add(new ToolStripSeparator());
        _verticalTubeItem.ToolTipText = "Scanlines run down the screen, as on a vertical arcade monitor.";
        _verticalTubeItem.Click += (_, _) => UpdateDisplay(o => o.Tube = o.Tube == TubeOrientation.Vertical ? TubeOrientation.Horizontal : TubeOrientation.Vertical);
        rotation.DropDownItems.Add(_verticalTubeItem);
        view.DropDownItems.Add(aspect);
        view.DropDownItems.Add(signal);
        view.DropDownItems.Add(filter);
        view.DropDownItems.Add(rotation);
        view.DropDownItems.Add(tvFrame);
        view.DropDownItems.Add(new ToolStripMenuItem("&Display settings (overscan, scanlines, Game Boy colours)…", null, (_, _) => ShowDisplayDialog()));
        _fullscreenItem.Click += (_, _) => ToggleFullscreen();
        view.DropDownItems.Add(_fullscreenItem);
        var rend = new ToolStripMenuItem("&Renderer");
        _rendD3d.Click += (_, _) => SetRenderer(true, true);
        _rendGdi.Click += (_, _) => SetRenderer(false, true);
        rend.DropDownItems.Add(_rendD3d);
        rend.DropDownItems.Add(_rendGdi);
        rend.DropDownItems.Add(new ToolStripSeparator());
        foreach (var (m, name) in new[] { (EmulatorHost.SyncMode.Auto, SyncAutoText),
                                          (EmulatorHost.SyncMode.Display, "Sync: lock to display refresh (smoothest on a 60 Hz display; speed follows the display, can hitch with window moves)"),
                                          (EmulatorHost.SyncMode.Timer, "Sync: timer (exact speed, no VRR)"),
                                          (EmulatorHost.SyncMode.Vrr, "Sync: variable refresh (G-Sync / FreeSync)") })
        {
            var mode = m;
            var it = new ToolStripMenuItem(name, null, (_, _) => { Host.Sync = mode; _settings.SyncMode = (int)mode; RefreshDisplayChecks(); });
            _syncItems[m] = it;
            rend.DropDownItems.Add(it);
        }
        _slowdownItem.Checked = _settings.ShowSlowdownIndicator;
        _slowdownItem.Click += (_, _) => { Host.ShowSlowdownIndicator = _settings.ShowSlowdownIndicator = _slowdownItem.Checked; };
        rend.DropDownItems.Add(_slowdownItem);
        rend.DropDownItems.Add(new ToolStripSeparator());
        rend.DropDownItems.Add(_hdrStatus);
        _hdrAuto.Click += (_, _) => SetHdr(HdrOutput.Auto, _settings.HdrWhiteNits);
        _hdrSdr.Click += (_, _) => SetHdr(HdrOutput.ForceSdr, _settings.HdrWhiteNits);
        rend.DropDownItems.Add(_hdrAuto);
        rend.DropDownItems.Add(_hdrSdr);
        foreach (int n in new[] { 0, 80, 120, 160, 200, 240, 280, 320, 400, 480 })
        {
            int nits = n;
            var it = new ToolStripMenuItem(n == 0 ? "Match Windows SDR content brightness" : n + " nits", null, (_, _) => SetHdr(_settings.HdrOutput, nits));
            _hdrNitsItems[n] = it;
            _hdrBrightness.DropDownItems.Add(it);
        }
        rend.DropDownItems.Add(_hdrBrightness);
        rend.DropDownOpening += (_, _) => { _display.UpdateHdr(); RefreshDisplayChecks(); }; // the Auto item shows what auto-detection chose
        view.DropDownItems.Add(rend);
        RefreshDisplayChecks();
    }

    const string SyncAutoText = "Sync: automatic - exact console speed (VRR pacing on variable-refresh displays)";
    readonly ToolStripMenuItem _slowdownItem = new("Flash a red mark when the emulation slows down or drops time") { CheckOnClick = true };

    void AddScreenshotMenu(ToolStripMenuItem file)
    {
        _shotItem.Click += (_, _) => TakeScreenshot(false);
        _shotFItem.Click += (_, _) => TakeScreenshot(true);
        file.DropDownItems.Add(_shotItem);
        file.DropDownItems.Add(_shotFItem);
        file.DropDownItems.Add(new ToolStripMenuItem("Open screenshots folder", null, (_, _) =>
        {
            ShellOpen.Folder(Settings.ScreenshotDir, create: true);
        }));
        file.DropDownItems.Add(new ToolStripSeparator());
    }

    void RefreshDisplayChecks()
    {
        var o = _display.Options;
        foreach (var (m, it) in _aspectItems) it.Checked = m == o.Aspect;
        foreach (var (m, it) in _filterItems) it.Checked = m == o.Filter;
        foreach (var (m, it) in _signalItems) it.Checked = m == o.Signal;
        foreach (var (m, it) in _tvFrameItems) it.Checked = m == o.TvFrame;
        foreach (var (r, it) in _rotationItems) it.Checked = r == o.Rotation;
        _verticalTubeItem.Checked = o.Tube == TubeOrientation.Vertical;
        _integer.Checked = o.IntegerScaling;
        _ntscMergeItem.Checked = o.NtscMergeFields;
        _curvatureItem.Checked = o.CrtCurvature;
        _tvGlassItem.Checked = o.TvGlass;
        foreach (var (m, it) in _handheldItems) it.Checked = m == o.HandheldFrame;
        foreach (var (m, it) in _shellItems) it.Checked = m == o.HandheldShell;
        _backlightItem.Checked = o.HandheldBacklight;
        _rendD3d.Checked = _display.GpuActive;
        _rendGdi.Checked = !_display.GpuActive;
        foreach (var (m, it) in _syncItems) { it.Checked = m == Host.Sync; it.Enabled = _display.GpuActive; }
        _hdrStatus.Text = _display.HdrStatus;
        _hdrAuto.Checked = _settings.HdrOutput != HdrOutput.ForceSdr;
        _hdrSdr.Checked = _settings.HdrOutput == HdrOutput.ForceSdr;
        _hdrAuto.Enabled = _hdrSdr.Enabled = _display.GpuActive;
        _hdrBrightness.Enabled = _display.GpuActive && _settings.HdrOutput != HdrOutput.ForceSdr;
        foreach (var (n, it) in _hdrNitsItems) it.Checked = n == _settings.HdrWhiteNits;
        if (_hdrNitsItems.TryGetValue(0, out var match))
            match.Text = "Match Windows SDR content brightness" + (_display.WindowsSdrWhiteNits > 0 ? $" ({_display.WindowsSdrWhiteNits:0} nits)" : "");
        _slowdownItem.ToolTipText = "So far: " + Host.SlowdownSummary;
        if (_syncItems.TryGetValue(EmulatorHost.SyncMode.Auto, out var auto))
            auto.Text = Host.AutoVrr && Host.AutoVrrReason is { } why ? $"Sync: automatic - {why}, VRR pacing" : SyncAutoText;
    }

    /// <summary>Applies a change to a copy of the display options, then stores, persists on exit and redraws.</summary>
    void UpdateDisplay(Action<DisplayOptions> change)
    {
        var o = _display.Options.Clone();
        change(o);
        SetDisplayOptions(o.Normalize());
    }

    void SetDisplayOptions(DisplayOptions o)
    {
        _display.Options = o;
        _settings.Display = o;
        Host.SetGbPalette(o.GameBoyPalette == GameBoyPalette.ClassicGreen);
        RefreshDisplayChecks();
        if (!_fullscreen) ApplyScale(_settings.Scale);
        _display.Invalidate();
    }

    /// <summary>For --display "a=1;f=4;t=8;b=8" (see DisplayOptions.Serialize): sets the display options from the command line.</summary>
    public void SetDisplayFromString(string s) => SetDisplayOptions(DisplayOptions.Parse(s, _display.Options));

    Size ScaledClientSize(int s)
    {
        var o = _display.DrawnOptions; // the running console's picture size (the Game Boy's is smaller)
        var (w, h) = DisplayGeometry.ScaledSize(o, s * DisplayGeometry.WindowScaleFactor(o.System)); // turned with the picture (the Pokémon Mini's at twice)
        (w, h) = TvFrame.ViewSizeFor(o.ActiveTvFrame, w, h); // room for the TV set around the picture
        w = Math.Max(w, MenuWidth()); // a small picture (Game Boy) must not push menus into the overflow
        return new Size(w, h + _menu.Height + _statusBar.Height);
    }

    /// <summary>Width the visible top-level menus need side by side.</summary>
    int MenuWidth()
    {
        int w = _menu.Padding.Horizontal;
        foreach (ToolStripItem it in _menu.Items) if (it.Available) w += it.GetPreferredSize(Size.Empty).Width + it.Margin.Horizontal;
        return w;
    }

    void ShowDisplayDialog()
    {
        var before = _display.Options;
        var inputBefore = _settings.InputDisplay;
        using var dlg = new DisplayDialog(before, SetDisplayOptions, inputBefore, SetInputDisplayOptions);
        if (dlg.ShowDialog(this) != DialogResult.OK) { SetDisplayOptions(before); SetInputDisplayOptions(inputBefore); }
    }

    // ------------------------------------------------------------------ renderer
    /// <summary>The game view (selftest / pacing test hooks).</summary>
    public Controls.DisplayControl GameView => _display;

    /// <summary>Starts the configured renderer once the window exists; Direct3D 11 falls back to GDI with a status message.</summary>
    void InitRenderer()
    {
        Host.Sync = (EmulatorHost.SyncMode)Math.Clamp(_settings.SyncMode, 0, 3);
        Host.ShowSlowdownIndicator = _settings.ShowSlowdownIndicator;
        _display.RendererFallback += why => { _statusLabel.Text = why + " - switched to GDI"; RefreshDisplayChecks(); };
        _display.HdrChanged += RefreshDisplayChecks;
        _display.SetHdrOptions(_settings.HdrOutput, _settings.HdrWhiteNits);
        SetRenderer(!string.Equals(_settings.Renderer, "GDI", StringComparison.OrdinalIgnoreCase), false);
        LocationChanged += (_, _) => _display.UpdateRefresh();
        Resize += (_, _) => _display.UpdateRefresh();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        FormClosed += (_, _) => Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
    }

    void OnDisplaySettingsChanged(object? sender, EventArgs e) => BeginInvokeSafe(_display.UpdateRefresh);

    /// <summary>View > Renderer HDR items: output mode (automatic scRGB / always SDR) and white level (0 = Windows' setting).</summary>
    void SetHdr(int mode, int nits)
    {
        _settings.HdrOutput = mode is HdrOutput.Auto or HdrOutput.ForceSdr ? mode : HdrOutput.Auto;
        _settings.HdrWhiteNits = nits == 0 ? 0 : Math.Clamp(nits, HdrOutput.MinNits, HdrOutput.MaxNits);
        _display.SetHdrOptions(_settings.HdrOutput, _settings.HdrWhiteNits);
        _settings.Save();
        RefreshDisplayChecks();
        _statusLabel.Text = _display.HdrStatus;
    }

    void SetRenderer(bool d3d, bool save)
    {
        if (!_display.SetRenderer(d3d, out var err)) _statusLabel.Text = "Direct3D 11 unavailable (" + err + ") - using GDI";
        else if (save) _statusLabel.Text = "Renderer: " + _display.RendererName;
        if (save) { _settings.Renderer = d3d ? "D3D11" : "GDI"; _settings.Save(); }
        RefreshDisplayChecks();
        _display.Invalidate();
    }

    // ------------------------------------------------------------------ fullscreen
    void ToggleFullscreen()
    {
        if (!_fullscreen)
        {
            _savedBorder = FormBorderStyle; _savedState = WindowState; _savedBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            _fullscreen = true;
            _statusBar.Visible = false;
            _menu.Visible = false;
            WindowState = FormWindowState.Normal;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
            _display.MouseMove += FullscreenMouse;
        }
        else
        {
            _fullscreen = false;
            _display.MouseMove -= FullscreenMouse;
            Cursor.Show();
            FormBorderStyle = _savedBorder;
            WindowState = _savedState;
            if (_savedState == FormWindowState.Normal) Bounds = _savedBounds;
            _menu.Visible = true;
            _statusBar.Visible = true;
        }
        _fullscreenItem.Checked = _fullscreen;
        _display.Invalidate();
    }

    /// <summary>In fullscreen the menu is hidden until the mouse touches the top edge.</summary>
    void FullscreenMouse(object? sender, MouseEventArgs e)
    {
        if (!_fullscreen) return;
        bool want = e.Y <= 1 || (_menu.Visible && e.Y < _menu.Height + _display.Px(6));
        if (want != _menu.Visible) { _menu.Visible = want; _display.BringToFront(); }
    }

    // ------------------------------------------------------------------ screenshots
    void TakeScreenshot(bool filtered)
    {
        if (!Host.IsLoaded) { _statusLabel.Text = "No ROM loaded"; return; }
        try
        {
            Directory.CreateDirectory(Settings.ScreenshotDir);
            string name = string.Concat(Host.RomName.Select(c => Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 ? '_' : c));
            string path = Path.Combine(Settings.ScreenshotDir, $"{name}_{DateTime.Now:yyyyMMdd_HHmmss_fff}{(filtered ? "_filtered" : "")}.png");
            if (filtered)
            {
                var px = _display.CaptureFilteredWithOverlay(_settings.LuaScreenshotOverlay, out int w, out int h);
                PngWriter.Save(path, px, w, h);
            }
            else if (_display.CaptureRawHd(out int hw, out int hh) is { } hdpx)
            {
                hdpx = FrameFilter.Turned(hdpx, hw, hh, _display.Options.QuarterTurns, out hw, out hh); // as the screen shows it
                PngWriter.Save(path, hdpx, hw, hh); // HD pack picture at the pack's resolution
            }
            else
            {
                var px = _display.CaptureRaw(out int w, out int h);
                if (_settings.LuaScreenshotOverlay && Host.NesActive) px = _display.ApplyOverlay(px, ref w, ref h, false);
                px = FrameFilter.Turned(px, w, h, _display.Options.QuarterTurns, out w, out h); // a tate game upright, as on screen
                PngWriter.Save(path, px, w, h);
            }
            _statusLabel.Text = "Screenshot saved: " + path;
        }
        catch (Exception ex) { _statusLabel.Text = "Screenshot failed: " + ex.Message; }
    }

    bool HandleDisplayKey(Keys keyData)
    {
        // Esc always leaves fullscreen (fixed); fullscreen / screenshots themselves are hotkeys (MainForm.Input.cs)
        if (keyData == Keys.Escape && _fullscreen) { ToggleFullscreen(); return true; }
        return false;
    }
}
