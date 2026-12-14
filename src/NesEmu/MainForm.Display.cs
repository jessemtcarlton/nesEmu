using NesCore.Display;

namespace NesEmu;

/// <summary>View menu display options, fullscreen and screenshots.</summary>
public sealed partial class MainForm
{
    readonly Dictionary<AspectMode, ToolStripMenuItem> _aspectItems = new();
    readonly Dictionary<FilterMode, ToolStripMenuItem> _filterItems = new();
    readonly ToolStripMenuItem _ntscMergeItem = new("NTSC: blend alternate fields (as seen on a CRT)");
    readonly ToolStripMenuItem _fullscreenItem = new("&Fullscreen") { ShortcutKeyDisplayString = "F11 / Alt+Enter" };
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
        foreach (var (m, name) in new[] { (FilterMode.Nearest, "Nearest (sharp)"), (FilterMode.Smooth, "Smooth (bilinear)"), (FilterMode.Scanlines, "Scanlines"),
                                          (FilterMode.Crt, "CRT (scanlines + bloom + aperture grille)"), (FilterMode.Ntsc, "NTSC composite (artifacts / dot crawl)") })
        {
            var mode = m;
            var it = new ToolStripMenuItem(name, null, (_, _) => UpdateDisplay(o => o.Filter = mode));
            _filterItems[m] = it;
            filter.DropDownItems.Add(it);
        }
        filter.DropDownItems.Add(new ToolStripSeparator());
        _ntscMergeItem.Click += (_, _) => UpdateDisplay(o => o.NtscMergeFields = !o.NtscMergeFields);
        filter.DropDownItems.Add(_ntscMergeItem);
        view.DropDownItems.Add(aspect);
        view.DropDownItems.Add(filter);
        view.DropDownItems.Add(new ToolStripMenuItem("&Display settings (overscan, scanlines)...", null, (_, _) => ShowDisplayDialog()));
        _fullscreenItem.Click += (_, _) => ToggleFullscreen();
        view.DropDownItems.Add(_fullscreenItem);
        RefreshDisplayChecks();
    }

    void AddScreenshotMenu(ToolStripMenuItem file)
    {
        file.DropDownItems.Add(new ToolStripMenuItem("Sc&reenshot", null, (_, _) => TakeScreenshot(false)) { ShortcutKeyDisplayString = "F12" });
        file.DropDownItems.Add(new ToolStripMenuItem("Screenshot (&filtered)", null, (_, _) => TakeScreenshot(true)) { ShortcutKeyDisplayString = "Shift+F12" });
        file.DropDownItems.Add(new ToolStripMenuItem("Open screenshots folder", null, (_, _) =>
        {
            try { Directory.CreateDirectory(Settings.ScreenshotDir); System.Diagnostics.Process.Start("explorer.exe", Settings.ScreenshotDir); } catch { }
        }));
        file.DropDownItems.Add(new ToolStripSeparator());
    }

    void RefreshDisplayChecks()
    {
        var o = _display.Options;
        foreach (var (m, it) in _aspectItems) it.Checked = m == o.Aspect;
        foreach (var (m, it) in _filterItems) it.Checked = m == o.Filter;
        _integer.Checked = o.IntegerScaling;
        _ntscMergeItem.Checked = o.NtscMergeFields;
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
        RefreshDisplayChecks();
        if (!_fullscreen) ApplyScale(_settings.Scale);
        _display.Invalidate();
    }

    /// <summary>For --display "a=1;f=4;t=8;b=8" (see DisplayOptions.Serialize): sets the display options from the command line.</summary>
    public void SetDisplayFromString(string s) => SetDisplayOptions(DisplayOptions.Parse(s, _display.Options));

    Size ScaledClientSize(int s)
    {
        var o = _display.Options;
        int w = (int)Math.Round(o.CroppedWidth * DisplayGeometry.PixelAspect(o) * s);
        return new Size(w, o.CroppedHeight * s + _menu.Height + _statusBar.Height);
    }

    void ShowDisplayDialog()
    {
        var before = _display.Options;
        using var dlg = new DisplayDialog(before, SetDisplayOptions);
        if (dlg.ShowDialog(this) != DialogResult.OK) SetDisplayOptions(before);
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
        bool want = e.Y <= 1 || (_menu.Visible && e.Y < _menu.Height + 6);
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
                var px = _display.CaptureFiltered(out int w, out int h);
                if (_settings.LuaScreenshotOverlay) px = _display.ApplyOverlay(px, ref w, ref h, true);
                PngWriter.Save(path, px, w, h);
            }
            else
            {
                var px = _display.CaptureRaw();
                int w = NesCore.Ppu.Width, h = NesCore.Ppu.Height;
                if (_settings.LuaScreenshotOverlay) px = _display.ApplyOverlay(px, ref w, ref h, false);
                PngWriter.Save(path, px, w, h);
            }
            _statusLabel.Text = "Screenshot saved: " + path;
        }
        catch (Exception ex) { _statusLabel.Text = "Screenshot failed: " + ex.Message; }
    }

    bool HandleDisplayKey(Keys keyData)
    {
        switch (keyData)
        {
            case Keys.F11:
            case Keys.Alt | Keys.Enter: ToggleFullscreen(); return true;
            case Keys.Escape when _fullscreen: ToggleFullscreen(); return true;
            case Keys.F12: TakeScreenshot(false); return true;
            case Keys.Shift | Keys.F12: TakeScreenshot(true); return true;
        }
        return false;
    }
}
