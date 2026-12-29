using NesCore;
using NesEmu.Viewers;

namespace NesEmu;

// TAS tools in the main window: TAS editor, on-screen display toggles, autofire / autohold, frame advance / frame rewind with
// hold-to-repeat, movie shortcuts (read-only toggle, play from start) and BizHawk .bk2 import/export.
public sealed partial class MainForm
{
    TasEditorForm? _tas;
    readonly System.Windows.Forms.Timer _repeatTimer = new() { Interval = 16 };
    Hotkey _repeatKey;
    long _repeatStart;
    const int RepeatDelayMs = 400;
    readonly Dictionary<OsdItems, ToolStripMenuItem> _osdItems = new();

    public TasEditorForm ShowTasEditor()
    {
        if (_tas == null || _tas.IsDisposed)
        {
            if (!Host.IsLoaded) { _statusLabel.Text = "Load a ROM first"; }
            if (NetBlocked()) return _tas!;
            var f = new TasEditorForm(Host, _settings);
            f.Location = new Point(Left + this.Px(60), Top + this.Px(40));
            f.Owner = this;
            f.FormClosed += (_, _) => { if (_tas == f) _tas = null; _display.Redraw(); };
            _tas = f;
            f.Show();
        }
        else
        {
            if (_tas.WindowState == FormWindowState.Minimized) _tas.WindowState = FormWindowState.Normal;
            _tas.Activate();
        }
        return _tas;
    }

    void InitTas()
    {
        _repeatTimer.Tick += (_, _) => RepeatTick();
        Host.TasSeekDone += () => BeginInvokeSafe(() => _display.Redraw());
        Host.InputDisplay.Options = _settings.InputDisplay;
        _display.Osd = HudText.FromSettings(_settings);
        FormClosed += (_, _) => _repeatTimer.Stop();
    }

    // ------------------------------------------------------------------ OSD
    ToolStripMenuItem BuildOsdMenu()
    {
        var m = new ToolStripMenuItem("On-screen &display");
        foreach (var (item, text) in new[] { (OsdItems.FrameCounter, "&Frame counter"), (OsdItems.LagCounter, "&Lag counter (red on a lag frame)"), (OsdItems.InputDisplay, "&Input display"),
                     (OsdItems.Rerecords, "&Rerecord count"), (OsdItems.MovieMode, "&Movie mode (REC / PLAY RO / RW)") })
        {
            var it = new ToolStripMenuItem(text, null, (_, _) => ToggleOsd(item));
            _osdItems[item] = it;
            m.DropDownItems.Add(it);
        }
        m.DropDownItems.Add(BuildInputDisplayMenu());
        void Refresh() { foreach (var (k, it) in _osdItems) it.Checked = (_display.Osd & k) != 0; }
        m.DropDownOpening += (_, _) => Refresh();
        // stays open on a choice: each switch ticks at once, and so does the input display's look (MenuStaysOpen.cs)
        return MenuStaysOpen.Apply(m, () => { Refresh(); _inputLookRefresh?.Invoke(); });
    }

    ToolStripMenuItem? _inputDisplayModeItem;
    Action? _inputLookRefresh;

    /// <summary>View > On-screen display > Input display look: text or diagram, corner, size, opacity, players (also on Settings > On-screen display).</summary>
    ToolStripMenuItem BuildInputDisplayMenu()
    {
        var m = new ToolStripMenuItem("Input display &look");
        var checks = new List<(ToolStripMenuItem Item, Func<InputDisplayOptions, bool> On)>();
        void Item(ToolStripMenuItem parent, string text, Func<InputDisplayOptions, bool> on, Func<InputDisplayOptions, InputDisplayOptions> change)
        {
            var it = new ToolStripMenuItem(text, null, (_, _) => SetInputDisplayOptions(change(_settings.InputDisplay)));
            parent.DropDownItems.Add(it);
            checks.Add((it, on));
        }
        Item(m, "&Text (button names)", o => o.Mode == InputDisplayMode.Text, o => o with { Mode = InputDisplayMode.Text });
        _inputDisplayModeItem = new ToolStripMenuItem("&Diagram (controller drawing)", null, (_, _) => SetInputDisplayOptions(_settings.InputDisplay with { Mode = InputDisplayMode.Diagram }));
        m.DropDownItems.Add(_inputDisplayModeItem);
        checks.Add((_inputDisplayModeItem, o => o.Mode == InputDisplayMode.Diagram));
        m.DropDownItems.Add(new ToolStripSeparator());
        var corner = new ToolStripMenuItem("&Corner");
        foreach (var (c, text) in new[] { (InputDisplayCorner.TopLeft, "Top &left"), (InputDisplayCorner.TopRight, "Top &right"), (InputDisplayCorner.BottomLeft, "&Bottom left"), (InputDisplayCorner.BottomRight, "Bottom ri&ght") })
            Item(corner, text, o => o.Corner == c, o => o with { Corner = c });
        var size = new ToolStripMenuItem("&Size");
        foreach (var (z, text) in new[] { (InputDisplaySize.Small, "&Small"), (InputDisplaySize.Medium, "&Medium"), (InputDisplaySize.Large, "&Large") })
            Item(size, text, o => o.Size == z, o => o with { Size = z });
        var opacity = new ToolStripMenuItem("&Opacity");
        foreach (int p in new[] { 100, 75, 50, 25 })
            Item(opacity, p + "%", o => o.Opacity == p, o => o with { Opacity = p });
        var players = new ToolStripMenuItem("&Players");
        for (int i = 0; i < 5; i++) // five: the PC Engine's multitap
        {
            int bit = 1 << i;
            Item(players, "Player &" + (i + 1), o => (o.Players & bit) != 0, o => o with { Players = (o.Players ^ bit) == 0 ? o.Players : o.Players ^ bit }); // at least one stays on
        }
        m.DropDownItems.AddRange(new ToolStripItem[] { corner, size, opacity, players, new ToolStripSeparator(),
            MovedItem("Display settings", "osd") }); // the look's rows are on Settings > On-screen display (MainForm.Settings.cs)
        void Refresh() { var o = _settings.InputDisplay; foreach (var (it, on) in checks) it.Checked = on(o); }
        _inputLookRefresh = Refresh;
        m.DropDownOpening += (_, _) => Refresh();
        foreach (var sub in new[] { corner, size, opacity, players }) sub.DropDownOpening += (_, _) => Refresh();
        return m;
    }

