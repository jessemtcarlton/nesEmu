using System.Globalization;
using MusicCore.Studio;
using MusicCore.Studio.Export;
using NesCore.ChipStudio;
using NesEmu.Viewers;

namespace NesEmu.ChipStudio;

/// <summary>
/// The chip debugger (Debug > Chip Debugger): a sound chip of the running game, its registers as written and the last writes with
/// their times; a capture of the writes between Start and Stop, saved as a chip log or a VGM; and the captured stretch played in a
/// loop on the chip alone (the game paused), with each channel's mute, solo and scope. Opening a chip log or a VGM plays it the
/// same way. All reads of the core are under the emulation lock (ViewerForm.SafeRefresh).
/// </summary>
sealed class ChipDebuggerForm : ViewerForm
{
    readonly List<LiveChip> _chips;
    readonly ComboBox _pick = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    readonly Button _capture = new() { Text = "Start capture", AutoSize = true };
    readonly Button _loop = new() { Text = "Play loop", AutoSize = true, Enabled = false };
    readonly Button _save = new() { Text = "Save log…", AutoSize = true, Enabled = false };
    readonly Button _vgm = new() { Text = "Export VGM…", AutoSize = true, Enabled = false };
    readonly Button _open = new() { Text = "Open log…", AutoSize = true };
    readonly Label _status = new() { AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(6, 0, 0, 0) };
    readonly ListView _regs = new() { View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, HeaderStyle = ColumnHeaderStyle.Nonclickable };
    readonly TextBox _log = new()
    {
        Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, Font = new Font("Consolas", 9f), WordWrap = false, ScrollBars = ScrollBars.Vertical,
    };
    readonly Panel _loopArea = new() { Dock = DockStyle.Fill };
    readonly ToolTip _tips = Tips.Track(new ToolTip());
    readonly RegisterWrite[] _recent = new RegisterWrite[64];
    LiveChipMonitor? _mon;
    RegisterLog? _captured;
    ChipLoopPlayer? _player;
    ChipLoopPanel? _panel;
    StudioAudio? _audio;
    readonly object _audioLock = new();
    bool _pausedByLoop;
    int _regCount = -1;
    long _shownWrites = -1;

