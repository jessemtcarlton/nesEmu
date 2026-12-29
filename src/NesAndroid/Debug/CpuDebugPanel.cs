using System.Globalization;
using Android.Content;
using Android.Graphics;
using Android.Views;
using NesCore;
using NesCore.Inspect.Cpu;
using NesCore.Inspect.Source;
using Path = System.IO.Path;

namespace NesAndroid.Debug;

/// <summary>
/// The Debugger tab on the systems other than the NES: the processor debugger (NesCore.Inspect.Cpu, the host's session shared with
/// strict mode) with the desktop window's tools sized for touch. A processor picker; the registers, flags and cycle count; the
/// disassembly with labels (tap a line: an execute breakpoint; long-press: run to it; drag: scroll); Continue, Break, Step into,
/// over and out; Breakpoints (by address or range, exec / read / write, with conditions); Go to; Trace (the newest lines, shared as
/// a file); Symbols (a symbol file picked from the device). The session opens with the tab and closes with the Debug screen: the
/// tab's own breakpoints go with it, so nothing stops the game once the screen is gone.
/// </summary>
public sealed class CpuDebugPanel : DebugPanel
{
    readonly Activity _act;
    readonly EmulatorHost _host;
    readonly LinearLayout _root;
    readonly TextView _cpuName, _status, _regs;
    readonly Button _traceBtn;
    readonly Canvas2 _canvas;
    readonly float _d;
    CpuDebugSession? _session;
    string? _refusal;
    int _cpu;
    long? _viewAt;      // first address shown when the user moved it; null: around the PC
    int _lastStop = -1;
    string _traceFile = "";

    // captured under the lock
    string _regText = "", _statusText = "", _nameText = "";
    DisasmRow[] _rows = [];
    int _cpuCount;

    /// <summary>The request code of the symbol file picker (DebugActivity routes the result here).</summary>
    public const int RequestSymbols = 0x5D01;
    /// <summary>The request code of the code/data log picker.</summary>
    public const int RequestCdl = 0x5D02;