    /// <summary>Applies and keeps a new input display look (menu, Display settings, hotkey).</summary>
    void SetInputDisplayOptions(InputDisplayOptions o)
    {
        o = o.Normalize();
        _settings.InputDisplay = o;
        Host.InputDisplay.Options = o;
        _display.Redraw();
    }

    void ToggleOsd(OsdItems item)
    {
        var o = _display.Osd ^ item;
        _display.Osd = o;
        HudText.Store(_settings, item, (o & item) != 0);
        _display.Redraw();
    }

    void RefreshTasTexts()
    {
        var m = _inputMap;
        void S(OsdItems i, Hotkey h) { if (_osdItems.TryGetValue(i, out var it)) it.ShortcutKeyDisplayString = m.HotkeyText(h); }
        S(OsdItems.FrameCounter, Hotkey.ToggleFrameCounter); S(OsdItems.LagCounter, Hotkey.ToggleLagCounter); S(OsdItems.InputDisplay, Hotkey.ToggleInputDisplay);
        S(OsdItems.Rerecords, Hotkey.ToggleRerecordCount); S(OsdItems.MovieMode, Hotkey.ToggleMovieMode);
        if (_inputDisplayModeItem != null) _inputDisplayModeItem.ShortcutKeyDisplayString = m.HotkeyText(Hotkey.ToggleInputDisplayMode);
        if (_tasItem != null) _tasItem.ShortcutKeyDisplayString = m.HotkeyText(Hotkey.TasEditor);
        if (_frameRewindItem != null) _frameRewindItem.ShortcutKeyDisplayString = m.HotkeyText(Hotkey.FrameRewind);
        _movieReadOnly.ShortcutKeyDisplayString = m.HotkeyText(Hotkey.ToggleReadOnly);
        if (_moviePlayStart != null) _moviePlayStart.ShortcutKeyDisplayString = m.HotkeyText(Hotkey.PlayMovieFromStart);
    }

    ToolStripMenuItem? _tasItem, _frameRewindItem, _moviePlayStart;

    // ------------------------------------------------------------------ autofire / autohold
    ToolStripMenuItem BuildAutoMenu()
    {
        var m = new ToolStripMenuItem(KeyboardMenuModel.AutoMenuText) { ToolTipText = KeyboardMenuModel.AutoMenuTip };
        m.DropDownOpening += (_, _) => RebuildAutoMenu(m);
        m.DropDownItems.Add(new ToolStripMenuItem("(building)"));
        // stays open on a button: the ticks follow the model, copied onto the open lists (MenuStaysOpen.cs)
        return MenuStaysOpen.Apply(m, () =>
        {
            using var fresh = new ToolStripMenuItem();
            RebuildAutoMenu(fresh);
            MenuStaysOpen.CopyState(m.DropDownItems, fresh.DropDownItems);
        });
    }

    /// <summary>The shared model's items (KeyboardMenuModel.AutoItems), made again each time the menu opens.</summary>
    void RebuildAutoMenu(ToolStripMenuItem m)
    {
        m.DropDownItems.Clear();
        foreach (var it in KeyboardMenuModel.AutoItems(Host, t => _statusLabel.Text = t)) m.DropDownItems.Add(MenuItemOf(it));
    }

    // ------------------------------------------------------------------ frame advance / rewind with hold-to-repeat
    void FrameAdvancePressed(bool fromMenu = false)
    {
        if (!Host.IsLoaded) return;
        if (!fromMenu && _repeatTimer.Enabled && _repeatKey == Hotkey.FrameAdvance) return; // key auto-repeat: the timer repeats
        if (!Host.Paused) { Host.SetPausedSynced(true); UpdatePauseText(); }
        else Host.StepFrame();
        if (!fromMenu) StartRepeat(Hotkey.FrameAdvance);
    }

