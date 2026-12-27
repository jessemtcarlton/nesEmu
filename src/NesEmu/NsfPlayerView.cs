using NesCore;
using NesCore.Nsf;
using System.Globalization;

namespace NesEmu;

/// <summary>
/// Main-window view shown instead of the game picture while an NSF / NSFe is loaded: title / artist / copyright, the track
/// list (NSFe playlist order, labels, lengths), transport controls (previous / play-pause / next, repeat mode), position,
/// per-channel mute switches with level meters (2A03 channels + each expansion chip of the file), a master oscilloscope,
/// a scrub bar (seek by click / drag, level outline and clip marks from the background track scan, A-B loop region),
/// A-B loop + clip export, a clip light, WAV export of the current track and a shortcut to the full audio viewer.
/// </summary>
sealed class NsfPlayerView : UserControl
{
    static readonly string[] ApuNames = { "Pulse 1", "Pulse 2", "Triangle", "Noise", "DMC" };
    static readonly Color[] MeterColors =
    {
        Color.FromArgb(0xE0, 0x50, 0x50), Color.FromArgb(0xE0, 0x90, 0x40), Color.FromArgb(0x50, 0xC0, 0x60),
        Color.FromArgb(0xA0, 0xA0, 0xA0), Color.FromArgb(0xA0, 0x60, 0xE0), Color.FromArgb(0x40, 0xB0, 0xE0),
    };

