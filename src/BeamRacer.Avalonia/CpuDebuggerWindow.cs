using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using NesCore.Inspect.Cpu;
using NesCore.Inspect.Source;
using NesEmu;
using M = NesEmu.DebugToolsModel;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Debug > Debugger on the systems other than the NES, as the Windows app's CpuDebuggerForm and the Android app's Debugger tab
/// (all three on NesCore.Inspect.Cpu's <see cref="CpuDebugView"/> and the host's shared <see cref="CpuDebugSession"/>): pick a
/// processor, see its disassembly (with the labels of a symbol file beside the game) and registers, set execute, read and write
/// breakpoints with conditions, step into, over and out, run to a line, and log a trace. Keys: F6 continue, F11 step into, F10
/// step over, Shift+F11 step out, F9 toggle a breakpoint on the selected line, F4 run to it.
/// </summary>
sealed class CpuDebuggerWindow : ViewerWindow
{
    const int Lines = 40;
    readonly IAppUi _ui;
    readonly CpuDebugSession? _session;
    readonly ComboBox _cpu = new() { Width = 220 };
    readonly TextTable _disasm;
    readonly TextBox _regs = new() { IsReadOnly = true, AcceptsReturn = true, Height = 250, FontFamily = DisasmView.Mono.FontFamily, Margin = new Thickness(4) };
    readonly TextTable _list;
    readonly ComboBox _kind;
    readonly TextBox _addr, _cond, _goto, _after, _logMsg, _line;
    readonly TextBox _logList = new() { IsReadOnly = true, AcceptsReturn = true, Height = 110, FontFamily = DisasmView.Mono.FontFamily, Margin = new Thickness(4) };
    int _logVersion = -1;
    readonly ComboBox _traceCpu = new() { Width = 160 };
    readonly TextBox _traceRange, _traceCond;
    readonly TextBlock _status = new() { Margin = new Thickness(8, 4), FontFamily = DisasmView.Mono.FontFamily };
    readonly Button _trace;
    readonly TextBlock _sourceTitle = new() { Margin = new Thickness(6, 2) };
    readonly TextBox _source = new() { IsReadOnly = true, AcceptsReturn = true, Height = 190, FontFamily = DisasmView.Mono.FontFamily, Margin = new Thickness(4) };
    readonly SourceMap _symbols = new();
    readonly Dictionary<string, string[]?> _sourceFiles = new(StringComparer.OrdinalIgnoreCase);
    List<DisasmRow> _rows = [];
    List<CpuBreakpoint> _bps = [];
    string _listKey = "", _sourceKey = "";
    long? _viewAt;
    string? _message; // what the last command said, shown until the console stops again
    int _lastStop = -1;

    public CpuDebuggerWindow(EmulatorHost host, IAppUi ui) : base(host, "Debugger", 1000, 680)
    {
        _ui = ui;
        _session = host.OpenCpuDebug(out string? refusal);
        ToolTip.SetTip(_cpu, M.CpuChoiceTip);
        _trace = Btn("Trace…", M.CpuTraceTip, ToggleTrace);
        var bar = Row(_cpu, Btn("Continue", "Run on (F6).", Continue), Btn("Break", "Stop at the next instruction.", () => _session?.RequestBreak()),
            Btn("Step into", "Run one instruction of this processor (F11).", () => Step(s => _session!.StepInto(s))),
            Btn("Step over", "Run a call whole (F10).", () => Step(s => _session!.StepOver(s))),
            Btn("Step out", "Run until this subroutine returns (Shift+F11).", () => Step(s => _session!.StepOut(s))),
            Btn("Run to cursor", "Run to the selected line (F4).", RunToCursor),
            Btn("Frame", M.CpuFrameTip, () => Raster(s => _session!.RunToFrame(s))), Btn("Scanline", M.CpuScanlineTip, RunToLine),
            _line = Box(60, M.CpuLineTip, "line"), _trace,
            Btn("CDL…", M.CpuCdlTip, () => _ui.ShowTool(ToolWindow.Cdl)), Btn("Symbols…", M.CpuSymbolsTip, () => _ = LoadSymbols()));

        _disasm = new TextTable(("Disassembly", 900, "Double-click a line or press F9 to toggle a breakpoint; F4 runs to it."))
        {
            RowCount = () => _rows.Count,
            Cell = (r, _) => r < _rows.Count && Hook is { } h ? CpuDebugView.RowText(h.Cpu, _rows[r]) : "",
        };
        _disasm.Activated += ToggleAtSelection;
        _goto = Box(130, M.CpuGotoTip, "go to (hex)");
        _goto.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            _viewAt = CpuDebugView.TryHex(_goto.Text, out long a) ? a : null;
            SafeRefresh();
        };

