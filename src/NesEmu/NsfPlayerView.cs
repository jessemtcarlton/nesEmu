using NesCore;
using NesCore.Nsf;

namespace NesEmu;

/// <summary>
/// Main-window view shown instead of the game picture while an NSF / NSFe is loaded: title / artist / copyright, the track
/// list (NSFe playlist order, labels, lengths), transport controls (previous / play-pause / next, repeat mode), position,
/// per-channel mute switches with level meters (2A03 channels + each expansion chip of the file), a master oscilloscope,
/// WAV export of the current track and a shortcut to the full audio viewer.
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
    readonly Label _copyright = new() { AutoSize = true, Font = new Font("Segoe UI", 9f), ForeColor = SystemColors.GrayText };
    readonly Label _info = new() { AutoSize = true, Font = new Font("Segoe UI", 8.5f), ForeColor = SystemColors.GrayText };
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
    readonly Label _time = new() { AutoSize = true, Font = new Font("Consolas", 11f), Anchor = AnchorStyles.Left, Margin = new Padding(8, 6, 8, 0) };
    readonly ProgressBar _progress = new() { Dock = DockStyle.Fill, Maximum = 1000, Margin = new Padding(3, 8, 3, 8) };
    readonly FlowLayoutPanel _channels = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
    readonly Scope _scope = new() { Dock = DockStyle.Fill };
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };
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
        Font = new Font("Segoe UI", 9f);
        BackColor = SystemColors.Window;

        var head = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new Padding(10, 8, 10, 4) };
        head.Controls.AddRange(new Control[] { _title, _artist, _copyright, _info });

        _tracks.Columns.Add("#", 36, HorizontalAlignment.Right);
        _tracks.Columns.Add("Title", 300);
        _tracks.Columns.Add("Length", 64, HorizontalAlignment.Right);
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

        var transport = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 8, RowCount = 1, AutoSize = true, Padding = new Padding(6, 4, 6, 6) };
        for (int i = 0; i < 8; i++) transport.ColumnStyles.Add(i == 4 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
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
        transport.Controls.Add(_prev, 0, 0); transport.Controls.Add(_play, 1, 0); transport.Controls.Add(_next, 2, 0);
        transport.Controls.Add(_time, 3, 0); transport.Controls.Add(_progress, 4, 0); transport.Controls.Add(_repeat, 5, 0);
        transport.Controls.Add(_export, 6, 0); transport.Controls.Add(_viewer, 7, 0);
        _repeat.Margin = new Padding(3, 5, 3, 3);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); // the view's width, not the widest row's (the transport row would push it past the window)
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(head, 0, 0);
        root.Controls.Add(split, 0, 1);
        root.Controls.Add(transport, 0, 2);
        Controls.Add(root);

        _timer.Tick += (_, _) => Tick();
        VisibleChanged += (_, _) =>
        {
            if (Visible) _timer.Start();
            else { _timer.Stop(); if (_host.Nes.Apu.Tap == _tap) _host.Nes.Apu.Tap = null; }
        };
        Disposed += (_, _) => { _timer.Dispose(); _exportCts?.Cancel(); };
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
        var tip = new ToolTip();
        tip.SetToolTip(_info, f.Text.Length > 0 ? f.Text : "");
        tip.SetToolTip(_title, f.Text.Length > 0 ? f.Text : "");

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
            _tracks.Items.Add(new ListViewItem(new[] { (i + 1).ToString(), label, len }) { ToolTipText = $"Song {song + 1}" });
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
            it.Font = new Font(_tracks.Font, FontStyle.Bold);
            it.Selected = true; it.Focused = true;
            it.EnsureVisible();
        }
        double el = p.ElapsedMs, total = p.TotalMs(p.Song);
        bool loopOne = p.Repeat == NsfRepeat.One;
        _time.Text = NsfPlayer.FormatTime(el) + (loopOne ? " / ∞" : " / " + NsfPlayer.FormatTime(total));
        _progress.Value = loopOne || total <= 0 ? 0 : (int)Math.Clamp(el / total * 1000, 0, 1000);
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

    void ExportWav()
    {
        if (_exportCts != null) { _exportCts.Cancel(); return; }
        var p = _host.Nsf;
        if (p == null) return;
        int song = p.Song, pos = p.Index;
        string label = p.File.TrackLabel(song);
        string baseName = $"{(p.File.Title.Length > 0 ? p.File.Title : Path.GetFileNameWithoutExtension(_host.RomPath ?? "nsf"))} - {pos + 1:00} {label}";
        foreach (char c in Path.GetInvalidFileNameChars()) baseName = baseName.Replace(c, '_');
        using var dlg = new SaveFileDialog { Filter = "WAV audio (*.wav)|*.wav", FileName = baseName + ".wav", Title = "Export track as WAV" };
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
        string path = dlg.FileName;
        byte[] data = p.File.Raw;
        int apuMute, chipMute;
        lock (_host.EmuLock) { apuMute = _host.Nes.Apu.MuteMask & 0x1F; chipMute = p.Mapper.ChipMuteMask; }
        int rate = 44100;
        var cts = _exportCts = new CancellationTokenSource();
        _export.Text = "Cancel export";
        _status($"Exporting \"{label}\"...");
        Task.Run(() =>
        {
            int lastPct = -1;
            var samples = NsfPlayer.Render(data, song, rate, muteMask: apuMute, chipMute: chipMute, progress: f =>
            {
                int pct = (int)(f * 100);
                if (pct != lastPct) { lastPct = pct; BeginInvokeSafe(() => _status($"Exporting \"{label}\"... {pct}%")); }
                return !cts.IsCancellationRequested;
            });
            if (cts.IsCancellationRequested) return "Export cancelled";
            using (var fs = File.Create(path)) NsfPlayer.WriteWav(fs, samples, rate);
            return $"Exported {NsfPlayer.FormatTime(samples.Length * 1000.0 / rate)} to {Path.GetFileName(path)}";
        }).ContinueWith(t => BeginInvokeSafe(() =>
        {
            _exportCts = null;
            _export.Text = "Export WAV…";
            _status(t.IsFaulted ? "Export failed: " + t.Exception!.GetBaseException().Message : t.Result);
        }));
    }

    void BeginInvokeSafe(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(a); } catch (InvalidOperationException) { }
    }

    /// <summary>Selftest hook: one UI refresh.</summary>
    public void RefreshNow() => Tick();
    public string TitleText => _title.Text;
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