    void FrameRewindPressed(bool fromMenu = false)
    {
        if (!Host.IsLoaded) return;
        if (!fromMenu && _repeatTimer.Enabled && _repeatKey == Hotkey.FrameRewind) return;
        DoFrameRewind();
        if (!fromMenu) StartRepeat(Hotkey.FrameRewind);
    }

    void DoFrameRewind()
    {
        var t = Host.FrameRewind();
        UpdatePauseText();
        if (t.Length > 0) _statusLabel.Text = t;
        _display.Redraw();
    }

    void StartRepeat(Hotkey h)
    {
        _repeatKey = h;
        _repeatStart = Environment.TickCount64;
        _repeatTimer.Start();
    }

    void RepeatTick()
    {
        if (!Host.Input.HotkeyHeld(_repeatKey)) { _repeatTimer.Stop(); return; }
        if (Environment.TickCount64 - _repeatStart < RepeatDelayMs) return;
        if (_repeatKey == Hotkey.FrameAdvance) { if (Host.Paused) Host.StepFrame(); }
        else if (_repeatKey == Hotkey.FrameRewind) DoFrameRewind();
    }

    // ------------------------------------------------------------------ hotkeys
    /// <summary>TAS hotkeys; false if <paramref name="h"/> is not one of them.</summary>
    bool RunTasHotkey(Hotkey h)
    {
        switch (h)
        {
            case Hotkey.FrameAdvance: FrameAdvancePressed(); return true;
            case Hotkey.FrameRewind: FrameRewindPressed(); return true;
            case Hotkey.ToggleReadOnly: _statusLabel.Text = Host.ToggleReadOnly(); _movieReadOnly.Checked = Host.Movies.ReadOnly; _display.Redraw(); return true;
            case Hotkey.PlayMovieFromStart:
                if (NetBlocked()) return true;
                try { _statusLabel.Text = Host.PlayMovieFromStart(); } catch (Exception ex) { _statusLabel.Text = ex.Message; }
                UpdatePauseText(); _display.Redraw(); return true;
            case Hotkey.TasEditor: if (Host.MusicMode) _statusLabel.Text = TasProject.NotForMusic; else if (!HardcoreBlocked("The TAS editor")) ShowTasEditor(); return true;
            case Hotkey.ToggleFrameCounter: ToggleOsd(OsdItems.FrameCounter); return true;
            case Hotkey.ToggleLagCounter: ToggleOsd(OsdItems.LagCounter); return true;
            case Hotkey.ToggleInputDisplay: ToggleOsd(OsdItems.InputDisplay); return true;
            case Hotkey.ToggleInputDisplayMode:
            {
                var o = _settings.InputDisplay;
                SetInputDisplayOptions(o with { Mode = o.Mode == InputDisplayMode.Text ? InputDisplayMode.Diagram : InputDisplayMode.Text });
                if ((_display.Osd & OsdItems.InputDisplay) == 0) ToggleOsd(OsdItems.InputDisplay); // switching the look shows it
                return true;
            }
            case Hotkey.ToggleRerecordCount: ToggleOsd(OsdItems.Rerecords); return true;
            case Hotkey.ToggleMovieMode: ToggleOsd(OsdItems.MovieMode); return true;
        }
        return false;
    }

    /// <summary>A key pressed in a tool window (TAS editor): run the main window's hotkey for it, if any.</summary>
    internal bool ForwardHotkey(Keys keyData) => HandleHotkeyKey(keyData);

    // ------------------------------------------------------------------ bk2
    /// <summary>A .bk2 of a movie for the loaded ROM (game name + BizHawk's SHA1 of the ROM without header). Call under EmuLock.</summary>
    internal static byte[] Bk2Bytes(EmulatorHost host, Movie m, List<string>? warnings = null) => host.Bk2Bytes(m, warnings);

    /// <summary>The TAS editor's menu items: every system with a game (not the music player).</summary>
    T TasOffered<T>(T item) where T : ToolStripItem => ForSystemsWhere(item, s => s != NesCore.Systems.ConsoleSystem.Music);

    void ExportBk2()
    {
        var mv = Host.Tas?.Movie ?? Host.Movies.Movie;
        if (mv == null) return;
        using var dlg = new SaveFileDialog { Filter = "BizHawk movie (*.bk2)|*.bk2", Title = "Export movie for BizHawk", FileName = Host.RomName + ".bk2" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            byte[] data;
            var warnings = new List<string>();
            lock (Host.EmuLock) data = Bk2Bytes(Host, mv, warnings);
            File.WriteAllBytes(dlg.FileName, data);
            _statusLabel.Text = "Exported " + Path.GetFileName(dlg.FileName) + (warnings.Count > 0 ? " - " + string.Join("; ", warnings) : "");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
}
