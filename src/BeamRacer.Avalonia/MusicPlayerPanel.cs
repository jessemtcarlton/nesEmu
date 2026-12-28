using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The main window's music player, shown instead of the game picture while the music player runs (GBS, VGM, SPC, SID, HES,
/// KSS, SAP, GSF files, NSF tracks and .m3u playlists): the shared <see cref="MusicPlayerModel"/> drawn as the Windows app's
/// view, with the playing track's tags, the list, its editing, a seek bar and transport.
/// </summary>
sealed class MusicPlayerPanel : UserControl
{
    readonly MusicPlayerModel _m;
    readonly IAppUi _ui;
    readonly Action _togglePause;
    readonly TextBlock _title = new() { FontSize = 22, FontWeight = FontWeight.Bold };
    readonly TextBlock _artist = new() { FontSize = 15 };
    readonly TextBlock _info = new() { FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace"), FontSize = 11, Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Dim)) };
    readonly TextBlock _time = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0), FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace") };
    readonly TextTable _list;
    readonly Slider _seek = new() { Minimum = 0, Maximum = 1000, Margin = new Thickness(10, 0) };
    readonly Button _play, _export;
    readonly CheckBox _shuffle = new() { Content = "Shuffle", Margin = new Thickness(10, 0, 4, 0) };
    readonly ComboBox _repeat = new() { ItemsSource = MusicPlayerModel.RepeatNames, Width = 160 };
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    List<string[]> _rows = [];
    int _shownIndex = -2, _shownCount = -1;
    bool _syncing, _seeking;
    CancellationTokenSource? _exportCts;