        _kind = Choice(["exec", "read", "write"], M.CpuKindTip, 100);
        _addr = Box(160, M.CpuAddressTip, "addr[-addr] (hex)");
        _cond = Box(230, M.CpuConditionTip, "condition, e.g. A == $10");
        _after = Box(80, M.CpuAfterTip, "after n");
        _traceRange = Box(130, M.CpuTraceRangeTip, "trace first-last");
        _traceCond = Box(160, M.CpuTraceCondTip, "trace condition");
        ToolTip.SetTip(_traceCpu, M.CpuTraceCpuTip);
        _logMsg = Box(230, M.CpuLogTip, "log message (logpoint)");
        ToolTip.SetTip(_logList, M.CpuLogListTip);
        _list = new TextTable(("Breakpoint", 320, M.CpuListTip), ("Hits", 60, M.CpuHitsTip))
        {
            RowCount = () => _bps.Count,
            Cell = (r, c) => r >= _bps.Count ? "" : c == 0 ? _bps[r].ToString() ?? "" : _bps[r].Hits.ToString(CultureInfo.InvariantCulture),
            Ticked = r => r < _bps.Count && _bps[r].Enabled,
        };
        _list.TickClicked += r => { if (r < _bps.Count) { lock (Host.EmuLock) { _bps[r].Enabled = !_bps[r].Enabled; Hook?.Rebuild(); } _listKey = ""; SafeRefresh(); } };
        _list.DeletePressed += RemoveSelected;

        var right = new DockPanel { Width = 450 };
        var addRows = new StackPanel();
        addRows.Children.Add(Row(_kind, _addr, Btn("Add", M.CpuAddTip, AddBreakpoint), Btn("Remove", M.CpuRemoveTip, RemoveSelected)));
        addRows.Children.Add(Row(_cond, _after));
        addRows.Children.Add(Row(_logMsg, Btn("Clear log", M.ClearLogTip, () => { _session?.ClearLog(); SafeRefresh(); })));
        addRows.Children.Add(Row(_traceCpu, _traceRange, _traceCond));
        DockPanel.SetDock(_regs, Dock.Top);
        DockPanel.SetDock(addRows, Dock.Top);
        DockPanel.SetDock(_logList, Dock.Bottom);
        right.Children.Add(_regs);
        right.Children.Add(addRows);
        right.Children.Add(_logList);
        right.Children.Add(_list);

        var left = new DockPanel();
        var gotoRow = Row(_goto);
        DockPanel.SetDock(gotoRow, Dock.Top);
        left.Children.Add(gotoRow);
        if (_session is { Hooks.Count: > 0 })
        {
            _symbols = SourceMapLoader.LoadForRom(host.RomPath, SourceMapLoader.SystemFor(_session.Hooks[0].Cpu.Disassembler.Name));
            if (_symbols.LineCount > 0)
            {
                ToolTip.SetTip(_source, M.CpuSourceTip);
                DockPanel.SetDock(_source, Dock.Bottom);
                DockPanel.SetDock(_sourceTitle, Dock.Bottom);
                left.Children.Add(_source);
                left.Children.Add(_sourceTitle);
            }
        }
        left.Children.Add(_disasm);

        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        DockPanel.SetDock(right, Dock.Right);
        dock.Children.Add(bar);
        dock.Children.Add(_status);
        dock.Children.Add(right);
        dock.Children.Add(left);
        Content = dock;

