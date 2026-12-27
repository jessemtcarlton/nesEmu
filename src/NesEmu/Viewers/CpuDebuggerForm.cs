using System.Globalization;
using System.Text;
using NesCore.Inspect.Cpu;

namespace NesEmu.Viewers;

/// <summary>
/// The processor debugger of the systems other than the NES (the NES has <see cref="DebuggerForm"/>): pick a processor of the
/// console ("Main 68000", "Z80", "SPC700"...), see its disassembly and registers, set execute, read and write breakpoints with
/// conditions, step into, over and out, run to a line, and log a trace. It works through NesCore.Inspect.Cpu (the host's
/// <see cref="EmulatorHost.CpuDebug"/> session). Keys: F6 continue, F11 step into, F10 step over, Shift+F11 step out, F9 toggle a
/// breakpoint on the selected line, F4 run to the selected line.
/// </summary>
public sealed class CpuDebuggerForm : ViewerForm
{
    const int Lines = 40;
    readonly CpuDebugSession? _session;
    readonly ComboBox _cpu = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    readonly ListBox _disasm = new() { Dock = DockStyle.Fill, Font = new Font("Consolas", 10f), IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle };
    readonly TextBox _regs = new() { Multiline = true, ReadOnly = true, Dock = DockStyle.Top, Height = 190, Font = new Font("Consolas", 10f), BorderStyle = BorderStyle.FixedSingle };
    readonly ListView _list = new() { View = View.Details, CheckBoxes = true, FullRowSelect = true, HideSelection = false, Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f) };
    readonly ComboBox _kind = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70 };
    readonly TextBox _addr = new() { Width = 150, Font = new Font("Consolas", 10f), PlaceholderText = "addr[-addr] (hex)" };
    readonly TextBox _cond = new() { Width = 200, Font = new Font("Consolas", 10f), PlaceholderText = "condition, e.g. A == $10" };
    readonly TextBox _goto = new() { Width = 110, Font = new Font("Consolas", 10f), PlaceholderText = "go to (hex)" };
    readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 22, Font = new Font("Consolas", 10f), Padding = new Padding(4, 3, 0, 0), BackColor = Theme.Night };
    readonly ToolStripButton _traceBtn = new("Trace…") { ToolTipText = "Log every instruction of every processor to a file." };
    readonly ToolTip _tips = Tips.Track(new ToolTip());
    readonly List<long> _lineAddr = new();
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
        tb.Items.Add(new ToolStripControlHost(_cpu) { ToolTipText = "The processor to show and step." });
        tb.Items.Add(new ToolStripSeparator());
        B("Continue", "Continue (F6)", Continue);
        B("Break", "Stop at the next instruction", () => _session?.RequestBreak());
        tb.Items.Add(new ToolStripSeparator());
        B("Step Into", "Run one instruction of this processor (F11)", () => Step(s => _session!.StepInto(s)));
        B("Step Over", "Run a call whole (F10)", () => Step(s => _session!.StepOver(s)));
        B("Step Out", "Run until this subroutine returns (Shift+F11)", () => Step(s => _session!.StepOut(s)));
        B("Run to Cursor", "Run to the selected line (F4)", RunToCursor);
        tb.Items.Add(new ToolStripSeparator());
        _traceBtn.Click += (_, _) => ToggleTrace();
        tb.Items.Add(_traceBtn);

        _kind.Items.AddRange(["exec", "read", "write"]);
        _kind.SelectedIndex = 0;
        var add = new Button { Text = "Add", AutoSize = true };
        add.Click += (_, _) => AddBreakpoint();
        var remove = new Button { Text = "Remove", AutoSize = true };
        remove.Click += (_, _) => RemoveSelected();
        _tips.SetToolTip(_cond, "Registers by name, $hex or decimal numbers, [address] for a byte of memory, and C operators (== != < > && || & | + -).");
        _tips.SetToolTip(_addr, "A hex address, or first-last.");
        _tips.SetToolTip(_goto, "Show the disassembly from this hex address (empty: follow the PC).");
        _goto.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            _viewAt = TryHex(_goto.Text.Trim(), out long a) ? a : null;
            SafeRefresh();
        };
        var addRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 32, WrapContents = false };
        addRow.Controls.AddRange([_kind, _addr, _cond, add, remove]);
        _list.Columns.Add("Breakpoint", 330);
        _list.Columns.Add("Hits", 60);
        _list.ItemChecked += (_, e) =>
        {
            if (_session == null || e.Item.Tag is not CpuBreakpoint bp) return;
            lock (Host.EmuLock) { bp.Enabled = e.Item.Checked; Hook?.Rebuild(); }
        };
        var right = new Panel { Dock = DockStyle.Right, Width = 440 };
        right.Controls.Add(_list);
        right.Controls.Add(addRow);
        right.Controls.Add(_regs);
        var gotoRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 30 };
        gotoRow.Controls.Add(_goto);
        var left = new Panel { Dock = DockStyle.Fill };
        left.Controls.Add(_disasm);
        left.Controls.Add(gotoRow);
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
        FormClosed += (_, _) => { if (_session != null && ReferenceEquals(Host.CpuDebug, _session)) Host.CloseCpuDebug(); };
        Theme.Apply(this, keepFont: true);
    }

    CpuDebugHook? Hook => _session != null && _cpu.SelectedIndex >= 0 && _cpu.SelectedIndex < _session.Hooks.Count ? _session.Hooks[_cpu.SelectedIndex] : null;

    void Continue() => _session?.Continue();

    // the selftest's handles (Program.ViewersOther.cs)
    internal int ProcessorCountForTest => _session?.Hooks.Count ?? 0;
    internal string ProcessorNameForTest => Hook?.Cpu.Name ?? "";
    internal void SelectProcessorForTest(int i) => _cpu.SelectedIndex = i;
    internal void StepIntoForTest() => Step(s => _session!.StepInto(s));

    void Step(Action<CpuDebugHook> step)
    {
        if (_session is not { Broken: true } || Hook is not { } h) { _status.Text = "Stop the console first (Break or a breakpoint)"; return; }
        _viewAt = null;
        step(h);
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
        lock (Host.EmuLock)
        {
            var bp = h.Breakpoints.FirstOrDefault(b => b.Kind == CpuBreakKind.Exec && b.Start == a && b.End == a);
            if (bp != null) h.Remove(bp); else h.Add(CpuBreakKind.Exec, a, a);
        }
        _listKey = "";
        SafeRefresh();
    }

    void AddBreakpoint()
    {
        if (Hook is not { } h) return;
        string text = _addr.Text.Trim();
        int dash = text.IndexOf('-', StringComparison.Ordinal);
        if (!TryHex(dash < 0 ? text : text[..dash], out long a) || !TryHex(dash < 0 ? text : text[(dash + 1)..], out long b))
        {
            _status.Text = "The address is not hex (first or first-last)";
            return;
        }
        try
        {
            lock (Host.EmuLock) h.Add((CpuBreakKind)_kind.SelectedIndex, Math.Min(a, b), Math.Max(a, b), _cond.Text);
            _status.Text = "Breakpoint added";
        }
        catch (FormatException ex) { _status.Text = "Condition: " + ex.Message; }
        _listKey = "";
        SafeRefresh();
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
        using var dlg = new SaveFileDialog { Filter = "Trace log (*.txt)|*.txt", FileName = (Host.RomName ?? "trace") + ".trace.txt", Title = "Trace log" };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            lock (Host.EmuLock) _session.StartTrace(dlg.FileName);
            _traceBtn.Checked = true;
            _status.Text = "Tracing to " + Path.GetFileName(dlg.FileName);
        }
        catch (IOException ex) { _status.Text = ex.Message; }
        catch (UnauthorizedAccessException ex) { _status.Text = ex.Message; }
    }

    static bool TryHex(string s, out long v)
    {
        s = s.Trim().TrimStart('$');
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return long.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v);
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
        // registers
        var sb = new StringBuilder();
        var names = cpu.RegisterNames;
        for (int i = 0; i < names.Count; i++)
        {
            sb.Append(names[i].PadRight(5)).Append(cpu.GetRegister(i).ToString("X" + cpu.RegisterDigits(i), CultureInfo.InvariantCulture));
            sb.Append(i % 3 == 2 ? "\r\n" : "   ");
        }
        if (cpu.FlagsText.Length > 0) sb.Append("\r\nflags ").Append(cpu.FlagsText);
        sb.Append("\r\ncycles ").Append(cpu.Cycles.ToString(CultureInfo.InvariantCulture));
        if (_regs.Text != sb.ToString()) _regs.Text = sb.ToString();
        // disassembly from the PC (or where the user moved it)
        long pc = cpu.Pc;
        long at = _viewAt ?? pc;
        long mask = cpu.AddressBits >= 63 ? -1 : (1L << cpu.AddressBits) - 1;
        var exec = hook.Breakpoints.Where(b => b.Kind == CpuBreakKind.Exec && b.Enabled).ToArray();
        var lines = new string[Lines];
        _lineAddr.Clear();
        int digits = (cpu.AddressBits + 3) / 4;
        for (int i = 0; i < Lines; i++)
        {
            var line = cpu.Disassemble(at);
            bool bp = exec.Any(b => at >= b.Start && at <= b.End);
            lines[i] = (bp ? "● " : "  ") + (at == pc ? "▶ " : "  ") + at.ToString("X" + digits, CultureInfo.InvariantCulture) + "  " + line.Text;
            _lineAddr.Add(at);
            at = (at + Math.Max(1, line.Length)) & mask;
        }
        if (!_disasm.Items.Cast<string>().SequenceEqual(lines))
        {
            int sel = _disasm.SelectedIndex;
            _disasm.BeginUpdate();
            _disasm.Items.Clear();
            _disasm.Items.AddRange(lines);
            if (sel >= 0 && sel < Lines) _disasm.SelectedIndex = sel;
            _disasm.EndUpdate();
        }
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
        _status.Text = broken
            ? $"Stopped: {_session.Reason} ({_session.StoppedOn?.Cpu.Name} at ${_session.StoppedPc.ToString("X", CultureInfo.InvariantCulture)})"
            : _session.Tracing ? "Running (tracing)" : "Running";
    }
}
