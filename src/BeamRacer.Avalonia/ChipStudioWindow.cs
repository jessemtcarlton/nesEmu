using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using MusicCore.Studio;
using MusicCore.Studio.Midi;
using NesCore.ChipStudio;
using NesEmu;
using C = NesEmu.ChipToolsModel;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Tools > Chip Studio, as the Windows app's ChipStudioForm: a tracker for the chips BeamRacer emulates, several at once. The
/// song's chips side by side in the pattern grid, the order list, the instruments with each chip's settings, and a mixer
/// (volume, pan and mute per chip; a track's mute from its name in the grid). Plays through its own sound output; saves
/// BeamRacer songs (.brsong) and exports WAV, VGM, NSF and chip logs; imports MIDI files. Independent of the running game; the
/// song editing is MusicCore's StudioEdit and the files are ChipToolsModel's, shared with the Windows app.
/// </summary>
sealed class ChipStudioWindow : Window
{
    readonly IAppUi _ui;
    readonly Func<int, IHostAudio>? _openAudio;
    readonly bool _testRun;
    readonly object _lock = new();
    readonly PatternGridView _grid = new();
    readonly ListBox _order = new() { FontFamily = DisasmView.Mono.FontFamily };
    readonly ListBox _instruments = new();
    readonly StackPanel _params = new() { Margin = new Thickness(4) };
    readonly StackPanel _mixer = new() { Margin = new Thickness(4) };
    readonly TextBox _env, _arp, _wave;
    readonly NumericUpDown _tick, _speed, _rows, _octave, _step;
    readonly TextBox _title, _author;
    readonly Button _play;
    readonly TextBlock _status = new() { Margin = new Thickness(8, 4) };
    readonly DispatcherTimer _follow = new() { Interval = TimeSpan.FromMilliseconds(40) };
    Song _song = Song.New(ChipKind.Apu2A03);
    string? _path;
    bool _dirty, _loading, _closeAsked;
    SongPlayer? _player;
    StudioAudio? _audio;