        _cpu.SelectionChanged += (_, _) => { _viewAt = null; _listKey = ""; SafeRefresh(); };
        if (_session != null)
        {
            _cpu.ItemsSource = _session.Hooks.Select(h => h.Cpu.Name).ToList();
            _cpu.SelectedIndex = 0;
            _traceCpu.ItemsSource = new[] { "Trace every processor" }.Concat(_session.Hooks.Select(h => "Trace " + h.Cpu.Name)).ToList();
            _traceCpu.SelectedIndex = 0;
        }
        else _status.Text = refusal ?? "No processor debugger";
        KeyDown += OnKey;
        Closed += (_, _) => { if (_session != null) Host.CloseCpuDebug(_session); };
    }

    CpuDebugHook? Hook => _session != null && _cpu.SelectedIndex >= 0 && _cpu.SelectedIndex < _session.Hooks.Count ? _session.Hooks[_cpu.SelectedIndex] : null;

    void Continue() => _session?.Continue();

    void Step(Action<CpuDebugHook> step)
    {
        if (_session is not { Broken: true } || Hook is not { } h) { _message = M.StopFirst; _status.Text = _message; return; }
        _viewAt = null;
        step(h);
    }

    long? SelectedAddress => _disasm.SelectedRows is [int r, ..] && r < _rows.Count ? _rows[r].Address : null;

    void RunToCursor()
    {
        if (_session != null && Hook is { } h && SelectedAddress is long a) _session.RunTo(h, a);
    }

    void ToggleAtSelection()
    {
        if (Hook is not { } h || SelectedAddress is not long a) return;
        lock (Host.EmuLock) CpuDebugView.ToggleExec(h, a);
        _listKey = "";
        SafeRefresh();
    }

    void AddBreakpoint()
    {
        if (Hook is not { } h) return;
        string? error;
        lock (Host.EmuLock) error = CpuDebugView.AddTyped(h, (CpuBreakKind)Math.Max(0, _kind.SelectedIndex), _addr.Text, _cond.Text, _after.Text, _logMsg.Text);
        _message = error ?? "Breakpoint added";
        _status.Text = _message;
        _listKey = "";
        SafeRefresh();
    }

    void Raster(Func<CpuDebugHook, bool> run)
    {
        if (_session is not { Broken: true } || Hook is not { } h) { _message = M.StopFirst; _status.Text = _message; return; }
        if (_session.Raster == null) { _message = M.CpuNoRaster; _status.Text = _message; return; }
        if (!run(h)) { _message = CpuDebugView.NoLines; _status.Text = _message; return; }
        _viewAt = null;
    }

    void RunToLine()
    {
        int line = -1;
        string t = (_line.Text ?? "").Trim();
        if (t.Length > 0 && (!int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out line) || line < 0))
        {
            _message = "The line is not a number";
            _status.Text = _message;
            return;
        }
        Raster(s => _session!.RunToScanline(s, line));
    }

    async Task LoadSymbols()
    {
        if (_session is not { Hooks.Count: > 0 }) return;
        var path = await _ui.PickFile("Symbol file", [("Symbol files", ["*.dbg", "*.elf", "*.sym", "*.map", "*.noi", "*.cdb"]), ("All files", ["*.*"])], null).ConfigureAwait(true);
        if (path != null) LoadSymbolsFrom(path);
    }

    /// <summary>Adds the labels of <paramref name="path"/> (the selftest's way past the dialog).</summary>
    internal void LoadSymbolsFrom(string path)
    {
        if (_session is not { Hooks.Count: > 0 }) return;
        try
        {
            SourceMapLoader.Load(_symbols, path, SourceMapLoader.SystemFor(_session.Hooks[0].Cpu.Disassembler.Name));
            _message = $"Symbols: {_symbols.Symbols.Count} labels from {Path.GetFileName(path)}";
        }
        catch (InvalidDataException ex) { _message = ex.Message; }
        catch (IOException ex) { _message = ex.Message; }
        catch (UnauthorizedAccessException ex) { _message = ex.Message; }
        _status.Text = _message;
        SafeRefresh();
    }

    void RemoveSelected()
    {
        if (Hook is not { } h) return;
        var sel = _list.SelectedRows.Where(r => r < _bps.Count).Select(r => _bps[r]).ToList();
        lock (Host.EmuLock) foreach (var b in sel) h.Remove(b);
        _listKey = "";
        SafeRefresh();
    }

    async void ToggleTrace()
    {
        if (_session == null) return;
        if (_session.Tracing)
        {
            lock (Host.EmuLock) _session.StopTrace();
            _message = "Trace stopped";
            _status.Text = _message;
            return;
        }
        var path = await _ui.PickSaveFile("Trace log", ("Trace log (*.txt)", ["*.txt"]), (Host.RomName ?? "trace") + ".trace.txt").ConfigureAwait(true);
        if (path != null) StartTrace(path);
    }

    /// <summary>Starts the trace into <paramref name="path"/> (the selftest's way past the save dialog).</summary>
    internal void StartTrace(string path)
    {
        if (_session == null) return;
        try
        {
            var filter = CpuTraceFilter.Parse(Math.Max(0, _traceCpu.SelectedIndex) - 1, _traceRange.Text, _traceCond.Text);
            lock (Host.EmuLock) _session.StartTrace(path, filter);
            _message = "Tracing " + (_session.TraceFilter?.Describe(_session.Hooks.Select(h => h.Cpu).ToList()) ?? "everything") + " to " + Path.GetFileName(path);
        }
        catch (FormatException ex) { _message = ex.Message; }
        catch (IOException ex) { _message = ex.Message; }
        catch (UnauthorizedAccessException ex) { _message = ex.Message; }
        _status.Text = _message;
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        bool shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        switch (e.Key)
        {
            case Key.F6: Continue(); break;
            case Key.F11 when shift: Step(s => _session!.StepOut(s)); break;
            case Key.F11: Step(s => _session!.StepInto(s)); break;
            case Key.F10: Step(s => _session!.StepOver(s)); break;
            case Key.F9: ToggleAtSelection(); break;
            case Key.F4: RunToCursor(); break;
            default: return;
        }
        e.Handled = true;
    }

    protected override void RefreshView()
    {
        if (_session == null || Hook is not { } hook) return;
        if (!ReferenceEquals(Host.CpuDebug, _session)) { Avalonia.Threading.Dispatcher.UIThread.Post(Close); return; } // another game ended it
        var cpu = hook.Cpu;
        int perRow = Math.Max(1, (int)((_regs.Bounds.Width > 0 ? _regs.Bounds.Width : 440) - 24) / (8 * Math.Max(1, CpuDebugView.CellWidth(cpu))));
        string regs = CpuDebugView.Registers(cpu, perRow);
        if (_regs.Text != regs) _regs.Text = regs;
        long pc = cpu.Pc;
        _rows = CpuDebugView.Disassembly(hook, _viewAt ?? pc, Lines, _symbols);
        _disasm.Refresh();
        if (_symbols.LineCount > 0) ShowSource(_symbols.LineAt(pc, (Host.Core as IRomMapping)?.RomOffsetOf(_cpu.SelectedIndex, pc) ?? -1));
        string key = "#" + string.Join("|", hook.Breakpoints.Select(b => b + ":" + b.Hits + b.Enabled)); // never "", the reset value
        if (key != _listKey) { _listKey = key; _bps = [.. hook.Breakpoints]; _list.Refresh(); }
        if (_session.Broken && _session.StopCount != _lastStop)
        {
            _lastStop = _session.StopCount;
            _message = null;
            if (_session.StoppedOn is { } on && !ReferenceEquals(on, hook)) _cpu.SelectedIndex = _session.Hooks.ToList().IndexOf(on);
        }
        if (_session.LogVersion != _logVersion)
        {
            _logVersion = _session.LogVersion;
            var log = _session.Log();
            _logList.Text = string.Join("\n", log.Skip(Math.Max(0, log.Length - 200)));
            _logList.CaretIndex = _logList.Text.Length;
        }
        string st = _message ?? CpuDebugView.Status(_session);
        if (_status.Text != st) _status.Text = st;
    }

    void ShowSource(SourceLocation? at)
    {
        string key = at is { } l ? l.File + ":" + l.Line : "";
        if (key == _sourceKey) return;
        _sourceKey = key;
        if (at is not { } loc) { _sourceTitle.Text = "Source: no source line here"; _source.Text = ""; return; }
        _sourceTitle.Text = $"Source: {Path.GetFileName(loc.File)}:{loc.Line}";
        if (!_sourceFiles.TryGetValue(loc.File, out var text))
        {
            try { text = File.Exists(loc.File) && new FileInfo(loc.File).Length < 16 << 20 ? File.ReadAllLines(loc.File) : null; }
            catch (IOException) { text = null; }
            catch (UnauthorizedAccessException) { text = null; }
            _sourceFiles[loc.File] = text;
        }
        if (text == null) { _source.Text = $"({loc.File} is not on this computer)"; return; }
        int first = Math.Max(1, loc.Line - 6), last = Math.Min(text.Length, loc.Line + 12);
        _source.Text = string.Join("\n", Enumerable.Range(first, Math.Max(0, last - first + 1))
            .Select(n => (n == loc.Line ? "▶ " : "  ") + n.ToString(CultureInfo.InvariantCulture).PadLeft(5) + "  " + text[n - 1].Replace("\t", "    ", StringComparison.Ordinal)));
    }

    // ---- the selftest's handles
    internal CpuDebugSession? Session => _session;
    internal int ProcessorCount => _session?.Hooks.Count ?? 0;
    internal string ProcessorName => Hook?.Cpu.Name ?? "";
    internal void SelectProcessor(int i) => _cpu.SelectedIndex = i;
    internal void StepInto() => Step(s => _session!.StepInto(s));
    internal string RegistersText => _regs.Text ?? "";
    internal IReadOnlyList<DisasmRow> Rows => _rows;
    internal IReadOnlyList<CpuBreakpoint> Breakpoints => _bps;
    internal string StatusText => _status.Text ?? "";
    internal void TestAdd(int kind, string address, string condition, string after = "", string log = "")
    {
        _kind.SelectedIndex = kind;
        _addr.Text = address;
        _cond.Text = condition;
        _after.Text = after;
        _logMsg.Text = log;
        AddBreakpoint();
    }
    internal string LogText => _logList.Text ?? "";
    internal void TestTraceFilter(int cpu, string range, string condition) { _traceCpu.SelectedIndex = cpu + 1; _traceRange.Text = range; _traceCond.Text = condition; }
    internal void TestRunToFrame() => Raster(s => _session!.RunToFrame(s));
    internal void TestToggleRow(int row) { _disasm.Select(row); ToggleAtSelection(); }
    internal void TestRemoveRow(int row) { _list.Select(row); RemoveSelected(); }
}
