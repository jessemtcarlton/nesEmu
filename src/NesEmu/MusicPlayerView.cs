
namespace NesEmu;

/// <summary>
/// Main-window view shown instead of the game picture while the music player runs (GBS, VGM / VGZ, SPC, SID, HES, KSS, SAP, GSF
/// files and .m3u playlists, NSF tracks included): the tags of the playing track, the list (title, file and track, length and
/// fade), transport (previous / play-pause / next, shuffle, repeat), a seek bar, and the list's editing: add files, remove,
/// move up / down, set a track's title, length, loop and fade, open and save a playlist, export the track as WAV.
/// </summary>
sealed class MusicPlayerView : UserControl
{
    readonly MusicPlayerModel _m;
    readonly Action _togglePause;
    readonly Action<string> _status;
    readonly Label _title = new() { AutoSize = true, Font = new Font("Segoe UI", 16f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 2) };
    readonly Label _artist = new() { AutoSize = true, Font = new Font("Segoe UI", 11f) };
    readonly Label _info = new() { AutoSize = true, Font = Theme.Font(FontRole.Mono, 8f), ForeColor = Theme.Dim };
    readonly ListView _list = new()
    {
        View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, Dock = DockStyle.Fill,
        HeaderStyle = ColumnHeaderStyle.Nonclickable, Font = new Font("Segoe UI", 9.5f),
    };
    readonly Button _prev = new() { Text = "⏮ Prev", AutoSize = true };
    readonly Button _play = new() { Text = "⏸ Pause", AutoSize = true };
    readonly Button _next = new() { Text = "Next ⏭", AutoSize = true };
    readonly CheckBox _shuffle = new() { Text = "Shuffle", AutoSize = true, Margin = new Padding(8, 7, 3, 3) };
    readonly ComboBox _repeat = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, Margin = new Padding(3, 5, 3, 3) };
    readonly Label _time = new() { AutoSize = true, Font = new Font("Consolas", 11f), Anchor = AnchorStyles.Left, Margin = new Padding(8, 6, 8, 0) };
    readonly TrackBar _seek = new() { Dock = DockStyle.Fill, TickStyle = TickStyle.None, Minimum = 0, Maximum = 1000, Margin = new Padding(8, 4, 8, 0) };
    readonly Button _add = new() { Text = "Add files…", AutoSize = true };
    readonly Button _remove = new() { Text = "Remove", AutoSize = true };
    readonly Button _up = new() { Text = "Up", AutoSize = true };
    readonly Button _down = new() { Text = "Down", AutoSize = true };
    readonly Button _edit = new() { Text = "Edit track…", AutoSize = true };
    readonly Button _open = new() { Text = "Open list…", AutoSize = true };
    readonly Button _save = new() { Text = "Save list…", AutoSize = true };
    readonly Button _export = new() { Text = "Export WAV…", AutoSize = true };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
    readonly ToolTip _tips = Tips.Track(new ToolTip());
    bool _syncing, _seeking;
    int _shownIndex = -2, _shownCount = -1;
    CancellationTokenSource? _exportCts;

    public MusicPlayerView(EmulatorHost host, Action togglePause, Action<string> status)
    {
        _togglePause = togglePause; _status = status;
        _m = new MusicPlayerModel(host);
        Disposed += (_, _) => _tips.Dispose(); // the field's one ToolTip goes with the view
        Font = Theme.UiFont;
        BackColor = Theme.Night;
        ForeColor = Theme.Ink;
        var head = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(10, 8, 10, 4) };
        head.Controls.AddRange(new Control[] { _title, _artist, _info });

        _tips.SetToolTip(_prev, MusicPlayerModel.PrevTip);
        _tips.SetToolTip(_play, MusicPlayerModel.PlayTip);
        _tips.SetToolTip(_next, MusicPlayerModel.NextTip);
        _tips.SetToolTip(_shuffle, MusicPlayerModel.ShuffleTip);
        _tips.SetToolTip(_repeat, MusicPlayerModel.RepeatTip);
        _tips.SetToolTip(_seek, MusicPlayerModel.SeekTip);
        _tips.SetToolTip(_add, MusicPlayerModel.AddTip);
        _tips.SetToolTip(_remove, MusicPlayerModel.RemoveTip);
        _tips.SetToolTip(_up, MusicPlayerModel.UpTip);
        _tips.SetToolTip(_down, MusicPlayerModel.DownTip);
        _tips.SetToolTip(_edit, MusicPlayerModel.EditTip);
        _tips.SetToolTip(_open, MusicPlayerModel.OpenTip);
        _tips.SetToolTip(_save, MusicPlayerModel.SaveTip);
        _tips.SetToolTip(_export, MusicPlayerModel.ExportTip);
        foreach (var (header, width, _) in MusicPlayerModel.Columns)
            _list.Columns.Add(header, width, header is "Title" or "File" ? HorizontalAlignment.Left : HorizontalAlignment.Right);
        Tips.Columns(_list, _tips, MusicPlayerModel.Columns.Select(c => c.Tip).ToArray());
        _list.ItemActivate += (_, _) => { if (_list.SelectedIndices.Count > 0) _m.Play(_list.SelectedIndices[0]); };

        var edit = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Padding = new Padding(6, 2, 6, 2) };
        edit.Controls.AddRange(new Control[] { _add, _remove, _up, _down, _edit, _open, _save, _export });
        _add.Click += (_, _) => AddFiles();
        _remove.Click += (_, _) => { if (Selected() is int i) _m.Remove(i); Refill(); };
        _up.Click += (_, _) => MoveSelected(-1);
        _down.Click += (_, _) => MoveSelected(1);
        _edit.Click += (_, _) => EditTrack();
        _open.Click += (_, _) => OpenList();
        _save.Click += (_, _) => SaveList();
        _export.Click += (_, _) => ExportWav();

        var transport = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Padding = new Padding(6, 4, 6, 6) };
        _repeat.Items.AddRange(MusicPlayerModel.RepeatNames);
        _repeat.SelectedIndex = 0;
        _repeat.SelectedIndexChanged += (_, _) => { if (!_syncing) _m.SetRepeat(_repeat.SelectedIndex); };
        _shuffle.CheckedChanged += (_, _) => { if (!_syncing) _m.SetShuffle(_shuffle.Checked); };
        _prev.Click += (_, _) => _m.Previous();
        _next.Click += (_, _) => _m.Next();
        _play.Click += (_, _) => _m.PlayPause(_togglePause);
        transport.Controls.AddRange(new Control[] { _prev, _play, _next, _time, _shuffle, _repeat });

        _seek.MouseDown += (_, _) => _seeking = true;
        _seek.MouseUp += (_, _) =>
        {
            _seeking = false;
            _m.Seek(_seek.Value / 1000.0);
        };

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, LogicalToDeviceUnits(40)));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(head, 0, 0);
        root.Controls.Add(_list, 0, 1);
        root.Controls.Add(edit, 0, 2);
        root.Controls.Add(_seek, 0, 3);
        root.Controls.Add(transport, 0, 4);
        Controls.Add(root);
        _timer.Tick += (_, _) => Tick();
        VisibleChanged += (_, _) => { if (Visible) _timer.Start(); else _timer.Stop(); };
        Disposed += (_, _) => { _timer.Dispose(); _exportCts?.Cancel(); };
    }

    int? Selected() => _list.SelectedIndices.Count > 0 ? _list.SelectedIndices[0] : null;

    /// <summary>Shows the music player's list (after a load).</summary>
    public void Bind()
    {
        _shownIndex = -2;
        _shownCount = -1;
        Refill();
        Tick();
    }

    /// <summary>The window's title text for the selftest and the title bar.</summary>
    internal string TitleText => _title.Text;

    /// <summary>The rows shown (selftest).</summary>
    internal int RowCount => _list.Items.Count;

    void Refill()
    {
        var rows = _m.Rows();
        _syncing = true;
        _repeat.SelectedIndex = (int)_m.Repeat;
        _shuffle.Checked = _m.Shuffle;
        _syncing = false;
        int keep = Selected() ?? -1;
        _list.BeginUpdate();
        _list.Items.Clear();
        for (int i = 0; i < rows.Count; i++)
        {
            var it = new ListViewItem(rows[i][0]);
            for (int k = 1; k < rows[i].Length; k++) it.SubItems.Add(rows[i][k]);
            _list.Items.Add(it);
        }
        if (keep >= 0 && keep < _list.Items.Count) _list.Items[keep].Selected = true;
        _list.EndUpdate();
        _shownCount = rows.Count;
        _shownIndex = -2;
    }

    void Tick()
    {
        // the emulation thread changes the list and the track (a gapless switch removes and inserts entries): the views' snapshot
        // is taken under the lock, and the controls are set after it
        var s = _m.Snapshot();
        if (s.Count != _shownCount) Refill();
        if (s.Count != _shownCount || s.Index != _shownIndex)
        {
            _shownIndex = s.Index;
            for (int i = 0; i < _list.Items.Count; i++) _list.Items[i].ForeColor = i == s.Index ? Theme.Cyan : _list.ForeColor;
            _title.Text = s.Title;
            _artist.Text = s.Artist;
            _info.Text = s.Info;
        }
        _time.Text = MusicPlayerModel.TimeText(s);
        if (!_seeking && s.TotalMs > 0) _seek.Value = (int)(MusicPlayerModel.SeekPosition(s) * 1000);
        _play.Text = _m.PlayText(s);
    }

    void MoveSelected(int by)
    {
        if (Selected() is not int i) return;
        if (!_m.Move(i, by)) return;
        Refill();
        _list.Items[i + by].Selected = true;
    }

    void AddFiles()
    {
        using var dlg = new OpenFileDialog { Multiselect = true, Title = "Add music to the list", Filter = MusicFilter };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        _m.AddFiles(dlg.FileNames);
        Refill();
    }

    /// <summary>The open dialog's filter for music files.</summary>
    internal static string MusicFilter =>
        "Music (" + string.Join(";", MusicPlayerModel.MusicPatterns) + ")|" + string.Join(";", MusicPlayerModel.MusicPatterns)
        + "|Playlists (*.m3u)|*.m3u|All files (*.*)|*.*";

    void EditTrack()
    {
        if (Selected() is not int i || _m.EditFields(i) is not { } fields) return;
        using var f = new Form
        {
            Text = "Edit track", FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
            StartPosition = FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Font = Theme.UiFont,
        };
        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding(10) };
        var boxes = new List<TextBox>();
        for (int k = 0; k < fields.Length; k++)
        {
            grid.Controls.Add(new Label { Text = MusicPlayerModel.EditLabels[k], AutoSize = true, Anchor = AnchorStyles.Left });
            var t = new TextBox { Text = fields[k], Width = 240 };
            grid.Controls.Add(t);
            boxes.Add(t);
        }
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        Tips.Of(f).SetToolTip(ok, MusicPlayerModel.EditOkTip);
        grid.Controls.Add(ok);
        f.Controls.Add(grid);
        f.AcceptButton = ok;
        if (f.ShowDialog(FindForm()) != DialogResult.OK) return;
        if (_m.Edit(i, boxes.Select(b => b.Text).ToList()) is { } error) { MessageBox.Show(FindForm(), error, "Edit track", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        Refill();
    }

    void OpenList()
    {
        using var dlg = new OpenFileDialog { Filter = "Playlists (*.m3u)|*.m3u", Title = "Open a playlist" };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        if (_m.OpenList(dlg.FileName) is { } error) MessageBox.Show(FindForm(), error, "Open playlist", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        else Bind();
    }

    void SaveList()
    {
        var (name, folder) = _m.SaveSuggestion();
        using var dlg = new SaveFileDialog { Filter = "Playlists (*.m3u)|*.m3u", Title = MusicPlayerModel.SaveTitle, FileName = name, InitialDirectory = folder };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        string said = _m.SaveList(dlg.FileName, out bool failed);
        if (failed) MessageBox.Show(FindForm(), said, "Save playlist", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        else _status(said);
    }

    void ExportWav()
    {
        if (_exportCts != null) { _exportCts.Cancel(); return; }
        if (_m.ExportTarget() is not { } target) return;
        using var dlg = new SaveFileDialog { Filter = "WAV audio (*.wav)|*.wav", FileName = target.Name, Title = "Export track as WAV" };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        var cts = _exportCts = new CancellationTokenSource();
        _export.Text = "Cancel export";
        MusicPlayerModel.ExportWav(target.Track, dlg.FileName, f => BeginInvokeSafe(() => _status($"Exporting... {(int)(f * 100)}%")), cts.Token)
            .ContinueWith(t => BeginInvokeSafe(() =>
            {
                _exportCts = null;
                _export.Text = "Export WAV…";
                _status(t.IsFaulted ? MusicPlayerModel.ExportFailed(t.Exception!) : t.Result);
            }), TaskScheduler.Default);
    }

    void BeginInvokeSafe(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(a); } catch (InvalidOperationException) { }
    }
}
