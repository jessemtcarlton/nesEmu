using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MusicCore.Studio;
using NesCore.ChipStudio;
using NesEmu;
using C = NesEmu.ChipToolsModel;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Debug > Chip Debugger, as the Windows app's ChipDebuggerForm: a sound chip of the running game, its registers as written and
/// the last writes with their times; a capture of the writes between Start and Stop, saved as a chip log or a VGM; and the
/// captured stretch played in a loop on the chip alone (the game paused), with each channel's mute, solo and scope. Opening a
/// chip log or a VGM plays it the same way. Every read of the core is under the emulation lock (ViewerWindow.SafeRefresh).
/// </summary>
sealed class ChipDebuggerWindow : ViewerWindow
{
    readonly IAppUi _ui;
    readonly Func<int, IHostAudio>? _openAudio;
    readonly List<LiveChip> _chips;
    readonly ComboBox _pick;
    readonly Button _capture, _loop, _save, _vgm;
    readonly TextBlock _status = new() { Margin = new Thickness(8, 4), VerticalAlignment = VerticalAlignment.Center };
    readonly TextTable _regs;
    readonly TextBox _log = new() { IsReadOnly = true, AcceptsReturn = true, FontFamily = DisasmView.Mono.FontFamily, Margin = new Thickness(4) };
    readonly ContentControl _loopArea = new();
    readonly RegisterWrite[] _recent = new RegisterWrite[64];
    readonly object _audioLock = new();
    LiveChipMonitor? _mon;
    RegisterLog? _captured;
    ChipLoopPlayer? _player;
    ChipLoopView? _panel;
    StudioAudio? _audio;
    bool _pausedByLoop;
    long _shownWrites = -1;

    /// <summary>A chip debugger on the running core's chips; <paramref name="openAudio"/> opens the loop's sound output (null: none,
    /// as in a test run).</summary>
    public ChipDebuggerWindow(EmulatorHost host, IAppUi ui, Func<int, IHostAudio>? openAudio) : base(host, "Chip Debugger", 900, 640)
    {
        _ui = ui;
        _openAudio = openAudio;
        lock (host.EmuLock) _chips = LiveChips.Find(host.Core);
        _pick = Choice(_chips.Select(c => c.Name), C.PickTip, 220);
        _capture = Btn("Start capture", C.CaptureTip, ToggleCapture);
        _loop = Btn("Play loop", C.LoopTip, ToggleLoop);
        _save = Btn("Save log…", C.SaveLogTip, () => _ = SaveLog());
        _vgm = Btn("Export VGM…", C.VgmTip, () => _ = SaveVgm());
        _loop.IsEnabled = _save.IsEnabled = _vgm.IsEnabled = false;
        var top = new WrapPanel { Margin = new Thickness(4) };
        foreach (var c in new Control[] { Lbl("Chip"), _pick, _capture, _loop, _save, _vgm, Btn("Open log…", C.OpenLogTip, () => _ = OpenLog()), _status }) top.Children.Add(c);
        _regs = new TextTable([.. C.RegisterColumns.Select((c, i) => (c.Header, i switch { 0 => 90.0, 1 => 180.0, _ => 60.0 }, c.Tip))])
        {
            RowCount = () => _mon?.Registers.Count ?? 0,
            Cell = (r, c) => _mon is not { } m || r >= m.Registers.Count ? "" : c == 0 ? m.Registers.Info(r).Label : c == 1 ? m.Registers.Info(r).Name : m.Registers.Known(r) ? m.Registers.Hex(r) : "--",
        };
        ToolTip.SetTip(_log, C.WritesTip);
        var upper = new Grid { ColumnDefinitions = new ColumnDefinitions("55*,45*"), Height = 320 };
        Grid.SetColumn(_log, 1);
        upper.Children.Add(_regs);
        upper.Children.Add(_log);
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(upper, Dock.Top);
        dock.Children.Add(top);
        dock.Children.Add(upper);
        dock.Children.Add(_loopArea);
        Content = dock;
        _pick.SelectionChanged += (_, _) => { if (_pick.SelectedIndex >= 0) Choose(_pick.SelectedIndex); };
        Closed += (_, _) => { StopLoop(); lock (host.EmuLock) _mon?.Detach(); };
        if (_chips.Count > 0) Choose(0);
        else { _status.Text = C.UnknownChip; _capture.IsEnabled = false; }
    }

    void Choose(int i)
    {
        lock (Host.EmuLock)
        {
            _mon?.Detach();
            _mon = new LiveChipMonitor(_chips[i]);
            _mon.Attach();
        }
        _shownWrites = -1;
        _capture.Content = "Start capture";
        _regs.Refresh();
    }

