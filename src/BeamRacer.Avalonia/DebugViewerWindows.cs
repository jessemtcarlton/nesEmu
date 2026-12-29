using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NesCore;
using NesCore.Inspect;
using NesCore.Systems;
using NesEmu;
using NesEmu.Viewers;
using M = NesEmu.DebugToolsModel;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Debug > Code/Data Logger on the NES, as the Windows app's CdlForm: start, stop and reset the log, save and load FCEUX .cdl
/// files, the coverage numbers and a map of the program ROM (green: code it ran, blue: data it read, dark: not seen).
/// </summary>
sealed class CdlWindow : ViewerWindow
{
    readonly IAppUi _ui;
    readonly Debugger _dbg;
    readonly Button _toggle;
    readonly TextBlock _stats = new() { FontFamily = DisasmView.Mono.FontFamily, Margin = new Thickness(8, 6) };
    readonly TextBlock _status = new() { Margin = new Thickness(8, 4) };
    readonly PixelCanvas _map = new(M.CdlMapColumns, 1, 4);
    int _statTick;
    string _statText = "";

    public CdlWindow(EmulatorHost host, IAppUi ui) : base(host, "Code/Data Logger", 780, 520)
    {
        _ui = ui;
        _dbg = DebuggerHub.Acquire(host);
        _toggle = Btn("Start logging", M.CdlToggleTip, Toggle);
        ToolTip.SetTip(_map, M.CdlMapTip);
        var bar = Row(_toggle, Btn("Reset", M.CdlResetTip, () => { lock (Host.EmuLock) _dbg.Cdl?.Reset(); _statTick = 0; SafeRefresh(); }),
            Btn("Save…", M.CdlSaveTip, () => _ = Save()), Btn("Load…", M.CdlLoadTip, () => _ = LoadFile()));
        var help = new TextBlock { Text = M.CdlHelp, Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Dim)), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 2) };
        var dock = new DockPanel();
        foreach (var (c, d) in new (Control, Dock)[] { (bar, Dock.Top), (_stats, Dock.Top), (_status, Dock.Bottom), (help, Dock.Bottom) })
        {
            DockPanel.SetDock(c, d);
            dock.Children.Add(c);
        }
        dock.Children.Add(new ScrollViewer { Content = _map, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        Content = dock;
        Closed += (_, _) => DebuggerHub.Release(host);
    }

    /// <summary>Starts or stops the log.</summary>
    internal void Toggle()
    {
        lock (Host.EmuLock)
        {
            if (!Host.Nes.IsLoaded) return;
            if (_dbg.CdlLogging) _dbg.StopCdl(); else _dbg.StartCdl();
        }
        _statTick = 0;
        SafeRefresh();
    }

    async Task Save()
    {
        if (_dbg.Cdl == null) { _status.Text = "Nothing logged yet"; return; }
        var path = await _ui.PickSaveFile("Save code/data log", (M.CdlFileType, ["*.cdl"]), M.CdlFileName(Host)).ConfigureAwait(true);
        if (path != null) SaveTo(path);
    }

    /// <summary>Saves the log to <paramref name="path"/> (the selftest's way past the dialog).</summary>
    internal void SaveTo(string path)
    {
        try { lock (Host.EmuLock) _dbg.Cdl?.Save(path); _status.Text = "Saved " + path; }
        catch (IOException ex) { _status.Text = ex.Message; }
        catch (UnauthorizedAccessException ex) { _status.Text = ex.Message; }
    }

    async Task LoadFile()
    {
        var path = await _ui.PickFile("Load code/data log", [(M.CdlFileType, ["*.cdl"]), ("All files", ["*.*"])], null).ConfigureAwait(true);
        if (path != null) LoadFrom(path);
    }

    /// <summary>Loads a log from <paramref name="path"/>.</summary>
    internal void LoadFrom(string path)
    {
        try { lock (Host.EmuLock) _dbg.LoadCdl(path); _status.Text = "Loaded " + path; _statTick = 0; SafeRefresh(); }
        catch (IOException ex) { _status.Text = ex.Message; }
        catch (UnauthorizedAccessException ex) { _status.Text = ex.Message; }
        catch (InvalidDataException ex) { _status.Text = ex.Message; }
    }

    protected override void RefreshView()
    {
        var cdl = _dbg.Cdl;
        bool on = _dbg.CdlLogging;
        _toggle.Content = on ? "Stop logging" : "Start logging";
        if (!Host.Nes.IsLoaded) { _stats.Text = "No ROM loaded"; return; }
        if (cdl == null) { _stats.Text = M.CdlIdle; _status.Text = "Idle"; return; }
        if (_statTick-- <= 0)
        {
            _statTick = on ? 8 : 1_000_000;
            _statText = cdl.Summary();
            var map = M.CdlMap(cdl, out int rows);
            if (_map.ImageHeight != Math.Max(1, rows)) _map.SetSize(M.CdlMapColumns, Math.Max(1, rows));
            var px = _map.Pixels;
            for (int i = 0; i < px.Length && i < map.Length; i++) px[i] = map[i] == 0 ? 0xFF18181C : map[i];
            _map.Flush();
        }
        _stats.Text = (on ? "LOGGING\n" : "Stopped\n") + _statText.Replace("\r\n", "\n", StringComparison.Ordinal);
        if ((_status.Text ?? "").Length == 0 || _status.Text == "Idle") _status.Text = on ? "Logging…" : "Stopped";
    }

    // the selftest's handles
    internal Debugger Debugger => _dbg;
    internal string StatsText => _stats.Text ?? "";
    internal string StatusText => _status.Text ?? "";
    internal PixelCanvas Map => _map;
}

