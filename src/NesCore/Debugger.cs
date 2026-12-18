using System.Text;
using System.Globalization;

namespace NesCore;

public enum BreakKind { None, User, Breakpoint, Watch, Step, Cursor, Nmi, Irq, Brk, Scanline, Frame }

/// <summary>Common state of breakpoints and watchpoints: optional condition, hit counting and logpoint message.</summary>
public abstract class BreakItem
{
    public bool Enabled = true;
    /// <summary>Condition expression text ("" = always). Set through <see cref="Debugger.SetCondition"/>.</summary>
    public string Condition { get; internal set; } = "";
    /// <summary>Logpoint message ("" = a normal breakpoint). Set through <see cref="Debugger.SetLogMessage"/>.</summary>
    public string LogMessage { get; internal set; } = "";
    /// <summary>Only stop once <see cref="HitCount"/> has reached this value (0/1 = every hit).</summary>
    public int BreakAfter;
    /// <summary>Number of times the condition held (incremented even while still counting down BreakAfter).</summary>
    public int HitCount;
    internal DebugExpr? Expr;
    internal Func<ExprEnv, string>? Msg;
}

public sealed class Breakpoint : BreakItem
{
    public ushort Address;
}

public sealed class Watchpoint : BreakItem
{
    public ushort Start, End;
    public bool Read, Write = true;
}

/// <summary>
/// CPU debugger. Attach with <see cref="Nes.AttachDebugger"/>; while attached, <see cref="Nes.RunFrame"/> runs the
/// instruction loop in <see cref="RunFrame"/> which checks breakpoints / stepping conditions at instruction
/// boundaries. Nothing here is part of save states and nothing changes emulated behaviour: the CPU still executes
/// exactly the same Step() calls, only the loop around them differs. When no debugger is attached the cost is one
/// null check per frame (RunFrame) plus one bool test per CPU bus cycle (watchpoint flag).
///
/// A stop leaves emulation exactly at an instruction boundary (execute breakpoints/step: before the instruction at
/// PC; watchpoints/NMI/IRQ: after the instruction that triggered them). Any Continue/Step* call followed by
/// RunFrame resumes from there. All members must be used under the host's emulation lock (or from the emulation
/// thread), except <see cref="RequestBreak"/> and <see cref="Broken"/>.
/// </summary>
public sealed class Debugger : IDisposable
{
    enum Mode { Run, StepInto, StepOver, StepOut, Scanline, Frame }

    readonly Nes _nes;
    readonly bool[] _exec = new bool[0x10000];
    readonly List<Breakpoint> _bps = new();
    readonly List<Watchpoint> _watch = new();
    Watchpoint[] _watchArr = Array.Empty<Watchpoint>();

    public IReadOnlyList<Breakpoint> Breakpoints => _bps;
    public IReadOnlyList<Watchpoint> Watchpoints => _watch;

    public bool BreakOnNmi, BreakOnIrq, BreakOnBrk;

    /// <summary>True while emulation is stopped by the debugger.</summary>
    public volatile bool Broken;
    public BreakKind Reason { get; private set; }
    public string ReasonText { get; private set; } = "";
    /// <summary>Incremented on every stop (UI can detect a new stop).</summary>
    public int StopCount { get; private set; }

    volatile bool _breakReq;
    Mode _mode = Mode.Run;
    int _skipPc = -1;
    int _runTo = -1;           // run-to-cursor address
    int _overPc = -1, _overSp; // step over: stop when PC/SP return here
    int _outSp;                // step out: stop after RTS/RTI leaves SP above this
    int _startScanline;
    bool _watchHit;
    string _watchText = "";

    // trace
    StreamWriter? _trace;
    public bool Tracing => _trace != null;