    public ChipStudioWindow(IAppUi ui, Func<int, IHostAudio>? openAudio, bool testRun)
    {
        _ui = ui;
        _openAudio = openAudio;
        _testRun = testRun;
        Width = 1200;
        Height = 760;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        static NumericUpDown Num(decimal min, decimal max, decimal value, string tip, int places = 0)
        {
            var n = new NumericUpDown { Minimum = min, Maximum = max, Value = value, FormatString = places > 0 ? "0.00" : "0", Increment = 1, MinWidth = 110, Margin = new Thickness(0, 0, 6, 0) };
            ToolTip.SetTip(n, tip);
            return n;
        }
        static TextBox Box(string hint, string tip, double width = 0)
        {
            var t = new TextBox { Watermark = hint, Margin = new Thickness(0, 2) };
            if (width > 0) t.Width = width;
            ToolTip.SetTip(t, tip);
            return t;
        }
        _tick = Num(10, 1000, 60, C.TickTip, 2);
        _speed = Num(1, 32, 6, C.SpeedTip);
        _rows = Num(1, Song.MaxRows, 64, C.RowsTip);
        _octave = Num(0, 7, 3, C.OctaveTip);
        _step = Num(0, 16, 1, C.StepTip);
        _title = Box("Title", C.TitleTip, 180);
        _author = Box("Author", C.AuthorTip, 140);
        _env = Box(C.EnvelopeHint, C.EnvelopeTip);
        _arp = Box(C.ArpeggioHint, C.ArpeggioTip);
        _wave = Box(C.WaveHint, C.WaveTip);
        _play = Button("Play", C.PlayTip, () => { if (_player != null) Stop(); else Play(fromCursor: false); });
        ToolTip.SetTip(_grid, C.GridTip);
        ToolTip.SetTip(_order, C.OrderTip);
        ToolTip.SetTip(_instruments, C.InstrumentsTip);

        var bar = new WrapPanel { Margin = new Thickness(4, 2) };
        foreach (var c in new Control[] { _play, Button("Play from row", C.PlayHereTip, () => Play(fromCursor: true)), Label("Ticks/s"), _tick, Label("Speed"), _speed,
            Label("Rows"), _rows, Label("Octave"), _octave, Label("Step"), _step, _title, _author }) bar.Children.Add(c);

        var orderButtons = new WrapPanel();
        foreach (var (text, tip, edit) in C.OrderButtons) orderButtons.Children.Add(Button(text, tip, () => Order(edit)));
        var left = new DockPanel { Width = 250 };
        var orderHead = Head("Order");
        DockPanel.SetDock(orderHead, Dock.Top);
        DockPanel.SetDock(_order, Dock.Top);
        DockPanel.SetDock(orderButtons, Dock.Top);
        _order.Height = 260;
        var mixHead = Head("Mixer");
        DockPanel.SetDock(mixHead, Dock.Top);
        left.Children.Add(orderHead);
        left.Children.Add(_order);
        left.Children.Add(orderButtons);
        left.Children.Add(mixHead);
        left.Children.Add(new ScrollViewer { Content = _mixer });

        var right = new DockPanel { Width = 300 };
        var instButtons = new WrapPanel();
        instButtons.Children.Add(Button("Add", C.AddInstrumentTip, AddInstrument));
        instButtons.Children.Add(Button("Copy", C.CopyInstrumentTip, CopyInstrument));
        instButtons.Children.Add(Button("Rename", C.RenameInstrumentTip, () => _ = RenameInstrument()));
        _instruments.Height = 140;
        var instHead = Head("Instruments");
        foreach (var c in new Control[] { instHead, _instruments, instButtons, _env, _arp, _wave }) { DockPanel.SetDock(c, Dock.Top); right.Children.Add(c); }
        right.Children.Add(new ScrollViewer { Content = _params });

        var menu = BuildMenu();
        var dock = new DockPanel();
        DockPanel.SetDock(menu, Dock.Top);
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        dock.Children.Add(menu);
        dock.Children.Add(bar);
        dock.Children.Add(_status);
        dock.Children.Add(left);
        dock.Children.Add(right);
        dock.Children.Add(_grid);
        Content = dock;

        _grid.Edited += Changed;
        _grid.MutesChanged += () => _dirty = true;
        _order.SelectionChanged += (_, _) => { if (!_loading && _order.SelectedIndex >= 0) { _grid.PatternIndex = _song.Order[_order.SelectedIndex]; SyncRows(); } };
        _instruments.SelectionChanged += (_, _) => { if (!_loading) { _grid.Instrument = Math.Max(0, _instruments.SelectedIndex); ShowInstrument(); } };
        _tick.ValueChanged += (_, _) => { if (!_loading) { lock (_lock) _song.TickHz = (double)(_tick.Value ?? 60); Changed(); } };
        _speed.ValueChanged += (_, _) => { if (!_loading) { lock (_lock) _song.Speed = (int)(_speed.Value ?? 6); Changed(); } };
        _rows.ValueChanged += (_, _) => { if (!_loading && _song.Patterns.Count > 0) { lock (_lock) _song.Patterns[_grid.PatternIndex].Resize((int)(_rows.Value ?? 64)); Changed(); _grid.InvalidateVisual(); } };
        _octave.ValueChanged += (_, _) => _grid.Octave = (int)(_octave.Value ?? 3);
        _step.ValueChanged += (_, _) => _grid.Step = (int)(_step.Value ?? 1);
        _title.TextChanged += (_, _) => { if (!_loading) { _song.Title = _title.Text ?? ""; Changed(); } };
        _author.TextChanged += (_, _) => { if (!_loading) { _song.Author = _author.Text ?? ""; Changed(); } };
        _env.LostFocus += (_, _) => SequenceEdited(_env, i => i.Envelope, 0, 15);
        _arp.LostFocus += (_, _) => SequenceEdited(_arp, i => i.Arpeggio, -96, 96);
        _wave.LostFocus += (_, _) => WaveEdited();
        _follow.Tick += (_, _) => Follow();
        KeyDown += OnKey;
        Closing += OnClosing;
        Closed += (_, _) => Stop();
        LoadSong(_song, null);
    }

    static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
    static TextBlock Head(string text) => new() { Text = text, FontWeight = FontWeight.Bold, Margin = new Thickness(4, 6, 4, 2) };

