using System.Globalization;
using MusicCore.Studio;
using NesCore.ChipStudio;

namespace NesEmu.ChipStudio;

/// <summary>
/// The chip studio (Tools > Chip Studio): a tracker for the chips BeamRacer emulates, several at once. The song's chips side by
/// side in the pattern grid, the order list, the instruments with each chip's settings, and a mixer (volume, pan and mute per
/// chip; a track's mute from its name in the grid). Plays through its own sound output; saves BeamRacer songs (.brsong) and exports
/// WAV, VGM, NSF and chip logs (ChipStudioForm.Files.cs); imports MIDI files (MidiImportForm). Independent of the running game.
/// </summary>
sealed partial class ChipStudioForm : Form
{
    Song _song;
    string? _path;
    bool _dirty;
    SongPlayer? _player;
    StudioAudio? _audio;
    readonly object _lock = new();
    readonly PatternGrid _grid = new() { Dock = DockStyle.Fill };
    readonly ListBox _order = new() { Dock = DockStyle.Fill, IntegralHeight = false, Font = new Font("Consolas", 9.5f) };
    readonly ListBox _instruments = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly DataGridView _params = new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, SelectionMode = DataGridViewSelectionMode.CellSelect,
    };
    readonly TextBox _env = new() { Dock = DockStyle.Top, PlaceholderText = "Volume envelope: 15 12 9 6 …" };
    readonly TextBox _arp = new() { Dock = DockStyle.Top, PlaceholderText = "Arpeggio (semitones): 0 4 7 …" };
    readonly TextBox _wave = new() { Dock = DockStyle.Top, PlaceholderText = "Wave: 32 values 0-63" };
    readonly FlowLayoutPanel _mixer = new() { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
    readonly NumericUpDown _tick = new() { Minimum = 10, Maximum = 1000, DecimalPlaces = 2, Width = 95 };
    readonly NumericUpDown _speed = new() { Minimum = 1, Maximum = 32, Width = 55 };
    readonly NumericUpDown _rows = new() { Minimum = 1, Maximum = Song.MaxRows, Width = 60 };
    readonly NumericUpDown _octave = new() { Minimum = 0, Maximum = 7, Value = 3, Width = 50 };
    readonly NumericUpDown _step = new() { Minimum = 0, Maximum = 16, Value = 1, Width = 50 };
    readonly TextBox _title = new() { Width = 180, PlaceholderText = "Title" };
    readonly TextBox _author = new() { Width = 140, PlaceholderText = "Author" };
    readonly Button _play = new() { Text = "Play", AutoSize = true };
    readonly Button _playHere = new() { Text = "Play from row", AutoSize = true };
    readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 22, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0) };
    readonly System.Windows.Forms.Timer _follow = new() { Interval = 40 };
    readonly ToolTip _tips = Tips.Track(new ToolTip());
    bool _loading;

    /// <summary>A studio with a new song of a 2A03.</summary>
    public ChipStudioForm()
    {
        _song = Song.New(ChipKind.Apu2A03);
        Text = "Chip Studio";
        Font = new Font("Segoe UI", 9f);
        ClientSize = new Size(1200, 760);
        StartPosition = FormStartPosition.CenterScreen;
        ShowIcon = false;
        KeyPreview = true;
        Disposed += (_, _) => { _tips.Dispose(); _follow.Dispose(); };
        Controls.Add(BuildLayout());
        Controls.Add(BuildToolbar());
        Controls.Add(BuildMenu());
        Controls.Add(_status);
        _grid.Edited += () => { _dirty = true; UpdateTitle(); };
        _grid.MutesChanged += () => _dirty = true;
        _follow.Tick += (_, _) => Follow();
        FormClosing += (_, e) => { if (!AskSave()) e.Cancel = true; };
        FormClosed += (_, _) => Stop();
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F5) { Play(fromCursor: false); e.Handled = true; }
            else if (e.KeyCode == Keys.F6) { Play(fromCursor: true); e.Handled = true; }
            else if (e.KeyCode == Keys.F8 || (e.KeyCode == Keys.Escape && _audio != null)) { Stop(); e.Handled = true; }
        };
        LoadSong(_song, null);
        Theme.Apply(this, keepFont: true);
    }

    /// <summary>The song being edited (the selftest reads it).</summary>
    internal Song Song => _song;
    /// <summary>The player while the song plays.</summary>
    internal SongPlayer? Player => _player;

    Control BuildLayout()
    {
        var main = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterDistance = 240 };
        // left: order list and mixer
        var left = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 300 };
        var orderBox = new GroupBox { Text = "Order", Dock = DockStyle.Fill };
        var orderButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        orderButtons.Controls.AddRange([
            Btn("New", "A new empty pattern at the end of the order.", () => OrderEdit(o => { o.Order.Add(o.AddPattern()); return o.Order.Count - 1; })),
            Btn("Repeat", "The selected pattern again, after it.", () => OrderEdit(o => { int i = Sel(); o.Order.Insert(i + 1, o.Order[i]); return i + 1; })),
            Btn("Copy", "A copy of the selected pattern, after it.", () => OrderEdit(o => { int i = Sel(); int p = o.AddPattern(o.Patterns[o.Order[i]].Rows); CopyPattern(o, o.Order[i], p); o.Order.Insert(i + 1, p); return i + 1; })),
            Btn("Remove", "Takes the entry out of the order (the pattern is kept).", () => OrderEdit(o => { int i = Sel(); if (o.Order.Count > 1) o.Order.RemoveAt(i); return Math.Min(i, o.Order.Count - 1); })),
            Btn("Up", "Moves the entry earlier.", () => OrderEdit(o => { int i = Sel(); if (i > 0) (o.Order[i - 1], o.Order[i]) = (o.Order[i], o.Order[i - 1]); return Math.Max(0, i - 1); })),
            Btn("Down", "Moves the entry later.", () => OrderEdit(o => { int i = Sel(); if (i < o.Order.Count - 1) (o.Order[i + 1], o.Order[i]) = (o.Order[i], o.Order[i + 1]); return Math.Min(o.Order.Count - 1, i + 1); })),
            Btn("Loop here", "The song loops back to this entry.", () => OrderEdit(o => { o.LoopOrder = Sel(); return Sel(); })),
            Btn("+1", "The entry plays the next pattern.", () => OrderEdit(o => { int i = Sel(); o.Order[i] = Math.Min(o.Patterns.Count - 1, o.Order[i] + 1); return i; })),
            Btn("-1", "The entry plays the previous pattern.", () => OrderEdit(o => { int i = Sel(); o.Order[i] = Math.Max(0, o.Order[i] - 1); return i; })),
        ]);
        orderBox.Controls.Add(_order);
        orderBox.Controls.Add(orderButtons);
        _order.SelectedIndexChanged += (_, _) => { if (!_loading && _order.SelectedIndex >= 0) _grid.PatternIndex = _song.Order[_order.SelectedIndex]; };
        left.Panel1.Controls.Add(orderBox);
        var mixBox = new GroupBox { Text = "Mixer", Dock = DockStyle.Fill };
        mixBox.Controls.Add(_mixer);
        left.Panel2.Controls.Add(mixBox);
        main.Panel1.Controls.Add(left);
        // centre: the grid; right: instruments
        var right = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel2 };
        right.Panel1.Controls.Add(_grid);
        var instBox = new GroupBox { Text = "Instruments", Dock = DockStyle.Fill };
        var instSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 120 };
        var instButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        instButtons.Controls.AddRange([
            Btn("Add", "A new instrument for the chip of the track the cursor is on.", AddInstrument),
            Btn("Copy", "A copy of the selected instrument.", () => { var i = CurrentInstrument(); if (i != null && _song.Instruments.Count < Song.MaxInstruments) { var c = i.Clone(); c.Name += " copy"; _song.Instruments.Add(c); Changed(); ShowInstruments(_song.Instruments.Count - 1); } }),
            Btn("Rename", "Renames the selected instrument.", RenameInstrument),
        ]);
        instSplit.Panel1.Controls.Add(_instruments);
        instSplit.Panel1.Controls.Add(instButtons);
        _params.Columns.Add("name", "Setting");
        _params.Columns.Add("value", "Value");
        _params.Columns[0].ReadOnly = true;
        _params.Columns[0].ToolTipText = "The chip's setting (hover a row for its meaning).";
        _params.Columns[1].ToolTipText = "Its value; type a number.";
        _params.CellEndEdit += (_, e) => ParamEdited(e.RowIndex);
        instSplit.Panel2.Controls.Add(_params);
        instSplit.Panel2.Controls.Add(_wave);
        instSplit.Panel2.Controls.Add(_arp);
        instSplit.Panel2.Controls.Add(_env);
        _env.Leave += (_, _) => SequenceEdited(_env, i => i.Envelope, 0, 15);
        _arp.Leave += (_, _) => SequenceEdited(_arp, i => i.Arpeggio, -96, 96);
        _wave.Leave += (_, _) => WaveEdited();
        _instruments.SelectedIndexChanged += (_, _) => { if (!_loading) { _grid.Instrument = Math.Max(0, _instruments.SelectedIndex); ShowInstrument(); } };
        instBox.Controls.Add(instSplit);
        right.Panel2.Controls.Add(instBox);
        main.Panel2.Controls.Add(right);
        Load += (_, _) =>
        {
            right.SplitterDistance = Math.Max(200, right.Width - 290);
            main.SplitterDistance = 240;
        };
        return main;
    }

    Button Btn(string text, string tip, Action click)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(1) };
        b.Click += (_, _) => click();
        _tips.SetToolTip(b, tip);
        return b;
    }

    Control BuildToolbar()
    {
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(4, 2, 4, 2) };
        _play.Click += (_, _) => { if (_audio != null) Stop(); else Play(fromCursor: false); };
        _playHere.Click += (_, _) => Play(fromCursor: true);
        _tips.SetToolTip(_play, "Plays the song from the start (F5); again to stop (F8).");
        _tips.SetToolTip(_playHere, "Plays from the cursor's row (F6).");
        Label L(string t) => new() { Text = t, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(6, 0, 0, 0) };
        bar.Controls.AddRange([_play, _playHere, L("Ticks/s"), _tick, L("Speed"), _speed, L("Rows"), _rows, L("Octave"), _octave, L("Step"), _step, _title, _author]);
        _tips.SetToolTip(_tick, "Ticks a second: the drivers update the chips once a tick.");
        _tips.SetToolTip(_speed, "Ticks a row.");
        _tips.SetToolTip(_rows, "Rows of the pattern shown.");
        _tick.ValueChanged += (_, _) => { if (!_loading) { lock (_lock) _song.TickHz = (double)_tick.Value; Changed(); } };
        _speed.ValueChanged += (_, _) => { if (!_loading) { lock (_lock) _song.Speed = (int)_speed.Value; Changed(); } };
        _rows.ValueChanged += (_, _) => { if (!_loading && _song.Patterns.Count > 0) { lock (_lock) _song.Patterns[_grid.PatternIndex].Resize((int)_rows.Value); Changed(); _grid.Invalidate(); } };
        _octave.ValueChanged += (_, _) => _grid.Octave = (int)_octave.Value;
        _step.ValueChanged += (_, _) => _grid.Step = (int)_step.Value;
        _title.TextChanged += (_, _) => { if (!_loading) { _song.Title = _title.Text; Changed(); } };
        _author.TextChanged += (_, _) => { if (!_loading) { _song.Author = _author.Text; Changed(); } };
        return bar;
    }

    int Sel() => Math.Clamp(_order.SelectedIndex, 0, Math.Max(0, _song.Order.Count - 1));

    void OrderEdit(Func<Song, int> edit)
    {
        int sel;
        lock (_lock)
        {
            if (_song.Order.Count == 0) _song.Order.Add(0);
            if (_song.Order.Count >= Song.MaxOrder && _song.Patterns.Count >= Song.MaxPatterns) return;
            try { sel = edit(_song); }
            catch (InvalidOperationException e) { _status.Text = e.Message; return; }
            _song.LoopOrder = Math.Clamp(_song.LoopOrder, 0, _song.Order.Count - 1);
        }
        Changed();
        ShowOrder(sel);
    }

    static void CopyPattern(Song s, int from, int to)
    {
        for (int t = 0; t < s.TrackCount; t++)
            for (int r = 0; r < s.Patterns[from].Rows; r++) s.Patterns[to][t, r] = s.Patterns[from][t, r];
    }

    void ShowOrder(int select)
    {
        _loading = true;
        _order.BeginUpdate();
        _order.Items.Clear();
        for (int i = 0; i < _song.Order.Count; i++)
            _order.Items.Add(string.Create(CultureInfo.InvariantCulture, $"{i:X2}{(i == _song.LoopOrder ? " ↻" : "  ")} pattern {_song.Order[i]:X2}"));
        _order.EndUpdate();
        _loading = false;
        if (_order.Items.Count > 0) _order.SelectedIndex = Math.Clamp(select, 0, _order.Items.Count - 1);
    }

    void ShowMixer()
    {
        _mixer.SuspendLayout();
        var old = _mixer.Controls.Cast<Control>().ToArray();
        _mixer.Controls.Clear();
        foreach (var c in old) c.Dispose();
        for (int i = 0; i < _song.Chips.Count; i++)
        {
            var sc = _song.Chips[i];
            var box = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Width = 205, Margin = new Padding(2, 2, 2, 8) };
            box.Controls.Add(new Label { Text = sc.Name, AutoSize = true, Font = new Font(Font, FontStyle.Bold) }, 0, 0);
            var mute = new CheckBox { Text = "Mute", AutoSize = true, Checked = sc.Muted };
            mute.CheckedChanged += (_, _) => sc.Muted = mute.Checked;
            _tips.SetToolTip(mute, "Silence this chip.");
            box.Controls.Add(mute, 1, 0);
            var vol = new TrackBar { Minimum = 0, Maximum = 100, TickStyle = TickStyle.None, Value = (int)Math.Round(sc.Volume * 50), Width = 120, AutoSize = false, Height = 26 };
            vol.ValueChanged += (_, _) => { sc.Volume = vol.Value / 50f; _dirty = true; };
            var pan = new TrackBar { Minimum = -10, Maximum = 10, TickStyle = TickStyle.None, Value = (int)Math.Round(sc.Pan * 10), Width = 120, AutoSize = false, Height = 26 };
            pan.ValueChanged += (_, _) => { sc.Pan = pan.Value / 10f; _dirty = true; };
            _tips.SetToolTip(vol, "The chip's volume (the middle is as it plays).");
            _tips.SetToolTip(pan, "The chip's place between left and right.");
            box.Controls.Add(new Label { Text = "Volume", AutoSize = true }, 0, 1);
            box.Controls.Add(vol, 1, 1);
            box.Controls.Add(new Label { Text = "Pan", AutoSize = true }, 0, 2);
            box.Controls.Add(pan, 1, 2);
            _mixer.Controls.Add(box);
        }
        _mixer.ResumeLayout();
        Theme.Apply(this, keepFont: true);
    }

    void ShowInstruments(int select)
    {
        _loading = true;
        _instruments.BeginUpdate();
        _instruments.Items.Clear();
        for (int i = 0; i < _song.Instruments.Count; i++)
            _instruments.Items.Add(string.Create(CultureInfo.InvariantCulture, $"{i:X2} {_song.Instruments[i].Name} ({SoundChips.Name(_song.Instruments[i].Kind)})"));
        _instruments.EndUpdate();
        _loading = false;
        if (_instruments.Items.Count > 0) _instruments.SelectedIndex = Math.Clamp(select, 0, _instruments.Items.Count - 1);
        else ShowInstrument();
    }

    Instrument? CurrentInstrument() => _song.InstrumentAt(_instruments.SelectedIndex);

    void ShowInstrument()
    {
        var inst = CurrentInstrument();
        _params.Rows.Clear();
        _env.Text = _arp.Text = _wave.Text = "";
        if (inst == null) return;
        foreach (var (name, meaning) in Instrument.ParamNames(inst.Kind))
        {
            int row = _params.Rows.Add(name, inst.Get(name, 0).ToString(CultureInfo.InvariantCulture));
            _params.Rows[row].Cells[0].ToolTipText = meaning;
        }
        _env.Text = string.Join(' ', inst.Envelope);
        _arp.Text = string.Join(' ', inst.Arpeggio);
        _wave.Text = string.Join(' ', inst.Wave);
        _wave.Visible = inst.Kind is ChipKind.Apu2A03 or ChipKind.GbApu or ChipKind.HuC6280 or ChipKind.SDsp;
    }

    void ParamEdited(int row)
    {
        var inst = CurrentInstrument();
        if (inst == null || row < 0) return;
        string name = Convert.ToString(_params.Rows[row].Cells[0].Value, CultureInfo.InvariantCulture) ?? "";
        if (int.TryParse(Convert.ToString(_params.Rows[row].Cells[1].Value, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
        {
            lock (_lock) inst.Params[name] = v;
            Changed();
        }
        _params.Rows[row].Cells[1].Value = inst.Get(name, 0).ToString(CultureInfo.InvariantCulture);
    }

    void SequenceEdited(TextBox box, Func<Instrument, List<int>> list, int min, int max)
    {
        var inst = CurrentInstrument();
        if (inst == null) return;
        var values = Numbers(box.Text, min, max, Instrument.MaxSequence);
        lock (_lock) { list(inst).Clear(); list(inst).AddRange(values); }
        box.Text = string.Join(' ', values);
        Changed();
    }

    void WaveEdited()
    {
        var inst = CurrentInstrument();
        if (inst == null) return;
        var values = Numbers(_wave.Text, 0, 63, Instrument.WaveLength);
        if (values.Count == Instrument.WaveLength) { lock (_lock) values.CopyTo(inst.Wave); Changed(); }
        _wave.Text = string.Join(' ', inst.Wave);
    }

    static List<int> Numbers(string text, int min, int max, int count)
    {
        var r = new List<int>();
        foreach (var w in text.Split([' ', ',', ';', '\t'], StringSplitOptions.RemoveEmptyEntries))
            if (r.Count < count && int.TryParse(w, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) r.Add(Math.Clamp(v, min, max));
        return r;
    }

    void AddInstrument()
    {
        if (_song.Instruments.Count >= Song.MaxInstruments || _song.Chips.Count == 0) return;
        var kind = _song.Chips[_song.Locate(Math.Min(_grid.Caret.Track, _song.TrackCount - 1)).Chip].Kind;
        var i = Instrument.Default(kind);
        lock (_lock) _song.Instruments.Add(i);
        Changed();
        ShowInstruments(_song.Instruments.Count - 1);
    }

    void RenameInstrument()
    {
        var inst = CurrentInstrument();
        if (inst == null) return;
        var r = Viewers.PromptDialog.Ask(this, "Rename instrument", ("Name", inst.Name));
        if (r == null) return;
        inst.Name = r[0].Trim();
        Changed();
        ShowInstruments(_instruments.SelectedIndex);
    }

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

    void UpdateTitle() => Text = "Chip Studio - " + (_path != null ? Path.GetFileName(_path) : "untitled") + (_dirty ? " *" : "");

    /// <summary>Plays the song (from the start or the cursor's row) through the studio's own output.</summary>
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
        if (sound) _audio = new StudioAudio(buf => { lock (_lock) _player?.Render(buf); });
        _play.Text = "Stop";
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
        _grid.Invalidate();
        _play.Text = "Play";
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
        if (order != _order.SelectedIndex && order < _order.Items.Count) _order.SelectedIndex = order;
        if (_grid.PlayRow != row) { _grid.PlayRow = row; _grid.Invalidate(); }
        _status.Text = string.Create(CultureInfo.InvariantCulture, $"Playing order {order:X2}, row {row:X2}");
    }
}