/// <summary>Debug > CPU / PPU Status on the NES, as the Windows app's StatusForm: the CPU, the PPU, the cartridge, the next
/// instructions and the emulator, updated live (<see cref="DebugToolsModel.NesStatus"/>).</summary>
sealed class StatusWindow : ViewerWindow
{
    readonly TextBox _text = new() { IsReadOnly = true, AcceptsReturn = true, FontFamily = DisasmView.Mono.FontFamily, Margin = new Thickness(4) };

    public StatusWindow(EmulatorHost host) : base(host, "CPU / PPU Status", 560, 780)
    {
        ToolTip.SetTip(_text, M.StatusTip);
        var dock = new DockPanel { Margin = new Thickness(8) };
        var head = new TextBlock { Text = "Updated live while the game runs.", Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        dock.Children.Add(_text);
        Content = dock;
    }

    protected override void RefreshView()
    {
        string s = M.NesStatus(Host);
        if (_text.Text != s) _text.Text = s;
    }

    internal string Text => _text.Text ?? "";
}

/// <summary>
/// Debug > Audio Viewer for any core with <see cref="ISoundInspector"/>, as the Windows app's AudioViewerForm: a scope per
/// channel and for the master mix (trigger-aligned), Mute and Solo per channel (what you hear, until the window closes), and
/// the sound hardware's registers. The history is on while the window is open; closing clears the mutes.
/// </summary>
sealed class AudioViewerWindow : ViewerWindow
{
    const int Samples = 512;
    readonly ISoundInspector _snd;
    readonly IConsoleCore _core; // the core the viewer opened on (a plugin platform's own core is _snd, inside it)
    readonly int _channels;
    readonly CheckBox[] _mute, _solo;
    readonly Scope[] _scopes;
    readonly float[] _raw = new float[AudioTap.Size];
    readonly TextBox _text = new() { IsReadOnly = true, AcceptsReturn = true, FontFamily = DisasmView.Mono.FontFamily, Height = 220, Margin = new Thickness(4) };
    readonly System.Diagnostics.Stopwatch _textClock = System.Diagnostics.Stopwatch.StartNew();
    bool _updating;
    int _asked;