    /// <summary>Starts or stops the capture (the selftest presses it).</summary>
    internal void ToggleCapture()
    {
        if (_mon == null) return;
        lock (Host.EmuLock)
        {
            if (!_mon.Capturing) { _mon.StartCapture(); _capture.Content = "Stop capture"; return; }
            _captured = _mon.StopCapture();
        }
        _capture.Content = "Start capture";
        if (_captured != null) LoadLoop(_captured);
    }

    void LoadLoop(RegisterLog log)
    {
        StopLoop();
        _captured = log;
        lock (_audioLock) _player = new ChipLoopPlayer(log);
        _panel = new ChipLoopView(_player.Chip, _audioLock);
        _loopArea.Content = new ScrollViewer { Content = _panel };
        _loop.IsEnabled = _save.IsEnabled = true;
        _vgm.IsEnabled = MusicCore.Studio.Export.VgmFile.HasCommand(log.Chip);
        _status.Text = C.LoopText(log);
    }

    void ToggleLoop()
    {
        if (_audio != null) { StopLoop(); return; }
        if (_player == null || _openAudio == null) return;
        if (!Host.Paused) { Host.Paused = true; _pausedByLoop = true; }
        _audio = new StudioAudio(_openAudio, buf => { lock (_audioLock) _player?.Render(buf); });
        _loop.Content = "Stop loop";
    }

    void StopLoop()
    {
        _audio?.Dispose();
        _audio = null;
        _loop.Content = "Play loop";
        if (_pausedByLoop) { Host.Paused = false; _pausedByLoop = false; }
    }

    async Task SaveLog()
    {
        if (_captured == null) return;
        var path = await _ui.PickSaveFile("Save chip log", C.ChipLogType, C.LogName(_captured, ".chiplog")).ConfigureAwait(true);
        if (path != null) Write(path, _captured.ToBytes());
    }

    async Task SaveVgm()
    {
        if (_captured == null) return;
        var path = await _ui.PickSaveFile("Export VGM", C.VgmType, C.LogName(_captured, ".vgm")).ConfigureAwait(true);
        if (path == null) return;
        var skipped = new List<string>();
        if (Write(path, C.Vgm(_captured, skipped)) && skipped.Count > 0) _ui.Warn("Export VGM", "Left out of the VGM:\n" + string.Join("\n", skipped));
    }

    bool Write(string path, byte[] bytes)
    {
        try { File.WriteAllBytes(path, bytes); _status.Text = "Saved " + Path.GetFileName(path); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _ui.Warn("Save", e.Message); return false; }
    }

    async Task OpenLog()
    {
        var path = await _ui.PickFile("Open chip log", [C.LogOrVgmType, ("All files", ["*.*"])], null).ConfigureAwait(true);
        if (path != null) OpenFile(path);
    }

    /// <summary>Plays a chip log or a VGM file in the loop (the selftest's way past the dialog).</summary>
    internal void OpenFile(string path)
    {
        try
        {
            var log = C.ReadLog(File.ReadAllBytes(path), out int chips);
            if (log == null) { _ui.Warn("Open", C.NoChipInFile); return; }
            LoadLoop(log);
            if (chips > 1) _status.Text += $" (the first of {chips} chips)";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { _ui.Warn("Open", e.Message); }
    }

    protected override void RefreshView()
    {
        if (_mon != null)
        {
            _regs.Refresh();
            if (_mon.TotalWrites != _shownWrites)
            {
                _shownWrites = _mon.TotalWrites;
                _log.Text = C.RecentText(_mon, _recent);
            }
            if (_mon.Capturing) _status.Text = C.CapturingText(_mon);
        }
        _panel?.RefreshScopes();
    }

    // the selftest's handles
    internal LiveChipMonitor? Monitor => _mon;
    internal RegisterLog? Captured => _captured;
    internal ChipLoopPlayer? Player => _player;
    internal ChipLoopView? Loop => _panel;
    internal TextTable Registers => _regs;
    internal string LogText => _log.Text ?? "";
    internal string StatusText => _status.Text ?? "";
}

/// <summary>
/// A chip playing alone (a <see cref="ChipLoopPlayer"/>'s chip, or the studio's): a row per channel with mute, solo and the
/// channel's scope, and the mix's scope last. Every read of the chip is under <see cref="Lock"/>, which its sound thread holds.
/// </summary>
sealed class ChipLoopView : Grid
{
    readonly SoundChip _chip;
    readonly CheckBox[] _mute, _solo;
    readonly ChipScopeView[] _scopes;
    bool _updating;

