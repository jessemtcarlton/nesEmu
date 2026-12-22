using System.Text;
using Android.Content;
using Android.Graphics;
using Android.Views;
using NesCore;
using System.Globalization;

namespace NesAndroid.Debug;

/// <summary>
/// Owns the debugger shared by the debug screen: attached when the Debugger tab opens, detached when the screen is left
/// unless breakpoints / watchpoints are armed. A stop is always continued on leaving so the game never stays frozen.
/// </summary>
public static class DebugSession
{
    static Debugger? _shared;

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
            var d = _shared;
            if (d == null || host.Nes.Debugger != d) return;
            if (d.Broken) d.Continue();
            bool armed = d.Breakpoints.Any(b => b.Enabled) || d.Watchpoints.Any(w => w.Enabled) || d.BreakOnNmi || d.BreakOnIrq || d.BreakOnBrk;
            if (!armed) host.Nes.DetachDebugger();
        }
    }
}

/// <summary>
/// Debugger tab: disassembly around PC with labels (current line highlighted, tap a line to toggle a breakpoint, drag to
/// scroll), registers, stop reason and Run / Break / Step into / Step over / Step out / Frame buttons.
/// </summary>
public sealed class DebuggerPanel : DebugPanel
{
    sealed class Row
    {
        public ushort Addr; public bool IsLabel, IsPc, HasBp, BpOff, BpCond; public string Text = "";
    }

    readonly EmulatorHost _host;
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

    public DebuggerPanel(Context c, EmulatorHost host)
    {
        _host = host;
        float d = c.Resources!.DisplayMetrics!.Density;
        _root = new LinearLayout(c) { Orientation = Android.Widget.Orientation.Vertical };
        _root.SetPadding((int)(6 * d), (int)(6 * d), (int)(6 * d), (int)(6 * d));
        _regs = UiUtil.Mono(c, 12);

        LinearLayout Row2() => new(c) { Orientation = Android.Widget.Orientation.Horizontal };
        void Add(LinearLayout row, string text, Action act)
        {
            var b = UiUtil.Btn(c, text);
            b.Click += (_, _) => act();
            row.AddView(b, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = (int)(3 * d), BottomMargin = (int)(3 * d) });
        }
        var r1 = Row2(); var r2 = Row2();
        Add(r1, "Run", () => Cmd(null)); Add(r1, "Break", BreakNow); Add(r1, "Frame", () => Cmd(dbg => dbg.StepFrame()));
        Add(r2, "Into", () => Cmd(dbg => dbg.StepInto())); Add(r2, "Over", () => Cmd(dbg => dbg.StepOver()));
        Add(r2, "Out", () => Cmd(dbg => dbg.StepOut())); Add(r2, "PC", () => { _follow = true; _lastStop = -1; Refresh(); });

        _canvas = new DisasmCanvas(c, this);
        _root.AddView(_regs);
        _root.AddView(r1);
        _root.AddView(r2);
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

    public override void Render()
    {
        if (!Loaded) { _regs.Text = "No ROM loaded."; return; }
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
        float _downY, _accum; bool _moved;
        public Row[] Rows = Array.Empty<Row>();
        public bool Stopped;
        int _cursor; // the row the D-pad picked (outlined while focused)

        public DisasmCanvas(Context c, DebuggerPanel owner) : base(c)
        {
            Focusable = true; // D-pad / remote: up / down move the cursor (scrolling at the edges), OK toggles a breakpoint
            _owner = owner;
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
                    _downY = e.GetY(); _accum = 0; _moved = false; return true;
                case MotionEventActions.Move:
                {
                    float dy = e.GetY() - _downY;
                    if (Math.Abs(dy) > 8 * _density) _moved = true;
                    if (_moved)
                    {
                        _accum += dy; _downY = e.GetY();
                        int n = (int)(_accum / _lineH);
                        if (n != 0) { _accum -= n * _lineH; _owner.Scroll(-n); }
                    }
                    return true;
                }
                case MotionEventActions.Up:
                    if (!_moved)
                    {
                        int row = (int)(e.GetY() / _lineH);
                        if (row >= 0 && row < Rows.Length) _owner.ToggleBp(Rows[row].Addr);
                    }
                    return true;
            }
            return base.OnTouchEvent(e);
        }
    }
}
