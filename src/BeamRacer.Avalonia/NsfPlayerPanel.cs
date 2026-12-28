using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NesCore.Nsf;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The main window's NSF player, shown instead of the game picture while an NSF plays, as the Windows app's NsfPlayerView: the
/// header, the track list, the channel switches with their level meters, the scrub bar (level outline, clip marks, A–B loop),
/// transport, repeat, A–B, the clip light, Add to playlist and WAV export (the track or its A–B part). The lines, texts and
/// actions are the shared <see cref="NsfPlayerModel"/>; Audio viewer… opens Debug > Audio viewer on the music.
/// </summary>
sealed class NsfPlayerPanel : UserControl
{
    static readonly uint[] MeterColors = [0xFFE05050, 0xFFE09040, 0xFF50C060, 0xFFA0A0A0, 0xFFA060E0, 0xFF40B0E0];
    readonly EmulatorHost _host;
    readonly NsfPlayerModel _m;
    readonly IAppUi _ui;
    readonly Action _togglePause;
    readonly TextBlock _title = new() { FontSize = 22, FontWeight = FontWeight.Bold };
    readonly TextBlock _artist = new() { FontSize = 15 };
    readonly TextBlock _copyright = new() { FontSize = 12 };
    readonly TextBlock _info = new() { FontSize = 11, Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Dim)) };
    readonly TextBlock _time = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0), FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace") };
    readonly TextTable _tracks;
    readonly StackPanel _channels = new() { Spacing = 2, Margin = new Thickness(8) };
    readonly NsfTimeline _timeline = new();
    readonly Button _play, _ab, _exportClip, _export;
    readonly Border _clipLight = new() { Width = 40, Height = 22, CornerRadius = new CornerRadius(3), Child = new TextBlock { Text = "CLIP", FontSize = 10, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
    readonly ComboBox _repeat = new() { ItemsSource = MusicPlayerModel.RepeatNames, Width = 160 };
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    readonly List<(NsfPlayerModel.Channel Channel, CheckBox On, LevelBar? Meter)> _rows = [];
    readonly NesCore.AudioTap _tap = new();
    readonly float[] _raw = new float[NesCore.AudioTap.Size];
    readonly List<float> _peaks = [];
    readonly List<int> _clips = [];
    List<string[]> _trackRows = [];
    NsfPlayer? _player;
    int _shownIndex = -1, _lastClipCount;
    long _clipLitUntil, _lastScrub;
    bool _syncing;
    CancellationTokenSource? _exportCts;

    public NsfPlayerPanel(EmulatorHost host, IAppUi ui, Action togglePause)
    {
        _host = host;
        _m = new NsfPlayerModel(host);
        _ui = ui;
        _togglePause = togglePause;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        _tracks = new TextTable(NsfPlayerModel.Columns) { RowCount = () => _trackRows.Count, RowColor = r => r == _shownIndex ? Brand.Cyan : null };
        _tracks.Cell = (r, c) => r < _trackRows.Count && c < _trackRows[r].Length ? _trackRows[r][c] : "";
        _tracks.Activated += () => { if (_tracks.Current >= 0) _host.NsfPlay(_tracks.Current); };
        ToolTip.SetTip(_repeat, NsfPlayerModel.RepeatTip);
        _repeat.SelectionChanged += (_, _) => { if (!_syncing && _repeat.SelectedIndex >= 0) _host.SetNsfRepeat((NsfRepeat)_repeat.SelectedIndex); };
        _play = Btn("⏸ Pause", NsfPlayerModel.PlayTip, () => _m.PlayPause(_togglePause));
        _ab = Btn("A–B", NsfPlayerModel.AbTip, () => { if (_m.CycleAb() is { } said) _ui.Status(said); Tick(); });
        _exportClip = Btn("Export clip…", NsfPlayerModel.ClipExportTip, () => Export(clip: true));
        _export = Btn("Export WAV…", NsfPlayerModel.ExportTip, () => Export(clip: false));
        ToolTip.SetTip(_clipLight, "Lights when the output goes past full scale.");
        ToolTip.SetTip(_timeline, NsfPlayerModel.TimelineTip);
        _timeline.Scrub += (ms, final) =>
        {
            long now = Environment.TickCount64;
            if (!final && now - _lastScrub < 90) return; // live scrubbing: at most about 11 seeks a second
            _lastScrub = now;
            _host.NsfSeek(ms);
            Tick();
        };
        _timeline.SetA += ms => { _host.NsfDoQuiet(p => p.SetLoopA(ms)); Tick(); };
        _timeline.SetB += ms => { _host.NsfDoQuiet(p => p.SetLoopB(ms)); Tick(); };
        _timeline.ClearAb += () => { _host.NsfDoQuiet(p => p.ClearLoop()); Tick(); };
        _timeline.ExportAb += () => Export(clip: true);

        var head = new StackPanel { Margin = new Thickness(12, 8, 12, 4), Spacing = 2 };
        foreach (var t in new[] { _title, _artist, _copyright, _info }) head.Children.Add(t);
        var channelsBox = new DockPanel { Width = 280 };
        var channelsHead = new TextBlock { Text = "Channels (untick to mute)", FontWeight = FontWeight.Bold, Margin = new Thickness(8, 4) };
        DockPanel.SetDock(channelsHead, Dock.Top);
        channelsBox.Children.Add(channelsHead);
        channelsBox.Children.Add(new ScrollViewer { Content = _channels });
        var scrubRow = new DockPanel { Height = 44, Margin = new Thickness(8, 4) };
        var scrubButtons = Row(_ab, _exportClip, _clipLight, Btn("Add to playlist…", NsfPlayerModel.AddTip, AddToPlaylist),
            Btn("Audio viewer…", NsfPlayerModel.ViewerTip, () => _ui.ShowTool(ToolWindow.Audio)));
        DockPanel.SetDock(scrubButtons, Dock.Right);
        scrubRow.Children.Add(scrubButtons);
        scrubRow.Children.Add(_timeline);
        var transport = Row(Btn("⏮ Prev", NsfPlayerModel.PrevTip, _host.NsfPrevious), _play, Btn("Next ⏭", NsfPlayerModel.NextTip, _host.NsfNext), _time, _repeat, _export);
        var bottom = new StackPanel();
        bottom.Children.Add(scrubRow);
        bottom.Children.Add(transport);
        var dock = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(channelsBox, Dock.Right);
        dock.Children.Add(head);
        dock.Children.Add(bottom);
        dock.Children.Add(channelsBox);
        dock.Children.Add(_tracks);
        Content = dock;
        _timer.Tick += (_, _) => Tick();
        PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty) return;
            if (IsVisible) { _player = null; _timer.Start(); Tick(); }
            else { _timer.Stop(); lock (_host.EmuLock) if (_host.Nes.Apu.Tap == _tap) _host.Nes.Apu.Tap = null; }
        };
        DetachedFromVisualTree += (_, _) => { _timer.Stop(); _exportCts?.Cancel(); };
    }

    static Button Btn(string text, string tip, Action click)
    {
        var b = new Button { Content = text };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    static StackPanel Row(params Control[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8, 4), VerticalAlignment = VerticalAlignment.Center };
        foreach (var c in items) p.Children.Add(c);
        return p;
    }

    /// <summary>Shows a (new) NSF: the header, the track list and the channel rows.</summary>
    void Bind(NsfPlayer p)
    {
        _player = p;
        _shownIndex = -1;
        var (title, artist, copyright, info, notes) = _m.Header(p);
        _title.Text = title;
        _artist.Text = artist;
        _copyright.Text = copyright;
        _info.Text = info;
        ToolTip.SetTip(_title, notes.Length > 0 ? notes : null);
        _trackRows = NsfPlayerModel.Tracks(p);
        _tracks.Refresh();
        _channels.Children.Clear();
        _rows.Clear();
        foreach (var c in NsfPlayerModel.Channels(p.File))
        {
            var on = new CheckBox { Content = c.Name, IsChecked = true, Width = 110 };
            ToolTip.SetTip(on, NsfPlayerModel.ChannelTip);
            on.IsCheckedChanged += (_, _) => { if (!_syncing) _m.SetMutes(_rows.Select(r => (r.Channel, r.On.IsChecked == true))); };
            var meter = c.Meter ? new LevelBar(MeterColors[Math.Min(c.TapChannel, MeterColors.Length - 1)]) : null;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(on);
            if (meter != null) row.Children.Add(meter);
            _channels.Children.Add(row);
            _rows.Add((c, on, meter));
        }
    }

    /// <summary>The time, the bar, the buttons, the switches and the meters (and the header when the file changed); also the selftest's step.</summary>
    internal void Tick()
    {
        var p = _host.Nsf;
        if (p == null) return;
        if (p != _player) Bind(p);
        var apu = _host.Nes.Apu;
        lock (_host.EmuLock) apu.Tap ??= _tap; // the Windows app's audio viewer installs its own tap: use whichever is there
        _syncing = true;
        foreach (var (c, on, _) in _rows) { bool want = _m.IsOn(c); if (on.IsChecked != want) on.IsChecked = want; }
        if (_repeat.SelectedIndex != (int)p.Repeat) _repeat.SelectedIndex = (int)p.Repeat;
        _syncing = false;
        if (p.Index != _shownIndex) { _shownIndex = p.Index; _tracks.Select(p.Index); _tracks.Refresh(); }
        double total = NsfPlayerModel.TotalMs(p);
        _time.Text = NsfPlayerModel.TimeText(p, _timeline.Dragging ? _timeline.DragMs : null, total);
        int buckets = p.Scan?.CopyOutline(_peaks, _clips) ?? 0;
        if (p.Scan == null) { _peaks.Clear(); _clips.Clear(); }
        _timeline.Update(total, p.ElapsedMs, p.LoopA, p.LoopB, _peaks, _clips, buckets);
        _ab.Content = NsfPlayerModel.AbText(p);
        _exportClip.IsEnabled = p.Looping && _exportCts == null;
        _play.Content = _m.PlayText(p);
        // the clip light: lit for 1.5 s after the output clipped
        long now = Environment.TickCount64;
        if (p.ClipCount < _lastClipCount) _lastClipCount = 0; // a new track
        if (p.ClipCount > _lastClipCount) { _lastClipCount = p.ClipCount; _clipLitUntil = now + 1500; }
        bool lit = now < _clipLitUntil;
        _clipLight.Background = new SolidColorBrush(lit ? Color.FromRgb(0xE0, 0x30, 0x30) : Color.FromRgb(0x30, 0x34, 0x3C));
        ToolTip.SetTip(_clipLight, NsfPlayerModel.ClipTip(p));
        // the meters from the APU's tap
        if (apu.Tap is { } tap)
            foreach (var (c, on, meter) in _rows)
            {
                if (meter == null) continue;
                tap.Copy(c.TapChannel, _raw);
                float lo = float.MaxValue, hi = float.MinValue;
                for (int i = NesCore.AudioTap.Size - 1024; i < NesCore.AudioTap.Size; i++) { float v = _raw[i]; if (v < lo) lo = v; if (v > hi) hi = v; }
                meter.Set(_host.Paused ? 0 : Math.Clamp((hi - lo) / NesCore.AudioTap.FullScale[c.TapChannel], 0f, 1f), on.IsChecked != true);
            }
    }

    async void AddToPlaylist()
    {
        if (_host.Nsf == null) return;
        string? path = await _ui.PickSaveFile(NsfPlayerModel.AddTitle, ("Playlist (*.m3u)", ["*.m3u"]), "Playlist.m3u").ConfigureAwait(true);
        if (path == null) return;
        try { _ui.Status(_m.AddToPlaylist(path)); }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException) { _ui.Warn("Add to playlist", e.Message); }
    }

    async void Export(bool clip)
    {
        if (_exportCts != null) { _exportCts.Cancel(); return; }
        if (_m.Export(clip) is not { } job) return;
        string? path = await _ui.PickSaveFile(clip ? "Export A–B clip as WAV" : "Export track as WAV", ("WAV audio (*.wav)", ["*.wav"]), job.FileName).ConfigureAwait(true);
        if (path == null) return;
        var cts = _exportCts = new CancellationTokenSource();
        _export.Content = "Cancel export";
        string said;
        try { said = await Task.Run(() => NsfPlayerModel.RunExport(job, path, pct => Dispatcher.UIThread.Post(() => _ui.Status(NsfPlayerModel.ExportingText(job, pct))), cts.Token)).ConfigureAwait(true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { said = "Export failed: " + e.Message; }
        _exportCts = null;
        _export.Content = "Export WAV…";
        _ui.Status(said);
    }

    // ---- the selftest's handles
    internal string TitleText => _title.Text ?? "";
    internal int TrackRows => _trackRows.Count;
    internal int ChannelRows => _rows.Count;
    internal string TimeText => _time.Text ?? "";
    internal NsfTimeline Bar => _timeline;
    internal NsfPlayerModel Model => _m;
    internal void SetChannel(int row, bool on) => _rows[row].On.IsChecked = on;

    /// <summary>A channel's level: a bar in its colour, grey when the channel is muted.</summary>
    internal sealed class LevelBar(uint color) : Control
    {
        float _level;
        bool _muted;

        protected override Size MeasureOverride(Size availableSize) => new(140, 12);

        public void Set(float level, bool muted)
        {
            if (Math.Abs(level - _level) < 0.01f && muted == _muted) return;
            _level = level;
            _muted = muted;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            var b = Bounds;
            context.FillRectangle(new SolidColorBrush(Color.FromRgb(0x1C, 0x20, 0x28)), new Rect(0, 0, b.Width, b.Height));
            context.FillRectangle(new SolidColorBrush(_muted ? Color.FromRgb(0x50, 0x50, 0x50) : Color.FromUInt32(color)), new Rect(0, 0, b.Width * _level, b.Height));
        }
    }
}

/// <summary>
/// The NSF scrub bar, as the Windows app's: the track's level outline (from the background scan; the rest flat), red marks
/// where the output clips, the A–B region, the played part and the play head. Click or drag to seek (<see cref="Scrub"/> while
/// dragging, then once more with final = true on release); right-click for loop points; arrow keys move 5 s.
/// </summary>
sealed class NsfTimeline : Control
{
    double _total = 1, _pos, _menuMs;
    double? _a, _b;
    float[] _peaks = [];
    int[] _clips = [];
    int _count;
    readonly MenuItem _setA = new(), _setB = new(), _clear = new() { Header = "Clear A–B" }, _export = new() { Header = "Export A–B clip as WAV…" };

    public NsfTimeline()
    {
        Focusable = true;
        MinHeight = 32;
        Cursor = new Cursor(StandardCursorType.Hand);
        _setA.Click += (_, _) => SetA?.Invoke(_menuMs);
        _setB.Click += (_, _) => SetB?.Invoke(_menuMs);
        _clear.Click += (_, _) => ClearAb?.Invoke();
        _export.Click += (_, _) => ExportAb?.Invoke();
        ContextMenu = new ContextMenu { ItemsSource = new Control[] { _setA, _setB, _clear, new Separator(), _export } };
    }

    public bool Dragging { get; private set; }
    public double DragMs { get; private set; }
    public event Action<double, bool>? Scrub;
    public event Action<double>? SetA, SetB;
    public event Action? ClearAb, ExportAb;

    public void Update(double total, double pos, double? a, double? b, List<float> peaks, List<int> clips, int count)
    {
        _total = Math.Max(1, total);
        _pos = pos;
        _a = a;
        _b = b;
        if (count != _count || _peaks.Length < count) { _count = count; _peaks = [.. peaks]; _clips = [.. clips]; }
        InvalidateVisual();
    }

    Rect Bar => new(4, 4, Math.Max(1, Bounds.Width - 8), Math.Max(1, Bounds.Height - 8));
    internal double MsAt(double x) { var r = Bar; return Math.Clamp((x - r.Left) / r.Width, 0, 1) * _total; }
    double XAt(double ms) { var r = Bar; return r.Left + Math.Clamp(ms / _total, 0, 1) * r.Width; }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerPressed(e);
        Focus();
        var pt = e.GetCurrentPoint(this);
        _menuMs = MsAt(pt.Position.X);
        if (pt.Properties.IsRightButtonPressed)
        {
            bool loop = _a is double a && _b is double b && b > a;
            _setA.Header = $"Set loop start (A) at {NsfPlayer.FormatTime(_menuMs)}";
            _setB.Header = $"Set loop end (B) at {NsfPlayer.FormatTime(_menuMs)}";
            _clear.IsEnabled = _a != null || _b != null;
            _export.IsEnabled = loop;
            return;
        }
        if (!pt.Properties.IsLeftButtonPressed) return;
        Dragging = true;
        e.Pointer.Capture(this);
        DragMs = _menuMs;
        Scrub?.Invoke(DragMs, false);
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerMoved(e);
        if (!Dragging) return;
        DragMs = MsAt(e.GetPosition(this).X);
        Scrub?.Invoke(DragMs, false);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerReleased(e);
        if (!Dragging) return;
        Dragging = false;
        e.Pointer.Capture(null);
        DragMs = MsAt(e.GetPosition(this).X);
        Scrub?.Invoke(DragMs, true);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        double? to = e.Key switch { Key.Left => _pos - 5000, Key.Right => _pos + 5000, Key.Home => 0, Key.End => _total - 1000, _ => null };
        if (to is double t) { Scrub?.Invoke(Math.Clamp(t, 0, _total), true); e.Handled = true; }
    }

    /// <summary>The selftest: a click at a fraction of the bar (a final seek).</summary>
    internal void ClickAt(double fraction) => Scrub?.Invoke(Math.Clamp(fraction, 0, 1) * _total, true);

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var r = Bar;
        context.FillRectangle(new SolidColorBrush(Color.FromRgb(0x1C, 0x20, 0x28)), r);
        double mid = r.Top + r.Height / 2, half = r.Height / 2 - 1;
        if (_a is double a)
        {
            double xa = XAt(a), xb = _b is double b && b > a ? XAt(b) : xa;
            if (xb > xa) context.FillRectangle(new SolidColorBrush(Color.FromRgb(0x30, 0x40, 0x80)), new Rect(xa, r.Top, xb - xa, r.Height));
            var mk = new Pen(new SolidColorBrush(Color.FromRgb(0x70, 0x90, 0xFF)), 2);
            context.DrawLine(mk, new Point(xa, r.Top), new Point(xa, r.Bottom));
            if (xb > xa) context.DrawLine(mk, new Point(xb, r.Top), new Point(xb, r.Bottom));
        }
        double bucketsPerPx = _total / NsfTrackScan.BucketMs / r.Width;
        double xPos = XAt(Dragging ? DragMs : _pos);
        var played = new Pen(new SolidColorBrush(Color.FromRgb(0x60, 0xC0, 0xF0)), 1);
        var ahead = new Pen(new SolidColorBrush(Color.FromRgb(0x50, 0x70, 0x88)), 1);
        var clipPen = new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0x40, 0x40)), 1);
        var flat = new Pen(new SolidColorBrush(Color.FromRgb(0x38, 0x40, 0x4C)), 1);
        for (int x = (int)r.Left; x < (int)r.Right; x++)
        {
            int b0 = (int)((x - r.Left) * bucketsPerPx), b1 = Math.Max(b0 + 1, (int)((x - r.Left + 1) * bucketsPerPx));
            if (b0 >= _count) { context.DrawLine(flat, new Point(x, mid), new Point(x + 1, mid)); continue; }
            float pk = 0;
            bool clip = false;
            for (int i = b0; i < b1 && i < _count; i++) { pk = Math.Max(pk, _peaks[i]); clip |= _clips[i] > 0; }
            double h = Math.Max(1, Math.Min(1f, pk) * half);
            context.DrawLine(x < xPos ? played : ahead, new Point(x + 0.5, mid - h), new Point(x + 0.5, mid + h));
            if (clip) context.DrawLine(clipPen, new Point(x + 0.5, r.Top), new Point(x + 0.5, r.Top + 4));
        }
        context.DrawLine(new Pen(Brushes.White, 2), new Point(xPos, r.Top - 2), new Point(xPos, r.Bottom + 2));
    }
}
