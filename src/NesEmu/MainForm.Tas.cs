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
        var o = OsdItems.None;
        if (_settings.OsdFrameCounter) o |= OsdItems.FrameCounter;
        if (_settings.OsdLagCounter) o |= OsdItems.LagCounter;
        if (_settings.OsdInputDisplay) o |= OsdItems.InputDisplay;
        if (_settings.OsdRerecords) o |= OsdItems.Rerecords;
        if (_settings.OsdMovieMode) o |= OsdItems.MovieMode;
        Host.InputDisplay.Options = _settings.InputDisplay;
        _display.Osd = o;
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
        m.DropDownOpening += (_, _) => { foreach (var (k, it) in _osdItems) it.Checked = (_display.Osd & k) != 0; };
        return m;
    }

    ToolStripMenuItem? _inputDisplayModeItem;

    /// <summary>View > On-screen display > Input display look: text or diagram, corner, size, opacity, players (also in Display settings).</summary>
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
            new ToolStripMenuItem("Display &settings...", null, (_, _) => ShowDisplayDialog()) });
        void Refresh() { var o = _settings.InputDisplay; foreach (var (it, on) in checks) it.Checked = on(o); }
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
        _settings.OsdFrameCounter = (o & OsdItems.FrameCounter) != 0;
        _settings.OsdLagCounter = (o & OsdItems.LagCounter) != 0;
        _settings.OsdInputDisplay = (o & OsdItems.InputDisplay) != 0;
        _settings.OsdRerecords = (o & OsdItems.Rerecords) != 0;
        _settings.OsdMovieMode = (o & OsdItems.MovieMode) != 0;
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
    static readonly (byte Bit, string Name)[] AutoButtons =
    {
        (Controller.A, "A"), (Controller.B, "B"), (Controller.Select, "Select"), (Controller.Start, "Start"),
        (Controller.Up, "Up"), (Controller.Down, "Down"), (Controller.Left, "Left"), (Controller.Right, "Right"),
    };

    ToolStripMenuItem BuildAutoMenu()
    {
        var m = new ToolStripMenuItem("Auto&fire / autohold (TAS)");
        m.DropDownOpening += (_, _) => RebuildAutoMenu(m);
        m.DropDownItems.Add(new ToolStripMenuItem("(building)"));
        return m;
    }

    void RebuildAutoMenu(ToolStripMenuItem m)
    {
        m.DropDownItems.Clear();
        int players = Host.Nes.InputConfig.PlayerCount;
        foreach (var (arr, kind) in new[] { (Host.AutoHold, "Autohold"), (Host.AutoFire, "Autofire") })
        {
            var sub = new ToolStripMenuItem(kind + (kind == "Autofire" ? " (pressed every other frame)" : " (held every frame)"));
            for (int p = 0; p < players; p++)
            {
                var ps = new ToolStripMenuItem("Player " + (p + 1));
                foreach (var (bit, name) in AutoButtons)
                {
                    int pp = p; byte b = bit; var a = arr;
                    var it = new ToolStripMenuItem(name, null, (_, _) =>
                    {
                        int v = Volatile.Read(ref a[pp]) ^ b;
                        Volatile.Write(ref a[pp], v);
                        if ((v & b) != 0) { int other = ReferenceEquals(a, Host.AutoHold) ? 1 : 0; var o = other == 1 ? Host.AutoFire : Host.AutoHold; Volatile.Write(ref o[pp], o[pp] & ~b); }
                        _statusLabel.Text = $"{kind} player {pp + 1} {name}: {((v & b) != 0 ? "on" : "off")}";
                    }) { Checked = (Volatile.Read(ref arr[p]) & bit) != 0 };
                    ps.DropDownItems.Add(it);
                }
                sub.DropDownItems.Add(ps);
            }
            m.DropDownItems.Add(sub);
        }
        m.DropDownItems.Add(new ToolStripMenuItem("Autofire on &odd frames (instead of even)", null, (_, _) => Host.AutoFireOffset ^= 1) { Checked = Host.AutoFireOffset == 1 });
        m.DropDownItems.Add(new ToolStripMenuItem("&Clear all", null, (_, _) => { Host.ClearAuto(); _statusLabel.Text = "Autofire / autohold cleared"; }) { Enabled = Host.AutoActive });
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
            case Hotkey.TasEditor: if (!Host.NesActive) _statusLabel.Text = "The TAS editor is for NES games"; else if (!HardcoreBlocked("The TAS editor")) ShowTasEditor(); return true;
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
    internal static byte[] Bk2Bytes(EmulatorHost host, Movie m)
    {
        string? sha1 = null;
        var cart = host.Nes.Cart;
        if (cart != null && cart.Prg.Length > 0)
        {
            var all = new byte[cart.Prg.Length + (cart.ChrIsRam ? 0 : cart.Chr.Length)];
            Buffer.BlockCopy(cart.Prg, 0, all, 0, cart.Prg.Length);
            if (!cart.ChrIsRam) Buffer.BlockCopy(cart.Chr, 0, all, cart.Prg.Length, cart.Chr.Length);
            sha1 = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(all));
        }
        return m.ToBk2(host.RomName, sha1);
    }

    void ExportBk2()
    {
        var mv = Host.Tas?.Movie ?? Host.Movies.Movie;
        if (mv == null) return;
        using var dlg = new SaveFileDialog { Filter = "BizHawk movie (*.bk2)|*.bk2", Title = "Export movie for BizHawk", FileName = Host.RomName + ".bk2" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            byte[] data;
            lock (Host.EmuLock) data = Bk2Bytes(Host, mv);
            File.WriteAllBytes(dlg.FileName, data);
            _statusLabel.Text = "Exported " + Path.GetFileName(dlg.FileName);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
}