    // symbols / code-data logger / log pane
    public Symbols Symbols { get; }
    /// <summary>Code/data log for the current cartridge (null until created; recording only while <see cref="CdlLogging"/>).</summary>
    public Cdl? Cdl { get; private set; }
    public bool CdlLogging => Cdl is { Logging: true };
    Cartridge? _cart;
    readonly ExprEnv _env = new();
    int _curPc, _curEnd; bool _curInd;
    readonly List<string> _log = new();
    /// <summary>Incremented whenever a logpoint line is added or the log is cleared.</summary>
    public int LogVersion { get; private set; }
    const int MaxLog = 2000;

    public Debugger(Nes nes)
    {
        _nes = nes; _env.Nes = nes;
        Symbols = new Symbols(nes);
        CartChanged();
    }

    /// <summary>Called when the loaded cartridge object changed (new ROM): reloads symbol files and drops the CDL.</summary>
    void CartChanged()
    {
        _cart = _nes.Cart;
        StopCdl();
        Cdl = null;
        Symbols.Clear();
        if (_cart != null && !string.IsNullOrEmpty(_cart.Path)) Symbols.LoadForRom(_cart.Path);
        foreach (var b in _bps) Recompile(b);
        foreach (var w in _watch) Recompile(w);
    }

    // ------------------------------------------------------------------ conditions / logpoints

    int? Resolve(string name) => Symbols.Resolve(name);

    /// <summary>Sets (or clears with "") the condition expression. Throws <see cref="ExprException"/> on a syntax error.</summary>
    public void SetCondition(BreakItem item, string text)
    {
        text = text.Trim();
        item.Expr = text.Length == 0 ? null : DebugExpr.Parse(text, Resolve);
        item.Condition = text;
    }

    /// <summary>Sets (or clears with "") a logpoint message with {expr} / {expr:X2} placeholders. A logpoint never stops.</summary>
    public void SetLogMessage(BreakItem item, string text)
    {
        item.Msg = text.Length == 0 ? null : DebugExpr.CompileMessage(text, Resolve);
        item.LogMessage = text;
    }

    void Recompile(BreakItem b)
    {
        try { if (b.Condition.Length > 0) b.Expr = DebugExpr.Parse(b.Condition, Resolve); } catch (ExprException) { b.Expr = null; }
        try { if (b.LogMessage.Length > 0) b.Msg = DebugExpr.CompileMessage(b.LogMessage, Resolve); } catch (ExprException) { b.Msg = null; }
    }

    public void ResetHitCounts() { foreach (var b in _bps) b.HitCount = 0; foreach (var w in _watch) w.HitCount = 0; }

    /// <summary>Evaluates condition / hit count / logpoint. True = stop.</summary>
    bool ShouldBreak(BreakItem b, int address, int value, bool write)
    {
        if (b.Expr != null)
        {
            _env.Address = address; _env.Value = value; _env.IsWrite = write;
            try { if (!b.Expr.EvalBool(_env)) return false; } catch { return false; }
        }
        b.HitCount++;
        if (b.BreakAfter > 1 && b.HitCount < b.BreakAfter) return false;
        if (b.Msg != null)
        {
            _env.Address = address; _env.Value = value; _env.IsWrite = write;
            try { AddLog(b.Msg(_env)); } catch { }
            return false;
        }
        return true;
    }

    public void AddLog(string line)
    {
        lock (_log) { _log.Add(line); if (_log.Count > MaxLog) _log.RemoveRange(0, _log.Count - MaxLog); LogVersion++; }
    }

    public string[] LogSnapshot() { lock (_log) return _log.ToArray(); }
    public void ClearLog() { lock (_log) { _log.Clear(); LogVersion++; } }

    // ------------------------------------------------------------------ code / data logger

    /// <summary>Creates the CDL for the current ROM if needed and starts recording.</summary>
    public Cdl StartCdl()
    {
        if (!_nes.IsLoaded) throw new InvalidOperationException("No ROM loaded");
        Cdl ??= new Cdl(_nes);
        Cdl.Logging = true;
        _nes.CdlHook = Cdl;
        Rebuild();
        return Cdl;
    }

    public void StopCdl()
    {
        if (Cdl != null) Cdl.Logging = false;
        _nes.CdlHook = null;
        Rebuild();
    }