    static Button Button(string text, string tip, Action click)
    {
        var b = new Button { Content = text, Margin = new Thickness(1) };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    Menu BuildMenu()
    {
        static MenuItem Item(string text, Action click, string? tip = null)
        {
            var i = new MenuItem { Header = text.Replace('&', '_') };
            if (tip != null) ToolTip.SetTip(i, tip);
            i.Click += (_, _) => click();
            return i;
        }
        var newSong = new MenuItem { Header = "_New song" };
        foreach (var (k, v) in StudioEdit.Offered) newSong.Items.Add(Item(SoundChips.Name(k, v), () => _ = NewSong(k, v)));
        var export = new MenuItem { Header = "_Export" };
        for (int i = 0; i < C.Exports.Length; i++) { int e = i; export.Items.Add(Item(C.Exports[i].Text, () => _ = Export(e), C.Exports[i].Tip)); }
        var file = new MenuItem { Header = "_File" };
        file.Items.Add(newSong);
        file.Items.Add(Item("&Open…", () => _ = OpenSong()));
        file.Items.Add(Item("&Save", () => _ = SaveSong(false)));
        file.Items.Add(Item("Save &as…", () => _ = SaveSong(true)));
        file.Items.Add(new Separator());
        file.Items.Add(Item("&Import MIDI…", () => _ = ImportMidi(), C.ImportMidiTip));
        file.Items.Add(export);
        file.Items.Add(new Separator());
        file.Items.Add(Item("&Close", Close));
        var add = new MenuItem { Header = "_Add chip" };
        foreach (var (k, v) in StudioEdit.Offered) add.Items.Add(Item(SoundChips.Name(k, v), () => AddChip(k, v)));
        var remove = new MenuItem { Header = "_Remove chip" };
        remove.Items.Add(new MenuItem { Header = "(none)", IsEnabled = false });
        remove.SubmenuOpened += (_, _) =>
        {
            remove.Items.Clear();
            for (int i = 0; i < _song.Chips.Count; i++)
            {
                int chip = i;
                var it = Item($"{i + 1}: {_song.Chips[i].Name}", () => RemoveChip(chip));
                it.IsEnabled = _song.Chips.Count > 1;
                remove.Items.Add(it);
            }
        };
        var chips = new MenuItem { Header = "_Chips" };
        chips.Items.Add(add);
        chips.Items.Add(remove);
        return new Menu { Items = { file, chips } };
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        bool ctrl = e.KeyModifiers == KeyModifiers.Control;
        if (e.Key == Key.F5) Play(fromCursor: false);
        else if (e.Key == Key.F6) Play(fromCursor: true);
        else if (e.Key == Key.F8 || e.Key == Key.Escape && _player != null) Stop();
        else if (ctrl && e.Key == Key.O) _ = OpenSong();
        else if (ctrl && e.Key == Key.S) _ = SaveSong(false);
        else return;
        e.Handled = true;
    }

    int Sel() => Math.Clamp(_order.SelectedIndex, 0, Math.Max(0, _song.Order.Count - 1));

    void Order(OrderEdit edit)
    {
        int sel;
        lock (_lock)
        {
            try { sel = StudioEdit.Order(_song, edit, Sel()); }
            catch (InvalidOperationException e) { _status.Text = e.Message; return; }
        }
        Changed();
        ShowOrder(sel);
    }

    void ShowOrder(int select)
    {
        _loading = true;
        _order.ItemsSource = Enumerable.Range(0, _song.Order.Count).Select(i => StudioEdit.OrderText(_song, i)).ToList();
        _loading = false;
        if (_song.Order.Count > 0) _order.SelectedIndex = Math.Clamp(select, 0, _song.Order.Count - 1);
    }

    void ShowMixer()
    {
        _mixer.Children.Clear();
        foreach (var sc in _song.Chips)
        {
            var chip = sc;
            var box = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto"), Margin = new Thickness(0, 2, 0, 8) };
            var name = new TextBlock { Text = sc.Name, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
            var mute = new CheckBox { Content = "Mute", IsChecked = sc.Muted };
            ToolTip.SetTip(mute, C.ChipMuteTip);
            mute.IsCheckedChanged += (_, _) => chip.Muted = mute.IsChecked == true;
            var vol = new Slider { Minimum = 0, Maximum = 100, Value = Math.Round(sc.Volume * 50), MinWidth = 130 };
            var pan = new Slider { Minimum = -10, Maximum = 10, Value = Math.Round(sc.Pan * 10), MinWidth = 130 };
            ToolTip.SetTip(vol, C.VolumeTip);
            ToolTip.SetTip(pan, C.PanTip);
            vol.ValueChanged += (_, _) => { chip.Volume = (float)(vol.Value / 50); _dirty = true; };
            pan.ValueChanged += (_, _) => { chip.Pan = (float)(pan.Value / 10); _dirty = true; };
            var volLabel = Label("Volume");
            var panLabel = Label("Pan");
            Grid.SetColumn(mute, 1);
            Grid.SetRow(volLabel, 1); Grid.SetRow(vol, 1); Grid.SetColumn(vol, 1);
            Grid.SetRow(panLabel, 2); Grid.SetRow(pan, 2); Grid.SetColumn(pan, 1);
            foreach (var c in new Control[] { name, mute, volLabel, vol, panLabel, pan }) box.Children.Add(c);
            _mixer.Children.Add(box);
        }
    }

    void ShowInstruments(int select)
    {
        _loading = true;
        _instruments.ItemsSource = Enumerable.Range(0, _song.Instruments.Count).Select(i => C.InstrumentText(_song, i)).ToList();
        _loading = false;
        if (_song.Instruments.Count > 0) _instruments.SelectedIndex = Math.Clamp(select, 0, _song.Instruments.Count - 1);
        else ShowInstrument();
    }

    Instrument? CurrentInstrument() => _song.InstrumentAt(_instruments.SelectedIndex);

    void ShowInstrument()
    {
        var inst = CurrentInstrument();
        _params.Children.Clear();
        _env.Text = _arp.Text = _wave.Text = "";
        if (inst == null) return;
        foreach (var (name, meaning) in Instrument.ParamNames(inst.Kind))
        {
            var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, MinWidth = 150 };
            ToolTip.SetTip(label, C.SettingTip);
            var value = new TextBox { Text = inst.Get(name, 0).ToString(CultureInfo.InvariantCulture), Width = 90 };
            ToolTip.SetTip(value, C.ValueTip);
            string key = name;
            value.LostFocus += (_, _) => ParamEdited(key, value);
            value.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ParamEdited(key, value); e.Handled = true; } };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1) };
            row.Children.Add(label);
            row.Children.Add(value);
            _params.Children.Add(row);
            if (meaning.Length > 0) _params.Children.Add(new TextBlock { Text = meaning, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 0, 0, 4), Foreground = new SolidColorBrush(Color.FromUInt32(Brand.Dim)), FontSize = 11 });
        }
        _env.Text = string.Join(' ', inst.Envelope);
        _arp.Text = string.Join(' ', inst.Arpeggio);
        _wave.Text = string.Join(' ', inst.Wave);
        _wave.IsVisible = StudioEdit.HasWave(inst.Kind);
    }

    /// <summary>A setting typed for the selected instrument (the selftest's way too).</summary>
    internal void ParamEdited(string name, TextBox box)
    {
        var inst = CurrentInstrument();
        if (inst == null) return;
        if (int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
        {
            lock (_lock) inst.Params[name] = v;
            Changed();
        }
        box.Text = inst.Get(name, 0).ToString(CultureInfo.InvariantCulture);
    }

    void SequenceEdited(TextBox box, Func<Instrument, List<int>> list, int min, int max)
    {
        var inst = CurrentInstrument();
        if (inst == null) return;
        var values = StudioEdit.Numbers(box.Text, min, max, Instrument.MaxSequence);
        lock (_lock) { list(inst).Clear(); list(inst).AddRange(values); }
        box.Text = string.Join(' ', values);
        Changed();
    }

    void WaveEdited()
    {
        var inst = CurrentInstrument();
        if (inst == null) return;
        var values = StudioEdit.Numbers(_wave.Text, 0, 63, Instrument.WaveLength);
        if (values.Count == Instrument.WaveLength) { lock (_lock) values.CopyTo(inst.Wave); Changed(); }
        _wave.Text = string.Join(' ', inst.Wave);
    }

    void AddInstrument()
    {
        int i;
        lock (_lock) i = StudioEdit.AddInstrument(_song, _grid.Caret.Track);
        if (i < 0) return;
        Changed();
        ShowInstruments(i);
    }

    void CopyInstrument()
    {
        var i = CurrentInstrument();
        if (i == null || _song.Instruments.Count >= Song.MaxInstruments) return;
        var c = i.Clone();
        c.Name += " copy";
        lock (_lock) _song.Instruments.Add(c);
        Changed();
        ShowInstruments(_song.Instruments.Count - 1);
    }

    async Task RenameInstrument()
    {
        var inst = CurrentInstrument();
        if (inst == null) return;
        var r = await Dialogs.Prompt(this, "Rename instrument", "Name", inst.Name).ConfigureAwait(true);
        if (r == null) return;
        inst.Name = r.Trim();
        Changed();
        ShowInstruments(_instruments.SelectedIndex);
    }

    void AddChip(ChipKind kind, int variant)
    {
        Stop();
        if (!StudioEdit.AddChip(_song, kind, variant, out string? error)) { _status.Text = error ?? ""; return; }
        Changed();
        _grid.Song = _song;
        ShowMixer();
        ShowInstruments(_instruments.SelectedIndex);
        ShowOrder(0);
    }

    void RemoveChip(int chip)
    {
        if (_song.Chips.Count <= 1) return;
        Stop();
        _song.RemoveChip(chip);
        Changed();
        _grid.Song = _song;
        ShowMixer();
        ShowOrder(0);
    }

    /// <summary>Shows a song (the selftest's way, and after a MIDI import).</summary>
    internal void ShowSong(Song song) => LoadSong(song, null);

    void LoadSong(Song song, string? path)
    {
        Stop();
        _song = song;
        _path = path;
        _dirty = false;
        _loading = true;
        _tick.Value = (decimal)Math.Clamp(song.TickHz, 10, 1000);
        _speed.Value = Math.Clamp(song.Speed, 1, 32);
        _title.Text = song.Title;
        _author.Text = song.Author;
        _loading = false;
        _grid.Song = song;
        ShowOrder(0);
        ShowMixer();
        ShowInstruments(0);
        SyncRows();
        UpdateTitle();
    }

    void SyncRows()
    {
        _loading = true;
        if (_song.Patterns.Count > 0) _rows.Value = Math.Clamp(_song.Patterns[_grid.PatternIndex].Rows, 1, Song.MaxRows);
        _loading = false;
    }

    void Changed()
    {
        _dirty = true;
        UpdateTitle();
    }

    void UpdateTitle() => Title = C.WindowTitle(_path, _dirty);

    /// <summary>Asks to save unsaved changes; false when the user cancels.</summary>
    async Task<bool> AskSave()
    {
        if (!_dirty || _testRun) return true;
        int r = await Dialogs.Choose(this, C.Title, C.SaveChanges, "Save", "Don't save", "Cancel").ConfigureAwait(true);
        return r == 1 || r == 0 && await SaveSong(false).ConfigureAwait(true);
    }

    async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeAsked || !_dirty || _testRun) return;
        e.Cancel = true;
        if (!await AskSave().ConfigureAwait(true)) return;
        _closeAsked = true;
        Close();
    }

    async Task NewSong(ChipKind kind, int variant)
    {
        if (await AskSave().ConfigureAwait(true)) LoadSong(Song.New(kind, variant), null);
    }

    async Task OpenSong()
    {
        if (!await AskSave().ConfigureAwait(true)) return;
        var path = await _ui.PickFile("Open song", [C.SongType, ("All files", ["*.*"])], null).ConfigureAwait(true);
        if (path != null) OpenSongFile(path);
    }

    /// <summary>Opens a .brsong file (the selftest's way past the dialog).</summary>
    internal void OpenSongFile(string path)
    {
        try { LoadSong(C.ReadSong(path), path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { _ui.Warn("Open song", e.Message); }
    }

    async Task<bool> SaveSong(bool ask)
    {
        string? path = _path;
        if (ask || path == null)
        {
            path = await _ui.PickSaveFile("Save song", C.SongType, StudioEdit.SafeName(_song.Title, "song") + ".brsong").ConfigureAwait(true);
            if (path == null) return false;
        }
        return SaveSongTo(path);
    }

    /// <summary>Saves the song to <paramref name="path"/>.</summary>
    internal bool SaveSongTo(string path)
    {
        try { File.WriteAllText(path, SongFile.Write(_song)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _ui.Warn("Save song", e.Message); return false; }
        _path = path;
        _dirty = false;
        UpdateTitle();
        return true;
    }

    async Task Export(int index)
    {
        var (_, _, type, ext) = C.Exports[index];
        if (index == 3)
        {
            var folder = await _ui.PickFolder("A folder for the chip logs (one file per chip)").ConfigureAwait(true);
            if (folder == null) return;
            try { _status.Text = $"Saved {C.ExportLogs(_song, folder)} chip logs"; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _ui.Warn("Export chip logs", e.Message); }
            return;
        }
        var path = await _ui.PickSaveFile("Export", type, StudioEdit.SafeName(_song.Title, "song") + ext).ConfigureAwait(true);
        if (path != null) ExportTo(index, path);
    }

    /// <summary>Writes export <paramref name="index"/> (WAV, VGM or NSF) to <paramref name="path"/>.</summary>
    internal void ExportTo(int index, string path)
    {
        var skipped = new List<string>();
        try
        {
            File.WriteAllBytes(path, C.Export(index, _song, skipped));
            _status.Text = "Saved " + Path.GetFileName(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException) { _ui.Warn("Export", e.Message); return; }
        if (skipped.Count > 0) _ui.Warn("Export VGM", "Left out of the VGM:\n" + string.Join("\n", skipped));
    }

    async Task ImportMidi()
    {
        var path = await _ui.PickFile("Import MIDI", [C.MidiType, ("All files", ["*.*"])], null).ConfigureAwait(true);
        if (path == null) return;
        MidiFile midi;
        try
        {
            if (new FileInfo(path).Length > MidiFile.MaxBytes) throw new InvalidDataException("The file is larger than a MIDI file can be.");
            midi = MidiFile.Parse(await File.ReadAllBytesAsync(path).ConfigureAwait(true));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { _ui.Warn("Import MIDI", e.Message); return; }
        if (!await AskSave().ConfigureAwait(true)) return;
        var w = new MidiImportWindow(midi, [.. _song.Chips.Select(c => (c.Kind, c.Variant))], Path.GetFileNameWithoutExtension(path));
        await w.ShowDialog(this).ConfigureAwait(true);
        if (w.Result == null || !w.Accepted) return;
        LoadSong(w.Result, null);
        _dirty = true;
        UpdateTitle();
        _status.Text = w.Summary;
    }

    /// <summary>Plays the song (from the start or the cursor's row) through the studio's own output (none in a test run, or when
    /// <paramref name="sound"/> is false: the selftest renders it itself).</summary>
    internal void Play(bool fromCursor, bool sound = true)
    {
        Stop();
        if (_song.Order.Count == 0 || _song.Chips.Count == 0) return;
        int order = fromCursor ? Sel() : 0, row = fromCursor ? _grid.Caret.Row : 0;
        lock (_lock)
        {
            _player = new SongPlayer(_song);
            _player.Restart(order, row);
        }
        if (sound && _openAudio != null) _audio = new StudioAudio(_openAudio, buf => { lock (_lock) _player?.Render(buf); });
        _play.Content = "Stop";
        _follow.Start();
    }

    /// <summary>Stops playing.</summary>
    internal void Stop()
    {
        _audio?.Dispose();
        _audio = null;
        _follow.Stop();
        lock (_lock) _player = null;
        _grid.PlayRow = -1;
        _grid.InvalidateVisual();
        _play.Content = "Play";
    }

    void Follow()
    {
        int order, row;
        lock (_lock)
        {
            if (_player == null) return;
            order = _player.OrderIndex;
            row = _player.Row;
        }
        if (order != _order.SelectedIndex && order < _song.Order.Count) _order.SelectedIndex = order;
        if (_grid.PlayRow != row) { _grid.PlayRow = row; _grid.InvalidateVisual(); }
        _status.Text = C.PlayingText(order, row);
    }

    // the selftest's handles
    internal Song Song => _song;
    internal SongPlayer? Player => _player;
    internal PatternGridView Pattern => _grid;
    internal bool Dirty => _dirty;
    internal string StatusText => _status.Text ?? "";
    internal void TestOrder(OrderEdit edit) => Order(edit);
    internal void TestAddChip(ChipKind kind) => AddChip(kind, 0);
    internal void TestAddInstrument() => AddInstrument();
    internal IReadOnlyList<TextBox> ParamBoxes => [.. _params.Children.OfType<StackPanel>().Select(r => (TextBox)r.Children[1])];
    internal void TestFollow() => Follow();
}

/// <summary>
/// The chip studio's MIDI import, as the Windows app's MidiImportForm: the file's parts (a track and channel each, with its
/// note range and how many notes it plays at once), the track each goes to (Auto, Leave out, or a track of the song's chips),
/// rows a beat and a transposition; Preview shows the transcoder's report, Import makes the song.
/// </summary>
sealed class MidiImportWindow : Window
{
    readonly MidiFile _midi;
    readonly List<(ChipKind Kind, int Variant)> _chips;
    readonly List<MidiPart> _parts;
    readonly List<ComboBox> _maps = [];
    readonly NumericUpDown _rowsPerBeat = new() { Minimum = 1, Maximum = 16, Value = 4, FormatString = "0", MinWidth = 110 };
    readonly NumericUpDown _transpose = new() { Minimum = -48, Maximum = 48, Value = 0, FormatString = "0", MinWidth = 110 };
    readonly TextBox _report = new() { IsReadOnly = true, AcceptsReturn = true, FontFamily = DisasmView.Mono.FontFamily, Height = 180, Margin = new Thickness(6) };
    readonly string _name;

    public MidiImportWindow(MidiFile midi, List<(ChipKind, int)> chips, string name)
    {
        _midi = midi;
        _chips = chips.Count > 0 ? chips : [(ChipKind.Apu2A03, 0)];
        _name = name;
        _parts = MidiTranscoder.Parts(midi);
        Title = "Import MIDI";
        Width = 780;
        Height = 580;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromUInt32(Brand.Night));
        var choices = C.TrackChoices(_chips);
        var table = new Grid { ColumnDefinitions = new ColumnDefinitions("6*,4*"), Margin = new Thickness(6) };
        int row = 0;
        foreach (var p in _parts.Take(C.MidiMaxRows))
        {
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = new TextBlock { Text = C.PartText(p), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var map = new ComboBox { ItemsSource = choices, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(4, 1) };
            ToolTip.SetTip(map, C.MidiMapTip);
            Grid.SetRow(text, row);
            Grid.SetRow(map, row);
            Grid.SetColumn(map, 1);
            table.Children.Add(text);
            table.Children.Add(map);
            _maps.Add(map);
            row++;
        }
        if (_parts.Count > C.MidiMaxRows)
        {
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var more = new TextBlock { Text = $"… and {_parts.Count - C.MidiMaxRows} more parts, placed automatically" };
            Grid.SetRow(more, row);
            table.Children.Add(more);
        }
        ToolTip.SetTip(_rowsPerBeat, C.MidiRowsTip);
        ToolTip.SetTip(_transpose, C.MidiTransposeTip);
        ToolTip.SetTip(_report, C.MidiReportTip);
        static Button Btn(string text, string tip, Action click, bool isDefault = false, bool isCancel = false)
        {
            var b = new Button { Content = text, IsDefault = isDefault, IsCancel = isCancel, Margin = new Thickness(4, 0) };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => click();
            return b;
        }
        var opts = new WrapPanel { Margin = new Thickness(6) };
        foreach (var c in new Control[] { new TextBlock { Text = "Rows a beat", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) }, _rowsPerBeat,
            new TextBlock { Text = "Transpose", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) }, _transpose,
            Btn("Preview", C.MidiPreviewTip, Make), new TextBlock { Text = C.MidiText(midi), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) } }) opts.Children.Add(c);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(6) };
        buttons.Children.Add(Btn("Import", C.MidiImportTip, () => { Make(); Accepted = true; Close(); }, isDefault: true));
        buttons.Children.Add(Btn("Cancel", C.MidiCancelTip, Close, isCancel: true));
        var dock = new DockPanel();
        DockPanel.SetDock(opts, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(_report, Dock.Bottom);
        dock.Children.Add(opts);
        dock.Children.Add(buttons);
        dock.Children.Add(_report);
        dock.Children.Add(new ScrollViewer { Content = table });
        Content = dock;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
    }

    /// <summary>The song made (after Import or Preview).</summary>
    public Song? Result { get; private set; }
    /// <summary>One line on what the transcoder did.</summary>
    public string Summary { get; private set; } = "";
    /// <summary>Import was pressed.</summary>
    public bool Accepted { get; private set; }

    /// <summary>Transcodes with the dialog's choices (the selftest calls it).</summary>
    internal void Make()
    {
        var (song, summary, report) = C.Transcode(_midi, _chips, _parts, [.. _maps.Select(m => m.SelectedIndex)], (int)(_rowsPerBeat.Value ?? 4), (int)(_transpose.Value ?? 0), _name);
        Result = song;
        Summary = summary;
        _report.Text = report;
    }

    internal string ReportText => _report.Text ?? "";
    internal void SetPart(int part, int choice) => _maps[part].SelectedIndex = choice;
}
