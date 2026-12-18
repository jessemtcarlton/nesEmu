using NesCore;

namespace NesEmu.Viewers;

/// <summary>Audio viewer: per-channel oscilloscopes (trigger-aligned), channel state, mute/solo, master waveform.</summary>
public sealed class AudioViewerForm : ViewerForm
{
    const int Rows = AudioTap.ChannelCount;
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
            float scale = AudioTap.FullScale[Index] / 2f;
            var pts = _pts;
            for (int i = 0; i < Window; i++)
                pts[i] = new PointF(i * (w - 1f) / (Window - 1), mid - Math.Clamp(Data[i] / scale, -1f, 1f) * (mid - 2));
            using var pen = new Pen(Dim ? Color.FromArgb(0x60, 0x60, 0x60) : Colors[Index], 1.2f);
            g.DrawLines(pen, pts);
        }
    }

    readonly AudioTap _tap = new();
    readonly CheckBox[] _mute = new CheckBox[Rows - 1], _solo = new CheckBox[Rows - 1];
    readonly Scope[] _scopes = new Scope[Rows];
    readonly float[] _raw = new float[AudioTap.Size];
    readonly TextBox _text = new()
    {
        Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, Font = new Font("Consolas", 9f),
        BorderStyle = BorderStyle.None, BackColor = Color.White, WordWrap = false, ScrollBars = ScrollBars.Both,
    };
    bool _updating;
    long _lastWritten = -1;
    readonly System.Diagnostics.Stopwatch _textClock = System.Diagnostics.Stopwatch.StartNew();

    public AudioViewerForm(EmulatorHost host) : base(host, "Audio Viewer")
    {
        ClientSize = new Size(760, 640);
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = Rows, Padding = new Padding(4) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 80));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < Rows; i++)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / Rows));
            table.Controls.Add(new Label { Text = AudioTap.Names[i], Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 9f, FontStyle.Bold) }, 0, i);
            var sc = new Scope { Index = i, Dock = DockStyle.Fill, Margin = new Padding(2) };
            _scopes[i] = sc;
            table.Controls.Add(sc, 2, i);
            if (i < Rows - 1)
            {
                var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
                int idx = i;
                _mute[i] = new CheckBox { Text = "Mute", AutoSize = true, Margin = new Padding(0) };
                _solo[i] = new CheckBox { Text = "Solo", AutoSize = true, Margin = new Padding(0) };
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

        Host.Nes.Apu.Tap = _tap;
        FormClosed += (_, _) => { lock (Host.EmuLock) { Host.Nes.Apu.Tap = null; Host.Nes.Apu.MuteMask = 0; } };
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
    }

    void Changed(int idx, bool mute)
    {
        if (_updating) return;
        _updating = true;
        if (!mute && _solo[idx].Checked) _mute[idx].Checked = false;
        // solo: every channel not soloed is muted (when any solo is active)
        int solo = 0, m = 0;
        for (int i = 0; i < _solo.Length; i++) { if (_solo[i].Checked) solo |= 1 << i; if (_mute[i].Checked) m |= 1 << i; }
        _updating = false;
        int mask = solo != 0 ? (~solo & 0x3F) : m;
        Host.Nes.Apu.MuteMask = mask;
        for (int i = 0; i < _scopes.Length - 1; i++) { _scopes[i].Dim = (mask & (1 << i)) != 0; _scopes[i].Invalidate(); }
    }

    protected override void RefreshView()
    {
        var apu = Nes.Apu;
        long written = _tap.Written;
        if (written != _lastWritten) // nothing new while paused: skip the copy and the repaint
        {
            _lastWritten = written;
            for (int c = 0; c < Rows; c++)
            {
                _tap.Copy(c, _raw);
                AudioTap.Trigger(_raw, _scopes[c].Data, Window);
                _scopes[c].Invalidate();
            }
        }
        // the register text is for reading, not watching: 4 updates/s keeps it legible and cheap
        if (_textClock.ElapsedMilliseconds < 250 && _text.TextLength > 0) return;
        _textClock.Restart();
        string s = Nes.IsLoaded ? apu.DescribeText().Replace("\n", "\r\n") : "No ROM loaded.";
        if (_text.Text != s)
        {
            int sel = _text.SelectionStart;
            _text.Text = s;
            _text.SelectionStart = Math.Min(sel, s.Length); _text.ScrollToCaret();
        }
    }
}
