using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using NesCore;
using NesEmu;
using NesEmu.Viewers;
using M = NesEmu.DebugToolsModel;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Debug > Debugger on the NES, as the Windows app's DebuggerForm: the disassembly with a breakpoint margin and labels, the
/// registers and flags (changed while stopped), the stack, the beam's place, the breakpoint and watchpoint list with
/// conditions, hit counts and logpoints, the logpoint log, NMI / IRQ / BRK stops, a trace file and symbol files. Keys: F6
/// continue, F10 step over, F11 step into, Shift+F11 step out, F9 toggle a breakpoint, F4 run to the selected line. Every
/// change to the debugger is made under the emulation lock (the shared <see cref="DebuggerHub"/> debugger).
/// </summary>
sealed class NesDebuggerWindow : ViewerWindow
{
    readonly IAppUi _ui;
    readonly Debugger _dbg;
    readonly DisasmView _view;
    readonly TextBlock _status = new() { Margin = new Thickness(8, 4), FontFamily = DisasmView.Mono.FontFamily };
    readonly TextBox _pc, _a, _x, _y, _sp;
    readonly CheckBox[] _flags = new CheckBox[8];
    readonly TextBlock _beam = new() { FontFamily = DisasmView.Mono.FontFamily, Margin = new Thickness(6, 4) };
    readonly TextBox _stack = new() { IsReadOnly = true, AcceptsReturn = true, Height = 70, FontFamily = DisasmView.Mono.FontFamily, Margin = new Thickness(4) };
    readonly TextTable _list;
    readonly TextBox _log = new() { IsReadOnly = true, AcceptsReturn = true, Height = 90, FontFamily = DisasmView.Mono.FontFamily, Margin = new Thickness(4) };
    readonly TextBox _goto, _addAddr;
    readonly CheckBox _wr, _ww;
    readonly ToggleButton _nmi = new() { Content = "NMI" }, _irq = new() { Content = "IRQ" }, _brk = new() { Content = "BRK" };
    readonly Button _trace;
    List<BreakItem> _items = [];
    string _listKey = "";
    int _logVersion = -1, _lastStop = -1;
    bool _lastBroken, _updating;