    /// <summary>Replaces the CDL contents from a file (FCEUX format).</summary>
    public void LoadCdl(string path)
    {
        Cdl ??= new Cdl(_nes);
        Cdl.Load(path);
    }

    // ------------------------------------------------------------------ symbol-aware disassembly

    /// <summary>
    /// Disassembles at addr using labels for operands and (when a CDL exists) shows runs of known data bytes as ".db".
    /// </summary>
    public string Disassemble(ushort addr, out int len)
    {
        var cdl = Cdl;
        if (cdl != null && addr >= 0x8000)
        {
            var m = _nes.Mapper;
            int off = m.CpuToPrgOffset(addr);
            if (off >= 0 && !cdl.IsCode(off) && cdl.IsData(off))
            {
                int n = 1;
                while (n < 8 && addr + n < 0x10000 && off + n < cdl.Prg.Length && m.CpuToPrgOffset((ushort)(addr + n)) == off + n
                       && !cdl.IsCode(off + n) && cdl.IsData(off + n) && Symbols.Find((ushort)(addr + n)) == null) n++;
                var sb = new StringBuilder(".db ");
                for (int i = 0; i < n; i++) { if (i > 0) sb.Append(','); sb.Append('$').Append(_nes.Peek((ushort)(addr + i)).ToString("X2", CultureInfo.InvariantCulture)); }
                len = n;
                return sb.ToString();
            }
        }
        return Disassembler.Disassemble(_nes.Peek, addr, out len, Symbols.Count == 0 ? null : a => Symbols.Label(a));
    }

    /// <summary>Resolves "label", "$hex" or "hex" to a CPU address.</summary>
    public bool TryParseAddress(string text, out ushort addr)
    {
        text = text.Trim(); addr = 0;
        if (text.Length == 0) return false;
        string h = text.TrimStart('$');
        if (int.TryParse(h, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out int v) && v >= 0 && v <= 0xFFFF && (text[0] == '$' || Symbols.Resolve(text) == null))
        { addr = (ushort)v; return true; }
        int? r = Symbols.Resolve(text);
        if (r != null) { addr = (ushort)r.Value; return true; }
        return false;
    }

    // ------------------------------------------------------------------ configuration

    public Breakpoint AddBreakpoint(ushort addr, bool enabled = true)
    {
        foreach (var b in _bps) if (b.Address == addr) { b.Enabled = enabled; Rebuild(); return b; }
        var n = new Breakpoint { Address = addr, Enabled = enabled };
        _bps.Add(n); Rebuild();
        return n;
    }

    public void RemoveBreakpoint(ushort addr) { _bps.RemoveAll(b => b.Address == addr); Rebuild(); }
    public Breakpoint? FindBreakpoint(ushort addr) { foreach (var b in _bps) if (b.Address == addr) return b; return null; }

    /// <summary>Toggles a breakpoint at addr (adds it if missing, removes otherwise). Returns true if now present.</summary>
    public bool ToggleBreakpoint(ushort addr)
    {
        if (FindBreakpoint(addr) != null) { RemoveBreakpoint(addr); return false; }
        AddBreakpoint(addr); return true;
    }

    public Watchpoint AddWatchpoint(ushort start, ushort end, bool read, bool write)
    {
        var w = new Watchpoint { Start = Math.Min(start, end), End = Math.Max(start, end), Read = read, Write = write };
        _watch.Add(w); Rebuild();
        return w;
    }

    public void RemoveWatchpoint(Watchpoint w) { _watch.Remove(w); Rebuild(); }

    /// <summary>Call after changing Enabled flags on breakpoints/watchpoints.</summary>
    public void Rebuild()
    {
        Array.Clear(_exec);
        foreach (var b in _bps) if (b.Enabled) _exec[b.Address] = true;
        _watchArr = _watch.Where(w => w.Enabled && (w.Read || w.Write)).ToArray();
        _nes.SetDbgWatch(_watchArr.Length > 0 || CdlLogging);
    }

