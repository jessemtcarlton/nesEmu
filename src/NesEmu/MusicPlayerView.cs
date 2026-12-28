using System.Globalization;
using NesCore.Music;
using NesCore.Nsf;

namespace NesEmu;

/// <summary>
/// Main-window view shown instead of the game picture while the music player runs (GBS, VGM / VGZ, SPC, SID, HES, KSS, SAP, GSF
/// files and .m3u playlists, NSF tracks included): the tags of the playing track, the list (title, file and track, length and
/// fade), transport (previous / play-pause / next, shuffle, repeat), a seek bar, and the list's editing: add files, remove,
/// move up / down, set a track's title, length, loop and fade, open and save a playlist, export the track as WAV.
/// </summary>
sealed class MusicPlayerView : UserControl
{
    readonly EmulatorHost _host;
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
        _host = host; _togglePause = togglePause; _status = status;
        Disposed += (_, _) => _tips.Dispose(); // the field's one ToolTip goes with the view
        Font = Theme.UiFont;
        BackColor = Theme.Night;
        ForeColor = Theme.Ink;
        var head = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(10, 8, 10, 4) };
        head.Controls.AddRange(new Control[] { _title, _artist, _info });

        _tips.SetToolTip(_prev, "Go back to the previous track, or to the start of this one after 3 s.");
        _tips.SetToolTip(_play, "Pause or resume; after the end, play the list from the start.");
        _tips.SetToolTip(_next, "Play the next track (in shuffle order when Shuffle is on).");
        _tips.SetToolTip(_shuffle, "Play the tracks in a random order.");
        _tips.SetToolTip(_repeat, "Play the list once, repeat the list, or repeat the playing track without end.");
        _tips.SetToolTip(_seek, "Jump to a point in the track. Does nothing on a track of unknown length.");
        _tips.SetToolTip(_add, "Add music files to the list.");
        _tips.SetToolTip(_remove, "Take the selected track out of the list (the file stays).");
        _tips.SetToolTip(_up, "Move the selected track up the list.");
        _tips.SetToolTip(_down, "Move the selected track down the list.");
        _tips.SetToolTip(_edit, "Change the selected track's title, length, loop, fade and loop count.");
        _tips.SetToolTip(_open, "Load a playlist (.m3u).");
        _tips.SetToolTip(_save, "Save the list as a playlist (.m3u).");
        _tips.SetToolTip(_export, "Write the track that is playing to a WAV file. Cancel stops it and leaves no file.");
        _list.Columns.Add("#", 36, HorizontalAlignment.Right);
        _list.Columns.Add("Title", 300);
        _list.Columns.Add("File", 200);
        _list.Columns.Add("Length", 70, HorizontalAlignment.Right);
        _list.Columns.Add("Fade", 56, HorizontalAlignment.Right);
        Tips.Columns(_list, _tips, "The track's place in the list.", "The track's title, from its file or as you edited it.",
            "The file the track is in.", "How long the track plays before it fades.", "How long it takes to fade out at the end.");
        _list.ItemActivate += (_, _) => { if (_list.SelectedIndices.Count > 0) { int i = _list.SelectedIndices[0]; _ = MusicPlayer.RunStepAsync(_host.WithMusic, _ => i, p => p.Start(i)); _host.Paused = false; } };

        var edit = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Padding = new Padding(6, 2, 6, 2) };
        edit.Controls.AddRange(new Control[] { _add, _remove, _up, _down, _edit, _open, _save, _export });
        _add.Click += (_, _) => AddFiles();
        _remove.Click += (_, _) => { if (Selected() is int i) _host.WithMusic(p => { p.RemoveAt(i); p.Modified = true; }); Refill(); };
        _up.Click += (_, _) => MoveSelected(-1);
        _down.Click += (_, _) => MoveSelected(1);
        _edit.Click += (_, _) => EditTrack();
        _open.Click += (_, _) => OpenList();
        _save.Click += (_, _) => SaveList();
        _export.Click += (_, _) => ExportWav();

        var transport = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, Padding = new Padding(6, 4, 6, 6) };
        _repeat.Items.AddRange(new object[] { "Play list once", "Repeat list", "Repeat track" });
        _repeat.SelectedIndex = 0;
        _repeat.SelectedIndexChanged += (_, _) => { if (!_syncing) _host.WithMusic(p => p.Repeat = (NsfRepeat)_repeat.SelectedIndex); };
        _shuffle.CheckedChanged += (_, _) => { if (!_syncing) _host.WithMusic(p => p.Shuffle = _shuffle.Checked); };
        _prev.Click += (_, _) => { _ = MusicPlayer.RunStepAsync(_host.WithMusic, p => p.PreviousTarget, p => p.Previous()); _host.Paused = false; };
        _next.Click += (_, _) => { _ = MusicPlayer.RunStepAsync(_host.WithMusic, p => p.NextTarget, p => p.Next()); _host.Paused = false; };
        _play.Click += (_, _) =>
        {
            bool stopped;
            lock (_host.EmuLock) stopped = _host.Music.Player.Stopped;
            if (stopped) { _ = MusicPlayer.RunStepAsync(_host.WithMusic, _ => 0, p => p.Start(0)); _host.Paused = false; }
            else _togglePause();
        };
        transport.Controls.AddRange(new Control[] { _prev, _play, _next, _time, _shuffle, _repeat });

        _seek.MouseDown += (_, _) => _seeking = true;
        _seek.MouseUp += (_, _) =>
        {
            _seeking = false;
            int total;
            lock (_host.EmuLock) total = _host.Music.Player.TotalMs;
            if (total > 0) { double ms = _seek.Value / 1000.0 * total; _host.WithMusic(p => p.Seek(ms)); }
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
        var p = _host.Music.Player;
        List<(string Title, string File, string Len, string Fade)> rows;
        lock (_host.EmuLock)
        {
            rows = p.Entries.Select(e => (p.TitleOf(e),
                e.Name + (e.Track >= 0 ? "  #" + (e.Track + 1).ToString(CultureInfo.InvariantCulture) : ""),
                e.LengthMs >= 0 ? MusicPlaylist.FormatTime(e.LengthMs) : "", e.FadeMs >= 0 ? MusicPlaylist.FormatTime(e.FadeMs) : "")).ToList();
            _syncing = true;
            _repeat.SelectedIndex = (int)p.Repeat;
            _shuffle.Checked = p.Shuffle;
            _syncing = false;
        }
        int keep = Selected() ?? -1;
        _list.BeginUpdate();
        _list.Items.Clear();
        for (int i = 0; i < rows.Count; i++)
        {
            var it = new ListViewItem((i + 1).ToString(CultureInfo.InvariantCulture));
            it.SubItems.Add(rows[i].Title); it.SubItems.Add(rows[i].File); it.SubItems.Add(rows[i].Len); it.SubItems.Add(rows[i].Fade);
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
        MusicSnapshot s;
        lock (_host.EmuLock) s = _host.Music.Player.Snapshot();
        if (s.Count != _shownCount) Refill();
        if (s.Count != _shownCount || s.Index != _shownIndex)
        {
            _shownIndex = s.Index;
            for (int i = 0; i < _list.Items.Count; i++) _list.Items[i].ForeColor = i == s.Index ? Theme.Cyan : _list.ForeColor;
            _title.Text = s.Title;
            _artist.Text = s.Artist;
            _info.Text = s.Info;
        }
        string seeking = s.SeekFraction < 1 ? $"Seeking {(int)(s.SeekFraction * 100)}%   " : "";
        _time.Text = seeking + MusicPlaylist.FormatTime((int)s.ElapsedMs) + (s.UnknownLength ? "" : " / " + MusicPlaylist.FormatTime(s.TotalMs));
        if (!_seeking && s.TotalMs > 0) _seek.Value = Math.Clamp((int)(s.ElapsedMs * 1000 / s.TotalMs), 0, 1000);
        _play.Text = _host.Paused || s.Stopped ? "▶ Play" : "⏸ Pause";
    }

    void MoveSelected(int by)
    {
        if (Selected() is not int i) return;
        int to = i + by;
        if (to < 0 || to >= _list.Items.Count) return;
        _host.WithMusic(p => { p.Move(i, to); p.Modified = true; });
        Refill();
        _list.Items[to].Selected = true;
    }

    void AddFiles()
    {
        using var dlg = new OpenFileDialog { Multiselect = true, Title = "Add music to the list", Filter = MusicFilter };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        var add = dlg.FileNames.Select(f => new MusicEntry { Path = Path.GetFullPath(f), Name = Path.GetFileName(f), Format = MusicFormats.CodeOfName(f) }).ToList();
        _host.WithMusic(p => { p.Add(add); p.Modified = true; });
        Refill();
    }

    /// <summary>The open dialog's filter for music files.</summary>
    internal static string MusicFilter =>
        "Music (" + string.Join(";", MusicFormats.Extensions.Select(e => "*" + e)) + ")|" + string.Join(";", MusicFormats.Extensions.Select(e => "*" + e))
        + "|Playlists (*.m3u)|*.m3u|All files (*.*)|*.*";

    void EditTrack()
    {
        if (Selected() is not int i) return;
        MusicEntry e;
        lock (_host.EmuLock) e = _host.Music.Player.Entries[i].Clone();
        using var f = new Form
        {
            Text = "Edit track", FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
            StartPosition = FormStartPosition.CenterParent, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Font = Theme.UiFont,
        };
        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding(10) };
        TextBox Row(string label, string value)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
            var t = new TextBox { Text = value, Width = 240 };
            grid.Controls.Add(t);
            return t;
        }
        var title = Row("Title", e.Title);
        var len = Row("Length (m:ss, empty: the file's)", e.LengthMs >= 0 ? MusicPlaylist.FormatTime(e.LengthMs) : "");
        var loop = Row("Loop (m:ss, \"-\": whole track)", e.LoopWhole ? "-" : e.LoopMs >= 0 ? MusicPlaylist.FormatTime(e.LoopMs) + (e.LoopIsStart ? "-" : "") : "");
        var fade = Row("Fade (m:ss, empty: the file's)", e.FadeMs >= 0 ? MusicPlaylist.FormatTime(e.FadeMs) : "");
        var count = Row("Loop count (empty: once)", e.LoopCount > 0 ? e.LoopCount.ToString(CultureInfo.InvariantCulture) : "");
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true };
        Tips.Of(f).SetToolTip(ok, "Keep the changes to the track (Enter).");
        grid.Controls.Add(ok);
        f.Controls.Add(grid);
        f.AcceptButton = ok;
        if (f.ShowDialog(FindForm()) != DialogResult.OK) return;
        // the fields as a playlist line reads them (MusicPlaylist.ParseLine), so the editor and the file agree
        string line = $"x::{(e.Format.Length > 0 ? e.Format : "NSF")},1,{title.Text.Replace(",", "\\,", StringComparison.Ordinal)},{len.Text},{loop.Text},{fade.Text},{count.Text}";
        var parsed = MusicPlaylist.ParseLine(line);
        if (parsed.Error != null) { MessageBox.Show(FindForm(), parsed.Error, "Edit track", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        _host.WithMusic(p =>
        {
            if (i >= p.Entries.Count) return;
            var t = p.Entries[i];
            t.Title = parsed.Title; t.LengthMs = parsed.LengthMs; t.LoopMs = parsed.LoopMs; t.LoopIsStart = parsed.LoopIsStart;
            t.LoopWhole = parsed.LoopWhole; t.FadeMs = parsed.FadeMs; t.LoopCount = parsed.LoopCount;
            p.Modified = true;
        });
        Refill();
    }

    void OpenList()
    {
        using var dlg = new OpenFileDialog { Filter = "Playlists (*.m3u)|*.m3u", Title = "Open a playlist" };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        try { _host.LoadRom(dlg.FileName); Bind(); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        { MessageBox.Show(FindForm(), ex.Message, "Open playlist", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    void SaveList()
    {
        var p = _host.Music.Player;
        string? listPath, firstPath;
        lock (_host.EmuLock) { listPath = p.ListPath; firstPath = p.Entries.FirstOrDefault()?.Path; }
        using var dlg = new SaveFileDialog
        {
            Filter = "Playlists (*.m3u)|*.m3u", Title = "Save the playlist (in the music's folder: a list names only files in its folder)",
            FileName = listPath != null ? Path.GetFileName(listPath) : "Playlist.m3u",
            InitialDirectory = Path.GetDirectoryName(listPath ?? firstPath ?? "") ?? "",
        };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        try
        {
            List<MusicEntry> copy;
            lock (_host.EmuLock) copy = p.Entries.Select(e => e.Clone()).ToList();
            MusicPlaylist.Save(dlg.FileName, copy);
            _host.WithMusic(q => { q.ListPath = Path.GetFullPath(dlg.FileName); q.Modified = false; });
            _status("Saved " + Path.GetFileName(dlg.FileName));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        { MessageBox.Show(FindForm(), ex.Message, "Save playlist", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    void ExportWav()
    {
        if (_exportCts != null) { _exportCts.Cancel(); return; }
        var p = _host.Music.Player;
        MusicEntry? e;
        string name;
        lock (_host.EmuLock) { e = p.Current?.Clone(); name = e == null ? "" : p.TitleOf(e); }
        if (e == null) return;
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        using var dlg = new SaveFileDialog { Filter = "WAV audio (*.wav)|*.wav", FileName = name + ".wav", Title = "Export track as WAV" };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        string path = dlg.FileName;
        var cts = _exportCts = new CancellationTokenSource();
        _export.Text = "Cancel export";
        Task.Run(() =>
        {
            // streamed to the file as it is rendered (the track is not held in memory); a cancelled or failed export leaves no file
            long frames = 0;
            bool done = false;
            try
            {
                using (var fs = File.Create(path))
                {
                    frames = MusicPlayer.ExportWav(fs, MusicCore.MusicEngines.Open, e, 44100, progress: f =>
                    {
                        BeginInvokeSafe(() => _status($"Exporting... {(int)(f * 100)}%"));
                        return !cts.IsCancellationRequested;
                    });
                }
                done = !cts.IsCancellationRequested;
            }
            finally
            {
                // a partly written file goes; a file the system will not let go of stays (the export's error is what the user sees)
                if (!done) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
            }
            if (!done) return "Export cancelled";
            return $"Exported {MusicPlaylist.FormatTime((int)(frames * 1000 / 44100))} to {Path.GetFileName(path)}";
        }).ContinueWith(t => BeginInvokeSafe(() =>
        {
            _exportCts = null;
            _export.Text = "Export WAV…";
            _status(t.IsFaulted ? "Export failed: " + t.Exception!.GetBaseException().Message : t.Result);
        }), TaskScheduler.Default);
    }

    void BeginInvokeSafe(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(a); } catch (InvalidOperationException) { }
    }
}