    public NesDebuggerWindow(EmulatorHost host, IAppUi ui) : base(host, "Debugger", 1080, 740)
    {
        _ui = ui;
        _dbg = DebuggerHub.Acquire(host);
        _view = new DisasmView(host.Nes, _dbg);
        ToolTip.SetTip(_view, M.DisasmTip);
        _view.MarginToggled += a => Do(() => _dbg.ToggleBreakpoint(a));
        _view.ContextMenu = ViewMenu();

        _trace = Btn("Trace…", M.TraceTip, ToggleTrace);
        var symbols = new Button { Content = "Symbols" };
        ToolTip.SetTip(symbols, "Load, reload, save or clear the labels the disassembly shows.");
        symbols.Flyout = SymbolsMenu();
        foreach (var (t, tip, on) in new[] { (_nmi, M.NmiTip, _dbg.BreakOnNmi), (_irq, M.IrqTip, _dbg.BreakOnIrq), (_brk, M.BrkTip, _dbg.BreakOnBrk) })
        {
            t.IsChecked = on;
            t.Margin = new Thickness(0, 0, 4, 0);
            ToolTip.SetTip(t, tip);
            t.IsCheckedChanged += (_, _) => Do(() => { _dbg.BreakOnNmi = _nmi.IsChecked == true; _dbg.BreakOnIrq = _irq.IsChecked == true; _dbg.BreakOnBrk = _brk.IsChecked == true; });
        }
        var bar = Row(Btn("Continue", "Run on (F6).", Continue), Btn("Break", "Stop at the next instruction.", BreakNow),
            Btn("Step into", "Run one instruction (F11).", () => Cmd(_dbg.StepInto)), Btn("Step over", "Run a subroutine call whole (F10).", () => Cmd(_dbg.StepOver)),
            Btn("Step out", "Run until this subroutine returns (Shift+F11).", () => Cmd(_dbg.StepOut)), Btn("Run to cursor", "Run to the selected line (F4).", RunToCursor),
            Btn("Scanline", "Run to the next scanline.", () => Cmd(_dbg.StepScanline)), Btn("Frame", "Run to the next frame.", () => Cmd(_dbg.StepFrame)),
            _nmi, _irq, _brk, _trace, symbols, Btn("CDL…", "Open the code/data logger.", () => _ui.ShowTool(ToolWindow.Cdl)));

        _goto = Box(140, M.GotoTip, "label or $addr");
        _goto.KeyDown += (_, e) => { if (e.Key == Key.Enter) { DoGoto(); e.Handled = true; } };
        var gotoRow = Row(Lbl("Go to"), _goto, Btn("Go", M.GoTip, DoGoto), Btn("To PC", M.ToPcTip, () => _view.CenterOn(Host.Nes.Cpu.PC, true)));

        TextBox Reg(string name) { var t = Box(56, M.RegisterTip); t.MaxLength = 4; t.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyRegs(); e.Handled = true; } }; t.Name = name; return t; }
        _pc = Reg("PC"); _sp = Reg("SP"); _a = Reg("A"); _x = Reg("X"); _y = Reg("Y");
        var regs = new StackPanel { Margin = new Thickness(4) };
        regs.Children.Add(Row(Lbl("PC"), _pc, Lbl("SP"), _sp));
        regs.Children.Add(Row(Lbl("A"), _a, Lbl("X"), _x, Lbl("Y"), _y));
        var flagRow = Row();
        const string names = "NV-BDIZC";
        for (int i = 0; i < 8; i++)
        {
            int bit = 7 - i;
            var cb = Tick(names[i].ToString(), M.FlagTips[i]);
            cb.Margin = new Thickness(0, 0, 10, 0);
            cb.IsCheckedChanged += (_, _) => { if (!_updating) Do(() => Host.Nes.Cpu.P = (byte)((Host.Nes.Cpu.P & ~(1 << bit)) | (cb.IsChecked == true ? 1 << bit : 0))); };
            _flags[bit] = cb;
            flagRow.Children.Add(cb);
        }
        regs.Children.Add(flagRow);
        ToolTip.SetTip(_stack, M.StackTip);

        _list = new TextTable([.. M.BreakColumns.Select((c, i) => (c.Header, i switch { 0 => 80.0, 1 => 120.0, 2 => 46.0, 3 => 120.0, _ => 50.0 }, c.Tip))])
        {
            RowCount = () => _items.Count,
            Cell = (r, c) => r < _items.Count ? M.BreakRow(_dbg, _items[r])[c] : "",
            Ticked = r => r < _items.Count && _items[r].Enabled,
            Height = 170,
        };
        _list.TickClicked += r => { if (r < _items.Count) Do(() => { _items[r].Enabled = !_items[r].Enabled; _dbg.Rebuild(); }); };
        _list.DeletePressed += RemoveSelected;
        _list.Activated += () => { if (Selected is Breakpoint b) _view.CenterOn(b.Address, true); };
        _list.ContextMenu = ListMenu();
        _addAddr = Box(170, M.AddAddressTip, "addr[-addr] or label");
        _wr = Tick("R", M.WatchReadTip);
        _ww = Tick("W", M.WatchWriteTip);
        _ww.IsChecked = true;
        var addRow = new StackPanel();
        addRow.Children.Add(Row(_addAddr, _wr, _ww));
        addRow.Children.Add(Row(Btn("+BP", M.AddBreakTip, AddBreak), Btn("+Watch", M.AddWatchTip, AddWatch), Btn("Remove", M.RemoveTip, RemoveSelected)));
        var logHead = Row(Lbl("Log"), Btn("Clear", M.ClearLogTip, () => { _dbg.ClearLog(); _logVersion = -1; SafeRefresh(); }));

        var right = new StackPanel { Width = 450 };
        right.Children.Add(regs);
        right.Children.Add(_beam);
        right.Children.Add(new TextBlock { Text = "Stack ($0100+SP)", Margin = new Thickness(6, 4, 0, 0) });
        right.Children.Add(_stack);
        right.Children.Add(new TextBlock { Text = "Breakpoints / watchpoints", Margin = new Thickness(6, 4, 0, 0) });
        right.Children.Add(_list);
        right.Children.Add(addRow);
        right.Children.Add(logHead);
        right.Children.Add(_log);

        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        DockPanel.SetDock(right, Dock.Right);
        DockPanel.SetDock(gotoRow, Dock.Top);
        var scroller = new ScrollViewer { Content = right, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        DockPanel.SetDock(scroller, Dock.Right);
        dock.Children.Add(bar);
        dock.Children.Add(_status);
        dock.Children.Add(scroller);
        dock.Children.Add(gotoRow);
        dock.Children.Add(_view);
        Content = dock;
        KeyDown += OnKey;
        Closed += (_, _) => DebuggerHub.Release(host);
    }

    BreakItem? Selected => _list.SelectedRows is [int r, ..] && r < _items.Count ? _items[r] : null;

    /// <summary>Runs a debugger change under the emulation lock, then shows it.</summary>
    void Do(Action a) { lock (Host.EmuLock) a(); SafeRefresh(); }

    void Cmd(Action resume)
    {
        lock (Host.EmuLock) { if (!_dbg.Broken) _dbg.BreakNow("Paused"); resume(); }
        if (Host.Paused) Host.StepFrame(); // the game is paused: one pass runs the step
    }

    void Continue() { lock (Host.EmuLock) if (_dbg.Broken) _dbg.Continue(); }

    void BreakNow()
    {
        if (Host.Paused) lock (Host.EmuLock) _dbg.BreakNow("Paused");
        else _dbg.RequestBreak();
    }

    ushort SelectedAddress => _view.Selected >= 0 ? (ushort)_view.Selected : Host.Nes.Cpu.PC;

    void RunToCursor() { ushort a = SelectedAddress; Cmd(() => _dbg.RunToCursor(a)); }

    void DoGoto()
    {
        if (_dbg.TryParseAddress(_goto.Text ?? "", out ushort a)) _view.CenterOn(a, false, true);
        else _status.Text = "Unknown label / address: " + _goto.Text;
    }

    void AddBreak() { if (M.TryRange(_dbg, _addAddr.Text, out var s, out _)) Do(() => _dbg.AddBreakpoint(s)); else _status.Text = "Not an address or label: " + _addAddr.Text; }

    void AddWatch()
    {
        if (!M.TryRange(_dbg, _addAddr.Text, out var s, out var e)) { _status.Text = "Not an address or range: " + _addAddr.Text; return; }
        if (_wr.IsChecked != true && _ww.IsChecked != true) { _status.Text = "Tick R, W or both for a watch"; return; }
        Do(() => _dbg.AddWatchpoint(s, e, _wr.IsChecked == true, _ww.IsChecked == true));
    }

    void RemoveSelected()
    {
        var sel = _list.SelectedRows.Where(r => r < _items.Count).Select(r => _items[r]).ToList();
        Do(() =>
        {
            foreach (var it in sel)
                if (it is Breakpoint b) _dbg.RemoveBreakpoint(b.Address);
                else if (it is Watchpoint w) _dbg.RemoveWatchpoint(w);
        });
    }

    ContextMenu ViewMenu()
    {
        var m = new ContextMenu();
        void Add(string text, Action act) { var i = new MenuItem { Header = text }; i.Click += (_, _) => act(); m.Items.Add(i); }
        Add("Toggle breakpoint (F9)", () => { var a = SelectedAddress; Do(() => _dbg.ToggleBreakpoint(a)); });
        Add("Breakpoint properties (condition / hit count / logpoint)…", () => { var a = SelectedAddress; BreakItem b; lock (Host.EmuLock) b = _dbg.FindBreakpoint(a) ?? _dbg.AddBreakpoint(a); _ = EditBreakItem(b); });
        Add("Run to here (F4)", RunToCursor);
        Add("Set PC here", () => { var a = SelectedAddress; if (_dbg.Broken) { Do(() => Host.Nes.Cpu.PC = a); _lastStop = -1; } });
        m.Items.Add(new Separator());
        Add("Add / edit label…", () => _ = EditLabel(SelectedAddress));
        Add("Remove label", () => { var a = SelectedAddress; Do(() => _dbg.Symbols.Remove(a)); SaveLabels(); });
        m.Items.Add(new Separator());
        Add("Copy address", () => _ = Clipboard?.SetTextAsync("$" + SelectedAddress.ToString("X4", CultureInfo.InvariantCulture)));
        m.Opening += (_, _) => { if (_view.Selected < 0) _view.Selected = Host.Nes.Cpu.PC; };
        return m;
    }

    ContextMenu ListMenu()
    {
        var m = new ContextMenu();
        void Add(string text, Action act) { var i = new MenuItem { Header = text }; i.Click += (_, _) => act(); m.Items.Add(i); }
        Add("Properties (condition, hit count, logpoint)…", () => { if (Selected is { } b) _ = EditBreakItem(b); });
        Add("Reset hit counts", () => Do(_dbg.ResetHitCounts));
        Add("Remove", RemoveSelected);
        return m;
    }

    MenuFlyout SymbolsMenu()
    {
        var f = new MenuFlyout();
        void Add(string text, Action act) { var i = new MenuItem { Header = text }; i.Click += (_, _) => act(); f.Items.Add(i); }
        Add("Load symbol file (.dbg .nl .mlb .labels)…", () => _ = LoadSymbolFile());
        Add("Reload symbol files next to the ROM", () => Do(() => { _dbg.Symbols.Clear(); if (Host.RomPath != null) _dbg.Symbols.LoadForRom(Host.RomPath); }));
        Add("Save user labels", SaveLabels);
        Add("Clear all symbols", () => Do(() => _dbg.Symbols.Clear()));
        return f;
    }

    async Task EditLabel(ushort addr)
    {
        var cur = _dbg.Symbols.Find(addr);
        var r = await Dialogs.Fields(this, $"Label at ${addr:X4}", ("Name (empty = remove)", cur?.Name ?? ""), ("Comment", cur?.Comment ?? "")).ConfigureAwait(true);
        if (r == null) return;
        string name = r[0].Trim().Replace(' ', '_').Replace(':', '_');
        Do(() => { if (name.Length == 0) _dbg.Symbols.Remove(addr); else _dbg.Symbols.Add(addr, name, r[1].Trim()); });
        SaveLabels();
    }

    /// <summary>The properties dialog: condition, hit count and logpoint message.</summary>
    internal async Task EditBreakItem(BreakItem item)
    {
        var r = await Dialogs.Fields(this, "Breakpoint properties", ("Condition (e.g. A == $10 && X > 3)", item.Condition),
            ("Break after N hits (0 = always)", item.BreakAfter.ToString(CultureInfo.InvariantCulture)), ("Log message (logpoint, no break)", item.LogMessage)).ConfigureAwait(true);
        if (r == null) return;
        _status.Text = SetProperties(item, r[0], r[1], r[2]) ?? _status.Text;
        _listKey = "";
        SafeRefresh();
    }

    /// <summary>Sets a breakpoint's condition, hit count and log message; the expression error, or null.</summary>
    internal string? SetProperties(BreakItem item, string condition, string after, string log)
    {
        try
        {
            lock (Host.EmuLock)
            {
                _dbg.SetCondition(item, condition);
                _dbg.SetLogMessage(item, log);
                item.BreakAfter = int.TryParse(after, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > 0 ? n : 0;
                item.HitCount = 0;
            }
            return null;
        }
        catch (ExprException ex) { return "Expression error: " + ex.Message; }
    }

    void SaveLabels()
    {
        try { _dbg.Symbols.SaveUser(); }
        catch (IOException ex) { _status.Text = "Could not save labels: " + ex.Message; }
        catch (UnauthorizedAccessException ex) { _status.Text = "Could not save labels: " + ex.Message; }
    }

    async Task LoadSymbolFile()
    {
        var path = await _ui.PickFile("Symbol file", [("Symbol files", ["*.dbg", "*.nl", "*.mlb", "*.labels"]), ("All files", ["*.*"])], null).ConfigureAwait(true);
        if (path == null) return;
        try { int n; lock (Host.EmuLock) n = _dbg.Symbols.LoadFile(path); _status.Text = $"Loaded {n} symbols"; }
        catch (IOException ex) { _status.Text = ex.Message; }
        catch (UnauthorizedAccessException ex) { _status.Text = ex.Message; }
        catch (FormatException ex) { _status.Text = ex.Message; }
    }

    async void ToggleTrace()
    {
        if (_dbg.Tracing) { Do(_dbg.StopTrace); return; }
        var path = await _ui.PickSaveFile("Trace log", ("Trace log (*.log)", ["*.log"]), Host.RomName + ".trace.log").ConfigureAwait(true);
        if (path == null) return;
        StartTrace(path);
    }

    /// <summary>Starts the trace into <paramref name="path"/> (the selftest's way past the save dialog).</summary>
    internal void StartTrace(string path)
    {
        try { Do(() => _dbg.StartTrace(path)); }
        catch (IOException ex) { _status.Text = ex.Message; }
        catch (UnauthorizedAccessException ex) { _status.Text = ex.Message; }
    }

    void ApplyRegs()
    {
        if (!_dbg.Broken) return;
        static bool Hex(string? s, out int v) => int.TryParse((s ?? "").Trim().TrimStart('$'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v) && v is >= 0 and <= 0xFFFF;
        lock (Host.EmuLock)
        {
            var c = Host.Nes.Cpu;
            if (Hex(_pc.Text, out int v)) c.PC = (ushort)v;
            if (Hex(_a.Text, out v) && v < 256) c.A = (byte)v;
            if (Hex(_x.Text, out v) && v < 256) c.X = (byte)v;
            if (Hex(_y.Text, out v) && v < 256) c.Y = (byte)v;
            if (Hex(_sp.Text, out v) && v < 256) c.SP = (byte)v;
        }
        _lastStop = -1;
        SafeRefresh();
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        bool shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        switch (e.Key)
        {
            case Key.F6: Continue(); break;
            case Key.F10: Cmd(_dbg.StepOver); break;
            case Key.F11 when shift: Cmd(_dbg.StepOut); break;
            case Key.F11: Cmd(_dbg.StepInto); break;
            case Key.F4: RunToCursor(); break;
            case Key.F9: { var a = SelectedAddress; Do(() => _dbg.ToggleBreakpoint(a)); break; }
            default: return;
        }
        e.Handled = true;
    }

    protected override void RefreshView()
    {
        var nes = Host.Nes;
        bool broken = _dbg.Broken;
        var c = nes.Cpu;
        _view.Stopped = broken;
        _view.Pc = c.PC;
        if (broken && (_lastStop != _dbg.StopCount || !_lastBroken))
        {
            _lastStop = _dbg.StopCount;
            if (!_view.ShowsAddress(c.PC)) _view.CenterOn(c.PC, false);
            _view.Selected = c.PC;
        }
        _lastBroken = broken;
        _updating = true;
        try
        {
            if (broken)
            {
                static void Set(TextBox t, string s) { if (!t.IsFocused && t.Text != s) t.Text = s; }
                Set(_pc, c.PC.ToString("X4", CultureInfo.InvariantCulture)); Set(_a, c.A.ToString("X2", CultureInfo.InvariantCulture));
                Set(_x, c.X.ToString("X2", CultureInfo.InvariantCulture)); Set(_y, c.Y.ToString("X2", CultureInfo.InvariantCulture));
                Set(_sp, c.SP.ToString("X2", CultureInfo.InvariantCulture));
                for (int i = 0; i < 8; i++) _flags[i].IsChecked = (c.P & (1 << i)) != 0;
            }
            foreach (var t in new[] { _pc, _a, _x, _y, _sp }) t.IsReadOnly = !broken;
            foreach (var f in _flags) f.IsEnabled = broken;
        }
        finally { _updating = false; }
        _beam.Text = M.Beam(nes);
        string stack = M.Stack(nes);
        if (_stack.Text != stack) _stack.Text = stack;
        string key = string.Join("|", M.BreakItems(_dbg).Select(i => string.Join(",", M.BreakRow(_dbg, i)) + i.Enabled)) + "S" + _dbg.Symbols.Version;
        if (key != _listKey) { _listKey = key; _items = M.BreakItems(_dbg); _list.Refresh(); }
        if (_logVersion != _dbg.LogVersion)
        {
            _logVersion = _dbg.LogVersion;
            var ll = _dbg.LogSnapshot();
            _log.Text = string.Join("\n", ll.Skip(Math.Max(0, ll.Length - 200)));
            _log.CaretIndex = _log.Text.Length;
        }
        _trace.Content = _dbg.Tracing ? "Stop trace" : "Trace…";
        string st = M.DebuggerStatus(Host, _dbg, _view.Selected);
        if (_status.Text != st) _status.Text = st;
        _view.InvalidateVisual();
    }

    // ---- the selftest's handles
    internal Debugger Debugger => _dbg;
    internal DisasmView View => _view;
    internal TextTable List => _list;
    internal string StatusText => _status.Text ?? "";
    internal string StackText => _stack.Text ?? "";
    internal string LogText => _log.Text ?? "";
    internal void TestCommand(string what)
    {
        switch (what)
        {
            case "break": BreakNow(); break;
            case "continue": Continue(); break;
            case "into": Cmd(_dbg.StepInto); break;
            case "over": Cmd(_dbg.StepOver); break;
            case "frame": Cmd(_dbg.StepFrame); break;
        }
    }
    internal void TestAdd(string address, bool watch)
    {
        _addAddr.Text = address;
        if (watch) AddWatch(); else AddBreak();
    }
    internal void TestRemoveRow(int row) { _list.Select(row); RemoveSelected(); }
    internal void TestTickRow(int row) => Do(() => { _items[row].Enabled = !_items[row].Enabled; _dbg.Rebuild(); });
    internal void TestSetRegister(string name, string hex)
    {
        var box = new[] { _pc, _a, _x, _y, _sp }.First(t => t.Name == name);
        box.Text = hex;
        ApplyRegs();
    }
    internal void TestGoto(string text) { _goto.Text = text; DoGoto(); }
}

/// <summary>
/// The NES debugger's disassembly: a breakpoint margin (click to toggle), the address, the bytes and the instruction with the
/// labels as headers above their lines; the processor's line tinted (amber while stopped), the selected line marked; the wheel,
/// the arrow keys and Page Up / Page Down scroll.
/// </summary>
sealed class DisasmView : Control
{
    internal static readonly Typeface Mono = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");
    const double LineH = 18, MarginW = 22, FontSize = 13;
    readonly Nes _nes;
    readonly Debugger _dbg;
    readonly List<(ushort Addr, int Len, bool IsLabel)> _lines = [];
    static IBrush B(uint c) => new SolidColorBrush(Color.FromUInt32(c));
    static readonly IBrush VoidB = B(Brand.Void), NightB = B(Brand.Night), InkB = B(Brand.Ink), DimB = B(Brand.Dim), CyanB = B(Brand.Cyan),
        GreenB = B(Brand.Green), CurB = B(Brand.Mix(Brand.Raised, Brand.Amber, 0.35f)), RunB = B(Brand.Raised), SelB = B(Brand.Mix(Brand.Raised, Brand.Rim, 0.6f));

    public DisasmView(Nes nes, Debugger dbg)
    {
        _nes = nes;
        _dbg = dbg;
        Focusable = true;
        ClipToBounds = true;
    }

    public ushort TopAddr { get; set; }
    public ushort Pc { get; set; }
    public bool Stopped { get; set; }
    public int Selected { get; set; } = -1;
    public event Action<ushort>? MarginToggled;

    /// <summary>The instruction addresses drawn last (the selftest reads them).</summary>
    public IEnumerable<ushort> Shown => _lines.Where(l => !l.IsLabel).Select(l => l.Addr);

    public bool ShowsAddress(ushort a) => _lines.Any(l => !l.IsLabel && l.Addr == a);

    /// <summary>Scrolls so that <paramref name="addr"/> shows a few lines below the top.</summary>
    public void CenterOn(ushort addr, bool select, bool force = false)
    {
        TopAddr = M.StartAbove(_dbg, addr);
        if (select || force) Selected = addr;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        int n = Math.Max(1, (int)Math.Abs(e.Delta.Y)) * 3;
        for (int i = 0; i < n; i++) TopAddr = e.Delta.Y > 0 ? M.Previous(_dbg, TopAddr) : (ushort)(TopAddr + M.Length(_dbg, TopAddr));
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var ins = _lines.Where(l => !l.IsLabel).ToList();
        int idx = ins.FindIndex(l => l.Addr == Selected);
        switch (e.Key)
        {
            case Key.Down:
                if (idx >= 0 && idx + 1 < ins.Count) Selected = ins[idx + 1].Addr;
                if (idx + 2 >= ins.Count) TopAddr = (ushort)(TopAddr + M.Length(_dbg, TopAddr));
                break;
            case Key.Up:
                if (idx > 0) Selected = ins[idx - 1].Addr;
                else if (idx == 0) { TopAddr = M.Previous(_dbg, TopAddr); Selected = TopAddr; }
                break;
            case Key.PageDown: TopAddr = (ushort)(TopAddr + ins.Sum(l => l.Len)); break;
            case Key.PageUp: for (int i = 0; i < ins.Count; i++) TopAddr = M.Previous(_dbg, TopAddr); break;
            default: return;
        }
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var p = e.GetPosition(this);
        int row = (int)(p.Y / LineH);
        if (row < 0 || row >= _lines.Count) return;
        Click(row, p.X < MarginW && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed);
    }

    /// <summary>A click on line <paramref name="row"/> (the margin toggles its breakpoint).</summary>
    internal void Click(int row, bool margin)
    {
        if (row < 0 || row >= _lines.Count) return;
        var a = _lines[row].Addr;
        if (margin) MarginToggled?.Invoke(a);
        else Selected = a;
        InvalidateVisual();
    }

    /// <summary>The line of an instruction address, -1 when it is not drawn.</summary>
    internal int RowOf(ushort addr) => _lines.FindIndex(l => !l.IsLabel && l.Addr == addr);

    FormattedText T(string s, IBrush b) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Mono, FontSize, b);

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var b = Bounds;
        context.FillRectangle(VoidB, new Rect(0, 0, b.Width, b.Height));
        context.FillRectangle(NightB, new Rect(0, 0, MarginW, b.Height));
        _lines.Clear();
        if (!_nes.IsLoaded) { context.DrawText(T("No ROM loaded", DimB), new Point(MarginW + 6, 4)); return; }
        double cw = T("0000000000", InkB).Width / 10;
        int rows = (int)(b.Height / LineH) + 1;
        double x0 = MarginW + 8;
        var bps = _dbg.Breakpoints.ToArray();
        var syms = _dbg.Symbols;
        ushort addr = TopAddr;
        for (int r = 0; r < rows; r++)
        {
            double y = r * LineH;
            var sym = syms.Find(addr);
            if (sym != null && r + 1 < rows && !(r > 0 && _lines[^1].IsLabel))
            {
                _lines.Add((addr, 0, true));
                context.DrawText(T(sym.Name + ":", GreenB), new Point(x0 + 6 * cw, y));
                r++;
                y = r * LineH;
            }
            string d;
            int len;
            try { d = _dbg.Disassemble(addr, out len); }
            catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException) { d = "???"; len = 1; }
            len = Math.Max(1, len);
            _lines.Add((addr, len, false));
            if (addr == Pc) context.FillRectangle(Stopped ? CurB : RunB, new Rect(MarginW, y, b.Width, LineH));
            else if (addr == Selected) context.FillRectangle(SelB, new Rect(MarginW, y, b.Width, LineH));
            var bp = bps.FirstOrDefault(x => x.Address == addr);
            if (bp != null)
            {
                uint col = !bp.Enabled ? Brand.Muted : bp.LogMessage.Length > 0 ? Brand.Amber : bp.Condition.Length > 0 || bp.BreakAfter > 1 ? Brand.Magenta : Brand.Orange;
                context.DrawEllipse(B(col), null, new Rect(4, y + 2, LineH - 4, LineH - 4));
            }
            if (addr == Pc) context.DrawText(T(">", InkB), new Point(MarginW - 4, y));
            context.DrawText(T(addr.ToString("X4", CultureInfo.InvariantCulture), CyanB), new Point(x0, y));
            context.DrawText(T(M.Bytes(_nes, addr, len), DimB), new Point(x0 + 6 * cw, y));
            context.DrawText(T(d, d.StartsWith(".db", StringComparison.Ordinal) || d.StartsWith('*') ? DimB : InkB), new Point(x0 + 16 * cw, y));
            if (!string.IsNullOrEmpty(sym?.Comment)) context.DrawText(T("; " + sym.Comment, GreenB), new Point(x0 + (16 + Math.Max(d.Length, 12) + 2) * cw, y));
            addr = (ushort)(addr + len);
        }
    }
}