    internal void OnDetach() { _nes.SetDbgWatch(false); _nes.CdlHook = null; if (Cdl != null) Cdl.Logging = false; StopTrace(); }

    // ------------------------------------------------------------------ watchpoints (called from the bus)

    internal void OnAccess(ushort addr, byte value, bool write)
    {
        if (!write && addr >= 0x8000 && CdlLogging && !(addr >= _curPc && addr <= _curEnd)) Cdl!.MarkData(addr, _curInd);
        if (_watchHit) return;
        foreach (var w in _watchArr)
        {
            if (addr < w.Start || addr > w.End) continue;
            if (write ? !w.Write : !w.Read) continue;
            if (!ShouldBreak(w, addr, value, write)) continue;
            _watchHit = true;
            _watchText = $"Watchpoint: {(write ? "write" : "read")} ${addr:X4} = ${value:X2}";
            return;
        }
    }

    // ------------------------------------------------------------------ run control

    /// <summary>Asks a running emulation to stop at the next instruction boundary (thread-safe).</summary>
    public void RequestBreak() => _breakReq = true;

    /// <summary>Stops immediately (between instructions); call under the emulation lock.</summary>
    public void BreakNow(string text = "Paused") { Stop(BreakKind.User, text); }

    void Stop(BreakKind kind, string text)
    {
        Reason = kind; ReasonText = text; _mode = Mode.Run; _runTo = -1;
        StopCount++;
        Broken = true;
    }

    void Resume(Mode mode)
    {
        _mode = mode;
        _skipPc = _nes.Cpu.PC;
        _watchHit = false;
        _breakReq = false;
        Broken = false;
    }

    public void Continue() { _runTo = -1; Resume(Mode.Run); }

    public void StepInto() { _runTo = -1; Resume(Mode.StepInto); }

    public void StepOver()
    {
        var cpu = _nes.Cpu;
        _runTo = -1;
        _overPc = -1;
        if (_nes.Peek(cpu.PC) == 0x20) { _overPc = (ushort)(cpu.PC + 3); _overSp = cpu.SP; }
        Resume(Mode.StepOver);
    }

    public void StepOut() { _runTo = -1; _outSp = _nes.Cpu.SP; Resume(Mode.StepOut); }

    public void RunToCursor(ushort addr) { Resume(Mode.Run); _runTo = addr; }

    public void StepScanline() { _runTo = -1; _startScanline = _nes.Ppu.Scanline; Resume(Mode.Scanline); }

    public void StepFrame() { _runTo = -1; Resume(Mode.Frame); }

    // ------------------------------------------------------------------ trace logger

    public void StartTrace(string path) { StopTrace(); _trace = new StreamWriter(path, false, new UTF8Encoding(false), 1 << 16); }

    public void StopTrace() { var t = _trace; _trace = null; t?.Dispose(); }

    /// <summary>Closes the trace log (detaching from the console does too).</summary>
    public void Dispose() => StopTrace();

    void WriteTrace()
    {
        var nes = _nes; var c = nes.Cpu;
        string dis = Disassembler.Disassemble(nes.Peek, c.PC, out int len);
        var sb = new StringBuilder(96);
        sb.Append(c.PC.ToString("X4", CultureInfo.InvariantCulture)).Append("  ");
        var bytes = new StringBuilder();
        for (int i = 0; i < len; i++) { if (i > 0) bytes.Append(' '); bytes.Append(nes.Peek((ushort)(c.PC + i)).ToString("X2", CultureInfo.InvariantCulture)); }
        sb.Append(bytes.ToString().PadRight(8)).Append(dis.StartsWith('*') ? " " : "  ").Append(dis.PadRight(dis.StartsWith('*') ? 31 : 32));
        sb.Append(CultureInfo.InvariantCulture, $"A:{c.A:X2} X:{c.X:X2} Y:{c.Y:X2} P:{c.P:X2} SP:{c.SP:X2} PPU:{nes.Ppu.Scanline,3},{nes.Ppu.Dot,3} CYC:{nes.CycleCount}");
        _trace!.WriteLine(sb.ToString());
    }

