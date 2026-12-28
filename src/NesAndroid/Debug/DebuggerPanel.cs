using System.Text;
using Android.Content;
using Android.Graphics;
using Android.Views;
using NesCore;
using System.Globalization;
using Path = System.IO.Path;

namespace NesAndroid.Debug;

/// <summary>
/// Owns the NES debugger shared by the debug screen and strict mode: attached when the Debugger tab opens, detached when the screen
/// is left unless breakpoints / watchpoints are armed or strict mode or the profiler holds it (<see cref="Hold"/>). A stop is
/// always continued on leaving so the game never stays frozen.
/// </summary>
public static class DebugSession
{
    static Debugger? _shared;
    static int _holds; // strict mode and the profiler (EmuLock)

    /// <summary>Attaches the debugger for strict mode or the profiler, which keep it attached until <see cref="Unhold"/>.</summary>
    public static Debugger Hold(EmulatorHost host)
    {
        lock (host.EmuLock) { _holds++; return Acquire(host); }
    }

    /// <summary>Gives back a <see cref="Hold"/>; the debugger comes off when nothing else wants it.</summary>
    public static void Unhold(EmulatorHost host)
    {
        lock (host.EmuLock)
        {
            if (_holds > 0) _holds--;
            if (_holds == 0) Detach(host);
        }
    }

    public static Debugger Acquire(EmulatorHost host)
    {
        lock (host.EmuLock)
        {
            _shared ??= new Debugger(host.Nes);
            if (host.Nes.Debugger != _shared) host.Nes.AttachDebugger(_shared);
            return _shared;
        }
    }

    /// <summary>Resumes a debugger stop (used by the screen-wide Run button).</summary>
    public static void ContinueIfBroken(EmulatorHost host)
    {
        lock (host.EmuLock) if (_shared is { Broken: true } d) d.Continue();
    }

    /// <summary>Called when the debug screen goes to the background.</summary>
    public static void Leave(EmulatorHost host)
    {
        lock (host.EmuLock)
        {
            if (_shared is { Broken: true } d && host.Nes.Debugger == d) d.Continue();
            Detach(host);
        }
    }

    /// <summary>Takes the debugger off unless something still wants it (EmuLock).</summary>
    static void Detach(EmulatorHost host)
    {
        var d = _shared;
        if (d == null || host.Nes.Debugger != d || _holds > 0) return;
        bool armed = d.Breakpoints.Any(b => b.Enabled) || d.Watchpoints.Any(w => w.Enabled) || d.BreakOnNmi || d.BreakOnIrq || d.BreakOnBrk || d.Tracing;
        if (!armed) host.Nes.DetachDebugger();
    }
}

/// <summary>
/// Debugger tab on the NES: disassembly around PC with labels (current line highlighted, tap a line to toggle a breakpoint,
/// long-press to run to it, drag to scroll), registers, stop reason and Run / Break / Step into / Step over / Step out / Frame
/// buttons; Breakpoints (by address with conditions, and read / write watchpoints over a range), Go to and Trace (to a file, the
/// newest lines shown and shared). Not available during netplay, as on the desktop.
/// </summary>
public sealed class DebuggerPanel : DebugPanel
{
    sealed class Row
    {
        public ushort Addr; public bool IsLabel, IsPc, HasBp, BpOff, BpCond; public string Text = "";
    }

    readonly EmulatorHost _host;
    readonly Activity _act;
    readonly Button _traceBtn;
    string _traceFile = "";
    readonly LinearLayout _root;
    readonly TextView _regs;
    readonly DisasmCanvas _canvas;
    Debugger? _dbg;

    // captured under the lock
    string _regText = "";
    readonly List<Row> _rows = new();
    bool _broken, _lastBroken;
    int _lastStop = -1;
    ushort _top;           // first disassembly address shown
    bool _follow = true;   // re-anchor on PC (false after the user scrolled)
    readonly StringBuilder _sb = new();
    const int MaxRows = 64;

