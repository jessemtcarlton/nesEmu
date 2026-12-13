using System.Globalization;
using System.Text;
using NesCore;

namespace NesEmu.Viewers;

/// <summary>
/// CPU debugger window: disassembly with breakpoint margin, registers (editable while stopped), stack, PPU position,
/// breakpoint / watchpoint list and run control. All debugger mutations happen under Host.EmuLock.
/// Keys: F6 continue, F10 step over, F11 step into, Shift+F11 step out, F9 toggle breakpoint, F4 run to cursor.
/// </summary>
public sealed class DebuggerForm : ViewerForm
{
    static Debugger? s_dbg;       // kept across window instances so breakpoints survive closing the window
    static Nes? s_dbgNes;

    readonly Debugger _dbg;
    readonly DisasmView _view;
    readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 22, Font = new Font("Consolas", 10f), Padding = new Padding(4, 3, 0, 0), BackColor = Color.FromArgb(235, 235, 235) };
    readonly TextBox _pc = Reg(), _a = Reg(), _x = Reg(), _y = Reg(), _sp = Reg();
    readonly CheckBox[] _flags = new CheckBox[8];
    readonly Label _ppu = new() { AutoSize = true, Font = new Font("Consolas", 10f) };
    readonly TextBox _stack = new() { Multiline = true, ReadOnly = true, Font = new Font("Consolas", 10f), BackColor = Color.White, Height = 150, Dock = DockStyle.Top, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle };
    readonly ListView _list = new() { View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f) };
    readonly TextBox _goto = new() { Width = 56, Font = new Font("Consolas", 10f), Text = "" };
    readonly TextBox _addAddr = new() { Width = 90, Font = new Font("Consolas", 10f), PlaceholderText = "addr[-addr]" };
    readonly CheckBox _wr = new() { Text = "R", AutoSize = true }, _ww = new() { Text = "W", AutoSize = true, Checked = true };
    readonly ToolStripButton _traceBtn = new("Trace...") { CheckOnClick = false };
    int _lastStop = -1;
    bool _lastBroken, _updating;
    string _listKey = "";

    static TextBox Reg() => new() { Width = 52, Font = new Font("Consolas", 10f), MaxLength = 4, CharacterCasing = CharacterCasing.Upper };

    public DebuggerForm(EmulatorHost host) : base(host, "Debugger")
    {
        ClientSize = new Size(960, 680);
        KeyPreview = true;
        lock (host.EmuLock)
        {
            if (s_dbg == null || s_dbgNes != host.Nes) { s_dbg = new Debugger(host.Nes); s_dbgNes = host.Nes; }
            _dbg = s_dbg;
            host.Nes.AttachDebugger(_dbg);
        }

        _view = new DisasmView(host.Nes, _dbg) { Dock = DockStyle.Fill };
        _view.MarginToggled += a => Do(() => _dbg.ToggleBreakpoint(a));

        // ---- toolbar
        var tb = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
        ToolStripButton B(string text, string tip, Action act) { var b = new ToolStripButton(text) { ToolTipText = tip }; b.Click += (_, _) => act(); tb.Items.Add(b); return b; }
        B("Continue", "Continue (F6)", Continue);
        B("Break", "Break now", BreakNow);
        tb.Items.Add(new ToolStripSeparator());
        B("Step Into", "Step into (F11)", () => Cmd(_dbg.StepInto));
        B("Step Over", "Step over (F10)", () => Cmd(_dbg.StepOver));
        B("Step Out", "Step out (Shift+F11)", () => Cmd(_dbg.StepOut));
        B("Run to Cursor", "Run to selected line (F4)", RunToCursor);
        tb.Items.Add(new ToolStripSeparator());
        B("Scanline", "Run to next scanline", () => Cmd(_dbg.StepScanline));
        B("Frame", "Run to next frame", () => Cmd(_dbg.StepFrame));
        tb.Items.Add(new ToolStripSeparator());
        var nmi = new ToolStripButton("NMI") { CheckOnClick = true, ToolTipText = "Break on NMI" };
        var irq = new ToolStripButton("IRQ") { CheckOnClick = true, ToolTipText = "Break on IRQ" };
        var brk = new ToolStripButton("BRK") { CheckOnClick = true, ToolTipText = "Break on BRK instruction" };
        nmi.CheckedChanged += (_, _) => Do(() => _dbg.BreakOnNmi = nmi.Checked);
        irq.CheckedChanged += (_, _) => Do(() => _dbg.BreakOnIrq = irq.Checked);
        brk.CheckedChanged += (_, _) => Do(() => _dbg.BreakOnBrk = brk.Checked);
        nmi.Checked = _dbg.BreakOnNmi; irq.Checked = _dbg.BreakOnIrq; brk.Checked = _dbg.BreakOnBrk;
        tb.Items.AddRange(new ToolStripItem[] { nmi, irq, brk, new ToolStripSeparator() });
        _traceBtn.Click += (_, _) => ToggleTrace();
        tb.Items.Add(_traceBtn);

        // ---- goto bar (above disassembly)
        var gb = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(2, 2, 0, 0) };
        gb.Controls.Add(new Label { Text = "Go to $", AutoSize = true, Margin = new Padding(3, 6, 0, 0) });
        gb.Controls.Add(_goto);
        var go = new Button { Text = "Go", AutoSize = true };
        gb.Controls.Add(go);
        var pcBtn = new Button { Text = "To PC", AutoSize = true };
        gb.Controls.Add(pcBtn);
        go.Click += (_, _) => DoGoto();
        pcBtn.Click += (_, _) => _view.CenterOn(Nes.Cpu.PC, true);
        _goto.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { DoGoto(); e.SuppressKeyPress = true; } };

        var left = new Panel { Dock = DockStyle.Fill };
        left.Controls.Add(_view);
        left.Controls.Add(gb);

        // ---- right column
        var right = new Panel { Dock = DockStyle.Right, Width = 400 };
        var regs = new TableLayoutPanel { Dock = DockStyle.Top, Height = 124, ColumnCount = 4, RowCount = 3, Padding = new Padding(4) };
        void AddReg(string name, TextBox tb2, int col, int row) { regs.Controls.Add(new Label { Text = name, AutoSize = true, Font = new Font("Consolas", 10f, FontStyle.Bold), Margin = new Padding(3, 6, 0, 0) }, col, row); regs.Controls.Add(tb2, col + 1, row); }
        AddReg("PC", _pc, 0, 0); AddReg("SP", _sp, 2, 0);
        AddReg("A", _a, 0, 1); AddReg("X", _x, 2, 1);
        AddReg("Y", _y, 0, 2);
        var flagRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 32, Padding = new Padding(4, 0, 0, 0) };
        const string names = "NV-BDIZC";
        for (int i = 0; i < 8; i++)
        {
            int bit = 7 - i;
            var cb = new CheckBox { Text = names[i].ToString(), AutoSize = true, Font = new Font("Consolas", 10f), Margin = new Padding(0, 3, 0, 0) };
            cb.CheckedChanged += (_, _) => { if (!_updating) Do(() => Nes.Cpu.P = (byte)((Nes.Cpu.P & ~(1 << bit)) | (cb.Checked ? 1 << bit : 0))); };
            _flags[bit] = cb; flagRow.Controls.Add(cb);
        }
        foreach (var t in new[] { _pc, _a, _x, _y, _sp })
        {
            var tt = t;
            tt.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { ApplyRegs(); e.SuppressKeyPress = true; } };
        }
        var ppuPanel = new Panel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(6, 4, 0, 0) };
        ppuPanel.Controls.Add(_ppu);

        var stackLabel = new Label { Text = "Stack ($0100+SP)", Dock = DockStyle.Top, Height = 24, Padding = new Padding(4, 2, 0, 0) };

        // breakpoint list + add controls
        var bpPanel = new Panel { Dock = DockStyle.Fill };
        _list.Columns.Add("Type", 135); _list.Columns.Add("Address", 110); _list.Columns.Add("Mode", 60);
        _list.ItemChecked += (_, e) => { if (_updating) return; ApplyListChecks(); };
        var addBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 76, Padding = new Padding(2) };
        addBar.Controls.Add(_addAddr);
        var addBp = new Button { Text = "+BP", AutoSize = true };
        var addW = new Button { Text = "+Watch", AutoSize = true };
        var del = new Button { Text = "Remove", AutoSize = true };
        addBar.Controls.AddRange(new Control[] { addBp, addW, _wr, _ww, del });
        addBp.Click += (_, _) => { if (ParseRange(_addAddr.Text, out var s, out _)) Do(() => _dbg.AddBreakpoint(s)); };
        addW.Click += (_, _) => { if (ParseRange(_addAddr.Text, out var s, out var e2) && (_wr.Checked || _ww.Checked)) Do(() => _dbg.AddWatchpoint(s, e2, _wr.Checked, _ww.Checked)); };
        del.Click += (_, _) => RemoveSelected();
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };
        _list.DoubleClick += (_, _) => { if (_list.SelectedItems.Count > 0 && _list.SelectedItems[0].Tag is Breakpoint b) _view.CenterOn(b.Address, true); };
        bpPanel.Controls.Add(_list);
        bpPanel.Controls.Add(addBar);
        bpPanel.Controls.Add(new Label { Text = "Breakpoints / watchpoints", Dock = DockStyle.Top, Height = 24, Padding = new Padding(4, 2, 0, 0) });

        right.Controls.Add(bpPanel);
        right.Controls.Add(_stack);
        right.Controls.Add(stackLabel);
        right.Controls.Add(ppuPanel);
        right.Controls.Add(flagRow);
        right.Controls.Add(regs);

        Controls.Add(left);
        Controls.Add(right);
        Controls.Add(tb);
        Controls.Add(_status);

        FormClosed += (_, _) =>
        {
            lock (host.EmuLock)
            {
                if (_dbg.Broken) _dbg.Continue();
                _dbg.StopTrace();
                host.Nes.DetachDebugger();
            }
        };
    }

    // ------------------------------------------------------------------ commands

    /// <summary>Runs a debugger mutation under the emulation lock.</summary>
    void Do(Action a) { lock (Host.EmuLock) a(); SafeRefresh(); }

    void Cmd(Action resume)
    {
        lock (Host.EmuLock) { if (!_dbg.Broken) _dbg.BreakNow("Paused"); resume(); }
        if (Host.Paused) Host.StepFrame();   // main window is paused: kick one pass so the step executes
    }

    void Continue()
    {
        lock (Host.EmuLock) { if (_dbg.Broken) _dbg.Continue(); }
    }

    void BreakNow()
    {
        if (Host.Paused) lock (Host.EmuLock) _dbg.BreakNow("Paused");
        else _dbg.RequestBreak();
    }

    void RunToCursor()
    {
        ushort a = _view.Selected >= 0 ? (ushort)_view.Selected : Nes.Cpu.PC;
        Cmd(() => _dbg.RunToCursor(a));
    }

    void DoGoto()
    {
        if (TryHex(_goto.Text, out int a)) _view.CenterOn((ushort)a, false, true);
    }

    static bool TryHex(string s, out int v) => int.TryParse(s.Trim().TrimStart('$'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v) && v >= 0 && v <= 0xFFFF;

    static bool ParseRange(string s, out ushort a, out ushort b)
    {
        a = b = 0;
        var parts = s.Split('-');
        if (parts.Length is < 1 or > 2 || !TryHex(parts[0], out int x)) return false;
        int y = x;
        if (parts.Length == 2 && !TryHex(parts[1], out y)) return false;
        a = (ushort)x; b = (ushort)y;
        return true;
    }

    void ApplyRegs()
    {
        if (!_dbg.Broken) return;
        lock (Host.EmuLock)
        {
            var c = Nes.Cpu;
            if (TryHex(_pc.Text, out int v)) c.PC = (ushort)v;
            if (TryHex(_a.Text, out v) && v < 256) c.A = (byte)v;
            if (TryHex(_x.Text, out v) && v < 256) c.X = (byte)v;
            if (TryHex(_y.Text, out v) && v < 256) c.Y = (byte)v;
            if (TryHex(_sp.Text, out v) && v < 256) c.SP = (byte)v;
        }
        _lastStop = -1; // force a refresh of the register boxes / disassembly position
        SafeRefresh();
    }

    void ApplyListChecks()
    {
        lock (Host.EmuLock)
        {
            foreach (ListViewItem it in _list.Items)
            {
                if (it.Tag is Breakpoint b) b.Enabled = it.Checked;
                else if (it.Tag is Watchpoint w) w.Enabled = it.Checked;
            }
            _dbg.Rebuild();
        }
    }

    void RemoveSelected()
    {
        lock (Host.EmuLock)
        {
            foreach (ListViewItem it in _list.SelectedItems)
            {
                if (it.Tag is Breakpoint b) _dbg.RemoveBreakpoint(b.Address);
                else if (it.Tag is Watchpoint w) _dbg.RemoveWatchpoint(w);
            }
        }
        SafeRefresh();
    }

    void ToggleTrace()
    {
        if (_dbg.Tracing) { Do(_dbg.StopTrace); return; }
        using var dlg = new SaveFileDialog { Filter = "Trace log (*.log)|*.log|All files|*.*", FileName = Host.RomName + ".trace.log" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try { Do(() => _dbg.StartTrace(dlg.FileName)); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Trace", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_goto.Focused || _addAddr.Focused || _pc.Focused || _a.Focused || _x.Focused || _y.Focused || _sp.Focused)
        {
            if (keyData is not (Keys.F4 or Keys.F6 or Keys.F9 or Keys.F10 or Keys.F11 or (Keys.Shift | Keys.F11))) return base.ProcessCmdKey(ref msg, keyData);
        }
        switch (keyData)
        {
            case Keys.F6: Continue(); return true;
            case Keys.F10: Cmd(_dbg.StepOver); return true;
            case Keys.F11: Cmd(_dbg.StepInto); return true;
            case Keys.Shift | Keys.F11: Cmd(_dbg.StepOut); return true;
            case Keys.F4: RunToCursor(); return true;
            case Keys.F9:
                { ushort a = _view.Selected >= 0 ? (ushort)_view.Selected : Nes.Cpu.PC; Do(() => _dbg.ToggleBreakpoint(a)); return true; }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ------------------------------------------------------------------ refresh

    static string Hex2(int v) => v.ToString("X2");

    protected override void RefreshView()
    {
        var nes = Nes;
        bool broken = _dbg.Broken;
        var c = nes.Cpu;
        _view.Stopped = broken;
        _view.Pc = c.PC;

        if (broken && (_lastStop != _dbg.StopCount || !_lastBroken))
        {
            _lastStop = _dbg.StopCount;
            if (!_view.IsVisible(c.PC)) _view.CenterOn(c.PC, false);
            _view.Selected = c.PC;
        }
        _lastBroken = broken;

        // registers: only overwrite the text boxes when stopped and the user isn't typing in them
        _updating = true;
        try
        {
            if (broken)
            {
                void Set(TextBox t, string s) { if (!t.Focused && t.Text != s) t.Text = s; }
                Set(_pc, c.PC.ToString("X4")); Set(_a, Hex2(c.A)); Set(_x, Hex2(c.X)); Set(_y, Hex2(c.Y)); Set(_sp, Hex2(c.SP));
                for (int i = 0; i < 8; i++) _flags[i].Checked = (c.P & (1 << i)) != 0;
            }
            foreach (var t in new[] { _pc, _a, _x, _y, _sp }) t.ReadOnly = !broken;
            foreach (var f in _flags) f.Enabled = broken;
        }
        finally { _updating = false; }

        var p = nes.Ppu;
        _ppu.Text = $"Scanline {p.Scanline,3}  Dot {p.Dot,3}  Frame {p.FrameCount}\nCPU cycles {nes.CycleCount}";

        var sb = new StringBuilder();
        int sp = c.SP;
        for (int i = sp + 1; i <= 0xFF && i <= sp + 64; i++)
        {
            if (((i - sp - 1) & 7) == 0) { if (i > sp + 1) sb.AppendLine(); sb.Append($"{0x100 + i:X4}: "); }
            sb.Append(Hex2(nes.Peek((ushort)(0x100 + i)))).Append(' ');
        }
        string stack = sb.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
        if (_stack.Text != stack) _stack.Text = stack;

        // breakpoint / watchpoint list
        var key = new StringBuilder();
        foreach (var b in _dbg.Breakpoints) key.Append("B").Append(b.Address).Append(b.Enabled ? '1' : '0');
        foreach (var w in _dbg.Watchpoints) key.Append("W").Append(w.Start).Append('-').Append(w.End).Append(w.Read ? 'r' : '_').Append(w.Write ? 'w' : '_').Append(w.Enabled ? '1' : '0');
        if (key.ToString() != _listKey)
        {
            _listKey = key.ToString();
            _updating = true;
            try
            {
                _list.BeginUpdate();
                _list.Items.Clear();
                foreach (var b in _dbg.Breakpoints.ToArray())
                    _list.Items.Add(new ListViewItem(new[] { "Execute", "$" + b.Address.ToString("X4"), "x" }) { Checked = b.Enabled, Tag = b });
                foreach (var w in _dbg.Watchpoints.ToArray())
                    _list.Items.Add(new ListViewItem(new[] { "Watch", w.Start == w.End ? "$" + w.Start.ToString("X4") : $"${w.Start:X4}-${w.End:X4}", (w.Read ? "R" : "") + (w.Write ? "W" : "") }) { Checked = w.Enabled, Tag = w });
                _list.EndUpdate();
            }
            finally { _updating = false; }
        }

        _traceBtn.Text = _dbg.Tracing ? "Stop Trace" : "Trace...";
        string st = !nes.IsLoaded ? "No ROM loaded"
            : broken ? $"Stopped: {_dbg.ReasonText}   PC=${c.PC:X4}"
            : Host.Paused ? "Emulation paused (P) - step commands advance one frame at a time" : "Running";
        if (_status.Text != st) _status.Text = st;
        _view.Invalidate();
    }

    // ================================================================== disassembly control

    sealed class DisasmView : Control
    {
        readonly Nes _nes;
        readonly Debugger _dbg;
        readonly Font _font = new("Consolas", 10.5f);
        readonly List<(ushort addr, int len)> _lines = new();
        int _lineH = 17;
        const int MarginW = 22;

        public ushort TopAddr;
        public ushort Pc;
        public bool Stopped;
        public int Selected = -1;
        public event Action<ushort>? MarginToggled;

        public DisasmView(Nes nes, Debugger dbg)
        {
            _nes = nes; _dbg = dbg;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Color.White;
            TabStop = true;
            _lineH = _font.Height + 2;
        }

        int _cw;
        int CharW(Graphics g) => _cw > 0 ? _cw : _cw = (int)Math.Ceiling(g.MeasureString("0000000000", _font, 1000, StringFormat.GenericTypographic).Width / 10);

        int Len(ushort a) { try { Disassembler.Disassemble(_nes.Peek, a, out int l); return Math.Max(1, l); } catch { return 1; } }

        public bool IsVisible(ushort a) { foreach (var l in _lines) if (l.addr == a) return true; return false; }

        ushort Prev(ushort a)
        {
            for (int back = 3; back >= 1; back--)
            {
                ushort s = (ushort)(a - back);
                if ((ushort)(s + Len(s)) == a) return s;
            }
            return (ushort)(a - 1);
        }

        /// <summary>Scrolls so that addr is visible (a few lines below the top).</summary>
        public void CenterOn(ushort addr, bool select, bool force = false)
        {
            ushort start = addr;
            for (int back = 12; back <= 36; back++)
            {
                ushort s = (ushort)(addr - back);
                var starts = new List<ushort>();
                ushort cur = s; int guard = 0;
                while (guard++ < 64 && (ushort)(cur - s) < back) { starts.Add(cur); cur = (ushort)(cur + Len(cur)); }
                if (cur == addr && starts.Count >= 1) { start = starts[Math.Max(0, starts.Count - 6)]; break; }
            }
            TopAddr = start;
            if (select || force) Selected = addr;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int n = Math.Max(1, Math.Abs(e.Delta) / 120) * 3;
            for (int i = 0; i < n; i++) TopAddr = e.Delta > 0 ? Prev(TopAddr) : (ushort)(TopAddr + Len(TopAddr));
            Invalidate();
        }

        protected override bool IsInputKey(Keys k) => k is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown || base.IsInputKey(k);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            int idx = -1;
            for (int i = 0; i < _lines.Count; i++) if (_lines[i].addr == Selected) idx = i;
            switch (e.KeyCode)
            {
                case Keys.Down: if (idx >= 0 && idx + 1 < _lines.Count) Selected = _lines[idx + 1].addr; if (idx + 2 >= _lines.Count) TopAddr = (ushort)(TopAddr + Len(TopAddr)); break;
                case Keys.Up: if (idx > 0) Selected = _lines[idx - 1].addr; else if (idx == 0) { TopAddr = Prev(TopAddr); Selected = TopAddr; } break;
                case Keys.PageDown: TopAddr = (ushort)(TopAddr + _lines.Sum(l => l.len)); break;
                case Keys.PageUp: for (int i = 0; i < _lines.Count; i++) TopAddr = Prev(TopAddr); break;
            }
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            int row = e.Y / _lineH;
            if (row < 0 || row >= _lines.Count) return;
            var a = _lines[row].addr;
            if (e.X < MarginW) MarginToggled?.Invoke(a);
            else Selected = a;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.White);
            using var margin = new SolidBrush(Color.FromArgb(240, 240, 240));
            g.FillRectangle(margin, 0, 0, MarginW, Height);
            _lines.Clear();
            if (!_nes.IsLoaded) { g.DrawString("No ROM loaded", _font, Brushes.Gray, MarginW + 6, 4); return; }
            int rows = Height / _lineH + 1;
            ushort addr = TopAddr;
            var bps = _dbg.Breakpoints.ToArray();
            for (int r = 0; r < rows; r++)
            {
                string d; int len;
                try { d = Disassembler.Disassemble(_nes.Peek, addr, out len); } catch { d = "???"; len = 1; }
                if (len < 1) len = 1;
                int y = r * _lineH;
                _lines.Add((addr, len));
                bool cur = addr == Pc;
                bool sel = addr == Selected;
                if (cur) g.FillRectangle(Stopped ? Brushes.Gold : Brushes.LightGray, MarginW, y, Width, _lineH);
                else if (sel) g.FillRectangle(Brushes.AliceBlue, MarginW, y, Width, _lineH);
                Breakpoint? bp = null;
                foreach (var b in bps) if (b.Address == addr) bp = b;
                if (bp != null)
                {
                    using var br = new SolidBrush(bp.Enabled ? Color.Firebrick : Color.Silver);
                    g.FillEllipse(br, 4, y + 2, _lineH - 4, _lineH - 4);
                }
                if (cur) g.DrawString(">", _font, Brushes.Black, MarginW - 4, y);
                var sb = new StringBuilder();
                for (int i = 0; i < 3; i++) sb.Append(i < len ? _nes.Peek((ushort)(addr + i)).ToString("X2") + " " : "   ");
                int cw = CharW(g); int x0 = MarginW + 8;
                g.DrawString(addr.ToString("X4"), _font, Brushes.DarkBlue, x0, y, StringFormat.GenericTypographic);
                g.DrawString(sb.ToString(), _font, Brushes.Gray, x0 + 6 * cw, y, StringFormat.GenericTypographic);
                g.DrawString(d, _font, d.StartsWith((char)42) ? Brushes.DimGray : Brushes.Black, x0 + 16 * cw, y, StringFormat.GenericTypographic);
                addr = (ushort)(addr + len);
            }
        }
    }
}