    // ------------------------------------------------------------------ the instruction loop

    /// <summary>
    /// Debug version of Nes.RunFrame. Returns true if the frame completed (even if a stop was also requested at that
    /// very instruction), false if it stopped mid-frame. When already <see cref="Broken"/> returns false immediately.
    /// </summary>
    internal bool RunFrame()
    {
        if (Broken) return false;
        var nes = _nes; var cpu = nes.Cpu; var ppu = nes.Ppu;
        if (nes.Cart != _cart) CartChanged();
        long frame = ppu.FrameCount;
        int skip = _skipPc; _skipPc = -1;
        _watchHit = false;
        while (true)
        {
            if (_breakReq) { _breakReq = false; Stop(BreakKind.User, "Paused"); return false; }
            ushort pc = cpu.PC;
            if (pc != skip)
            {
                if (nes.Hooks?.ExecMask is { } hx && hx[pc]) nes.Hooks.OnExec(pc);
                if (_exec[pc])
                {
                    var bp = FindBreakpoint(pc);
                    if (bp != null && bp.Enabled && ShouldBreak(bp, pc, 0, false)) { Stop(BreakKind.Breakpoint, $"Breakpoint at ${pc:X4}"); return false; }
                }
                if (pc == _runTo) { Stop(BreakKind.Cursor, $"Run to cursor ${pc:X4}"); return false; }
            }
            skip = -1;

            byte op = 0;
            bool needOp = BreakOnBrk || _mode == Mode.StepOut;
            if (needOp) op = nes.Peek(pc);
            if (BreakOnBrk && op == 0x00) { Stop(BreakKind.Brk, $"BRK at ${pc:X4}"); return false; }

            if (_trace != null) WriteTrace();
            bool cdl = CdlLogging;
            byte cop = 0;
            if (cdl)
            {
                cop = nes.Peek(pc);
                int clen = Disassembler.Length(cop);
                _curPc = pc; _curEnd = pc + clen; _curInd = Disassembler.IsIndirectData(cop);
                Cdl!.MarkCode(pc, clen);
            }
            cpu.Step();
            if (cdl && cop == 0x6C) Cdl!.MarkIndirectCode(cpu.PC);

            bool stopped = false;
            if (cpu.IntrKind != 0)
            {
                byte k = cpu.IntrKind; cpu.IntrKind = 0;
                if (k == 1 && BreakOnNmi) { Stop(BreakKind.Nmi, $"NMI -> ${cpu.PC:X4}"); stopped = true; }
                else if (k == 2 && BreakOnIrq) { Stop(BreakKind.Irq, $"IRQ -> ${cpu.PC:X4}"); stopped = true; }
            }
            if (!stopped && _watchHit) { _watchHit = false; Stop(BreakKind.Watch, _watchText); stopped = true; }
            if (!stopped)
            {
                switch (_mode)
                {
                    case Mode.StepInto: Stop(BreakKind.Step, "Step"); stopped = true; break;
                    case Mode.StepOver:
                        if (_overPc < 0 || (cpu.PC == _overPc && cpu.SP == _overSp)) { Stop(BreakKind.Step, "Step over"); stopped = true; }
                        break;
                    case Mode.StepOut:
                        if ((op == 0x60 || op == 0x40) && cpu.SP > _outSp) { Stop(BreakKind.Step, "Step out"); stopped = true; }
                        break;
                    case Mode.Scanline:
                        if (ppu.Scanline != _startScanline) { Stop(BreakKind.Scanline, $"Scanline {ppu.Scanline}"); stopped = true; }
                        break;
                }
            }

            bool done = ppu.FrameCount != frame;
            if (stopped) return done;
            if (done)
            {
                if (_mode == Mode.Frame) { Stop(BreakKind.Frame, $"Frame {ppu.FrameCount}"); }
                return true;
            }
        }
    }
}