    public CpuDebugPanel(Activity act, EmulatorHost host)
    {
        _act = act;
        _host = host;
        _d = act.Resources!.DisplayMetrics!.Density;
        _root = new LinearLayout(act) { Orientation = Android.Widget.Orientation.Vertical };
        _root.SetPadding((int)(6 * _d), (int)(4 * _d), (int)(6 * _d), (int)(4 * _d));

        var top = Row();
        var prev = UiUtil.Btn(act, "‹");
        var next = UiUtil.Btn(act, "›");
        _cpuName = UiUtil.Label(act, 14);
        _cpuName.Gravity = GravityFlags.CenterVertical;
        _cpuName.SetPadding((int)(6 * _d), 0, (int)(6 * _d), 0);
        prev.Click += (_, _) => PickCpu(-1);
        next.Click += (_, _) => PickCpu(1);
        prev.ContentDescription = "Previous processor";
        next.ContentDescription = "Next processor";
        top.AddView(prev);
        top.AddView(_cpuName, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
        top.AddView(next);
        _status = UiUtil.Mono(act, 12);
        _status.SetTextColor(UiUtil.Warn);
        _regs = UiUtil.Mono(act, 12);

        var r1 = Row(); var r2 = Row(); var r3 = Row();
        Add(r1, "Continue", Continue);
        Add(r1, "Break", Break);
        Add(r1, "Into", () => Step(h => _session!.StepInto(h)));
        Add(r1, "Over", () => Step(h => _session!.StepOver(h)));
        Add(r1, "Out", () => Step(h => _session!.StepOut(h)));
        Add(r2, "Breakpoints", ShowBreakpoints);
        Add(r2, "Go to", GoTo);
        _traceBtn = Add(r2, "Trace", ShowTrace);
        Add(r2, "Symbols", PickSymbols);
        Add(r3, "Frame", () => Raster(h => _session!.RunToFrame(h)));
        Add(r3, "Line", () => Raster(h => _session!.RunToScanline(h)));
        Add(r3, "CDL", ShowCdl);
        Add(r3, "Log", ShowLog);

        _canvas = new Canvas2(act, this);
        _root.AddView(top);
        _root.AddView(_status);
        _root.AddView(_regs);
        _root.AddView(r1);
        _root.AddView(r2);
        _root.AddView(r3);
        _root.AddView(_canvas, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
    }

    LinearLayout Row() => new(_act) { Orientation = Android.Widget.Orientation.Horizontal };

    Button Add(LinearLayout row, string text, Action act)
    {
        var b = UiUtil.Btn(_act, text);
        b.SetPadding((int)(4 * _d), b.PaddingTop, (int)(4 * _d), b.PaddingBottom);
        b.Click += (_, _) => act();
        row.AddView(b, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = (int)(3 * _d), BottomMargin = (int)(3 * _d) });
        return b;
    }

    public override View View => _root;

    public override bool AppliesTo(bool nes) => !nes;

    /// <summary>The session, opened (or opened again after another game) when the tab is shown; null with the refusal.</summary>
    CpuDebugSession? Session()
    {
        if (_session != null && ReferenceEquals(_host.CpuDebug, _session) && !_session.Released) return _session;
        if (_session != null) { _session = null; _cpu = 0; _viewAt = null; } // another game ended it
        _session = _host.OpenCpuDebug(out _refusal);
        return _session;
    }

    CpuDebugHook? Hook => _session is { } s && s.Hooks.Count > 0 ? s.Hooks[Math.Clamp(_cpu, 0, s.Hooks.Count - 1)] : null;

    /// <summary>The Debug screen closes: the tab's breakpoints and trace go, a stopped console runs on, the session is given back.</summary>
    public override void Close()
    {
        var s = _session;
        _session = null;
        if (s == null) return;
        lock (_host.EmuLock)
        {
            foreach (var h in s.Hooks)
                foreach (var b in h.Breakpoints.ToArray())
                    if (b.Owner == null) h.Remove(b);
            s.StopTrace();
            if (s.Broken) s.Continue();
        }
        _host.CloseCpuDebug(s);
    }

    void Refresh()
    {
        if (!_host.IsLoaded) return;
        lock (_host.EmuLock) Capture(_host.Nes);
        Render();
    }

    // ---------------------------------------------------------------- commands

    void PickCpu(int delta)
    {
        if (_session is not { Hooks.Count: > 0 } s) return;
        _cpu = ((_cpu + delta) % s.Hooks.Count + s.Hooks.Count) % s.Hooks.Count;
        _viewAt = null;
        Refresh();
    }

    void Continue()
    {
        if (_session == null) return;
        _session.Continue();
        _host.UserPaused = false;
        _viewAt = null;
        Refresh();
    }

    void Break()
    {
        if (_session == null) return;
        _session.RequestBreak();
        _host.UserPaused = false; // the next instruction has to run for the break to happen
    }

    void Step(Action<CpuDebugHook> step)
    {
        if (_session is not { Broken: true } || Hook is not { } h) { Toast("Stop the console first (Break or a breakpoint)"); return; }
        _viewAt = null;
        step(h);
        Refresh();
    }

    void Raster(Func<CpuDebugHook, bool> run)
    {
        if (_session is not { Broken: true } || Hook is not { } h) { Toast("Stop the console first (Break or a breakpoint)"); return; }
        if (_session.Raster == null) { Toast(CpuDebugView.NoRaster); return; }
        if (!run(h)) { Toast(CpuDebugView.NoLines); return; }
        _viewAt = null;
        _host.UserPaused = false;
        Refresh();
    }

    void RunTo(long address)
    {
        if (_session == null || Hook is not { } h) return;
        _session.RunTo(h, address);
        _host.UserPaused = false;
        Toast("Running to $" + address.ToString("X", CultureInfo.InvariantCulture));
        _viewAt = null;
    }

    void ToggleBp(long address)
    {
        if (Hook is not { } h) return;
        lock (_host.EmuLock) CpuDebugView.ToggleExec(h, address);
        Refresh();
    }

    void Scroll(int instructions)
    {
        if (Hook is not { } h) return;
        lock (_host.EmuLock)
        {
            var cpu = h.Cpu;
            long at = _viewAt ?? (_rows.Length > 0 ? _rows[0].Address : cpu.Pc);
            if (instructions > 0)
                for (int i = 0; i < instructions; i++) at = (at + Math.Max(1, cpu.Disassemble(at).Length)) & CpuDebugView.AddressMask(cpu);
            else at = CpuDebugView.StartBefore(cpu, at, -instructions);
            _viewAt = at;
        }
        Refresh();
    }

    void Toast(string text) => Android.Widget.Toast.MakeText(_act, text, Android.Widget.ToastLength.Short)!.Show();

    // ---------------------------------------------------------------- dialogs

    void GoTo()
    {
        var edit = UiUtil.StyleInput(_act, new EditText(_act) { Hint = "Address in hex (empty: the PC)" }, mono: true);
        edit.InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextFlagNoSuggestions;
        var dlg = new AlertDialog.Builder(_act).SetTitle("Go to")!.SetView(Pad(edit))!
            .SetPositiveButton("Show", (_, _) =>
            {
                _viewAt = CpuDebugView.TryHex(edit.Text, out long a) ? a : null;
                Refresh();
            })!.SetNegativeButton("Cancel", (_, _) => { })!.Create()!;
        dlg.Show();
        UiUtil.StyleDialog(_act, dlg);
    }

    View Pad(View v)
    {
        var f = new LinearLayout(_act) { Orientation = Android.Widget.Orientation.Vertical };
        f.SetPadding((int)(16 * _d), (int)(8 * _d), (int)(16 * _d), 0);
        f.AddView(v);
        return f;
    }

    void ShowBreakpoints()
    {
        if (Hook is not { } h) { Toast(_refusal ?? "No processor debugger"); return; }
        var box = new LinearLayout(_act) { Orientation = Android.Widget.Orientation.Vertical };
        box.SetPadding((int)(16 * _d), (int)(8 * _d), (int)(16 * _d), 0);
        var list = new LinearLayout(_act) { Orientation = Android.Widget.Orientation.Vertical };
        var kinds = new[] { "exec", "read", "write" };
        var kind = UiUtil.StyleSpinner(_act, new Spinner(_act));
        kind.Adapter = new ArrayAdapter<string>(_act, Android.Resource.Layout.SimpleSpinnerDropDownItem, kinds);
        var addr = UiUtil.StyleInput(_act, new EditText(_act) { Hint = "Address or first-last (hex)" }, mono: true);
        var cond = UiUtil.StyleInput(_act, new EditText(_act) { Hint = $"Condition, e.g. {h.Cpu.RegisterNames[0]} == $10 (empty: always)" }, mono: true);
        var after = UiUtil.StyleInput(_act, new EditText(_act) { Hint = "Stop from hit n (empty: every time)" }, mono: true);
        after.InputType = Android.Text.InputTypes.ClassNumber;
        var logMsg = UiUtil.StyleInput(_act, new EditText(_act) { Hint = "Log message, e.g. A={A:X2} (logpoint: no stop)" }, mono: true);
        addr.InputType = cond.InputType = logMsg.InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextFlagNoSuggestions;
        var msg = UiUtil.Label(_act, 12);
        msg.SetTextColor(UiUtil.Warn);
        var add = UiUtil.Btn(_act, "Add");
        void Fill()
        {
            list.RemoveAllViews();
            CpuBreakpoint[] bps;
            lock (_host.EmuLock) bps = [.. h.Breakpoints];
            if (bps.Length == 0) list.AddView(Text("No breakpoints on " + h.Cpu.Name + ".", 13));
            foreach (var b in bps)
            {
                var row = new LinearLayout(_act) { Orientation = Android.Widget.Orientation.Horizontal };
                var on = UiUtil.StyleCheck(_act, new CheckBox(_act) { Checked = b.Enabled, Text = b + "  (" + b.Hits.ToString(CultureInfo.InvariantCulture) + (b.Hits == 1 ? " hit)" : " hits)") });
                on.CheckedChange += (_, e) => { lock (_host.EmuLock) { b.Enabled = e.IsChecked; h.Rebuild(); } };
                var del = UiUtil.Btn(_act, "Remove");
                del.Click += (_, _) => { lock (_host.EmuLock) h.Remove(b); Fill(); };
                row.AddView(on, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                row.AddView(del);
                list.AddView(row);
            }
        }
        add.Click += (_, _) =>
        {
            string? error;
            lock (_host.EmuLock) error = CpuDebugView.AddTyped(h, (CpuBreakKind)Math.Max(0, kind.SelectedItemPosition), addr.Text, cond.Text, after.Text, logMsg.Text);
            msg.Text = error ?? "Added.";
            if (error == null) { addr.Text = ""; cond.Text = ""; after.Text = ""; logMsg.Text = ""; }
            Fill();
        };
        Fill();
        box.AddView(Text("exec stops before the instruction; read and write stop after the instruction that makes the access.", 12));
        box.AddView(kind);
        box.AddView(addr);
        box.AddView(cond);
        box.AddView(after);
        box.AddView(logMsg);
        box.AddView(add);
        box.AddView(msg);
        box.AddView(list);
        var scroll = new ScrollView(_act);
        scroll.AddView(box);
        var dlg = new AlertDialog.Builder(_act).SetTitle("Breakpoints: " + h.Cpu.Name)!.SetView(scroll)!
            .SetPositiveButton("Done", (_, _) => Refresh())!.Create()!;
        dlg.Show();
        UiUtil.StyleDialog(_act, dlg);
    }

    void ShowTrace()
    {
        if (_session is not { } s) { Toast(_refusal ?? "No processor debugger"); return; }
        var text = UiUtil.Mono(_act, 10);
        text.SetTextIsSelectable(true);
        string[] tail = s.TraceTail();
        text.Text = tail.Length == 0 ? "No trace yet. Start logs every instruction of every processor: processor, address, instruction, registers."
            : string.Join("\n", tail.Skip(Math.Max(0, tail.Length - 400)));
        var scroll = DebuggerPanel.TraceScroll(_act, text, wrap: tail.Length == 0);
        var b = new AlertDialog.Builder(_act).SetTitle(s.Tracing ? "Trace (running)" : "Trace")!.SetView(scroll)!
            .SetPositiveButton(s.Tracing ? "Stop" : "Start", (_, _) => ToggleTrace())!
            .SetNegativeButton("Close", (_, _) => { })!;
        if (!s.Tracing)
        {
            // three buttons at most: Filter, and Share in Close's place once a file exists (Back still closes the dialog)
            b.SetNeutralButton("Filter", (_, _) => ShowTraceFilter());
            if (_traceFile.Length > 0 && File.Exists(_traceFile))
                b.SetNegativeButton("Share", (_, _) => ShareFiles.SharePath(_act, _traceFile, "text/plain", "Share the trace"));
        }
        var dlg = b.Create()!;
        dlg.Show();
        UiUtil.StyleDialog(_act, dlg);
    }

    void ToggleTrace()
    {
        if (_session is not { } s) return;
        try
        {
            if (s.Tracing) { lock (_host.EmuLock) s.StopTrace(); Toast("Trace stopped"); }
            else
            {
                _traceFile = Path.Combine(ShareFiles.Folder(_act), TraceFileName(_host.RomName));
                lock (_host.EmuLock) s.StartTrace(_traceFile, _traceFilter);
                Toast(_traceFilter == null ? "Tracing every instruction" : "Tracing " + _traceFilter.Describe(s.Hooks.Select(x => x.Cpu).ToList()));
            }
        }
        catch (IOException ex) { Toast(ex.Message); }
        catch (UnauthorizedAccessException ex) { Toast(ex.Message); }
        Refresh();
    }

    CpuTraceFilter? _traceFilter;

    /// <summary>What the next trace keeps: this processor only, an address range, a condition.</summary>
    void ShowTraceFilter()
    {
        if (_session is not { } s || Hook is not { } h) return;
        var box = new LinearLayout(_act) { Orientation = Android.Widget.Orientation.Vertical };
        box.SetPadding((int)(16 * _d), (int)(8 * _d), (int)(16 * _d), 0);
        var only = UiUtil.StyleCheck(_act, new CheckBox(_act) { Text = "Only " + h.Cpu.Name, Checked = _traceFilter is { Cpu: >= 0 } });
        var range = UiUtil.StyleInput(_act, new EditText(_act) { Hint = "Addresses first-last (hex; empty: all)" }, mono: true);
        var cond = UiUtil.StyleInput(_act, new EditText(_act) { Hint = "Condition (empty: always)" }, mono: true);
        range.InputType = cond.InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextFlagNoSuggestions;
        if (_traceFilter is { } f) { range.Text = f.HasRange ? $"{f.Start:X}-{f.End:X}" : ""; cond.Text = f.Condition ?? ""; }
        box.AddView(only);
        box.AddView(range);
        box.AddView(cond);
        var dlg = new AlertDialog.Builder(_act).SetTitle("Trace filter")!.SetView(box)!
            .SetPositiveButton("Set", (_, _) =>
            {
                try
                {
                    var nf = CpuTraceFilter.Parse(only.Checked ? h.Index : -1, range.Text, cond.Text);
                    _traceFilter = nf.KeepsAll ? null : nf;
                    Toast(_traceFilter == null ? "The trace keeps every instruction" : "The trace keeps " + nf.Describe(s.Hooks.Select(x => x.Cpu).ToList()));
                }
                catch (FormatException ex) { Toast(ex.Message); }
            })!.SetNegativeButton("Cancel", (_, _) => { })!.Create()!;
        dlg.Show();
        UiUtil.StyleDialog(_act, dlg);
    }

    /// <summary>The logpoints' log.</summary>
    void ShowLog()
    {
        if (_session is not { } s) { Toast(_refusal ?? "No processor debugger"); return; }
        var text = UiUtil.Mono(_act, 10);
        text.SetTextIsSelectable(true);
        var log = s.Log();
        text.Text = log.Length == 0 ? "No logpoint has written yet. Add a breakpoint with a log message: it writes here and runs on." : string.Join("\n", log.Skip(Math.Max(0, log.Length - 400)));
        var scroll = DebuggerPanel.TraceScroll(_act, text, wrap: log.Length == 0);
        var dlg = new AlertDialog.Builder(_act).SetTitle("Logpoints")!.SetView(scroll)!
            .SetPositiveButton("Close", (_, _) => { })!.SetNeutralButton("Clear", (_, _) => s.ClearLog())!.Create()!;
        dlg.Show();
        UiUtil.StyleDialog(_act, dlg);
    }

    /// <summary>The code/data logger: start or stop, reset, save (and share), load; the coverage.</summary>
    void ShowCdl()
    {
        if (_session is not { } s) { Toast(_refusal ?? "No processor debugger"); return; }
        if (!s.CanLogCodeData) { Toast(CpuDebugView.NoCdl); return; }
        var text = UiUtil.Mono(_act, 11);
        string summary;
        bool on;
        lock (_host.EmuLock) { on = s.Cdl is { Logging: true }; summary = s.Cdl?.Summary() ?? CpuDebugView.CdlIdle; }
        text.Text = (on ? "LOGGING\n" : "Stopped\n") + summary + "\n\n" + CpuDebugView.CdlHelp;
        var dlg = new AlertDialog.Builder(_act).SetTitle("Code/Data Logger")!.SetView(Pad(text))!
            .SetPositiveButton(on ? "Stop" : "Start", (_, _) => { lock (_host.EmuLock) { if (on) s.StopCdl(); else s.StartCdl(); } Refresh(); })!
            .SetNeutralButton("Save", (_, _) => SaveCdl(s))!
            .SetNegativeButton("Load", (_, _) => PickCdl())!.Create()!;
        dlg.Show();
        UiUtil.StyleDialog(_act, dlg);
    }

    void SaveCdl(CpuDebugSession s)
    {
        if (s.Cdl is not { } cdl) { Toast("Nothing logged yet"); return; }
        string path = Path.Combine(ShareFiles.Folder(_act), TraceFileName(_host.RomName)[..^".trace.txt".Length] + ".cdl");
        try
        {
            lock (_host.EmuLock) cdl.Save(path, _host.Core.ContentCrc);
            ShareFiles.SharePath(_act, path, "application/octet-stream", "Share the code/data log");
        }
        catch (IOException ex) { Toast(ex.Message); }
        catch (UnauthorizedAccessException ex) { Toast(ex.Message); }
    }

    void PickCdl()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { _act.StartActivityForResult(intent, RequestCdl); }
        catch (ActivityNotFoundException) { Toast("No file picker on this device"); }
    }

    /// <summary>The picked code/data log (DebugActivity.OnActivityResult).</summary>
    public void CdlPicked(Android.Net.Uri uri)
    {
        if (_session is not { CanLogCodeData: true } s) return;
        try
        {
            using var stream = _act.ContentResolver!.OpenInputStream(uri) ?? throw new IOException("The file could not be opened");
            using var ms = new MemoryStream();
            var buf = new byte[1 << 16];
            int n;
            while ((n = stream.Read(buf, 0, buf.Length)) > 0)
            {
                if (ms.Length + n > CodeDataLog.MaxLength + CodeDataLog.HeaderSize) throw new InvalidDataException("The file is larger than a code/data log can be");
                ms.Write(buf, 0, n);
            }
            ms.Position = 0;
            lock (_host.EmuLock) s.EnsureCdl()!.Load(ms, _host.Core.ContentCrc);
            Toast("Code/data log loaded");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or Java.Lang.Exception)
        {
            Toast("Code/data log: " + ex.Message);
        }
        Refresh();
    }

    TextView Text(string text, float sp)
    {
        var t = UiUtil.Label(_act, sp);
        t.Text = text;
        return t;
    }

    /// <summary>"Game name.trace.txt" without the characters a file name cannot hold.</summary>
    internal static string TraceFileName(string? rom)
    {
        var stem = new string([.. Path.GetFileNameWithoutExtension(rom ?? "").Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' or '(' or ')')]).Trim();
        return (stem.Length > 0 ? stem : "trace") + ".trace.txt";
    }

    void PickSymbols()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { _act.StartActivityForResult(intent, RequestSymbols); }
        catch (ActivityNotFoundException) { Toast("No file picker on this device"); }
    }

    /// <summary>The picked symbol file (DebugActivity.OnActivityResult): read into the host's symbols for this game.</summary>
    public void SymbolsPicked(Android.Net.Uri uri)
    {
        try
        {
            using var stream = _act.ContentResolver!.OpenInputStream(uri) ?? throw new IOException("The file could not be opened");
            using var ms = new MemoryStream();
            var buf = new byte[1 << 16];
            int n;
            while ((n = stream.Read(buf, 0, buf.Length)) > 0)
            {
                if (ms.Length + n > SourceMapLoader.MaxFileBytes) throw new InvalidDataException("The file is larger than a symbol file can be");
                ms.Write(buf, 0, n);
            }
            string name = PatchStore.DisplayName(_act, uri, "symbols.sym");
            var map = _host.DebugSymbols ?? new SourceMap();
            var system = Hook is { } h ? SourceMapLoader.SystemFor(h.Cpu.Disassembler.Name) : SymbolSystem.Generic;
            SourceMapLoader.Read(map, ms.ToArray(), Path.GetExtension(name).ToLowerInvariant(), system);
            _host.DebugSymbols = map;
            Toast($"{map.Symbols.Count} symbols from {name}" + (map.Warnings.Count > 0 ? ": " + map.Warnings[^1] : ""));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or Java.Lang.Exception)
        {
            Toast("Symbols: " + ex.Message);
        }
        Refresh();
    }

    // ---------------------------------------------------------------- capture / render

    public override void Capture(Nes nes)
    {
        var s = Session();
        if (s == null || Hook is not { } hook) { _cpuCount = 0; return; }
        var cpu = hook.Cpu;
        _cpuCount = s.Hooks.Count;
        if (s.Broken && s.StopCount != _lastStop)
        {
            _lastStop = s.StopCount;
            _viewAt = null;
            if (s.StoppedOn is { } on && !ReferenceEquals(on, hook)) { _cpu = on.Index; hook = on; cpu = hook.Cpu; }
        }
        _nameText = cpu.Name + (_cpuCount > 1 ? $"  ({_cpu + 1} of {_cpuCount})" : "");
        int cell = Math.Max(1, CpuDebugView.CellWidth(cpu));
        int perRow = Math.Max(1, _canvas.Columns / cell);
        _regText = CpuDebugView.Registers(cpu, perRow);
        _statusText = CpuDebugView.Status(s) + (_host.UserPaused && !s.Broken ? " (emulation paused)" : "");
        long at = _viewAt ?? CpuDebugView.StartBefore(cpu, cpu.Pc, 4);
        _rows = [.. CpuDebugView.Disassembly(hook, at, Math.Max(12, _canvas.VisibleRows + 1), _host.DebugSymbols)];
        _digits = (cpu.AddressBits + 3) / 4;
        _tracing = s.Tracing;
    }

    int _digits = 4;
    bool _tracing;

    public override void Render()
    {
        if (!Loaded) { _status.Text = "No game is running."; return; }
        if (_cpuCount == 0)
        {
            _status.Text = _refusal ?? "This system has no processor debugger yet.";
            _regs.Text = ""; _cpuName.Text = "";
            _canvas.Rows = [];
            _canvas.Invalidate();
            return;
        }
        if (_cpuName.Text != _nameText) _cpuName.Text = _nameText;
        if (_status.Text != _statusText) _status.Text = _statusText;
        if (_regs.Text != _regText) _regs.Text = _regText;
        _traceBtn.Text = _tracing ? "Trace ●" : "Trace";
        _canvas.Rows = _rows;
        _canvas.Digits = _digits;
        _canvas.Stopped = _session?.Broken == true;
        _canvas.Invalidate();
    }

    // ---------------------------------------------------------------- the disassembly

    sealed class Canvas2 : View
    {
        readonly CpuDebugPanel _owner;
        readonly Paint _text = new() { AntiAlias = true };
        readonly Paint _fill = new();
        readonly float _density, _lineH, _charW;
        float _downY, _accum;
        bool _moved, _long;
        readonly Java.Lang.Runnable _longPress;
        public DisasmRow[] Rows = [];
        public bool Stopped;
        public int Digits = 4;
        int _cursor;

        public Canvas2(Context c, CpuDebugPanel owner) : base(c)
        {
            Focusable = true; // D-pad: up / down move the cursor, OK toggles a breakpoint
            _owner = owner;
            _longPress = new Java.Lang.Runnable(LongPress);
            _density = c.Resources!.DisplayMetrics!.Density;
            _text.SetTypeface(Typeface.Monospace);
            _text.TextSize = 12f * _density;
            _lineH = _text.FontSpacing + 3 * _density;
            _charW = Math.Max(1f, _text.MeasureText("0"));
            SetBackgroundColor(Color.Rgb(0x18, 0x1B, 0x24));
        }

        public int VisibleRows => Height > 0 ? (int)(Height / _lineH) : 24;

        /// <summary>Characters a line holds (the register text is wrapped to it too).</summary>
        public int Columns => Width > 0 ? (int)((Width - 8 * _density) / _charW) : 40;

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            float margin = 22 * _density, y = 0;
            _fill.Color = Color.Rgb(0x22, 0x26, 0x32);
            canvas.DrawRect(0, 0, margin, Height, _fill);
            for (int i = 0; i < Rows.Length && y < Height; i++)
            {
                var r = Rows[i];
                if (r.IsPc)
                {
                    _fill.Color = Stopped ? Color.Rgb(0x8A, 0x6A, 0x10) : Color.Rgb(0x3A, 0x3F, 0x50);
                    canvas.DrawRect(margin, y, Width, y + _lineH, _fill);
                }
                if (r.Breakpoint)
                {
                    _fill.Color = Color.Rgb(0xD0, 0x30, 0x30);
                    canvas.DrawCircle(margin / 2, y + _lineH / 2, _lineH * 0.32f, _fill);
                }
                string addr = r.Address.ToString("X" + Digits, CultureInfo.InvariantCulture);
                _text.Color = r.IsPc ? Color.White : UiUtil.Fg;
                float x = margin + 6 * _density, baseY = y + _lineH - 6 * _density;
                canvas.DrawText(addr + "  " + r.Instruction, x, baseY, _text);
                if (r.Label.Length > 0)
                {
                    _text.Color = Color.Rgb(0x70, 0xD0, 0x90);
                    float w = _text.MeasureText(addr + "  " + r.Instruction + "  ");
                    canvas.DrawText("; " + r.Label, x + w, baseY, _text);
                }
                if (IsFocused && !IsInTouchMode && i == _cursor)
                {
                    _fill.Color = UiUtil.Accent;
                    _fill.SetStyle(Paint.Style.Stroke);
                    _fill.StrokeWidth = 2 * _density;
                    canvas.DrawRect(_density, y + _density, Width - _density, y + _lineH - _density, _fill);
                    _fill.SetStyle(Paint.Style.Fill);
                }
                y += _lineH;
            }
        }

        public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
        {
            switch (keyCode)
            {
                case Keycode.DpadUp:
                    if (_cursor > 0) _cursor--; else _owner.Scroll(-1);
                    Invalidate();
                    return true;
                case Keycode.DpadDown:
                    if (_cursor < Math.Min(Rows.Length, VisibleRows) - 1) _cursor++; else _owner.Scroll(1);
                    Invalidate();
                    return true;
                case Keycode.DpadCenter or Keycode.Enter:
                    if (_cursor < Rows.Length) _owner.ToggleBp(Rows[_cursor].Address);
                    return true;
                case Keycode.MediaFastForward or Keycode.ButtonR1:
                    if (_cursor < Rows.Length) _owner.RunTo(Rows[_cursor].Address);
                    return true;
            }
            return base.OnKeyDown(keyCode, e);
        }

        protected override void OnFocusChanged(bool gainFocus, FocusSearchDirection direction, Rect? previouslyFocusedRect)
        {
            base.OnFocusChanged(gainFocus, direction, previouslyFocusedRect);
            Invalidate();
        }

        public override bool OnTouchEvent(MotionEvent? e)
        {
            if (e == null) return false;
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    _downY = e.GetY(); _accum = 0; _moved = false; _long = false;
                    PostDelayed(_longPress, 500);
                    return true;
                case MotionEventActions.Move:
                {
                    float dy = e.GetY() - _downY;
                    if (Math.Abs(dy) > 8 * _density) { _moved = true; RemoveCallbacks(_longPress); }
                    if (_moved)
                    {
                        _accum += dy; _downY = e.GetY();
                        int n = (int)(_accum / _lineH);
                        if (n != 0) { _accum -= n * _lineH; _owner.Scroll(-n); }
                    }
                    return true;
                }
                case MotionEventActions.Up:
                    RemoveCallbacks(_longPress);
                    if (!_moved && !_long)
                    {
                        int row = (int)(e.GetY() / _lineH);
                        if (row >= 0 && row < Rows.Length) _owner.ToggleBp(Rows[row].Address);
                    }
                    return true;
                case MotionEventActions.Cancel:
                    RemoveCallbacks(_longPress);
                    return true;
            }
            return base.OnTouchEvent(e);
        }

        void LongPress()
        {
            if (_moved) return;
            _long = true;
            int row = (int)(_downY / _lineH);
            if (row < 0 || row >= Rows.Length) return;
            PerformHapticFeedback(FeedbackConstants.LongPress);
            _owner.RunTo(Rows[row].Address);
        }

    }
}