    public ChipLoopView(SoundChip chip, object gate)
    {
        _chip = chip;
        Lock = gate;
        int n = chip.ChannelCount;
        _mute = new CheckBox[n];
        _solo = new CheckBox[n];
        _scopes = new ChipScopeView[n + 1];
        ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*");
        Margin = new Thickness(4);
        lock (gate) chip.Scopes = true;
        for (int c = 0; c <= n; c++)
        {
            RowDefinitions.Add(new RowDefinition(40, GridUnitType.Pixel));
            var name = new TextBlock { Text = c < n ? chip.ChannelName(c) : "Mix", FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            SetRow(name, c);
            Children.Add(name);
            if (c < n)
            {
                int ch = c;
                _mute[c] = new CheckBox { Content = "Mute", Margin = new Thickness(0, 0, 6, 0) };
                _solo[c] = new CheckBox { Content = "Solo", Margin = new Thickness(0, 0, 6, 0) };
                ToolTip.SetTip(_mute[c], C.MuteTip);
                ToolTip.SetTip(_solo[c], C.SoloTip);
                _mute[c].IsCheckedChanged += (_, _) => { if (!_updating) { lock (Lock) _chip.SetMuted(ch, _mute[ch].IsChecked == true); Sync(); } };
                _solo[c].IsCheckedChanged += (_, _) => { if (!_updating) { lock (Lock) _chip.Solo(_solo[ch].IsChecked == true ? ch : -1); Sync(); } };
                SetRow(_mute[c], c); SetColumn(_mute[c], 1);
                SetRow(_solo[c], c); SetColumn(_solo[c], 2);
                Children.Add(_mute[c]);
                Children.Add(_solo[c]);
            }
            _scopes[c] = new ChipScopeView { Margin = new Thickness(2), MinWidth = 300 };
            ToolTip.SetTip(_scopes[c], c < n ? "The channel's wave as the chip plays it alone." : "The mix of every channel heard.");
            SetRow(_scopes[c], c); SetColumn(_scopes[c], 3);
            Children.Add(_scopes[c]);
        }
    }

    /// <summary>The lock the chip is read and changed under.</summary>
    public object Lock { get; }

    void Sync()
    {
        _updating = true;
        lock (Lock)
        {
            int only = -1, heard = 0;
            for (int c = 0; c < _mute.Length; c++) if (!_chip.IsMuted(c)) { heard++; only = c; }
            for (int c = 0; c < _mute.Length; c++)
            {
                _mute[c].IsChecked = _chip.IsMuted(c);
                _solo[c].IsChecked = heard == 1 && only == c && _mute.Length > 1;
            }
        }
        _updating = false;
    }

    /// <summary>Redraws the scopes from the chip (UI thread).</summary>
    public void RefreshScopes()
    {
        lock (Lock)
            for (int c = 0; c < _scopes.Length; c++)
            {
                _scopes[c].Count = _chip.ReadScope(c, _scopes[c].Data);
                _scopes[c].Dim = c < _mute.Length && _chip.IsMuted(c);
            }
        foreach (var s in _scopes) s.InvalidateVisual();
    }

    // the selftest's handles
    internal int Channels => _mute.Length;
    internal void SetSolo(int channel, bool on) => _solo[channel].IsChecked = on;
    internal bool Muted(int channel) { lock (Lock) return _chip.IsMuted(channel); }
    internal int ScopeCount(int channel) => _scopes[channel].Count;
}

/// <summary>One channel's wave (the chip's solo copy of it), from the oldest sample to the newest, scaled to its peak.</summary>
sealed class ChipScopeView : Control
{
    static readonly IBrush Back = new SolidColorBrush(Color.FromUInt32(0xFF10141C));
    static readonly IPen Mid = new Pen(new SolidColorBrush(Color.FromUInt32(0xFF303848)), 1);
    static readonly IPen Wave = new Pen(new SolidColorBrush(Color.FromUInt32(0xFF50C060)), 1.2), Grey = new Pen(Brushes.Gray, 1.2);

    public float[] Data { get; } = new float[SoundChip.ScopeLength];
    public int Count { get; set; }
    public bool Dim { get; set; }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        double w = Bounds.Width, h = Bounds.Height, mid = h / 2;
        context.FillRectangle(Back, new Rect(0, 0, w, h));
        context.DrawLine(Mid, new Point(0, mid), new Point(w, mid));
        int n = Math.Min(Count, Data.Length);
        if (n < 2) return;
        float mean = 0, peak = 1e-4f;
        for (int i = 0; i < n; i++) mean += Data[i];
        mean /= n;
        for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs(Data[i] - mean));
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            for (int i = 0; i < n; i++)
            {
                var p = new Point(i * (w - 1) / (n - 1), mid - (Data[i] - mean) / peak * (mid - 2));
                if (i == 0) g.BeginFigure(p, false); else g.LineTo(p);
            }
            g.EndFigure(false);
        }
        context.DrawGeometry(null, Dim ? Grey : Wave, geo);
    }
}
