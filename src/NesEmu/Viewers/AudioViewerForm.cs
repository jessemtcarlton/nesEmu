using NesCore;
using NesCore.Inspect;
using NesCore.Systems;

namespace NesEmu.Viewers;

/// <summary>
/// Audio viewer for any core that implements <see cref="ISoundInspector"/>: per-channel scopes (trigger-aligned waveform history),
/// channel state, mute and solo, and the master mix. The history is on while the viewer is open and off (and the mutes cleared)
/// when it closes.
/// </summary>
public sealed class AudioViewerForm : ViewerForm
{
    const int Window = 512; // samples shown per strip
    static readonly Color[] Colors =
    {
        Color.FromArgb(0xE0, 0x50, 0x50), Color.FromArgb(0xE0, 0x90, 0x40), Color.FromArgb(0x50, 0xC0, 0x60),
        Color.FromArgb(0xA0, 0xA0, 0xA0), Color.FromArgb(0xA0, 0x60, 0xE0), Color.FromArgb(0x40, 0xB0, 0xE0), Color.FromArgb(0xF0, 0xF0, 0x60),
    };

    sealed class Scope : Control
    {
        public float[] Data = new float[Window];
        public bool Dim;
        public int Index;
        readonly PointF[] _pts = new PointF[Window];
        public Scope() { DoubleBuffered = true; BackColor = Color.Black; }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.FromArgb(0x10, 0x14, 0x1C));
            int w = Width, h = Height, mid = h / 2;
            using (var grid = new Pen(Color.FromArgb(0x30, 0x38, 0x48))) g.DrawLine(grid, 0, mid, w, mid);
            var pts = _pts;
            for (int i = 0; i < Window; i++)
                pts[i] = new PointF(i * (w - 1f) / (Window - 1), mid - Math.Clamp(Data[i], -1f, 1f) * (mid - 2));
            using var pen = new Pen(Dim ? Color.FromArgb(0x60, 0x60, 0x60) : Colors[Index % Colors.Length], 1.2f);
            g.DrawLines(pen, pts);
        }
    }

    readonly ISoundInspector _snd;
    readonly int _channels, _rows;
    readonly CheckBox[] _mute, _solo;
    readonly Scope[] _scopes;
    readonly float[] _raw = new float[AudioTap.Size];
    readonly TextBox _text = new()
    {
        Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, Font = new Font("Consolas", 9f),
        BorderStyle = BorderStyle.None, BackColor = Color.White, WordWrap = false, ScrollBars = ScrollBars.Both,
    };
    bool _updating;
    int _asked; // the mute mask the boxes last asked the core for
    readonly System.Diagnostics.Stopwatch _textClock = System.Diagnostics.Stopwatch.StartNew();

    readonly ToolTip _tips = Tips.Track(new ToolTip());

    public AudioViewerForm(EmulatorHost host) : base(host, "Audio Viewer")
    {
        Disposed += (_, _) => _tips.Dispose(); // the window's one ToolTip
        _snd = (ISoundInspector)host.Core;
        lock (host.EmuLock) _channels = _snd.SoundChannelCount;
        _rows = _channels + 1; // the master mix is the last row
        _mute = new CheckBox[_channels];
        _solo = new CheckBox[_channels];
        _scopes = new Scope[_rows];
        ClientSize = new Size(760, 640);
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = _rows, Padding = new Padding(4) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < _rows; i++)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / _rows));
            string name;
            lock (host.EmuLock) name = i < _channels ? _snd.SoundChannelName(i) : "Master";
            table.Controls.Add(new Label { Text = name, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 9f, FontStyle.Bold) }, 0, i);
            var sc = new Scope { Index = i, Dock = DockStyle.Fill, Margin = new Padding(2) };
            _scopes[i] = sc;
            table.Controls.Add(sc, 2, i);
            if (i < _channels)
            {
                var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
                int idx = i;
                _mute[i] = new CheckBox { Text = "Mute", AutoSize = true, Margin = new Padding(0) };
                _solo[i] = new CheckBox { Text = "Solo", AutoSize = true, Margin = new Padding(0) };
                _tips.SetToolTip(_mute[i], "Mute and Solo change the sound you hear until this window closes.");
                _tips.SetToolTip(_solo[i], "Mute and Solo change the sound you hear until this window closes.");
                _mute[i].CheckedChanged += (_, _) => Changed(idx, true);
                _solo[i].CheckedChanged += (_, _) => Changed(idx, false);
                flow.Controls.Add(_mute[i]); flow.Controls.Add(_solo[i]);
                table.Controls.Add(flow, 1, i);
            }
        }
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 400 };
        split.Panel1.Controls.Add(table);
        split.Panel2.Controls.Add(_text);
        Controls.Add(split);

        lock (Host.EmuLock) _snd.SetSoundHistory(true);
        // the viewer's own core, whichever core runs by now: unmuting is always allowed and no other core is touched
        FormClosed += (_, _) =>
        {
            lock (Host.EmuLock)
            {
                for (int c = 0; c < _channels; c++) _snd.SetSoundChannelMuted(c, false);
                _snd.SetSoundHistory(false);
            }
        };
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
    }

    // selftest: the boxes as a user sets them
    internal void SetSoloForTest(int channel, bool on) => _solo[channel].Checked = on;
    internal void SetMuteForTest(int channel, bool on) => _mute[channel].Checked = on;
    internal bool AnyMuteTicked { get { for (int i = 0; i < _channels; i++) if (_mute[i].Checked) return true; return false; } }
    internal bool AnySoloTicked { get { for (int i = 0; i < _channels; i++) if (_solo[i].Checked) return true; return false; } }

    void Changed(int idx, bool mute)
    {
        if (_updating) return;
        _updating = true;
        if (!mute && _solo[idx].Checked) _mute[idx].Checked = false;
        // solo: every channel not soloed is muted (when any solo is active)
        int solo = 0, m = 0;
        for (int i = 0; i < _channels; i++) { if (_solo[i].Checked) solo |= 1 << i; if (_mute[i].Checked) m |= 1 << i; }
        _updating = false;
        int mask = solo != 0 ? (~solo & ((1 << _channels) - 1)) : m;
        // the mask asked for is kept: the boxes are the request, and RefreshView unticks them when the core does not match
        _asked = mask;
        // one host call per click: a refused mute is reported once
        Host.SetDebugSoundMutes((IConsoleCore)_snd, mask);
    }

    protected override void RefreshView()
    {
        // the core is read under EmuLock (the refresh as a whole runs there, see ViewerForm.SafeRefresh)
        bool textDue = !(_textClock.ElapsedMilliseconds < 250 && _text.TextLength > 0); // the register text: 4 updates/s
        string? s = null;
        int coreMask = 0;
        for (int r = 0; r < _rows; r++)
        {
            // the master mix is channel SoundChannelCount for the history
            int got = _snd.SoundChannelHistory(r, _raw);
            if (got == AudioTap.Size) AudioTap.Trigger(_raw, _scopes[r].Data, Window);
            else Array.Clear(_scopes[r].Data);
        }
        for (int i = 0; i < _channels; i++)
        {
            bool muted = _snd.SoundChannelMuted(i);
            _scopes[i].Dim = muted;
            if (muted) coreMask |= 1 << i;
        }
        if (textDue) s = _snd.SoundDescription();
        // the boxes are the request: when the core does not hold what was asked (a refused mute, or hardcore or netplay cleared
        // it), every box is unticked and the core's mask becomes the request. A box is never ticked from the core.
        if (coreMask != _asked)
        {
            _asked = coreMask;
            _updating = true;
            for (int i = 0; i < _channels; i++) { _mute[i].Checked = false; _solo[i].Checked = false; }
            _updating = false;
        }
        for (int i = 0; i < _channels; i++) _scopes[i].Invalidate();
        _scopes[_channels].Invalidate();
        if (!textDue) return;
        _textClock.Restart();
        if (s != null && _text.Text != s)
        {
            int sel = _text.SelectionStart;
            _text.Text = s;
            _text.SelectionStart = Math.Min(sel, s.Length); _text.ScrollToCaret();
        }
    }
}