    public MusicPlayerPanel(EmulatorHost host, IAppUi ui, Action togglePause)
    {
        _m = new MusicPlayerModel(host);
        _ui = ui;
        _togglePause = togglePause;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        _list = new TextTable([.. MusicPlayerModel.Columns.Select(c => (c.Header, c.Width * 1.2, c.Tip))])
        {
            RowCount = () => _rows.Count,
            RowColor = r => r == _shownIndex ? Brand.Cyan : null,
        };
        _list.Cell = (r, c) => r < _rows.Count && c < _rows[r].Length ? _rows[r][c] : "";
        _list.Activated += () => { if (_list.Current >= 0) _m.Play(_list.Current); };
        _list.DeletePressed += Remove;
        ToolTip.SetTip(_seek, MusicPlayerModel.SeekTip);
        ToolTip.SetTip(_shuffle, MusicPlayerModel.ShuffleTip);
        ToolTip.SetTip(_repeat, MusicPlayerModel.RepeatTip);
        _repeat.SelectedIndex = 0;
        _repeat.SelectionChanged += (_, _) => { if (!_syncing) _m.SetRepeat(_repeat.SelectedIndex); };
        _shuffle.IsCheckedChanged += (_, _) => { if (!_syncing) _m.SetShuffle(_shuffle.IsChecked == true); };
        _seek.AddHandler(PointerPressedEvent, (_, _) => _seeking = true, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _seek.AddHandler(PointerReleasedEvent, (_, _) => { _seeking = false; _m.Seek(_seek.Value / 1000.0); }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _play = Btn("⏸ Pause", MusicPlayerModel.PlayTip, () => _m.PlayPause(_togglePause));
        _export = Btn("Export WAV…", MusicPlayerModel.ExportTip, Export);
        var transport = Row(Btn("⏮ Prev", MusicPlayerModel.PrevTip, _m.Previous), _play, Btn("Next ⏭", MusicPlayerModel.NextTip, _m.Next), _time, _shuffle, _repeat);
        var edit = Row(Btn("Add files…", MusicPlayerModel.AddTip, AddFiles), Btn("Remove", MusicPlayerModel.RemoveTip, Remove),
            Btn("Up", MusicPlayerModel.UpTip, () => Move(-1)), Btn("Down", MusicPlayerModel.DownTip, () => Move(1)), Btn("Edit track…", MusicPlayerModel.EditTip, EditTrack),
            Btn("Open list…", MusicPlayerModel.OpenTip, OpenList), Btn("Save list…", MusicPlayerModel.SaveTip, SaveList), _export);
        var head = new StackPanel { Margin = new Thickness(12, 8, 12, 4), Spacing = 2 };
        head.Children.Add(_title);
        head.Children.Add(_artist);
        head.Children.Add(_info);
        var bottom = new StackPanel();
        bottom.Children.Add(edit);
        bottom.Children.Add(_seek);
        bottom.Children.Add(transport);
        var dock = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        dock.Children.Add(head);
        dock.Children.Add(bottom);
        dock.Children.Add(_list);
        Content = dock;
        _timer.Tick += (_, _) => Tick();
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) { if (IsVisible) { Bind(); _timer.Start(); } else _timer.Stop(); } };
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
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8, 4) };
        foreach (var c in items) p.Children.Add(c);
        return p;
    }

    /// <summary>Shows the player's list again (after a load).</summary>
    public void Bind()
    {
        _shownIndex = -2;
        _shownCount = -1;
        Refill();
        Tick();
    }

    void Refill()
    {
        _rows = _m.Rows();
        _syncing = true;
        _repeat.SelectedIndex = (int)_m.Repeat;
        _shuffle.IsChecked = _m.Shuffle;
        _syncing = false;
        _shownCount = _rows.Count;
        _shownIndex = -2;
        _list.Refresh();
    }

    /// <summary>The time, the seek bar, the play button and (when the track changed) the tags; also the selftest's step.</summary>
    internal void Tick()
    {
        var s = _m.Snapshot();
        if (s.Count != _shownCount) Refill();
        if (s.Index != _shownIndex)
        {
            _shownIndex = s.Index;
            _title.Text = s.Title;
            _artist.Text = s.Artist;
            _info.Text = s.Info;
            _list.Refresh();
        }
        _time.Text = MusicPlayerModel.TimeText(s);
        if (!_seeking && s.TotalMs > 0) _seek.Value = MusicPlayerModel.SeekPosition(s) * 1000;
        _play.Content = _m.PlayText(s);
    }

    int? Selected => _list.Current >= 0 ? _list.Current : null;

    void Remove()
    {
        if (Selected is int i) _m.Remove(i);
        Refill();
    }

    void Move(int by)
    {
        if (Selected is not int i || !_m.Move(i, by)) return;
        Refill();
        _list.Select(i + by);
    }

    async void AddFiles()
    {
        var path = await _ui.PickFile("Add music to the list", [("Music", MusicPlayerModel.MusicPatterns), ("Playlists", ["*.m3u"])], null).ConfigureAwait(true);
        if (path == null) return;
        _m.AddFiles([path]);
        Refill();
    }

    async void EditTrack()
    {
        if (Selected is not int i || _m.EditFields(i) is not { } fields || TopLevel.GetTopLevel(this) is not Window owner) return;
        var w = new TrackEditWindow(fields);
        var edited = await w.ShowDialog<string[]?>(owner).ConfigureAwait(true);
        if (edited == null) return;
        if (_m.Edit(i, edited) is { } error) { _ui.Warn("Edit track", error); return; }
        Refill();
    }

    async void OpenList()
    {
        var path = await _ui.PickFile("Open a playlist", [("Playlists", ["*.m3u"])], null).ConfigureAwait(true);
        if (path == null) return;
        if (_m.OpenList(path) is { } error) _ui.Warn("Open playlist", error);
        else Bind();
    }

    async void SaveList()
    {
        var (name, _) = _m.SaveSuggestion();
        var path = await _ui.PickSaveFile(MusicPlayerModel.SaveTitle, ("Playlists", ["*.m3u"]), name).ConfigureAwait(true);
        if (path == null) return;
        string said = _m.SaveList(path, out bool failed);
        if (failed) _ui.Warn("Save playlist", said);
        else _ui.Status(said);
    }

    async void Export()
    {
        if (_exportCts != null) { _exportCts.Cancel(); return; }
        if (_m.ExportTarget() is not { } target) return;
        var path = await _ui.PickSaveFile("Export track as WAV", ("WAV audio", ["*.wav"]), target.Name).ConfigureAwait(true);
        if (path == null) return;
        var cts = _exportCts = new CancellationTokenSource();
        _export.Content = "Cancel export";
        string said;
        try { said = await MusicPlayerModel.ExportWav(target.Track, path, f => Dispatcher.UIThread.Post(() => _ui.Status($"Exporting... {(int)(f * 100)}%")), cts.Token).ConfigureAwait(true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { said = MusicPlayerModel.ExportFailed(e); }
        _exportCts = null;
        _export.Content = "Export WAV…";
        _ui.Status(said);
    }

    // ---- the selftest's handles
    internal string TitleText => _title.Text ?? "";
    internal int Rows => _rows.Count;
    internal string TimeText => _time.Text ?? "";
    internal TextTable List => _list;
    internal MusicPlayerModel Model => _m;
}

/// <summary>The music player's Edit track dialog: title, length, loop, fade and loop count as a playlist line has them.</summary>
sealed class TrackEditWindow : Window
{
    readonly List<TextBox> _boxes = [];

    public TrackEditWindow(string[] fields)
    {
        Title = "Edit track";
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowInTaskbar = false;
        CanResize = false;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,260"), Margin = new Thickness(12), RowSpacing = 6, ColumnSpacing = 10 };
        for (int k = 0; k < fields.Length && k < MusicPlayerModel.EditLabels.Length; k++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = new TextBlock { Text = MusicPlayerModel.EditLabels[k], VerticalAlignment = VerticalAlignment.Center };
            var box = new TextBox { Text = fields[k] };
            ToolTip.SetTip(box, "A track field as a playlist line has it.");
            Grid.SetRow(label, k);
            Grid.SetRow(box, k);
            Grid.SetColumn(box, 1);
            grid.Children.Add(label);
            grid.Children.Add(box);
            _boxes.Add(box);
        }
        var ok = new Button { Content = "OK", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        ToolTip.SetTip(ok, MusicPlayerModel.EditOkTip);
        ok.Click += (_, _) => Close(Fields);
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        Grid.SetRow(ok, fields.Length);
        Grid.SetColumn(ok, 1);
        grid.Children.Add(ok);
        Content = grid;
        KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) { Close(null); e.Handled = true; } };
    }

    internal string[] Fields => [.. _boxes.Select(b => b.Text ?? "")];
    internal IReadOnlyList<TextBox> Boxes => _boxes;
}
