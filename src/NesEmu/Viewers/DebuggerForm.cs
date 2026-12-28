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
    readonly Debugger _dbg;
    readonly DisasmView _view;
    readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 22, Font = new Font("Consolas", 10f), Padding = new Padding(4, 3, 0, 0), BackColor = Theme.Night };
    readonly TextBox _pc = Reg(), _a = Reg(), _x = Reg(), _y = Reg(), _sp = Reg();
    readonly CheckBox[] _flags = new CheckBox[8];
    readonly Label _ppu = new() { AutoSize = true, Font = new Font("Consolas", 10f) };
    readonly TextBox _stack = new() { Multiline = true, ReadOnly = true, Font = new Font("Consolas", 10f), Height = 100, Dock = DockStyle.Top, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle };
    readonly ListView _list = new() { View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f) };
    readonly TextBox _goto = new() { Width = 110, Font = new Font("Consolas", 10f), Text = "" };
    readonly TextBox _logBox = new() { Multiline = true, ReadOnly = true, Font = new Font("Consolas", 9f), Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle };
    int _logVersion = -1;
    readonly TextBox _addAddr = new() { Width = 165, Font = new Font("Consolas", 10f), PlaceholderText = "addr[-addr] or label" };
    readonly CheckBox _wr = new() { Text = "R", AutoSize = true }, _ww = new() { Text = "W", AutoSize = true, Checked = true };
    readonly ToolStripButton _traceBtn = new("Trace…") { CheckOnClick = false };
    int _lastStop = -1;
    bool _lastBroken, _updating;
    string _listKey = "";

    static TextBox Reg() => new() { Width = 52, Font = new Font("Consolas", 10f), MaxLength = 4, CharacterCasing = CharacterCasing.Upper };

    readonly ToolTip _tips = Tips.Track(new ToolTip());

    public DebuggerForm(EmulatorHost host) : base(host, "Debugger")
    {
        Disposed += (_, _) => _tips.Dispose(); // the window's one ToolTip
        _tips.SetToolTip(_wr, "A watch added with +Watch stops on reads.");
        _tips.SetToolTip(_ww, "A watch added with +Watch stops on writes.");
        _tips.SetToolTip(_goto, "A label, or a hex address (with or without $). The disassembly shows it.");
        _traceBtn.ToolTipText = "Write every instruction to a log file.";
        ClientSize = new Size(1080, 740);
        KeyPreview = true;
        _dbg = DebuggerHub.Acquire(host);

        _view = new DisasmView(host.Nes, _dbg) { Dock = DockStyle.Fill };
        _view.MarginToggled += a => Do(() => _dbg.ToggleBreakpoint(a));
        _view.ContextMenuStrip = BuildViewMenu();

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
        tb.Items.Add(new ToolStripSeparator());
        var symMenu = new ToolStripDropDownButton("Symbols");
        symMenu.DropDownItems.Add("Load symbol file (.dbg .nl .mlb .labels)…", null, (_, _) => LoadSymbolFile());
        symMenu.DropDownItems.Add("Reload symbol files next to the ROM", null, (_, _) => Do(() => { _dbg.Symbols.Clear(); if (Host.RomPath != null) _dbg.Symbols.LoadForRom(Host.RomPath); }));
        symMenu.DropDownItems.Add("Save user labels", null, (_, _) => SaveLabels());
        symMenu.DropDownItems.Add("Clear all symbols", null, (_, _) => Do(() => _dbg.Symbols.Clear()));
        tb.Items.Add(symMenu);
        B("CDL…", "Code/Data Logger window", () => (Owner as MainForm)?.ShowCdl());

        // ---- goto bar (above disassembly)
        var gb = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(2, 2, 0, 0) };
        gb.Controls.Add(new Label { Text = "Go to (label / $addr)", AutoSize = true, Margin = new Padding(3, 6, 0, 0) });
        gb.Controls.Add(_goto);
        var go = new Button { Text = "Go", AutoSize = true };
        gb.Controls.Add(go);
        var pcBtn = new Button { Text = "To PC", AutoSize = true };
        gb.Controls.Add(pcBtn);
        _tips.SetToolTip(go, "Show the address or label typed beside it in the disassembly (Enter).");
        _tips.SetToolTip(pcBtn, "Show the instruction the CPU runs next.");
        go.Click += (_, _) => DoGoto();
        pcBtn.Click += (_, _) => _view.CenterOn(Nes.Cpu.PC, true);
        _goto.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { DoGoto(); e.SuppressKeyPress = true; } };

        var left = new Panel { Dock = DockStyle.Fill };
        left.Controls.Add(_view);
        left.Controls.Add(gb);

        // ---- right column
        var right = new Panel { Dock = DockStyle.Right, Width = 440 };
        var regs = new TableLayoutPanel { Dock = DockStyle.Top, Height = 124, ColumnCount = 4, RowCount = 3, Padding = new Padding(4) };
        void AddReg(string name, TextBox tb2, int col, int row) { regs.Controls.Add(new Label { Text = name, AutoSize = true, Font = new Font("Consolas", 10f, FontStyle.Bold), Margin = new Padding(3, 6, 0, 0) }, col, row); regs.Controls.Add(tb2, col + 1, row); }
        AddReg("PC", _pc, 0, 0); AddReg("SP", _sp, 2, 0);
        AddReg("A", _a, 0, 1); AddReg("X", _x, 2, 1);
        AddReg("Y", _y, 0, 2);
        var flagRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 32, Padding = new Padding(4, 0, 0, 0) };
        const string names = "NV-BDIZC";
        string[] flagTips =
        {
            "N, negative: bit 7 of the last result. Click to change it while stopped.",
            "V, overflow: the last signed sum went out of range. Click to change it while stopped.",
            "Unused bit 5 of the status register.",
            "B, break: set in the copy pushed by BRK and PHP. Click to change it while stopped.",
            "D, decimal mode: kept, but the NES's CPU has no decimal arithmetic. Click to change it while stopped.",
            "I, interrupt disable: IRQs wait while it is set. Click to change it while stopped.",
            "Z, zero: the last result was zero. Click to change it while stopped.",
            "C, carry: the carry or borrow of the last sum or shift. Click to change it while stopped.",
        };
        for (int i = 0; i < 8; i++)
        {
            int bit = 7 - i;
            var cb = new CheckBox { Text = names[i].ToString(), AutoSize = true, Font = new Font("Consolas", 10f), Margin = new Padding(0, 3, 0, 0) };
            cb.CheckedChanged += (_, _) => { if (!_updating) Do(() => Nes.Cpu.P = (byte)((Nes.Cpu.P & ~(1 << bit)) | (cb.Checked ? 1 << bit : 0))); };
            _tips.SetToolTip(cb, flagTips[i]);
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
        // 430 logical px in all; the breakpoint columns must fit at 144 DPI, so Condition takes the room Address gives up
        _list.Columns.Add("Type", 90); _list.Columns.Add("Address", 120); _list.Columns.Add("Mode", 45); _list.Columns.Add("Condition / log", 130); _list.Columns.Add("Hits", 45);
        Tips.Columns(_list, _tips, "Execute (a breakpoint), Logpoint or Watch. Untick a row to turn it off.",
            "The address or range it watches.", "x: stops when the address runs. R, W: a watch stops on reads, writes or both.",
            "The condition that must hold, or the message a logpoint writes (right-click > Properties).",
            "How many times it was hit (right-click > Reset hit counts).");
        _list.ItemChecked += (_, e) => { if (_updating) return; ApplyListChecks(); };
        var addBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 76, Padding = new Padding(2) };
        addBar.Controls.Add(_addAddr);
        var addBp = new Button { Text = "+BP", AutoSize = true };
        _tips.SetToolTip(addBp, "Stop when this address runs.");
        var addW = new Button { Text = "+Watch", AutoSize = true };
        _tips.SetToolTip(addW, "Stop when this address range is read or written (R / W).");
        var del = new Button { Text = "Remove", AutoSize = true };
        _tips.SetToolTip(del, "Remove the selected breakpoint or watchpoint (Delete).");
        addBar.Controls.AddRange(new Control[] { addBp, addW, _wr, _ww, del });
        addBp.Click += (_, _) => { if (ParseRange(_addAddr.Text, out var s, out _)) Do(() => _dbg.AddBreakpoint(s)); };
        addW.Click += (_, _) => { if (ParseRange(_addAddr.Text, out var s, out var e2) && (_wr.Checked || _ww.Checked)) Do(() => _dbg.AddWatchpoint(s, e2, _wr.Checked, _ww.Checked)); };
        _tips.SetToolTip(_addAddr, "An address or label ($C000), or a range for a watchpoint ($0000-$00FF); then +BP or +Watch.");
        del.Click += (_, _) => RemoveSelected();
        var listMenu = new ContextMenuStrip();
        listMenu.Items.Add("Properties (condition, hit count, logpoint)…", null, (_, _) => { if (_list.SelectedItems.Count > 0 && _list.SelectedItems[0].Tag is BreakItem bi) EditBreakItem(bi); });
        listMenu.Items.Add("Reset hit counts", null, (_, _) => Do(_dbg.ResetHitCounts));
        listMenu.Items.Add("Remove", null, (_, _) => RemoveSelected());
        _list.ContextMenuStrip = listMenu;
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };
        _list.DoubleClick += (_, _) => { if (_list.SelectedItems.Count > 0 && _list.SelectedItems[0].Tag is Breakpoint b) _view.CenterOn(b.Address, true); };
        var logPanel = new Panel { Dock = DockStyle.Bottom, Height = 90 };
        // Clear sits on the Log heading's line, one row high (docked beside the log it took the log's whole height)
        var logHead = new Panel { Dock = DockStyle.Top, Height = 24 };
        var clearLog = new Button { Text = "Clear", Dock = DockStyle.Right, Width = 60 };
        _tips.SetToolTip(clearLog, "Empty the log of logpoint messages.");
        clearLog.Click += (_, _) => { _dbg.ClearLog(); _logVersion = -1; SafeRefresh(); };
        logPanel.Controls.Add(_logBox);
        logHead.Controls.Add(new Label { Text = "Log", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(4, 0, 0, 0) });
        logHead.Controls.Add(clearLog);
        logPanel.Controls.Add(logHead);
        bpPanel.Controls.Add(_list);
        bpPanel.Controls.Add(logPanel);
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

        FormClosed += (_, _) => DebuggerHub.Release(host);
        Theme.Apply(this, keepFont: true);
        this.AutoScale96();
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
        if (_dbg.TryParseAddress(_goto.Text, out ushort a)) _view.CenterOn(a, false, true);
        else _status.Text = "Unknown label / address: " + _goto.Text;
    }

    // ------------------------------------------------------------------ labels / breakpoint properties

    ContextMenuStrip BuildViewMenu()
    {
        var m = new ContextMenuStrip();
        ushort Sel() => _view.Selected >= 0 ? (ushort)_view.Selected : Nes.Cpu.PC;
        m.Items.Add("Toggle breakpoint (F9)", null, (_, _) => { var a = Sel(); Do(() => _dbg.ToggleBreakpoint(a)); });
        m.Items.Add("Breakpoint properties (condition / hit count / logpoint)…", null, (_, _) => { var a = Sel(); EditBreakItem(_dbg.FindBreakpoint(a) ?? AddBp(a)); });
        m.Items.Add("Run to here (F4)", null, (_, _) => RunToCursor());
        m.Items.Add("Set PC here", null, (_, _) => { var a = Sel(); if (_dbg.Broken) { Do(() => Nes.Cpu.PC = a); _lastStop = -1; } });
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Add / edit label…", null, (_, _) => EditLabel(Sel()));
        m.Items.Add("Remove label", null, (_, _) => { var a = Sel(); Do(() => _dbg.Symbols.Remove(a)); SaveLabels(); });
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Copy address", null, (_, _) => Clipboard.SetText("$" + Sel().ToString("X4", CultureInfo.InvariantCulture)));
        m.Opening += (_, _) => { if (_view.Selected < 0) _view.Selected = Nes.Cpu.PC; };
        return m;
    }

    Breakpoint AddBp(ushort a) { lock (Host.EmuLock) return _dbg.AddBreakpoint(a); }

    void EditLabel(ushort addr)
    {
        var cur = _dbg.Symbols.Find(addr);
        var r = PromptDialog.Ask(this, $"Label at ${addr:X4}", ("Name (empty = remove)", cur?.Name ?? ""), ("Comment", cur?.Comment ?? ""));
        if (r == null) return;
        string name = r[0].Trim().Replace(' ', '_').Replace(':', '_');
        lock (Host.EmuLock)
        {
            if (name.Length == 0) _dbg.Symbols.Remove(addr);
            else _dbg.Symbols.Add(addr, name, r[1].Trim());
        }
        SaveLabels();
        SafeRefresh();
    }

    void SaveLabels()
    {
        try { _dbg.Symbols.SaveUser(); }
        catch (Exception ex) { _status.Text = "Could not save labels: " + ex.Message; }
    }

    void LoadSymbolFile()
    {
        using var dlg = new OpenFileDialog { Filter = "Symbol files (*.dbg;*.nl;*.mlb;*.labels)|*.dbg;*.nl;*.mlb;*.labels|All files|*.*" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try { int n = 0; lock (Host.EmuLock) n = _dbg.Symbols.LoadFile(dlg.FileName); _status.Text = $"Loaded {n} symbols"; }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Symbols", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    void EditBreakItem(BreakItem item)
    {
        var r = PromptDialog.Ask(this, "Breakpoint properties",
            ("Condition (e.g. A == $10 && X > 3)", item.Condition),
            ("Break after N hits (0 = always)", item.BreakAfter.ToString(CultureInfo.InvariantCulture)),
            ("Log message (logpoint, no break)", item.LogMessage));
        if (r == null) return;
        try
        {
            lock (Host.EmuLock)
            {
                _dbg.SetCondition(item, r[0]);
                _dbg.SetLogMessage(item, r[2]);
                item.BreakAfter = int.TryParse(r[1], out int n) && n > 0 ? n : 0;
                item.HitCount = 0;
            }
        }
        catch (ExprException ex) { MessageBox.Show(this, ex.Message, "Expression error", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        _listKey = "";
        SafeRefresh();
    }

    static bool TryHex(string s, out int v) => int.TryParse(s.Trim().TrimStart('$'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v) && v >= 0 && v <= 0xFFFF;

    bool ParseRange(string s, out ushort a, out ushort b)
    {
        a = b = 0;
        var parts = s.Split('-');
        if (parts.Length is < 1 or > 2 || !_dbg.TryParseAddress(parts[0], out a)) return false;
        b = a;
        return parts.Length == 1 || _dbg.TryParseAddress(parts[1], out b);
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

    static string Hex2(int v) => v.ToString("X2", CultureInfo.InvariantCulture);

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
                Set(_pc, c.PC.ToString("X4", CultureInfo.InvariantCulture)); Set(_a, Hex2(c.A)); Set(_x, Hex2(c.X)); Set(_y, Hex2(c.Y)); Set(_sp, Hex2(c.SP));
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
            if (((i - sp - 1) & 7) == 0) { if (i > sp + 1) sb.AppendLine(); sb.Append(CultureInfo.InvariantCulture, $"{0x100 + i:X4}: "); }
            sb.Append(Hex2(nes.Peek((ushort)(0x100 + i)))).Append(' ');
        }
        string stack = sb.ToString().Replace("\r\n", "\n").Replace("\n", "\r\n");
        if (_stack.Text != stack) _stack.Text = stack;

        // breakpoint / watchpoint list
        var key = new StringBuilder();
        foreach (var b in _dbg.Breakpoints) key.Append('B').Append(b.Address).Append(b.Enabled ? '1' : '0').Append(b.Condition).Append('|').Append(b.LogMessage).Append(b.BreakAfter);
        foreach (var w in _dbg.Watchpoints) key.Append('W').Append(w.Start).Append('-').Append(w.End).Append(w.Read ? 'r' : '_').Append(w.Write ? 'w' : '_').Append(w.Enabled ? '1' : '0').Append(w.Condition).Append('|').Append(w.LogMessage).Append(w.BreakAfter);
        key.Append('S').Append(_dbg.Symbols.Version);
        if (key.ToString() != _listKey)
        {
            _listKey = key.ToString();
            _updating = true;
            try
            {
                _list.BeginUpdate();
                _list.Items.Clear();
                string Cond(BreakItem i) => (i.Condition.Length > 0 ? i.Condition : "") + (i.BreakAfter > 1 ? $" [after {i.BreakAfter}]" : "") + (i.LogMessage.Length > 0 ? $" LOG: {i.LogMessage}" : "");
                string Lbl(ushort a) { var l = _dbg.Symbols.Label(a); return l == null ? "" : " " + l; }
                foreach (var b in _dbg.Breakpoints.ToArray())
                    _list.Items.Add(new ListViewItem(new[] { b.LogMessage.Length > 0 ? "Logpoint" : "Execute", "$" + b.Address.ToString("X4", CultureInfo.InvariantCulture) + Lbl(b.Address), "x", Cond(b), b.HitCount.ToString(CultureInfo.InvariantCulture) }) { Checked = b.Enabled, Tag = b });
                foreach (var w in _dbg.Watchpoints.ToArray())
                    _list.Items.Add(new ListViewItem(new[] { "Watch", w.Start == w.End ? "$" + w.Start.ToString("X4", CultureInfo.InvariantCulture) + Lbl(w.Start) : $"${w.Start:X4}-${w.End:X4}", (w.Read ? "R" : "") + (w.Write ? "W" : ""), Cond(w), w.HitCount.ToString(CultureInfo.InvariantCulture) }) { Checked = w.Enabled, Tag = w });
                _list.EndUpdate();
            }
            finally { _updating = false; }
        }

        foreach (ListViewItem it in _list.Items)
        {
            string hits = it.Tag is BreakItem bi ? bi.HitCount.ToString(CultureInfo.InvariantCulture) : "";
            if (it.SubItems.Count > 4 && it.SubItems[4].Text != hits) it.SubItems[4].Text = hits;
        }
        if (_logVersion != _dbg.LogVersion)
        {
            _logVersion = _dbg.LogVersion;
            var ll = _dbg.LogSnapshot();
            _logBox.Text = string.Join("\r\n", ll.Skip(Math.Max(0, ll.Length - 200)));
            _logBox.SelectionStart = _logBox.TextLength; _logBox.ScrollToCaret();
        }
        _traceBtn.Text = _dbg.Tracing ? "Stop Trace" : "Trace…";
        var srcLine = _view.Selected >= 0 ? _dbg.Symbols.SourceLine((ushort)_view.Selected) : null;
        string src = srcLine != null ? $"   [{Path.GetFileName(srcLine.Value.File)}:{srcLine.Value.Line}]" : "";
        string st = !nes.IsLoaded ? "No ROM loaded"
            : broken ? $"Stopped: {_dbg.ReasonText}   PC=${c.PC:X4}{src}"
            : Host.Paused ? "Emulation paused (P) - step commands advance one frame at a time" : "Running";
        if (_status.Text != st) _status.Text = st;
        _view.Invalidate();
    }

    // ================================================================== disassembly control

    sealed class DisasmView : Control
    {
        readonly Nes _nes;
        readonly Debugger _dbg;
        // row = instruction (len >= 1) or a label header (isLabel) shown above the instruction at addr
        readonly List<(ushort addr, int len, bool isLabel)> _lines = new();
        int _lineH = 17;
        int MarginW => LogicalToDeviceUnits(22);

        public ushort TopAddr;
        public ushort Pc;
        public bool Stopped;
        public int Selected = -1;
        public event Action<ushort>? MarginToggled;

        public DisasmView(Nes nes, Debugger dbg)
        {
            _nes = nes; _dbg = dbg;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.Void;
            TabStop = true;
            Font = new Font("Consolas", 10.5f);
            _lineH = Font.Height + 2;
        }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            _lineH = Font.Height + 2; _cw = 0; // WinForms rescales the font when the DPI changes
            Invalidate();
        }

        int _cw;
        int CharW(Graphics g) => _cw > 0 ? _cw : _cw = (int)Math.Ceiling(g.MeasureString("0000000000", Font, 1000, StringFormat.GenericTypographic).Width / 10);

        int Len(ushort a) { try { _dbg.Disassemble(a, out int l); return Math.Max(1, l); } catch { return 1; } }

        public bool IsVisible(ushort a) { foreach (var l in _lines) if (!l.isLabel && l.addr == a) return true; return false; }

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
            var ins = _lines.Where(l => !l.isLabel).ToList();
            int idx = -1;
            for (int i = 0; i < ins.Count; i++) if (ins[i].addr == Selected) idx = i;
            switch (e.KeyCode)
            {
                case Keys.Down: if (idx >= 0 && idx + 1 < ins.Count) Selected = ins[idx + 1].addr; if (idx + 2 >= ins.Count) TopAddr = (ushort)(TopAddr + Len(TopAddr)); break;
                case Keys.Up: if (idx > 0) Selected = ins[idx - 1].addr; else if (idx == 0) { TopAddr = Prev(TopAddr); Selected = TopAddr; } break;
                case Keys.PageDown: TopAddr = (ushort)(TopAddr + ins.Sum(l => l.len)); break;
                case Keys.PageUp: for (int i = 0; i < ins.Count; i++) TopAddr = Prev(TopAddr); break;
            }
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            int row = e.Y / _lineH;
            if (row < 0 || row >= _lines.Count) return;
            var a = _lines[row].addr;
            if (e.X < MarginW && e.Button == MouseButtons.Left) MarginToggled?.Invoke(a);
            else Selected = a;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            // the theme's dense "lab" variant: Void page, cyan addresses, the current line tinted amber when stopped
            g.Clear(Theme.Void);
            using var margin = new SolidBrush(Theme.Night);
            g.FillRectangle(margin, 0, 0, MarginW, Height);
            _lines.Clear();
            if (!_nes.IsLoaded) { { using var dim = new SolidBrush(Theme.Dim); g.DrawString("No ROM loaded", Font, dim, MarginW + 6, 4); } return; }
            int rows = Height / _lineH + 1;
            ushort addr = TopAddr;
            var bps = _dbg.Breakpoints.ToArray();
            var syms = _dbg.Symbols;
            int cw = CharW(g); int x0 = MarginW + 8;
            using var labelBrush = new SolidBrush(Theme.Green);
            using var dataBrush = new SolidBrush(Theme.Dim);
            using var inkBrush = new SolidBrush(Theme.Ink);
            using var dimBrush = new SolidBrush(Theme.Dim);
            using var addrBrush = new SolidBrush(Theme.Cyan);
            using var curBrush = new SolidBrush(Stopped ? Theme.Waiting : Theme.Raised);
            using var selBrush = new SolidBrush(Theme.Hover);
            for (int r = 0; r < rows; r++)
            {
                int y = r * _lineH;
                var sym = syms.Find(addr);
                // label header row (only when the instruction row itself still fits afterwards)
                if (sym != null && r + 1 < rows && !(r > 0 && _lines[^1].isLabel))
                {
                    _lines.Add((addr, 0, true));
                    g.DrawString(sym.Name + ":", Font, labelBrush, x0 + 6 * cw, y, StringFormat.GenericTypographic);
                    r++; y = r * _lineH;
                }
                string d; int len;
                try { d = _dbg.Disassemble(addr, out len); } catch { d = "???"; len = 1; }
                if (len < 1) len = 1;
                _lines.Add((addr, len, false));
                bool cur = addr == Pc;
                bool sel = addr == Selected;
                if (cur) g.FillRectangle(curBrush, MarginW, y, Width, _lineH);
                else if (sel) g.FillRectangle(selBrush, MarginW, y, Width, _lineH);
                Breakpoint? bp = null;
                foreach (var b in bps) if (b.Address == addr) bp = b;
                if (bp != null)
                {
                    using var br = new SolidBrush(!bp.Enabled ? Theme.Muted : bp.LogMessage.Length > 0 ? Theme.Amber : bp.Condition.Length > 0 || bp.BreakAfter > 1 ? Theme.Magenta : Theme.Orange);
                    g.FillEllipse(br, 4, y + 2, _lineH - 4, _lineH - 4);
                }
                if (cur) g.DrawString(">", Font, inkBrush, MarginW - 4, y);
                var sb = new StringBuilder();
                for (int i = 0; i < 3; i++) sb.Append(i < len ? _nes.Peek((ushort)(addr + i)).ToString("X2", CultureInfo.InvariantCulture) + " " : "   ");
                g.DrawString(addr.ToString("X4", CultureInfo.InvariantCulture), Font, addrBrush, x0, y, StringFormat.GenericTypographic);
                g.DrawString(sb.ToString(), Font, dimBrush, x0 + 6 * cw, y, StringFormat.GenericTypographic);
                var brush = d.StartsWith(".db", StringComparison.Ordinal) ? dataBrush : d.StartsWith((char)42) ? dimBrush : inkBrush;
                g.DrawString(d, Font, brush, x0 + 16 * cw, y, StringFormat.GenericTypographic);
                string? cmt = sym?.Comment;
                if (!string.IsNullOrEmpty(cmt))
                    g.DrawString("; " + cmt, Font, labelBrush, x0 + (16 + Math.Max(d.Length, 12) + 2) * cw, y, StringFormat.GenericTypographic);
                addr = (ushort)(addr + len);
            }
        }
    }
}