    public AudioViewerWindow(EmulatorHost host) : base(host, "Audio Viewer", 760, 640)
    {
        _core = host.Core;
        _snd = (ISoundInspector)InspectTarget.Of(_core)!;
        lock (host.EmuLock) _channels = _snd.SoundChannelCount;
        _mute = new CheckBox[_channels];
        _solo = new CheckBox[_channels];
        _scopes = new Scope[_channels + 1];
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("112,90,*"), Margin = new Thickness(4) };
        for (int i = 0; i <= _channels; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));
            string name;
            lock (host.EmuLock) name = i < _channels ? _snd.SoundChannelName(i) : "Master";
            var label = new TextBlock { Text = name, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(label, i);
            grid.Children.Add(label);
            var sc = new Scope { Index = i, MinHeight = 36, Margin = new Thickness(2) };
            ToolTip.SetTip(sc, i < _channels ? "The channel's output over the last moments, lined up on a rising edge." : "The mix of every channel you hear.");
            _scopes[i] = sc;
            Grid.SetRow(sc, i);
            Grid.SetColumn(sc, 2);
            grid.Children.Add(sc);
            if (i == _channels) continue;
            int idx = i;
            _mute[i] = Tick("Mute", M.MuteSoloTip);
            _solo[i] = Tick("Solo", M.MuteSoloTip);
            _mute[i].IsCheckedChanged += (_, _) => Changed(idx, true);
            _solo[i].IsCheckedChanged += (_, _) => Changed(idx, false);
            var boxes = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            boxes.Children.Add(_mute[i]);
            boxes.Children.Add(_solo[i]);
            Grid.SetRow(boxes, i);
            Grid.SetColumn(boxes, 1);
            grid.Children.Add(boxes);
        }
        ToolTip.SetTip(_text, "The sound hardware's registers and state.");
        var dock = new DockPanel();
        DockPanel.SetDock(_text, Dock.Bottom);
        dock.Children.Add(_text);
        dock.Children.Add(grid);
        Content = dock;
        lock (host.EmuLock) _snd.SetSoundHistory(true);
        Closed += (_, _) =>
        {
            lock (Host.EmuLock)
            {
                for (int c = 0; c < _channels; c++) _snd.SetSoundChannelMuted(c, false);
                _snd.SetSoundHistory(false);
            }
        };
    }

    void Changed(int idx, bool mute)
    {
        if (_updating) return;
        _updating = true;
        if (!mute && _solo[idx].IsChecked == true) _mute[idx].IsChecked = false;
        _updating = false;
        int mask = M.MuteMask(_mute.Select(c => c.IsChecked == true).ToArray(), _solo.Select(c => c.IsChecked == true).ToArray());
        _asked = mask; // the boxes are the request; RefreshView unticks them when the core does not hold it
        Host.SetDebugSoundMutes(_core, mask);
    }

    protected override void RefreshView()
    {
        bool textDue = _textClock.ElapsedMilliseconds >= 250 || (_text.Text ?? "").Length == 0;
        int coreMask = 0;
        for (int r = 0; r <= _channels; r++)
        {
            int got = _snd.SoundChannelHistory(r, _raw);
            if (got == AudioTap.Size) AudioTap.Trigger(_raw, _scopes[r].Data, Samples);
            else Array.Clear(_scopes[r].Data);
        }
        for (int i = 0; i < _channels; i++)
        {
            bool muted = _snd.SoundChannelMuted(i);
            _scopes[i].Dim = muted;
            if (muted) coreMask |= 1 << i;
        }
        if (coreMask != _asked)
        {
            _asked = coreMask;
            _updating = true;
            for (int i = 0; i < _channels; i++) { _mute[i].IsChecked = false; _solo[i].IsChecked = false; }
            _updating = false;
        }
        foreach (var s in _scopes) s.InvalidateVisual();
        if (!textDue) return;
        _textClock.Restart();
        string text = _snd.SoundDescription().Replace("\r\n", "\n", StringComparison.Ordinal);
        if (_text.Text != text) _text.Text = text;
    }

    // the selftest's handles
    internal int Channels => _channels;
    internal void SetMute(int channel, bool on) => _mute[channel].IsChecked = on;
    internal void SetSolo(int channel, bool on) => _solo[channel].IsChecked = on;
    internal bool AnyTicked => _mute.Any(c => c.IsChecked == true) || _solo.Any(c => c.IsChecked == true);
    internal float[] ScopeData(int i) => _scopes[i].Data;
    internal string Text => _text.Text ?? "";

    /// <summary>One channel's (or the mix's) wave.</summary>
    sealed class Scope : Control
    {
        public float[] Data { get; } = new float[Samples];
        public bool Dim { get; set; }
        public int Index { get; set; }
        static readonly IBrush Back = new SolidColorBrush(Color.FromUInt32(0xFF10141C));
        static readonly IPen Mid = new Pen(new SolidColorBrush(Color.FromUInt32(0xFF303848)), 1);

        public override void Render(DrawingContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            double w = Bounds.Width, h = Bounds.Height, mid = h / 2;
            context.FillRectangle(Back, new Rect(0, 0, w, h));
            context.DrawLine(Mid, new Point(0, mid), new Point(w, mid));
            var pen = new Pen(new SolidColorBrush(Color.FromUInt32(Dim ? 0xFF606060 : M.ScopeColours[Index % M.ScopeColours.Length])), 1.2);
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                for (int i = 0; i < Samples; i++)
                {
                    var p = new Point(i * (w - 1) / (Samples - 1), mid - Math.Clamp(Data[i], -1f, 1f) * (mid - 2));
                    if (i == 0) g.BeginFigure(p, false); else g.LineTo(p);
                }
                g.EndFigure(false);
            }
            context.DrawGeometry(null, pen, geo);
        }
    }
}