    /// <summary>A chip debugger on the running core's chips.</summary>
    public ChipDebuggerForm(EmulatorHost host) : base(host, "Chip Debugger")
    {
        Disposed += (_, _) => _tips.Dispose();
        lock (host.EmuLock) _chips = LiveChips.Find(host.Core);
        ClientSize = new Size(900, 640);
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Padding = new Padding(4) };
        top.Controls.AddRange([new Label { Text = "Chip", AutoSize = true, Anchor = AnchorStyles.Left }, _pick, _capture, _loop, _save, _vgm, _open, _status]);
        foreach (var c in _chips) _pick.Items.Add(c.Name);
        _tips.SetToolTip(_capture, "Record every write to the chip from now until Stop.");
        _tips.SetToolTip(_loop, "Play the captured writes in a loop on the chip alone; the game pauses.");
        _tips.SetToolTip(_save, "Save the capture as a BeamRacer chip log (.chiplog).");
        _tips.SetToolTip(_vgm, "Save the capture as a VGM file (chips that VGM has a command for).");
        _tips.SetToolTip(_open, "Open a chip log or a VGM file and play it in a loop.");
        _regs.Columns.Add("Register", 90);
        _regs.Columns.Add("Name", 170);
        _regs.Columns.Add("Value", 60);
        Tips.Columns(_regs, _tips, "The register's address or number.", "What the register does.", "The last value written (-- until one is seen).");
        _tips.SetToolTip(_pick, "The sound chip to watch (the Mega Drive has two).");
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 300 };
        var upper = new SplitContainer { Dock = DockStyle.Fill, SplitterDistance = 340 };
        upper.Panel1.Controls.Add(_regs);
        upper.Panel2.Controls.Add(_log);
        split.Panel1.Controls.Add(upper);
        split.Panel2.Controls.Add(_loopArea);
        Controls.Add(split);
        Controls.Add(top);
        Load += (_, _) => { upper.SplitterDistance = Math.Max(200, upper.Width * 55 / 100); split.SplitterDistance = Math.Max(150, split.Height * 55 / 100); };
        _pick.SelectedIndexChanged += (_, _) => Choose(_pick.SelectedIndex);
        _capture.Click += (_, _) => ToggleCapture();
        _loop.Click += (_, _) => ToggleLoop();
        _save.Click += (_, _) => SaveLog();
        _vgm.Click += (_, _) => SaveVgm();
        _open.Click += (_, _) => OpenLog();
        FormClosed += (_, _) => { StopLoop(); lock (host.EmuLock) _mon?.Detach(); };
        if (_chips.Count > 0) _pick.SelectedIndex = 0;
        else { _status.Text = "This system's sound chip is not one the chip debugger knows."; _capture.Enabled = false; }
        Theme.Apply(this, keepFont: true);
    }

    /// <summary>The monitor on the chosen chip (the selftest reads it).</summary>
    internal LiveChipMonitor? Monitor => _mon;
    /// <summary>The last capture (or opened log).</summary>
    internal RegisterLog? Captured => _captured;
    /// <summary>The loop player while a loop is loaded.</summary>
    internal ChipLoopPlayer? Player => _player;

    void Choose(int i)
    {
        lock (Host.EmuLock)
        {
            _mon?.Detach();
            _mon = new LiveChipMonitor(_chips[i]);
            _mon.Attach();
        }
        _regCount = -1;
        _shownWrites = -1;
        _capture.Text = "Start capture";
    }

    /// <summary>Starts or stops the capture (the selftest presses it).</summary>
    internal void ToggleCapture()
    {
        if (_mon == null) return;
        lock (Host.EmuLock)
        {
            if (!_mon.Capturing) { _mon.StartCapture(); _capture.Text = "Stop capture"; return; }
            _captured = _mon.StopCapture();
        }
        _capture.Text = "Start capture";
        if (_captured != null) LoadLoop(_captured);
    }

    void LoadLoop(RegisterLog log)
    {
        StopLoop();
        _captured = log;
        lock (_audioLock) _player = new ChipLoopPlayer(log);
        _loopArea.Controls.Clear();
        _panel?.Dispose();
        _panel = new ChipLoopPanel(_player.Chip, _audioLock, _tips) { Dock = DockStyle.Fill };
        _loopArea.Controls.Add(_panel);
        Theme.Apply(this, keepFont: true);
        _loop.Enabled = _save.Enabled = true;
        _vgm.Enabled = VgmFile.HasCommand(log.Chip);
        _status.Text = string.Create(CultureInfo.InvariantCulture, $"{SoundChips.Name(log.Chip, log.Variant)}: {log.Writes.Count} writes, {log.Seconds:0.00} s");
    }

    /// <summary>Plays or stops the loop (the selftest renders it without the sound thread).</summary>
    void ToggleLoop()
    {
        if (_audio != null) { StopLoop(); return; }
        if (_player == null) return;
        if (!Host.Paused) { Host.Paused = true; _pausedByLoop = true; }
        _audio = new StudioAudio(buf => { lock (_audioLock) _player?.Render(buf); });
        _loop.Text = "Stop loop";
    }

    void StopLoop()
    {
        _audio?.Dispose();
        _audio = null;
        _loop.Text = "Play loop";
        if (_pausedByLoop) { Host.Paused = false; _pausedByLoop = false; }
    }

    void SaveLog()
    {
        if (_captured == null) return;
        using var d = new SaveFileDialog { Filter = "Chip logs (*.chiplog)|*.chiplog", FileName = SoundChips.Code(_captured.Chip) + ".chiplog" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try { File.WriteAllBytes(d.FileName, _captured.ToBytes()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MessageBox.Show(this, e.Message, "Save chip log", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    void SaveVgm()
    {
        if (_captured == null) return;
        using var d = new SaveFileDialog { Filter = "VGM files (*.vgm)|*.vgm", FileName = SoundChips.Code(_captured.Chip) + ".vgm" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var skipped = new List<string>();
        try { File.WriteAllBytes(d.FileName, VgmFile.Write([_captured], loopSample: 0, skipped: skipped)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MessageBox.Show(this, e.Message, "Export VGM", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        if (skipped.Count > 0) MessageBox.Show(this, "Left out of the VGM:\n" + string.Join("\n", skipped), "Export VGM", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    void OpenLog()
    {
        using var d = new OpenFileDialog { Filter = "Chip logs and VGM files (*.chiplog;*.vgm;*.vgz)|*.chiplog;*.vgm;*.vgz|All files (*.*)|*.*" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var bytes = File.ReadAllBytes(d.FileName);
            if (bytes.AsSpan().StartsWith("BRCHIPLOG"u8)) { LoadLoop(RegisterLog.Load(bytes)); return; }
            var logs = VgmFile.Read(bytes);
            if (logs.Count == 0) { MessageBox.Show(this, "The file has no chip the chip debugger plays.", "Open", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            LoadLoop(logs[0]);
            if (logs.Count > 1) _status.Text += $" (the first of {logs.Count} chips)";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(this, e.Message, "Open", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <inheritdoc/>
    protected override void RefreshView()
    {
        if (_mon != null)
        {
            var regs = _mon.Registers;
            if (_regCount != regs.Count)
            {
                _regCount = regs.Count;
                _regs.BeginUpdate();
                _regs.Items.Clear();
                for (int i = 0; i < regs.Count; i++)
                {
                    var info = regs.Info(i);
                    _regs.Items.Add(new ListViewItem([info.Label, info.Name, ""]));
                }
                _regs.EndUpdate();
            }
            for (int i = 0; i < regs.Count; i++)
            {
                string v = regs.Known(i) ? regs.Hex(i) : "--";
                var sub = _regs.Items[i].SubItems[2];
                if (sub.Text != v) sub.Text = v;
            }
            if (_mon.TotalWrites != _shownWrites)
            {
                _shownWrites = _mon.TotalWrites;
                int n = _mon.Recent(_recent);
                var sb = new System.Text.StringBuilder();
                double tick = _mon.Chip.TickHz;
                for (int i = n - 1; i >= 0; i--)
                {
                    var w = _recent[i];
                    int slot = regs.Slot(w.Register);
                    string name = slot >= 0 ? regs.Info(slot).Label : w.Register.ToString("X", CultureInfo.InvariantCulture);
                    sb.Append(CultureInfo.InvariantCulture, $"{w.Time / tick,12:0.000000} s  {name,-10} {w.Value:X2}\r\n");
                }
                _log.Text = sb.ToString();
            }
            if (_mon.Capturing) _status.Text = string.Create(CultureInfo.InvariantCulture, $"Capturing: {_mon.Captured} writes, {_mon.CaptureTicks / _mon.Chip.TickHz:0.0} s");
        }
        _panel?.RefreshScopes();
    }
}