    public DebuggerPanel(Activity c, EmulatorHost host)
    {
        _host = host;
        _act = c;
        float d = c.Resources!.DisplayMetrics!.Density;
        _root = new LinearLayout(c) { Orientation = Android.Widget.Orientation.Vertical };
        _root.SetPadding((int)(6 * d), (int)(6 * d), (int)(6 * d), (int)(6 * d));
        _regs = UiUtil.Mono(c, 12);

        LinearLayout Row2() => new(c) { Orientation = Android.Widget.Orientation.Horizontal };
        Button Add(LinearLayout row, string text, Action act)
        {
            var b = UiUtil.Btn(c, text);
            b.Click += (_, _) => act();
            row.AddView(b, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = (int)(3 * d), BottomMargin = (int)(3 * d) });
            return b;
        }
        var r1 = Row2(); var r2 = Row2(); var r3 = Row2();
        Add(r3, "Breakpoints", ShowBreakpoints); Add(r3, "Go to", GoTo); _traceBtn = Add(r3, "Trace", ShowTrace);
        Add(r1, "Run", () => Cmd(null)); Add(r1, "Break", BreakNow); Add(r1, "Frame", () => Cmd(dbg => dbg.StepFrame()));
        Add(r2, "Into", () => Cmd(dbg => dbg.StepInto())); Add(r2, "Over", () => Cmd(dbg => dbg.StepOver()));
        Add(r2, "Out", () => Cmd(dbg => dbg.StepOut())); Add(r2, "PC", () => { _follow = true; _lastStop = -1; Refresh(); });

        _canvas = new DisasmCanvas(c, this);
        _root.AddView(_regs);
        _root.AddView(r1);
        _root.AddView(r2);
        _root.AddView(r3);
        _root.AddView(_canvas, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
    }

    public override View View => _root;

    Debugger Dbg => _dbg ??= DebugSession.Acquire(_host);

    /// <summary>Makes sure the debugger is attached (called when the tab becomes visible).</summary>
    public void Attach() { _ = Dbg; }

    void Refresh()
    {
        if (!_host.IsLoaded) return;
        lock (_host.EmuLock) Capture(_host.Nes);
        Render();
    }

    // ------------------------------------------------------------------ commands

    void Cmd(Action<Debugger>? resume)
    {
        if (!_host.IsLoaded) return;
        var dbg = Dbg;
        lock (_host.EmuLock)
        {
            if (resume == null) { if (dbg.Broken) dbg.Continue(); }
            else { if (!dbg.Broken) dbg.BreakNow("Paused"); resume(dbg); }
        }
        if (resume == null) _host.UserPaused = false;
        else if (_host.UserPaused) _host.StepFrame(); // emulation is paused: run the step pass now
        _follow = true;
        _lastStop = -1;
        Refresh();
    }

    void RunTo(ushort addr)
    {
        if (!_host.IsLoaded) return;
        var dbg = Dbg;
        lock (_host.EmuLock) dbg.RunToCursor(addr);
        if (_host.UserPaused) _host.UserPaused = false;
        _follow = true;
        _lastStop = -1;
        Toast("Running to $" + addr.ToString("X4", CultureInfo.InvariantCulture));
    }

    void Toast(string text) => Android.Widget.Toast.MakeText(_act, text, Android.Widget.ToastLength.Short)!.Show();

    View Pad(View v)
    {
        float d = _act.Resources!.DisplayMetrics!.Density;
        var f = new LinearLayout(_act) { Orientation = Android.Widget.Orientation.Vertical };
        f.SetPadding((int)(16 * d), (int)(8 * d), (int)(16 * d), 0);
        f.AddView(v);
        return f;
    }

    TextView Text(string text, float sp)
    {
        var t = UiUtil.Label(_act, sp);
        t.Text = text;
        return t;
    }

    void GoTo()
    {
        var edit = UiUtil.StyleInput(_act, new EditText(_act) { Hint = "Address in hex or a label (empty: the PC)" }, mono: true);
        edit.InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextFlagNoSuggestions;
        var dlg = new AlertDialog.Builder(_act).SetTitle("Go to")!.SetView(Pad(edit))!
            .SetPositiveButton("Show", (_, _) =>
            {
                var dbg = Dbg;
                if (dbg.TryParseAddress(edit.Text ?? "", out ushort a)) { _top = a; _follow = false; } else _follow = true;
                Refresh();
            })!.SetNegativeButton("Cancel", (_, _) => { })!.Create()!;
        dlg.Show();
        UiUtil.StyleDialog(_act, dlg);
    }

