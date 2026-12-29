using System.Globalization;
using NesCore.Inspect.Cpu;
using NesCore.Inspect.Source;

namespace NesEmu.Viewers;

/// <summary>
/// The processor debugger of the systems other than the NES (the NES has <see cref="DebuggerForm"/>): pick a processor of the
/// console ("Main 68000", "Z80", "SPC700"...), see its disassembly and registers, set execute, read and write breakpoints with
/// conditions, step into, over and out, run to a line, and log a trace. It works through NesCore.Inspect.Cpu (the host's
/// <see cref="EmulatorHost.CpuDebug"/> session). Keys: F6 continue, F11 step into, F10 step over, Shift+F11 step out, F9 toggle a
/// breakpoint on the selected line, F4 run to the selected line. With a symbol file beside the game (game.dbg, game.elf, game.sym...,
/// <see cref="SourceMapLoader"/>) the disassembly names the labels and a source pane shows the line the processor is on.
/// </summary>
public sealed class CpuDebuggerForm : ViewerForm
{
    const int Lines = 40;
    readonly CpuDebugSession? _session;
    readonly ComboBox _cpu = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    readonly ListBox _disasm = new() { Dock = DockStyle.Fill, Font = new Font("Consolas", 10f), IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
    readonly TextBox _regs = new() { Multiline = true, ReadOnly = true, Dock = DockStyle.Top, Height = 260, Font = new Font("Consolas", 10f), BorderStyle = BorderStyle.FixedSingle, ScrollBars = ScrollBars.Vertical, WordWrap = false };
    readonly ListView _list = new() { View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f) };
    readonly ComboBox _kind = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100 };
    readonly TextBox _addr = new() { Width = 150, Font = new Font("Consolas", 10f), PlaceholderText = "addr[-addr] (hex)" };
    readonly TextBox _cond = new() { Width = 200, Font = new Font("Consolas", 10f), PlaceholderText = "condition, e.g. A == $10" };
    readonly TextBox _after = new() { Width = 70, Font = new Font("Consolas", 10f), PlaceholderText = "after n" };
    readonly TextBox _logMsg = new() { Width = 200, Font = new Font("Consolas", 10f), PlaceholderText = "log message (logpoint)" };
    readonly TextBox _line = new() { Width = 60, Font = new Font("Consolas", 10f), PlaceholderText = "line" };
    readonly ListBox _logList = new() { Dock = DockStyle.Bottom, Height = 110, Font = new Font("Consolas", 9f), IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
    int _logVersion = -1;
    readonly TextBox _goto = new() { Width = 110, Font = new Font("Consolas", 10f), PlaceholderText = "go to (hex)" };
    readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 22, Font = new Font("Consolas", 10f), Padding = new Padding(4, 3, 0, 0), BackColor = Theme.Night };
    readonly ToolStripButton _traceBtn = new("Trace…") { ToolTipText = DebugToolsModel.CpuTraceTip };
    readonly ToolTip _tips = Tips.Track(new ToolTip());
    readonly List<long> _lineAddr = new();
    readonly ListBox _source = new() { Dock = DockStyle.Bottom, Height = 200, Font = new Font("Consolas", 10f), IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
    readonly Label _sourceTitle = new() { Dock = DockStyle.Bottom, Height = 20, Font = new Font("Consolas", 9.5f), Padding = new Padding(4, 2, 0, 0) };
    readonly SourceMap _symbols = new();
    readonly Dictionary<string, string[]?> _sourceFiles = new(StringComparer.OrdinalIgnoreCase);
    string _sourceKey = "";
    long? _viewAt; // the disassembly's first address when the user moved it; null: follow the PC
    int _lastStop = -1;
    string _listKey = "";

    public CpuDebuggerForm(EmulatorHost host) : base(host, "Debugger")
    {
        Disposed += (_, _) => _tips.Dispose();
        ClientSize = new Size(1000, 680);
        KeyPreview = true;
        _session = host.OpenCpuDebug(out string? refusal);

        var tb = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
        void B(string text, string tip, Action act) { var b = new ToolStripButton(text) { ToolTipText = tip }; b.Click += (_, _) => act(); tb.Items.Add(b); }
        tb.Items.Add(new ToolStripControlHost(_cpu) { ToolTipText = DebugToolsModel.CpuChoiceTip });
        tb.Items.Add(new ToolStripSeparator());
        B("Continue", "Continue (F6)", Continue);
        B("Break", "Stop at the next instruction", () => _session?.RequestBreak());
        tb.Items.Add(new ToolStripSeparator());
        B("Step Into", "Run one instruction of this processor (F11)", () => Step(s => _session!.StepInto(s)));
        B("Step Over", "Run a call whole (F10)", () => Step(s => _session!.StepOver(s)));
        B("Step Out", "Run until this subroutine returns (Shift+F11)", () => Step(s => _session!.StepOut(s)));
        B("Run to Cursor", "Run to the selected line (F4)", RunToCursor);
        tb.Items.Add(new ToolStripSeparator());
        B("Frame", DebugToolsModel.CpuFrameTip, () => Raster(s => _session!.RunToFrame(s)));
        B("Scanline", DebugToolsModel.CpuScanlineTip, RunToLine);
        FitHint(_line);
        tb.Items.Add(new ToolStripControlHost(_line) { AutoSize = false, Width = _line.Width, ToolTipText = DebugToolsModel.CpuLineTip });
        tb.Items.Add(new ToolStripSeparator());
        _traceBtn.Click += (_, _) => ToggleTrace();
        tb.Items.Add(_traceBtn);
        B("CDL…", DebugToolsModel.CpuCdlTip, () => (Owner as MainForm ?? Application.OpenForms.OfType<MainForm>().FirstOrDefault())?.ShowCpuCdl());
        B("Symbols…", DebugToolsModel.CpuSymbolsTip, LoadSymbols);

        _kind.Items.AddRange(["exec", "read", "write"]);
        _kind.SelectedIndex = 0;
        var add = new Button { Text = "Add", AutoSize = true };
        add.Click += (_, _) => AddBreakpoint();
        var remove = new Button { Text = "Remove", AutoSize = true };
        remove.Click += (_, _) => RemoveSelected();
        _tips.SetToolTip(add, DebugToolsModel.CpuAddTip);
        _tips.SetToolTip(remove, DebugToolsModel.CpuRemoveTip);
        _tips.SetToolTip(_kind, DebugToolsModel.CpuKindTip);
        _tips.SetToolTip(_cpu, DebugToolsModel.CpuChoiceTip);
        _tips.SetToolTip(_cond, DebugToolsModel.CpuConditionTip);
        _tips.SetToolTip(_addr, DebugToolsModel.CpuAddressTip);
        _tips.SetToolTip(_goto, DebugToolsModel.CpuGotoTip);
        _tips.SetToolTip(_after, DebugToolsModel.CpuAfterTip);
        _tips.SetToolTip(_logMsg, DebugToolsModel.CpuLogTip);
        _tips.SetToolTip(_logList, DebugToolsModel.CpuLogListTip);
        _goto.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            _viewAt = CpuDebugView.TryHex(_goto.Text, out long a) ? a : null;
            SafeRefresh();
        };
        FitHint(_addr); FitHint(_cond); FitHint(_goto); FitHint(_after); FitHint(_logMsg);
        var addRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
        addRow.Controls.AddRange([_kind, _addr, add, remove]);
        addRow.SetFlowBreak(remove, true);
        addRow.Controls.Add(_cond);
        addRow.Controls.Add(_after);
        addRow.SetFlowBreak(_after, true);
        addRow.Controls.Add(_logMsg);
        var clearLog = new Button { Text = "Clear log", AutoSize = true };
        clearLog.Click += (_, _) => { _session?.ClearLog(); SafeRefresh(); };
        _tips.SetToolTip(clearLog, DebugToolsModel.ClearLogTip);
        addRow.Controls.Add(clearLog);
        _list.Columns.Add("Breakpoint", 330);
        _list.Columns.Add("Hits", 60);
        _list.Resize += (_, _) => FitColumns();
        Tips.Columns(_list, _tips, DebugToolsModel.CpuListTip, DebugToolsModel.CpuHitsTip);
        _list.ItemChecked += (_, e) =>
        {
            if (_session == null || e.Item.Tag is not CpuBreakpoint bp) return;
            lock (Host.EmuLock) { bp.Enabled = e.Item.Checked; Hook?.Rebuild(); }
        };
        var right = new Panel { Dock = DockStyle.Right, Width = 440 };
        right.Controls.Add(_list);
        right.Controls.Add(_logList);
        right.Controls.Add(addRow);
        right.Controls.Add(_regs);
        var gotoRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 30 };
        gotoRow.Controls.Add(_goto);
        var left = new Panel { Dock = DockStyle.Fill };
        left.Controls.Add(_disasm);
        left.Controls.Add(gotoRow);
        if (_session is { Hooks.Count: > 0 })
        {
            _symbols = SourceMapLoader.LoadForRom(host.RomPath, SourceMapLoader.SystemFor(_session.Hooks[0].Cpu.Disassembler.Name));
            if (_symbols.LineCount > 0)
            {
                left.Controls.Add(_sourceTitle);
                left.Controls.Add(_source);
                _tips.SetToolTip(_source, DebugToolsModel.CpuSourceTip);
            }
        }
        Controls.Add(left);
        Controls.Add(right);
        Controls.Add(tb);
        Controls.Add(_status);
        _disasm.DoubleClick += (_, _) => ToggleAtSelection();
        _cpu.SelectedIndexChanged += (_, _) => { _viewAt = null; _listKey = ""; SafeRefresh(); };
        if (_session != null)
        {
            foreach (var h in _session.Hooks) _cpu.Items.Add(h.Cpu.Name);
            _cpu.SelectedIndex = 0;
        }
        else _status.Text = refusal ?? "No processor debugger";
        FormClosed += (_, _) => { if (_session != null) Host.CloseCpuDebug(_session); };
        Theme.Apply(this, keepFont: true);
    }

    void FitColumns()
    {
        int hits = TextRenderer.MeasureText("Hits 00000", _list.Font).Width;
        _list.Columns[1].Width = hits;
        _list.Columns[0].Width = Math.Max(80, _list.ClientSize.Width - hits - 4);
    }

    /// <summary>Makes a hint box wide enough for its hint (the theme audit checks it).</summary>
    static void FitHint(TextBox tb)
    {
        int w = TextRenderer.MeasureText(tb.PlaceholderText, tb.Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
        tb.Width = Math.Max(tb.Width, w + 24);
    }

    CpuDebugHook? Hook => _session != null && _cpu.SelectedIndex >= 0 && _cpu.SelectedIndex < _session.Hooks.Count ? _session.Hooks[_cpu.SelectedIndex] : null;

    void Continue() => _session?.Continue();

    // the selftest's handles (Program.ViewersOther.cs)
    internal int ProcessorCountForTest => _session?.Hooks.Count ?? 0;
    internal string ProcessorNameForTest => Hook?.Cpu.Name ?? "";
    internal void SelectProcessorForTest(int i) => _cpu.SelectedIndex = i;
    internal void StepIntoForTest() => Step(s => _session!.StepInto(s));
    internal string StatusForTest => _status.Text;
    internal void RunToFrameForTest() => Raster(s => _session!.RunToFrame(s));
    internal string? AddForTest(CpuBreakKind kind, string range, string cond, string after, string log)
    {
        _kind.SelectedIndex = (int)kind; _addr.Text = range; _cond.Text = cond; _after.Text = after; _logMsg.Text = log;
        return AddBreakpoint();
    }

    void Step(Action<CpuDebugHook> step)
    {
        if (_session is not { Broken: true } || Hook is not { } h) { _status.Text = DebugToolsModel.StopFirst; return; }
        _viewAt = null;
        step(h);
    }

    void Raster(Func<CpuDebugHook, bool> run)
    {
        if (_session is not { Broken: true } || Hook is not { } h) { _status.Text = DebugToolsModel.StopFirst; return; }
        if (_session.Raster == null) { _status.Text = DebugToolsModel.CpuNoRaster; return; }
        if (!run(h)) { _status.Text = CpuDebugView.NoLines; return; }
        _viewAt = null;
    }

    void RunToLine()
    {
        int line = -1;
        if (_line.Text.Trim().Length > 0 && (!int.TryParse(_line.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out line) || line < 0))
        {
            _status.Text = "The line is not a number";
            return;
        }
        Raster(s => _session!.RunToScanline(s, line));
    }

    void LoadSymbols()
    {
        if (_session is not { Hooks.Count: > 0 }) return;
        using var dlg = new OpenFileDialog { Filter = "Symbol files|*.dbg;*.elf;*.sym;*.map;*.noi;*.cdb|All files|*.*", Title = "Symbol file" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            SourceMapLoader.Load(_symbols, dlg.FileName, SourceMapLoader.SystemFor(_session.Hooks[0].Cpu.Disassembler.Name));
            _status.Text = $"Symbols: {_symbols.Symbols.Count} labels from {Path.GetFileName(dlg.FileName)}";
        }
        catch (InvalidDataException ex) { _status.Text = ex.Message; }
        catch (IOException ex) { _status.Text = ex.Message; }
        catch (UnauthorizedAccessException ex) { _status.Text = ex.Message; }
        SafeRefresh();
    }

    void RunToCursor()
    {
        if (_session == null || Hook is not { } h || _disasm.SelectedIndex < 0 || _disasm.SelectedIndex >= _lineAddr.Count) return;
        _session.RunTo(h, _lineAddr[_disasm.SelectedIndex]);
    }

    void ToggleAtSelection()
    {
        if (Hook is not { } h || _disasm.SelectedIndex < 0 || _disasm.SelectedIndex >= _lineAddr.Count) return;
        long a = _lineAddr[_disasm.SelectedIndex];
        lock (Host.EmuLock) CpuDebugView.ToggleExec(h, a);
        _listKey = "";
        SafeRefresh();
    }

    /// <summary>Adds the typed breakpoint; returns what the status line said ("Breakpoint added" or why not).</summary>
    string AddBreakpoint()
    {
        if (Hook is not { } h) return DebugToolsModel.StopFirst;
        string? error;
        lock (Host.EmuLock) error = CpuDebugView.AddTyped(h, (CpuBreakKind)_kind.SelectedIndex, _addr.Text, _cond.Text, _after.Text, _logMsg.Text);
        string said = error ?? "Breakpoint added";
        _status.Text = said;
        _listKey = "";
        SafeRefresh();
        return said;
    }

    void RemoveSelected()
    {
        if (Hook is not { } h) return;
        lock (Host.EmuLock)
            foreach (ListViewItem it in _list.SelectedItems)
                if (it.Tag is CpuBreakpoint bp) h.Remove(bp);
        _listKey = "";
        SafeRefresh();
    }

    void ToggleTrace()
    {
        if (_session == null) return;
        if (_session.Tracing)
        {
            lock (Host.EmuLock) _session.StopTrace();
            _traceBtn.Checked = false;
            _status.Text = "Trace stopped";
            return;
        }
        CpuTraceFilter? filter;
        using (var fd = new CpuTraceFilterDialog(_session, _cpu.SelectedIndex))
        {
            if (fd.ShowDialog(this) != DialogResult.OK) return;
            filter = fd.Filter;
        }
        using var dlg = new SaveFileDialog { Filter = "Trace log (*.txt)|*.txt", FileName = (Host.RomName ?? "trace") + ".trace.txt", Title = "Trace log" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            lock (Host.EmuLock) _session.StartTrace(dlg.FileName, filter);
            _traceBtn.Checked = true;
            _status.Text = "Tracing to " + Path.GetFileName(dlg.FileName);
        }
        catch (IOException ex) { _status.Text = ex.Message; }
        catch (UnauthorizedAccessException ex) { _status.Text = ex.Message; }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.F6: Continue(); return true;
            case Keys.F11: Step(s => _session!.StepInto(s)); return true;
            case Keys.F10: Step(s => _session!.StepOver(s)); return true;
            case Keys.Shift | Keys.F11: Step(s => _session!.StepOut(s)); return true;
            case Keys.F9: ToggleAtSelection(); return true;
            case Keys.F4: RunToCursor(); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void RefreshView()
    {
        if (_session == null || Hook is not { } hook) return;
        if (!ReferenceEquals(Host.CpuDebug, _session)) { BeginInvoke(Close); return; } // another game: its session ended
        var cpu = hook.Cpu;
        bool broken = _session.Broken;
        // registers: as many a row as the box is wide for
        int cell = CpuDebugView.CellWidth(cpu);
        int charW = Math.Max(1, TextRenderer.MeasureText("0000000000", _regs.Font).Width / 10);
        int perRow = Math.Max(1, (_regs.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 8) / (charW * Math.Max(1, cell)));
        string regs = CpuDebugView.Registers(cpu, perRow, "\r\n");
        if (_regs.Text != regs) _regs.Text = regs;
        // disassembly from the PC (or where the user moved it)
        long pc = cpu.Pc;
        var rows = CpuDebugView.Disassembly(hook, _viewAt ?? pc, Lines, _symbols);
        var lines = rows.Select(r => CpuDebugView.RowText(cpu, r)).ToArray();
        _lineAddr.Clear();
        _lineAddr.AddRange(rows.Select(r => r.Address));
        if (!_disasm.Items.Cast<string>().SequenceEqual(lines))
        {
            int sel = _disasm.SelectedIndex;
            _disasm.BeginUpdate();
            _disasm.Items.Clear();
            _disasm.Items.AddRange(lines);
            if (sel >= 0 && sel < Lines) _disasm.SelectedIndex = sel;
            _disasm.EndUpdate();
        }
        if (_symbols.LineCount > 0) ShowSource(_symbols.LineAt(pc, (Core as IRomMapping)?.RomOffsetOf(_cpu.SelectedIndex, pc) ?? -1));
        // breakpoints
        string key = string.Join("|", hook.Breakpoints.Select(b => b + ":" + b.Hits));
        if (key != _listKey)
        {
            _listKey = key;
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var b in hook.Breakpoints)
            {
                var it = new ListViewItem(b.ToString()) { Tag = b };
                it.SubItems.Add(b.Hits.ToString(CultureInfo.InvariantCulture));
                _list.Items.Add(it);
                it.Checked = b.Enabled; // after Add: ItemChecked sees the item with its tag
            }
            _list.EndUpdate();
        }
        if (broken && _session.StopCount != _lastStop)
        {
            _lastStop = _session.StopCount;
            if (_session.StoppedOn is { } on && !ReferenceEquals(on, hook)) _cpu.SelectedIndex = _session.Hooks.ToList().IndexOf(on);
        }
        _status.Text = CpuDebugView.Status(_session);
        if (_session.LogVersion != _logVersion)
        {
            _logVersion = _session.LogVersion;
            var log = _session.Log();
            _logList.BeginUpdate();
            _logList.Items.Clear();
            foreach (var l in log.Skip(Math.Max(0, log.Length - 200))) _logList.Items.Add(l);
            if (_logList.Items.Count > 0) _logList.TopIndex = _logList.Items.Count - 1;
            _logList.EndUpdate();
        }
    }

    /// <summary>The source pane: the lines around <paramref name="at"/> (the processor's line), marked.</summary>
    void ShowSource(SourceLocation? at)
    {
        string key = at is { } l ? l.File + ":" + l.Line : "";
        if (key == _sourceKey) return;
        _sourceKey = key;
        _source.BeginUpdate();
        _source.Items.Clear();
        if (at is not { } loc)
        {
            _sourceTitle.Text = "Source: no source line here";
        }
        else
        {
            _sourceTitle.Text = $"Source: {Path.GetFileName(loc.File)}:{loc.Line}";
            if (!_sourceFiles.TryGetValue(loc.File, out var text))
            {
                try { text = File.Exists(loc.File) && new FileInfo(loc.File).Length < 16 << 20 ? File.ReadAllLines(loc.File) : null; }
                catch (IOException) { text = null; }
                catch (UnauthorizedAccessException) { text = null; }
                _sourceFiles[loc.File] = text;
            }
            if (text == null) _source.Items.Add($"({loc.File} is not on this computer)");
            else
            {
                int first = Math.Max(1, loc.Line - 6), last = Math.Min(text.Length, loc.Line + 12);
                for (int n = first; n <= last; n++) _source.Items.Add((n == loc.Line ? "▶ " : "  ") + n.ToString(CultureInfo.InvariantCulture).PadLeft(5) + "  " + text[n - 1].Replace("\t", "    ", StringComparison.Ordinal));
                _source.SelectedIndex = loc.Line - first;
            }
        }
        _source.EndUpdate();
    }
}