    readonly EmulatorHost _host;
    readonly Action _togglePause, _showAudioViewer;
    readonly Action<string> _status;
    readonly Label _title = new() { AutoSize = true, Font = new Font("Segoe UI", 16f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 2) };
    readonly Label _artist = new() { AutoSize = true, Font = new Font("Segoe UI", 11f) };
    readonly Label _copyright = new() { AutoSize = true, Font = Theme.Font(FontRole.Body, 9f), ForeColor = Theme.Dim };
    readonly Label _info = new() { AutoSize = true, Font = Theme.Font(FontRole.Mono, 8f), ForeColor = Theme.Dim };
    readonly ListView _tracks = new()
    {
        View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, Dock = DockStyle.Fill,
        HeaderStyle = ColumnHeaderStyle.Nonclickable, Font = new Font("Segoe UI", 9.5f),
    };
    readonly Button _prev = new() { Text = "⏮ Prev", AutoSize = true };
    readonly Button _play = new() { Text = "⏸ Pause", AutoSize = true };
    readonly Button _next = new() { Text = "Next ⏭", AutoSize = true };
    readonly ComboBox _repeat = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    readonly Button _export = new() { Text = "Export WAV…", AutoSize = true };
    readonly Button _viewer = new() { Text = "Audio viewer…", AutoSize = true };
    readonly Button _addToList = new() { Text = "Add to playlist…", AutoSize = true };
    readonly Label _time = new() { AutoSize = true, Font = new Font("Consolas", 11f), Anchor = AnchorStyles.Left, Margin = new Padding(8, 6, 8, 0) };
    readonly Timeline _timeline = new() { Dock = DockStyle.Fill, Margin = new Padding(8, 4, 8, 0) };
    readonly Button _ab = new() { Text = "A–B", AutoSize = true };
    readonly Button _exportClip = new() { Text = "Export clip…", AutoSize = true, Enabled = false };
    readonly Label _clipLight = new()
    {
        Text = "CLIP", AutoSize = false, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 8f, FontStyle.Bold),
        ForeColor = Color.FromArgb(0x90, 0x90, 0x90), BackColor = Color.FromArgb(0x30, 0x34, 0x3C),
    };
    readonly ToolTip _tips = Tips.Track(new ToolTip());
    readonly List<float> _outPeaks = new();
    readonly List<int> _outClips = new();
    int _lastClipCount;
    long _clipLitUntil;
    long _lastScrub;
    readonly FlowLayoutPanel _channels = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
    readonly Scope _scope = new() { Dock = DockStyle.Fill };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };
    readonly ToolTip _tip = Tips.Track(new ToolTip());
    Font? _boldTrack;
    readonly AudioTap _tap = new();
    readonly float[] _raw = new float[AudioTap.Size];

    sealed class ChannelRow
    {
        public CheckBox On = null!;
        public Meter? Meter;
        public int ApuBit = -1;          // Apu.MuteMask bit
        public NsfChips Chip;            // NsfMapper.ChipMuteMask bit
    }
    readonly List<ChannelRow> _rows = new();

    NsfPlayer? _player;
    int _shownIndex = -1;
    bool _syncing;
    CancellationTokenSource? _exportCts;

    public NsfPlayerView(EmulatorHost host, Action togglePause, Action showAudioViewer, Action<string> status)
    {
        _host = host; _togglePause = togglePause; _showAudioViewer = showAudioViewer; _status = status;
        Font = Theme.UiFont;
        BackColor = Theme.Night;
        ForeColor = Theme.Ink;

        var head = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(10, 8, 10, 4) };
        head.Controls.AddRange(new Control[] { _title, _artist, _copyright, _info });

        _tracks.Columns.Add("#", 36, HorizontalAlignment.Right);
        _tracks.Columns.Add("Title", 300);
        _tracks.Columns.Add("Length", 64, HorizontalAlignment.Right);
        Tips.Columns(_tracks, _tips, "The song's number in the file.", "The song's title, when the file names it.", "How long the song plays, when the file says.");
        _tracks.ItemActivate += (_, _) => { if (_tracks.SelectedIndices.Count > 0) _host.NsfPlay(_tracks.SelectedIndices[0]); };
        _tracks.Resize += (_, _) => FitColumns();

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 60));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 40));
        right.Controls.Add(new Label { Text = "Channels (untick to mute)", AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold), Margin = new Padding(3, 4, 3, 2) }, 0, 0);
        right.Controls.Add(_channels, 0, 1);
        right.Controls.Add(_scope, 0, 2);

        // Sized before Panel2MinSize: a new SplitContainer is 150 px wide, and a minimum wider than that throws
        // ("SplitterDistance must be between ..."); docking resizes it to the view afterwards.
        var split = new SplitContainer { Size = new Size(900, 500), Dock = DockStyle.Fill, Orientation = Orientation.Vertical, FixedPanel = FixedPanel.Panel2, SplitterWidth = 6 };
        split.Panel1.Controls.Add(_tracks);
        split.Panel2.Controls.Add(right);
        split.Panel2MinSize = 220;
        split.SplitterDistance = split.Width - split.SplitterWidth - 280; // channel panel ~280 px; FixedPanel keeps it as the view resizes
        Load += (_, _) => { try { split.SplitterDistance = Math.Max(200, split.Width - LogicalToDeviceUnits(280)); } catch (InvalidOperationException) { } };

        var transport = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 7, RowCount = 1, AutoSize = true, Padding = new Padding(6, 4, 6, 6) };
        for (int i = 0; i < 7; i++) transport.ColumnStyles.Add(i == 4 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
        _repeat.Items.AddRange(new object[] { "Play list once", "Repeat list", "Repeat track" });
        _repeat.SelectedIndex = (int)host.NsfRepeatMode;
        _repeat.SelectedIndexChanged += (_, _) => { if (!_syncing) _host.SetNsfRepeat((NsfRepeat)_repeat.SelectedIndex); };
        _prev.Click += (_, _) => _host.NsfPrevious();
        _next.Click += (_, _) => _host.NsfNext();
        _play.Click += (_, _) =>
        {
            if (_host.Nsf is { Stopped: true } p) _host.NsfPlay(p.Index == p.Order.Length - 1 ? 0 : p.Index);
            else _togglePause();
        };
        _export.Click += (_, _) => ExportWav();
        _viewer.Click += (_, _) => _showAudioViewer();
        _addToList.Click += (_, _) => AddToPlaylist();
        transport.Controls.Add(_prev, 0, 0); transport.Controls.Add(_play, 1, 0); transport.Controls.Add(_next, 2, 0);
        transport.Controls.Add(_time, 3, 0); transport.Controls.Add(_repeat, 5, 0);
        var more = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        more.Controls.Add(_export); more.Controls.Add(_viewer);
        transport.Controls.Add(more, 6, 0);
        // one row: every control centred in it with the same margins (the theme gives the buttons the drop-down's height)
        foreach (Control c in transport.Controls) { c.Anchor = AnchorStyles.Left; c.Margin = new Padding(3); }

        // scrub bar row: the bar, then the A-B / clip controls, the clip light and Add to playlist at its right end (the
        // transport row below has no room left for another button at the default window size)
        var scrubRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, Margin = new Padding(0), Padding = new Padding(0, 0, 8, 0) };
        scrubRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 4; i++) scrubRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _ab.Anchor = _exportClip.Anchor = _addToList.Anchor = AnchorStyles.Left;
        _addToList.Margin = new Padding(12, 3, 3, 3);
        _clipLight.Anchor = AnchorStyles.Left;
        _clipLight.Size = new Size(40, 22); // logical size: the view is DPI-scaled with the form
        _clipLight.Margin = new Padding(6, 0, 0, 0);
        scrubRow.Controls.Add(_timeline, 0, 0); scrubRow.Controls.Add(_ab, 1, 0); scrubRow.Controls.Add(_exportClip, 2, 0); scrubRow.Controls.Add(_clipLight, 3, 0);
        scrubRow.Controls.Add(_addToList, 4, 0);

        _ab.Click += (_, _) => CycleAb();
        _exportClip.Click += (_, _) => { if (_host.Nsf is { Looping: true } lp) ExportWav(lp.LoopA, lp.LoopB); };
        _timeline.Scrub += (ms, final) =>
        {
            long now = Environment.TickCount64;
            if (!final && now - _lastScrub < 90) return; // live scrubbing, at most ~11 seeks a second
            _lastScrub = now;
            _host.NsfSeek(ms);
            Tick();
        };
        _timeline.SetA += ms => { _host.NsfDoQuiet(p => p.SetLoopA(ms)); Tick(); };
        _timeline.SetB += ms => { _host.NsfDoQuiet(p => p.SetLoopB(ms)); Tick(); };
        _timeline.ClearAb += () => { _host.NsfDoQuiet(p => p.ClearLoop()); Tick(); };
        _timeline.ExportAb += () => { if (_host.Nsf is { Looping: true } lp) ExportWav(lp.LoopA, lp.LoopB); };
        _tips.SetToolTip(_ab, "A–B loop: first click sets A at the current position, the second sets B, the third clears.\nRight-click the bar to set A / B anywhere.");
        _tips.SetToolTip(_exportClip, "Save the A–B part of the track as a WAV file.");
        _tips.SetToolTip(_prev, "Play the previous song of the file.");
        _tips.SetToolTip(_play, "Pause or resume the song.");
        _tips.SetToolTip(_next, "Play the next song of the file.");
        _tips.SetToolTip(_repeat, "After a song: stop at the end of the file, play the file again, or play the same song again.");
        _tips.SetToolTip(_export, "Write the song that is playing to a WAV file.");
        _tips.SetToolTip(_viewer, "Open the audio viewer: each sound channel's wave and level.");
        _tips.SetToolTip(_addToList, "Add the song that is playing to a playlist file (.m3u): an existing one or a new one.");
        _tips.SetToolTip(_timeline, "Click or drag to seek. Right-click: set loop points. Arrow keys: ±5 s.\nRed marks: the output clips there.");

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // the view's width, not the widest row's (the transport row would push it past the window)
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, LogicalToDeviceUnits(44)));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(head, 0, 0);
        root.Controls.Add(split, 0, 1);
        root.Controls.Add(scrubRow, 0, 2);
        root.Controls.Add(transport, 0, 3);
        Controls.Add(root);

        _timer.Tick += (_, _) => Tick();
        VisibleChanged += (_, _) =>
        {
            if (Visible) _timer.Start();
            else { _timer.Stop(); if (_host.Nes.Apu.Tap == _tap) _host.Nes.Apu.Tap = null; }
        };
        Disposed += (_, _) => { _timer.Dispose(); _tip.Dispose(); _boldTrack?.Dispose(); _exportCts?.Cancel(); };
    }

    void FitColumns()
    {
        int w = _tracks.ClientSize.Width - _tracks.Columns[0].Width - _tracks.Columns[2].Width - 4;
        if (w > 60) _tracks.Columns[1].Width = w;
    }

    /// <summary>Shows a (new) NSF: header, track list and channel rows.</summary>
    public void Bind(NsfPlayer p)
    {
        _player = p;
        _shownIndex = -1;
        var f = p.File;
        _title.Text = f.Title.Length > 0 ? f.Title : Path.GetFileNameWithoutExtension(_host.RomPath ?? "NSF");
        _artist.Text = f.Artist.Length > 0 ? f.Artist : "Unknown artist";
        _copyright.Text = f.Copyright + (f.Ripper.Length > 0 ? $"   (ripped by {f.Ripper})" : "");
        var chips = Enum.GetValues<NsfChips>().Where(c => c != NsfChips.None && c != NsfChips.Vt02 && (f.Chips & c) != 0).Select(ChipName).ToList();
        _info.Text = $"{(f.IsNsfe ? "NSFe" : f.Version >= 2 ? "NSF2" : "NSF")} · {f.SongCount} song{(f.SongCount == 1 ? "" : "s")} · "
            + $"{(_host.Nes.Region == NesCore.Region.Pal ? "PAL" : "NTSC")}{(f.Dual ? " (dual)" : "")} · play {1_000_000.0 / f.SpeedFor(_host.Nes.Region):0.##} Hz"
            + (chips.Count > 0 ? " · " + string.Join(" + ", chips) : " · 2A03 only");
        _tip.SetToolTip(_info, f.Text.Length > 0 ? f.Text : ""); // one ToolTip for the view: a new one per file leaked a native window each time
        _tip.SetToolTip(_title, f.Text.Length > 0 ? f.Text : "");

        _tracks.BeginUpdate();
        _tracks.Items.Clear();
        for (int i = 0; i < p.Order.Length; i++)
        {
            int song = p.Order[i];
            string label = f.TrackLabel(song);
            string? author = song < f.TrackAuthors.Length ? f.TrackAuthors[song] : null;
            if (!string.IsNullOrWhiteSpace(author)) label += " — " + author;
            if (f.SoundEffects?.Contains(song) == true) label += " (SFX)";
            string len = p.HasKnownLength(song) ? NsfPlayer.FormatTime(p.LengthMs(song)) : "";
            _tracks.Items.Add(new ListViewItem(new[] { (i + 1).ToString(CultureInfo.InvariantCulture), label, len }) { ToolTipText = $"Song {song + 1}" });
        }
        _tracks.EndUpdate();
        _tracks.ShowItemToolTips = true;
        FitColumns();

        _channels.SuspendLayout();
        foreach (Control c in _channels.Controls) c.Dispose();
        _channels.Controls.Clear();
        _rows.Clear();
        for (int i = 0; i < ApuNames.Length; i++) AddRow(ApuNames[i], i, NsfChips.None, MeterColors[i], true);
        bool first = true;
        foreach (var c in Enum.GetValues<NsfChips>())
        {
            if (c == NsfChips.None || c == NsfChips.Vt02 || (f.Chips & c) == 0) continue;
            AddRow(ChipName(c), -1, c, MeterColors[5], first); // one meter for the expansion sum (on the first chip row)
            first = false;
        }
        _channels.ResumeLayout();
        _repeat.SelectedIndex = (int)p.Repeat;
        Tick();
    }

    void AddRow(string name, int apuBit, NsfChips chip, Color color, bool meter)
    {
        var row = new ChannelRow { ApuBit = apuBit, Chip = chip };
        var panel = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Width = LogicalToDeviceUnits(250), Height = LogicalToDeviceUnits(24), Margin = new Padding(0) };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, LogicalToDeviceUnits(110)));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.On = new CheckBox { Text = name, Checked = true, AutoSize = true, Anchor = AnchorStyles.Left };
        row.On.CheckedChanged += (_, _) => { if (!_syncing) ApplyMutes(); };
        _tips.SetToolTip(row.On, "Untick to mute this sound channel.");
        panel.Controls.Add(row.On, 0, 0);
        if (meter)
        {
            row.Meter = new Meter { Color = color, Dock = DockStyle.Fill, Margin = new Padding(2, 6, 2, 6) };
            panel.Controls.Add(row.Meter, 1, 0);
        }
        _channels.Controls.Add(panel);
        _rows.Add(row);
    }

    static string ChipName(NsfChips c) => c switch
    {
        NsfChips.Vrc6 => "VRC6", NsfChips.Vrc7 => "VRC7", NsfChips.Fds => "FDS", NsfChips.Mmc5 => "MMC5",
        NsfChips.N163 => "Namco 163", NsfChips.Sunsoft5B => "Sunsoft 5B", _ => c.ToString(),
    };

    void ApplyMutes()
    {
        int apu = 0, chips = 0;
        foreach (var r in _rows)
            if (!r.On.Checked) { if (r.ApuBit >= 0) apu |= 1 << r.ApuBit; else chips |= (int)r.Chip; }
        lock (_host.EmuLock)
        {
            _host.Nes.Apu.MuteMask = (_host.Nes.Apu.MuteMask & 0x20) | apu;
            if (_host.Nsf != null) _host.Nsf.Mapper.ChipMuteMask = chips;
        }
    }

    void Tick()
    {
        var p = _host.Nsf;
        if (p == null) return;
        if (p != _player) { Bind(p); return; }
        var apu = _host.Nes.Apu;
        if (apu.Tap == null) apu.Tap = _tap; // the audio viewer installs its own tap while open; use whichever is there

        // mute switches follow the APU (the audio viewer can change them too)
        _syncing = true;
        int mm = apu.MuteMask, cm = p.Mapper.ChipMuteMask;
        foreach (var r in _rows)
        {
            bool on = r.ApuBit >= 0 ? (mm & (1 << r.ApuBit)) == 0 : (cm & (int)r.Chip) == 0;
            if (r.On.Checked != on) r.On.Checked = on;
        }
        if (_repeat.SelectedIndex != (int)p.Repeat) _repeat.SelectedIndex = (int)p.Repeat;
        _syncing = false;

        int idx = p.Index;
        if (idx != _shownIndex && idx < _tracks.Items.Count)
        {
            if (_shownIndex >= 0 && _shownIndex < _tracks.Items.Count) _tracks.Items[_shownIndex].Font = _tracks.Font;
            _shownIndex = idx;
            var it = _tracks.Items[idx];
            it.Font = _boldTrack ??= new Font(_tracks.Font, FontStyle.Bold); // one font, not a new GDI font per track change
            it.Selected = true; it.Focused = true;
            it.EnsureVisible();
        }
        double el = p.ElapsedMs, total = p.TotalMs(p.Song);
        var scan = p.Scan;
        if (scan is { Done: true, EndMs: > 0 }) total = Math.Max(total, scan.EndMs);
        bool loopOne = p.Repeat == NsfRepeat.One;
        _time.Text = NsfPlayer.FormatTime(_timeline.Dragging ? _timeline.DragMs : el) + (loopOne ? " / ∞" : " / " + NsfPlayer.FormatTime(total));
        int buckets = scan?.CopyOutline(_outPeaks, _outClips) ?? 0;
        if (scan == null) { _outPeaks.Clear(); _outClips.Clear(); }
        _timeline.Update(total, el, p.LoopA, p.LoopB, _outPeaks, _outClips, buckets);
        _ab.Text = p.Looping ? "Clear A–B" : p.LoopA != null ? "Set B" : "A–B";
        _exportClip.Enabled = p.Looping && _exportCts == null;

        // clip light: lit for 1.5 s after the output clipped
        long nowMs = Environment.TickCount64;
        if (p.ClipCount < _lastClipCount) _lastClipCount = 0; // new track
        if (p.ClipCount > _lastClipCount) { _lastClipCount = p.ClipCount; _clipLitUntil = nowMs + 1500; }
        bool lit = nowMs < _clipLitUntil;
        var back = lit ? Color.FromArgb(0xE0, 0x30, 0x30) : Color.FromArgb(0x30, 0x34, 0x3C);
        if (_clipLight.BackColor != back) { _clipLight.BackColor = back; _clipLight.ForeColor = lit ? Color.White : Color.FromArgb(0x90, 0x90, 0x90); }
        string clipTip = p.ClipCount == 0 ? "Clip light: lights when the output goes past full scale (no clipping in this track so far)"
            : $"Clip light: {p.ClipCount:N0} clipped sample{(p.ClipCount == 1 ? "" : "s")} in this track, last at {NsfPlayer.FormatTime(p.LastClipMs)}"
              + (scan is { TotalClips: > 0 } ? $"\nWhole track: {scan.TotalClips:N0} (red marks on the bar)" : "");
        if (_tips.GetToolTip(_clipLight) != clipTip) _tips.SetToolTip(_clipLight, clipTip);
        string playText = _host.Paused || p.Stopped ? "▶ Play" : "⏸ Pause";
        if (_play.Text != playText) _play.Text = playText;

        // meters + scope from the APU tap
        if (apu.Tap is { } tap)
        {
            foreach (var r in _rows)
            {
                if (r.Meter == null) continue;
                int ch = r.ApuBit >= 0 ? r.ApuBit : 5;
                tap.Copy(ch, _raw);
                float lo = float.MaxValue, hi = float.MinValue;
                for (int i = AudioTap.Size - 1024; i < AudioTap.Size; i++) { float v = _raw[i]; if (v < lo) lo = v; if (v > hi) hi = v; }
                float level = Math.Clamp((hi - lo) / AudioTap.FullScale[ch], 0f, 1f);
                bool muted = !r.On.Checked;
                r.Meter.Set(_host.Paused ? 0 : level, muted);
            }
            tap.Copy(AudioTap.Master, _raw);
            AudioTap.Trigger(_raw, _scope.Data, Scope.Window);
            _scope.Invalidate();
        }
    }

    void CycleAb()
    {
        _host.NsfDoQuiet(p =>
        {
            if (p.Looping) p.ClearLoop();
            else if (p.LoopA == null) p.SetLoopA(p.ElapsedMs);
            else p.SetLoopB(p.ElapsedMs);
        });
        if (_host.Nsf is { LoopA: not null, LoopB: null } q && q.ElapsedMs <= q.LoopA) _status("Loop point B must be after A");
        Tick();
    }

    /// <summary>Adds the playing track to a playlist (.m3u, new or existing) in the music player's extended format: the NSF's
    /// file, the song (1-based in the line, as NSF lines are), its title, length and fade.</summary>
    void AddToPlaylist()
    {
        var p = _host.Nsf;
        string? rom = _host.RomPath;
        if (p == null || rom == null) return;
        int song = p.Song;
        using var dlg = new SaveFileDialog
        {
            Filter = "Playlist (*.m3u)|*.m3u", Title = "Add the track to a playlist (choose an existing list or name a new one)",
            OverwritePrompt = false, InitialDirectory = Path.GetDirectoryName(rom) ?? "", FileName = "Playlist.m3u",
        };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        try
        {
            _host.AddToPlaylist(dlg.FileName, rom, song, p.File.TrackLabel(song), p.HasKnownLength(song) ? p.LengthMs(song) : -1, p.File.TrackFade(song));
            _status($"Added \"{p.File.TrackLabel(song)}\" to {Path.GetFileName(dlg.FileName)}");
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(FindForm(), ex.Message, "Add to playlist", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>Exports the current track as WAV; with <paramref name="fromMs"/> / <paramref name="toMs"/> only that clip (the A-B part).</summary>
    void ExportWav(double? fromMs = null, double? toMs = null)
    {
        if (_exportCts != null) { _exportCts.Cancel(); return; }
        var p = _host.Nsf;
        if (p == null) return;
        int song = p.Song, pos = p.Index;
        bool clip = fromMs is double && toMs is double;
        string label = p.File.TrackLabel(song);
        string baseName = $"{(p.File.Title.Length > 0 ? p.File.Title : Path.GetFileNameWithoutExtension(_host.RomPath ?? "nsf"))} - {pos + 1:00} {label}";
        if (clip) baseName += $" ({NsfPlayer.FormatTime(fromMs!.Value).Replace(':', '.')}-{NsfPlayer.FormatTime(toMs!.Value).Replace(':', '.')})";
        foreach (char c in Path.GetInvalidFileNameChars()) baseName = baseName.Replace(c, '_');
        using var dlg = new SaveFileDialog { Filter = "WAV audio (*.wav)|*.wav", FileName = baseName + ".wav", Title = clip ? "Export A–B clip as WAV" : "Export track as WAV" };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        string path = dlg.FileName;
        byte[] data = p.File.Raw;
        int apuMute, chipMute;
        lock (_host.EmuLock) { apuMute = _host.Nes.Apu.MuteMask & 0x1F; chipMute = p.Mapper.ChipMuteMask; }
        int rate = 44100;
        var cts = _exportCts = new CancellationTokenSource();
        _export.Text = "Cancel export";
        _status($"Exporting \"{label}\"…");
        Task.Run(() =>
        {
            int lastPct = -1;
            var samples = NsfPlayer.Render(data, song, rate, muteMask: apuMute, chipMute: chipMute, progress: f =>
            {
                int pct = (int)(f * 100);
                if (pct != lastPct) { lastPct = pct; BeginInvokeSafe(() => _status($"Exporting \"{label}\"… {pct}%")); }
                return !cts.IsCancellationRequested;
            }, fromMs: fromMs ?? -1, toMs: toMs ?? -1);
            if (cts.IsCancellationRequested) return "Export cancelled";
            using (var fs = File.Create(path)) NsfPlayer.WriteWav(fs, samples, rate);
            return $"Exported {NsfPlayer.FormatTime(samples.Length * 1000.0 / rate)} to {Path.GetFileName(path)}";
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

    /// <summary>Selftest hook: one UI refresh.</summary>
    public void RefreshNow() => Tick();
    public string TitleText => _title.Text;
    /// <summary>Selftest: the scrub bar (scan progress, outline) and a scripted seek.</summary>
    internal Timeline Bar => _timeline;
    public int TrackCount => _tracks.Items.Count;

    // ------------------------------------------------------------------ small custom controls
    sealed class Meter : Control
    {
        public Color Color;
        float _shown; bool _muted;
        public Meter() { DoubleBuffered = true; }
        public void Set(float level, bool muted)
        {

            float s = Math.Max(level, _shown * 0.85f); // fast attack, smooth decay
            if (Math.Abs(s - _shown) > 0.005f || muted != _muted) { _shown = s; _muted = muted; Invalidate(); }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.FromArgb(0x20, 0x24, 0x2C));
            int w = (int)(Width * Math.Clamp(_shown, 0f, 1f));
            using var b = new SolidBrush(_muted ? Color.FromArgb(0x50, 0x50, 0x50) : Color);
            if (w > 0) g.FillRectangle(b, 0, 0, w, Height);
        }
    }

    /// <summary>
    /// Scrub bar: the track's level outline (from the background scan; the unscanned rest is drawn flat), red marks where the
    /// output clips, the A-B loop region, the played part and the play head. Click or drag to seek (<see cref="Scrub"/>
    /// fires while dragging, then once more with final = true on release); right-click for loop points; arrow keys ±5 s.
    /// </summary>
    internal sealed class Timeline : Control
    {
        double _total = 1, _pos;
        double? _a, _b;
        float[] _peaks = Array.Empty<float>();
        int[] _clips = Array.Empty<int>();
        int _count;
        public bool Dragging { get; private set; }
        public double DragMs { get; private set; }
        public event Action<double, bool>? Scrub;
        public event Action<double>? SetA, SetB;
        public event Action? ClearAb, ExportAb;
        double _menuMs;

        public Timeline()
        {
            DoubleBuffered = true;
            TabStop = true;
            Cursor = Cursors.Hand;
            var menu = new ContextMenuStrip();
            var setA = menu.Items.Add("Set loop start (A) here", null, (_, _) => SetA?.Invoke(_menuMs));
            var setB = menu.Items.Add("Set loop end (B) here", null, (_, _) => SetB?.Invoke(_menuMs));
            var clear = menu.Items.Add("Clear A–B", null, (_, _) => ClearAb?.Invoke());
            menu.Items.Add(new ToolStripSeparator());
            var export = menu.Items.Add("Export A–B clip as WAV…", null, (_, _) => ExportAb?.Invoke());
            menu.Opening += (_, _) =>
            {
                bool loop = _a is double a && _b is double b && b > a;
                clear.Enabled = _a != null || _b != null;
                export.Enabled = loop;
                setA.Text = $"Set loop start (A) at {NsfPlayer.FormatTime(_menuMs)}";
                setB.Text = $"Set loop end (B) at {NsfPlayer.FormatTime(_menuMs)}";
            };
            ContextMenuStrip = menu;
        }

        public void Update(double total, double pos, double? a, double? b, List<float> peaks, List<int> clips, int count)
        {
            _total = Math.Max(1, total); _pos = pos; _a = a; _b = b;
            if (count != _count || _peaks.Length < count)
            {
                _count = count;
                _peaks = peaks.ToArray(); _clips = clips.ToArray();
            }
            Invalidate();
        }

        Rectangle Bar => new(4, 4, Math.Max(1, Width - 8), Math.Max(1, Height - 8));
        double MsAt(int x) { var r = Bar; return Math.Clamp((x - r.Left) / (double)r.Width, 0, 1) * _total; }
        int XAt(double ms) { var r = Bar; return r.Left + (int)Math.Round(Math.Clamp(ms / _total, 0, 1) * r.Width); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (e.Button == MouseButtons.Right) { _menuMs = MsAt(e.X); return; }
            if (e.Button != MouseButtons.Left) return;
            Dragging = true; Capture = true;
            DragMs = MsAt(e.X);
            Scrub?.Invoke(DragMs, false);
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!Dragging) return;
            DragMs = MsAt(e.X);
            Scrub?.Invoke(DragMs, false);
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!Dragging || e.Button != MouseButtons.Left) return;
            Dragging = false; Capture = false;
            DragMs = MsAt(e.X);
            Scrub?.Invoke(DragMs, true);
        }
        protected override bool IsInputKey(Keys k) => k is Keys.Left or Keys.Right or Keys.Home or Keys.End || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            double? to = e.KeyCode switch
            {
                Keys.Left => _pos - 5000, Keys.Right => _pos + 5000, Keys.Home => 0, Keys.End => _total - 1000, _ => null,
            };
            if (to is double t) { Scrub?.Invoke(Math.Clamp(t, 0, _total), true); e.Handled = true; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Night);
            var r = Bar;
            using (var bg = new SolidBrush(Color.FromArgb(0x1C, 0x20, 0x28))) g.FillRectangle(bg, r);
            int mid = r.Top + r.Height / 2, half = r.Height / 2 - 1;
            // A-B region
            if (_a is double a)
            {
                int xa = XAt(a), xb = _b is double b && b > a ? XAt(b) : xa;
                using (var ab = new SolidBrush(Color.FromArgb(0x30, 0x40, 0x80))) if (xb > xa) g.FillRectangle(ab, xa, r.Top, xb - xa, r.Height);
                using var mk = new Pen(Color.FromArgb(0x70, 0x90, 0xFF), 2);
                g.DrawLine(mk, xa, r.Top, xa, r.Bottom);
                if (xb > xa) g.DrawLine(mk, xb, r.Top, xb, r.Bottom);
                using var f = new Font("Segoe UI", 7f, FontStyle.Bold);
                g.DrawString("A", f, Brushes.White, xa + 2, r.Top);
                if (xb > xa) g.DrawString("B", f, Brushes.White, xb - 10, r.Top);
            }
            // outline: max peak per pixel column; played part brighter
            double bucketsPerPx = _total / NsfTrackScan.BucketMs / r.Width;
            int xPos = XAt(Dragging ? DragMs : _pos);
            using var played = new Pen(Color.FromArgb(0x60, 0xC0, 0xF0));
            using var ahead = new Pen(Color.FromArgb(0x50, 0x70, 0x88));
            using var clipPen = new Pen(Color.FromArgb(0xFF, 0x40, 0x40));
            using var flat = new Pen(Color.FromArgb(0x38, 0x40, 0x4C));
            for (int x = r.Left; x < r.Right; x++)
            {
                int b0 = (int)((x - r.Left) * bucketsPerPx), b1 = Math.Max(b0 + 1, (int)((x - r.Left + 1) * bucketsPerPx));
                if (b0 >= _count) { g.DrawLine(flat, x, mid, x + 1, mid); continue; }
                float pk = 0; bool clip = false;
                for (int i = b0; i < b1 && i < _count; i++) { pk = Math.Max(pk, _peaks[i]); clip |= _clips[i] > 0; }
                int h = Math.Max(1, (int)(Math.Min(1f, pk) * half));
                g.DrawLine(x < xPos ? played : ahead, x, mid - h, x, mid + h);
                if (clip) g.DrawLine(clipPen, x, r.Top, x, r.Top + 4);
            }
            // play head (and the drag target)
            using (var head = new Pen(Color.White, 2)) g.DrawLine(head, xPos, r.Top - 2, xPos, r.Bottom + 2);
            if (Dragging)
            {
                string t = NsfPlayer.FormatTime(DragMs);
                using var f = new Font("Segoe UI", 8f, FontStyle.Bold);
                var sz = g.MeasureString(t, f);
                float tx = Math.Clamp(xPos + 4, r.Left, r.Right - sz.Width);
                using var tb = new SolidBrush(Color.FromArgb(0xC0, 0, 0, 0));
                g.FillRectangle(tb, tx, r.Top, sz.Width, sz.Height);
                g.DrawString(t, f, Brushes.White, tx, r.Top);
            }
            if (Focused) ControlPaint.DrawFocusRectangle(g, new Rectangle(1, 1, Width - 2, Height - 2));
        }
    }

    sealed class Scope : Control
    {
        public const int Window = 600;
        public readonly float[] Data = new float[Window];
        readonly PointF[] _pts = new PointF[Window];
        public Scope() { DoubleBuffered = true; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.FromArgb(0x10, 0x14, 0x1C));
            int w = Width, h = Height, mid = h / 2;
            if (w < 4 || h < 4) return;
            using (var grid = new Pen(Color.FromArgb(0x30, 0x38, 0x48))) g.DrawLine(grid, 0, mid, w, mid);
            float scale = AudioTap.FullScale[AudioTap.Master] / 2f;
            for (int i = 0; i < Window; i++)
                _pts[i] = new PointF(i * (w - 1f) / (Window - 1), mid - Math.Clamp(Data[i] / scale, -1f, 1f) * (mid - 2));
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.FromArgb(0xF0, 0xF0, 0x60), 1.3f);
            g.DrawLines(pen, _pts);
        }
    }
}