    void ShowBreakpoints()
    {
        if (!_host.IsLoaded || _host.NetplayActive) return;
        var dbg = Dbg;
        float d = _act.Resources!.DisplayMetrics!.Density;
        var box = new LinearLayout(_act) { Orientation = Android.Widget.Orientation.Vertical };
        box.SetPadding((int)(16 * d), (int)(8 * d), (int)(16 * d), 0);
        var list = new LinearLayout(_act) { Orientation = Android.Widget.Orientation.Vertical };
        var kind = UiUtil.StyleSpinner(_act, new Spinner(_act));
        kind.Adapter = new ArrayAdapter<string>(_act, Android.Resource.Layout.SimpleSpinnerDropDownItem, new[] { "exec", "read", "write", "read/write" });
        var addr = UiUtil.StyleInput(_act, new EditText(_act) { Hint = "Address, first-last (hex) or a label" }, mono: true);
        var cond = UiUtil.StyleInput(_act, new EditText(_act) { Hint = "Condition, e.g. A == $10 (empty: always)" }, mono: true);
        addr.InputType = cond.InputType = Android.Text.InputTypes.ClassText | Android.Text.InputTypes.TextFlagNoSuggestions;
        var msg = UiUtil.Label(_act, 12);
        msg.SetTextColor(UiUtil.Warn);
        var add = UiUtil.Btn(_act, "Add");
        void Fill()
        {
            list.RemoveAllViews();
            BreakItem[] items;
            lock (_host.EmuLock) items = [.. dbg.Breakpoints, .. dbg.Watchpoints];
            if (items.Length == 0) list.AddView(Text("No breakpoints or watchpoints.", 13));
            foreach (var it in items)
            {
                string what = it is Breakpoint b ? "exec $" + b.Address.ToString("X4", CultureInfo.InvariantCulture)
                    : it is Watchpoint w ? (w.Read && w.Write ? "read/write" : w.Read ? "read" : "write") + " $" + w.Start.ToString("X4", CultureInfo.InvariantCulture)
                                           + (w.End != w.Start ? "-$" + w.End.ToString("X4", CultureInfo.InvariantCulture) : "") : "?";
                if (it.Condition.Length > 0) what += " if " + it.Condition;
                var row = new LinearLayout(_act) { Orientation = Android.Widget.Orientation.Horizontal };
                var on = UiUtil.StyleCheck(_act, new CheckBox(_act) { Checked = it.Enabled, Text = what + "  (" + it.HitCount.ToString(CultureInfo.InvariantCulture) + (it.HitCount == 1 ? " hit)" : " hits)") });
                on.CheckedChange += (_, e) => { lock (_host.EmuLock) { it.Enabled = e.IsChecked; dbg.Rebuild(); } };
                var del = UiUtil.Btn(_act, "Remove");
                del.Click += (_, _) =>
                {
                    lock (_host.EmuLock) { if (it is Breakpoint b2) dbg.RemoveBreakpoint(b2.Address); else if (it is Watchpoint w2) dbg.RemoveWatchpoint(w2); }
                    Fill();
                };
                row.AddView(on, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                row.AddView(del);
                list.AddView(row);
            }
        }
        add.Click += (_, _) =>
        {
            string text = (addr.Text ?? "").Trim();
            int dash = text.IndexOf('-', StringComparison.Ordinal);
            if (!dbg.TryParseAddress(dash < 0 ? text : text[..dash], out ushort a) || !dbg.TryParseAddress(dash < 0 ? text : text[(dash + 1)..], out ushort e2))
            { msg.Text = "The address is not hex or a label (first or first-last)"; return; }
            int k = Math.Max(0, kind.SelectedItemPosition);
            lock (_host.EmuLock)
            {
                BreakItem item = k == 0 ? dbg.AddBreakpoint(a) : dbg.AddWatchpoint(Math.Min(a, e2), Math.Max(a, e2), k is 1 or 3, k is 2 or 3);
                try { dbg.SetCondition(item, cond.Text ?? ""); msg.Text = "Added."; addr.Text = ""; cond.Text = ""; }
                catch (ExprException ex)
                {
                    msg.Text = "Condition: " + ex.Message;
                    if (item is Breakpoint b) dbg.RemoveBreakpoint(b.Address); else if (item is Watchpoint w) dbg.RemoveWatchpoint(w);
                }
            }
            Fill();
        };
        Fill();
        box.AddView(Text("exec stops before the instruction; a watchpoint stops at the read or write.", 12));
        box.AddView(kind);
        box.AddView(addr);
        box.AddView(cond);
        box.AddView(add);
        box.AddView(msg);
        box.AddView(list);
        var scroll = new ScrollView(_act);
        scroll.AddView(box);
        var dlg = new AlertDialog.Builder(_act).SetTitle("Breakpoints")!.SetView(scroll)!.SetPositiveButton("Done", (_, _) => Refresh())!.Create()!;
        dlg.Show();
        UiUtil.StyleDialog(_act, dlg);
    }

    void ShowTrace()
    {
        if (!_host.IsLoaded || _host.NetplayActive) return;
        var dbg = Dbg;
        var text = UiUtil.Mono(_act, 10);
        text.SetTextIsSelectable(true);
        bool lines = !dbg.Tracing && _traceFile.Length > 0 && File.Exists(_traceFile);
        text.Text = dbg.Tracing ? "Tracing to " + Path.GetFileName(_traceFile) + ". Stop to see the newest lines and share the file."
            : lines ? string.Join("\n", TailLines(_traceFile, 400))
            : "No trace yet. Start writes every instruction to a file: address, instruction, registers.";
        var scroll = TraceScroll(_act, text, wrap: !lines);
        var b = new AlertDialog.Builder(_act).SetTitle(dbg.Tracing ? "Trace (running)" : "Trace")!.SetView(scroll)!
            .SetPositiveButton(dbg.Tracing ? "Stop" : "Start", (_, _) => ToggleTrace())!
            .SetNegativeButton("Close", (_, _) => { })!;
        if (!dbg.Tracing && _traceFile.Length > 0 && File.Exists(_traceFile))
            b.SetNeutralButton("Share", (_, _) => ShareFiles.SharePath(_act, _traceFile, "text/plain", "Share the trace"));
        var dlg = b.Create()!;
        dlg.Show();
        UiUtil.StyleDialog(_act, dlg);
    }

    /// <summary>A trace dialog's body: the lines scroll both ways (they are wide), a message wraps.</summary>
    internal static ScrollView TraceScroll(Activity act, TextView text, bool wrap)
    {
        int pad = (int)(16 * act.Resources!.DisplayMetrics!.Density);
        text.SetPadding(pad, pad / 2, pad, 0);
        var scroll = new ScrollView(act);
        if (wrap) scroll.AddView(text);
        else
        {
            var hs = new HorizontalScrollView(act);
            hs.AddView(text);
            scroll.AddView(hs);
            scroll.Post(() => scroll.FullScroll(FocusSearchDirection.Down));
        }
        return scroll;
    }

    /// <summary>The last <paramref name="n"/> lines of a file, reading only its end (a trace grows by megabytes a second).</summary>
    static string[] TailLines(string path, int n)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long start = Math.Max(0, f.Length - 160L * n);
            f.Seek(start, SeekOrigin.Begin);
            using var r = new StreamReader(f);
            var lines = r.ReadToEnd().Split('\n');
            return lines.Skip(start > 0 ? 1 : 0).TakeLast(n).ToArray();
        }
        catch (IOException ex) { return [ex.Message]; }
    }

    void ToggleTrace()
    {
        var dbg = Dbg;
        try
        {
            if (dbg.Tracing) { lock (_host.EmuLock) dbg.StopTrace(); Toast("Trace stopped"); }
            else
            {
                _traceFile = Path.Combine(ShareFiles.Folder(_act), CpuDebugPanel.TraceFileName(_host.RomName));
                lock (_host.EmuLock) dbg.StartTrace(_traceFile);
                Toast("Tracing every instruction");
            }
        }
        catch (IOException ex) { Toast(ex.Message); }
        catch (UnauthorizedAccessException ex) { Toast(ex.Message); }
        _traceBtn.Text = dbg.Tracing ? "Trace ●" : "Trace";
    }

    void BreakNow()
    {
        var dbg = Dbg;
        if (_host.UserPaused) lock (_host.EmuLock) dbg.BreakNow("Paused");
        else dbg.RequestBreak();
    }

    void ToggleBp(ushort addr)
    {
        var dbg = Dbg;
        lock (_host.EmuLock) dbg.ToggleBreakpoint(addr);
        Refresh();
    }

    void Scroll(int instructions)
    {
        if (!_broken && _follow) { /* running: scrolling pins the view */ }
        _follow = false;
        var dbg = Dbg;
        lock (_host.EmuLock)
        {
            for (int i = 0; i < Math.Abs(instructions); i++)
                _top = instructions > 0 ? (ushort)(_top + Len(dbg, _top)) : Prev(dbg, _top);
        }
        Refresh();
    }

    static int Len(Debugger d, ushort a) { try { d.Disassemble(a, out int l); return Math.Max(1, l); } catch { return 1; } }

    static ushort Prev(Debugger d, ushort a)
    {
        for (int back = 3; back >= 1; back--)
        {
            ushort s = (ushort)(a - back);
            if ((ushort)(s + Len(d, s)) == a) return s;
        }
        return (ushort)(a - 1);
    }

    /// <summary>Picks a start address a few instructions before addr (heuristic backward disassembly).</summary>
    static ushort StartBefore(Debugger d, ushort addr, int lines)
    {
        for (int back = lines * 3; back >= 3; back--)
        {
            ushort s = (ushort)(addr - back);
            var starts = new List<ushort>();
            ushort cur = s; int guard = 0;
            while (guard++ < 64 && (ushort)(cur - s) < back) { starts.Add(cur); cur = (ushort)(cur + Len(d, cur)); }
            if (cur == addr && starts.Count >= lines) return starts[starts.Count - lines];
        }
        return addr;
    }

    // ------------------------------------------------------------------ capture / render

    static void Flags(StringBuilder sb, byte p)
    {
        const string names = "NV-BDIZC";
        for (int i = 0; i < 8; i++) sb.Append((p & (0x80 >> i)) != 0 ? names[i] : '.');
    }

    public override void Capture(Nes nes)
    {
        if (_host.NetplayActive) { _regText = "The debugger is not available during netplay."; _rows.Clear(); _netplay = true; return; }
        _netplay = false;
        var dbg = Dbg;
        var c = nes.Cpu; var p = nes.Ppu;
        _broken = dbg.Broken;
        var sb = _sb; sb.Clear();
        sb.Append(_broken ? "STOPPED: " + dbg.ReasonText : _host.UserPaused ? "Paused (emulation)" : "Running").Append('\n');
        sb.Append("PC ").Append(c.PC.ToString("X4", CultureInfo.InvariantCulture)).Append("  A ").Append(c.A.ToString("X2", CultureInfo.InvariantCulture)).Append("  X ").Append(c.X.ToString("X2", CultureInfo.InvariantCulture)).Append("  Y ").Append(c.Y.ToString("X2", CultureInfo.InvariantCulture))
          .Append("  SP ").Append(c.SP.ToString("X2", CultureInfo.InvariantCulture)).Append('\n');
        sb.Append("P ").Append(c.P.ToString("X2", CultureInfo.InvariantCulture)).Append(" [");
        Flags(sb, c.P);
        sb.Append("]  scan ").Append(p.Scanline).Append(" dot ").Append(p.Dot).Append(" fr ").Append(p.FrameCount);
        var lbl = dbg.Symbols.Label(c.PC);
        if (lbl != null) sb.Append('\n').Append(lbl).Append(':');
        _regText = sb.ToString();

        if (_broken && (dbg.StopCount != _lastStop || !_lastBroken)) { _lastStop = dbg.StopCount; _follow = true; }
        _lastBroken = _broken;
        if (_follow) _top = StartBefore(dbg, c.PC, 5);

        _rows.Clear();
        ushort addr = _top;
        int maxRows = Math.Max(12, _canvas.VisibleRows + 2);
        var bps = dbg.Breakpoints;
        for (int i = 0; i < maxRows && _rows.Count < MaxRows; i++)
        {
            var sym = dbg.Symbols.Find(addr);
            if (sym != null) _rows.Add(new Row { Addr = addr, IsLabel = true, Text = sym.Name + ":" });
            string text; int len;
            try { text = dbg.Disassemble(addr, out len); } catch { text = "???"; len = 1; }
            if (len < 1) len = 1;
            var row = new Row { Addr = addr, IsPc = addr == c.PC };
            var bytes = new StringBuilder();
            for (int k = 0; k < 3; k++) bytes.Append(k < len ? nes.Peek((ushort)(addr + k)).ToString("X2", CultureInfo.InvariantCulture) + " " : "   ");
            row.Text = addr.ToString("X4", CultureInfo.InvariantCulture) + "  " + bytes + " " + text + (sym != null && sym.Comment.Length > 0 ? "  ; " + sym.Comment : "");
            foreach (var b in bps)
                if (b.Address == addr) { row.HasBp = true; row.BpOff = !b.Enabled; row.BpCond = b.Condition.Length > 0 || b.BreakAfter > 1; }
            _rows.Add(row);
            addr = (ushort)(addr + len);
        }
    }

    bool _netplay;

    /// <summary>The Debug screen closes: a trace in progress is finished (its file is kept for sharing).</summary>
    public override void Close()
    {
        if (_dbg is { Tracing: true } d) lock (_host.EmuLock) d.StopTrace();
    }

    public override void Render()
    {
        if (!Loaded) { _regs.Text = "No ROM loaded."; return; }
        if (_netplay) { _regs.Text = _regText; _canvas.Rows = []; _canvas.Invalidate(); return; }
        if (_regs.Text != _regText) _regs.Text = _regText;
        _canvas.Rows = _rows.ToArray();
        _canvas.Stopped = _broken;
        _canvas.Invalidate();
    }

    // ------------------------------------------------------------------ disassembly drawing / touch

    sealed class DisasmCanvas : View
    {
        readonly DebuggerPanel _owner;
        readonly Paint _text = new() { AntiAlias = true, TextSize = 13f };
        readonly Paint _fill = new();
        readonly float _density;
        float _lineH;
        float _downY, _accum; bool _moved, _long;
        readonly Java.Lang.Runnable _longPress;
        public Row[] Rows = Array.Empty<Row>();
        public bool Stopped;
        int _cursor; // the row the D-pad picked (outlined while focused)

        public DisasmCanvas(Context c, DebuggerPanel owner) : base(c)
        {
            Focusable = true; // D-pad / remote: up / down move the cursor (scrolling at the edges), OK toggles a breakpoint
            _owner = owner;
            _longPress = new Java.Lang.Runnable(LongPress);
            _density = c.Resources!.DisplayMetrics!.Density;
            _text.SetTypeface(Typeface.Monospace);
            _text.TextSize = 12f * _density;
            _lineH = _text.FontSpacing + 3 * _density;
            SetBackgroundColor(Color.Rgb(0x18, 0x1B, 0x24));
        }

        public int VisibleRows => Height > 0 ? (int)(Height / _lineH) : 24;

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            float y = 0;
            float marginW = 22 * _density;
            _fill.Color = Color.Rgb(0x22, 0x26, 0x32);
            canvas.DrawRect(0, 0, marginW, Height, _fill);
            int ri = -1;
            foreach (var r in Rows)
            {
                ri++;
                if (y > Height) break;
                if (r.IsLabel)
                {
                    _text.Color = Color.Rgb(0x70, 0xD0, 0x90);
                    canvas.DrawText(r.Text, marginW + 6 * _density, y + _lineH - 6 * _density, _text);
                }
                else
                {
                    if (r.IsPc)
                    {
                        _fill.Color = Stopped ? Color.Rgb(0x8A, 0x6A, 0x10) : Color.Rgb(0x3A, 0x3F, 0x50);
                        canvas.DrawRect(marginW, y, Width, y + _lineH, _fill);
                    }
                    if (r.HasBp)
                    {
                        _fill.Color = r.BpOff ? Color.Gray : r.BpCond ? Color.Rgb(0xC0, 0x30, 0x90) : Color.Rgb(0xD0, 0x30, 0x30);
                        canvas.DrawCircle(marginW / 2, y + _lineH / 2, _lineH * 0.32f, _fill);
                    }
                    _text.Color = r.IsPc ? Color.White : UiUtil.Fg;
                    canvas.DrawText(r.Text, marginW + 6 * _density, y + _lineH - 6 * _density, _text);
                }
                if (IsFocused && !IsInTouchMode && ri == _cursor)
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
                    if (_cursor < Rows.Length && !Rows[_cursor].IsLabel) _owner.ToggleBp(Rows[_cursor].Addr);
                    return true;
            }
            return base.OnKeyDown(keyCode, e); // left / right: the focus moves on to the buttons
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
                case MotionEventActions.Cancel:
                    RemoveCallbacks(_longPress);
                    return true;
                case MotionEventActions.Up:
                    RemoveCallbacks(_longPress);
                    if (!_moved && !_long)
                    {
                        int row = (int)(e.GetY() / _lineH);
                        if (row >= 0 && row < Rows.Length) _owner.ToggleBp(Rows[row].Addr);
                    }
                    return true;
            }
            return base.OnTouchEvent(e);
        }

        /// <summary>A long press runs to the line (the NES debugger's run to cursor).</summary>
        void LongPress()
        {
            if (_moved) return;
            _long = true;
            int row = (int)(_downY / _lineH);
            if (row < 0 || row >= Rows.Length || Rows[row].IsLabel) return;
            PerformHapticFeedback(FeedbackConstants.LongPress);
            _owner.RunTo(Rows[row].Addr);
        }
    }
}
