namespace NesCore.Inspect.Cpu;

/// <summary>
/// The debugger's hook on one processor (<see cref="DebugCpu"/>): its breakpoints, its step request and its share of the trace
/// log. The processor calls <see cref="Exec"/> before each instruction and, while <see cref="WatchesAccess"/> is set,
/// <see cref="Access(long, int, bool)"/> for each read and write. A processor with no hook spends one null test an instruction; a hook with no
/// breakpoints, no step and no trace returns at once. Nothing here is console state.
/// </summary>
public sealed class CpuDebugHook
{
    enum StepMode : byte { None, Into, Over, Out, ToAddress, Until, Frame, Scanline, ScanlineAt }

    readonly CpuDebugSession _session;
    readonly List<CpuBreakpoint> _breakpoints = [];
    CpuBreakpoint[] _exec = [], _access = [];
    StepMode _step;
    long _stepTarget, _stepSp;
    int _intoSlots; // delay slots a step into still runs before it stops
    bool _returned;
    Func<bool>? _until;
    CpuBreakpoint? _accessHit;
    long _accessAddress;
    bool _accessWrite;
    // the raster step: the frame and line at its start, and the line asked for
    long _stepFrame;
    int _stepLine, _stepLineTarget;
    bool _stepLineLeft;
    // the code/data logger: the instruction running now (its accesses inside it are its own fetches, not data) and the flow of
    // the one before (a jump or call that landed somewhere else marks a jump target or a subroutine entry)
    long _insnPc = -1, _insnNext = -1;
    DisasmFlow _insnFlow;
    int _insnSlots;
    // step out on a processor whose calls keep the return address in a register: the calls entered and not yet returned from, the
    // instructions still to run before a return lands (its delay slots; -1: no return seen yet), the address the last instruction
    // falls through to, and the instructions since the last one that changed the flow (an interrupt shows as a landing elsewhere
    // after an instruction that did not jump)
    int _outDepth, _outPending = -1, _outSinceFlow;
    long _outNext = -1;

    internal CpuDebugHook(CpuDebugSession session, DebugCpu cpu, int index)
    {
        _session = session;
        Cpu = cpu;
        Index = index;
    }

    /// <summary>The session this hook belongs to.</summary>
    public CpuDebugSession Session => _session;

    /// <summary>The processor's place in the core's list (<see cref="ICpuDebugger.DebugCpus"/>).</summary>
    public int Index { get; }

    /// <summary>The processor this hook watches.</summary>
    public DebugCpu Cpu { get; }

    /// <summary>The breakpoints of this processor (change them through <see cref="Add"/> and <see cref="Remove"/>).</summary>
    public IReadOnlyList<CpuBreakpoint> Breakpoints => _breakpoints;

    /// <summary>True while a read or write breakpoint is enabled, or an observer (<see cref="CpuDebugSession.Observer"/>) wants
    /// the accesses: only then does the processor report them.</summary>
    public bool WatchesAccess { get; private set; }

    /// <summary>True when <see cref="Exec"/> has nothing to do (no breakpoint, step, trace, observer or break request), so a processor may skip it.</summary>
    internal bool Idle => _exec.Length == 0 && _step == StepMode.None && !_session.Tracing && !_session.BreakRequested && _accessHit == null && _session.Observer == null && _session.Cdl is not { Logging: true };

    public CpuBreakpoint Add(CpuBreakKind kind, long start, long end, string? condition = null)
    {
        var b = new CpuBreakpoint { Kind = kind, Start = start, End = Math.Max(start, end) };
        b.SetCondition(condition);
        _breakpoints.Add(b);
        Rebuild();
        return b;
    }

    public void Remove(CpuBreakpoint b)
    {
        _breakpoints.Remove(b);
        Rebuild();
    }

    /// <summary>Call after changing a breakpoint's fields (its range or <see cref="CpuBreakpoint.Enabled"/>).</summary>
    public void Rebuild()
    {
        _exec = _breakpoints.Where(b => b.Enabled && b.Kind == CpuBreakKind.Exec).ToArray();
        _access = _breakpoints.Where(b => b.Enabled && b.Kind != CpuBreakKind.Exec).ToArray();
        WatchesAccess = _access.Length > 0 || _session.Observer is { WantsAccess: true } || _session.Cdl is { Logging: true };
    }

    internal void StepInto()
    {
        _step = StepMode.Into;
        _intoSlots = Cpu.StepsOverDelaySlots && (Cpu.Disassemble(Cpu.Pc).Flow & (DisasmFlow.Jump | DisasmFlow.Call | DisasmFlow.Return)) != 0 ? Cpu.DelaySlots : 0;
    }

    /// <summary>Step over: a call runs whole and the stop comes at the instruction after it (with the stack back where it was);
    /// any other instruction is a step into.</summary>
    internal void StepOver()
    {
        var line = Cpu.Disassemble(Cpu.Pc);
        if ((line.Flow & DisasmFlow.Call) == 0) { StepInto(); return; }
        _step = StepMode.Over;
        _stepTarget = Cpu.ReturnAddress(Cpu.Pc, line) & CpuDebugView.AddressMask(Cpu);
        _stepSp = Cpu.StackPointer;
    }

    /// <summary>Step out: runs until a return leaves the stack above where it is now.</summary>
    internal void StepOut()
    {
        _step = StepMode.Out;
        _stepSp = Cpu.StackPointer;
        _returned = false;
        _outDepth = 0;
        _outPending = -1;
        _outSinceFlow = 0;
        _outNext = -1;
        // the instruction stopped at runs first (it may be the return itself)
        if (Cpu.LinkRegisterCalls) OutDoneByCalls(Cpu.Pc);
    }

    /// <summary>Runs to <paramref name="address"/> (run to cursor).</summary>
    internal void RunTo(long address)
    {
        _step = StepMode.ToAddress;
        _stepTarget = address;
    }

    /// <summary>Runs while <paramref name="keepGoing"/> holds, asking it before each instruction from the next one on (a source-line
    /// step: run until the line changes). It is called on the emulation thread and must only read.</summary>
    internal void StepUntil(Func<bool> keepGoing)
    {
        _until = keepGoing;
        _step = StepMode.Until;
    }

    /// <summary>Runs to the first instruction of the next frame (<see cref="IDebugRaster"/>).</summary>
    internal void RunToFrame(IDebugRaster raster)
    {
        _stepFrame = raster.DebugFrame;
        _step = StepMode.Frame;
    }

    /// <summary>Runs to the first instruction on another line (<paramref name="line"/> &lt; 0: the next line; else that line,
    /// after leaving the line the processor is on now).</summary>
    internal void RunToScanline(IDebugRaster raster, int line)
    {
        _stepLine = raster.DebugScanline;
        _stepFrame = raster.DebugFrame;
        _stepLineTarget = line;
        _stepLineLeft = false;
        _step = line < 0 ? StepMode.Scanline : StepMode.ScanlineAt;
    }

    internal void ClearStep() { _step = StepMode.None; _until = null; }

    /// <summary>Forgets the instruction the logger saw last (a state load or a new log: the next one starts afresh).</summary>
    internal void ForgetFlow() { _insnPc = _insnNext = -1; _insnFlow = DisasmFlow.None; _insnSlots = 0; }

    /// <summary>The processor is about to run the instruction at <paramref name="pc"/>. May stop the console here (the call then
    /// returns when the debugger resumes it). The trace logs the instruction after any stop, as it is about to run, so a trace
    /// started at a stop begins with the instruction stopped at.</summary>
    public void Exec(long pc)
    {
        _session.Observer?.Exec(Index, Cpu, pc);
        if (_accessHit != null)
        {
            var b = _accessHit;
            _accessHit = null;
            b.Hits++;
            _session.Stop(this, pc, $"{(_accessWrite ? "write" : "read")} of ${_accessAddress:X} ({b})", b);
        }
        else if (_step != StepMode.None && StepDone(pc))
        {
            _step = StepMode.None;
            _session.Stop(this, pc, "step");
        }
        else if (ExecHit(pc) is { } b)
        {
            b.Hits++;
            _session.Stop(this, pc, $"breakpoint {b}", b);
        }
        else if (_session.BreakRequested) _session.Stop(this, pc, "break");
        // after the stops: a log started at a stop then counts the instruction stopped at, which runs next
        if (_session.Cdl is { Logging: true } cdl) LogCode(cdl, pc);
        if (_session.Tracing && (_session.TraceFilter is not { } f || f.Keeps(Index, Cpu, pc))) _session.Trace(this, pc);
    }

    void LogCode(CodeDataLog cdl, long pc)
    {
        var map = _session.CdlMap;
        if (map == null) return;
        var line = Cpu.Disassemble(pc);
        int len = Math.Max(1, line.Length);
        long mask = CpuDebugView.AddressMask(Cpu);
        long first = map.CdlOffsetOf(Index, pc);
        if (first >= 0)
        {
            cdl.Mark(first, CodeDataLog.Code);
            for (int i = 1; i < len; i++) cdl.Mark(map.CdlOffsetOf(Index, (pc + i) & mask), CodeDataLog.Code);
            if (_insnNext >= 0 && pc != _insnNext && (_insnFlow & (DisasmFlow.Jump | DisasmFlow.Call | DisasmFlow.Conditional)) != 0)
                cdl.Mark(first, (_insnFlow & DisasmFlow.Call) != 0 ? CodeDataLog.SubEntry : CodeDataLog.JumpTarget);
        }
        _insnPc = pc;
        _insnNext = (pc + len) & mask;
        // a jump's delay slots run before it lands: the landing is still the jump's
        if (_insnSlots > 0) _insnSlots--;
        else
        {
            _insnFlow = line.Flow;
            if ((line.Flow & (DisasmFlow.Jump | DisasmFlow.Call | DisasmFlow.Return)) != 0) _insnSlots = Cpu.DelaySlots;
        }
    }

    CpuBreakpoint? ExecHit(long pc)
    {
        var exec = _exec;
        for (int i = 0; i < exec.Length; i++)
        {
            var b = exec[i];
            if (pc < b.Start || pc > b.End) continue;
            if (b.Compiled != null && !b.Compiled.Holds(Cpu)) continue;
            if (!b.Pass()) continue;
            if (b.LogMessage != null) { b.Hits++; _session.AddLog(this, pc, b); continue; }
            return b;
        }
        return null;
    }

    bool StepDone(long pc)
    {
        switch (_step)
        {
            case StepMode.Into:
                if (_intoSlots > 0) { _intoSlots--; return false; } // the jump's delay slot runs with it (DebugCpu.StepsOverDelaySlots)
                return true;
            case StepMode.ToAddress: return pc == _stepTarget;
            case StepMode.Over: return pc == _stepTarget && Cpu.StackPointer >= _stepSp;
            case StepMode.Until: return _until == null || !_until();
            case StepMode.Frame: return _session.Raster is not { } r || r.DebugFrame != _stepFrame;
            case StepMode.Scanline:
                return _session.Raster is not { } rs || rs.DebugScanline != _stepLine || rs.DebugFrame != _stepFrame;
            case StepMode.ScanlineAt:
                if (_session.Raster is not { } ra) return true;
                int now = ra.DebugScanline;
                if (now != _stepLine || ra.DebugFrame != _stepFrame) _stepLineLeft = true;
                return _stepLineLeft && now == _stepLineTarget;
            default:
                if (Cpu.LinkRegisterCalls) return OutDoneByCalls(pc);
                // out: the previous instruction was a return that left the stack above the starting point
                if (_returned && Cpu.StackPointer > _stepSp) return true;
                _returned = (Cpu.Disassemble(pc).Flow & DisasmFlow.Return) != 0;
                return false;
        }
    }

    /// <summary>Step out where calls do not use the stack: counts the calls (and the interrupts, seen as a landing away from the next
    /// instruction after one that did not jump) and their returns, and stops once a return at depth 0 has landed, after its delay
    /// slots.</summary>
    bool OutDoneByCalls(long pc)
    {
        if (_outPending >= 0)
        {
            if (_outPending == 0) return true;
            _outPending--;
            return false;
        }
        if (_outNext >= 0 && pc != _outNext && _outSinceFlow > Cpu.DelaySlots) _outDepth++;
        var line = Cpu.Disassemble(pc);
        _outNext = (pc + Math.Max(1, line.Length)) & CpuDebugView.AddressMask(Cpu);
        _outSinceFlow = line.Flow != DisasmFlow.None ? 0 : _outSinceFlow + 1;
        if ((line.Flow & DisasmFlow.Call) != 0) _outDepth++;
        else if ((line.Flow & DisasmFlow.Return) != 0 && (line.Flow & DisasmFlow.Conditional) == 0)
        {
            if (_outDepth == 0) _outPending = Cpu.DelaySlots;
            else _outDepth--;
        }
        return false;
    }

    /// <summary>The processor reads (<paramref name="write"/> false) or writes <paramref name="address"/>; called only while
    /// <see cref="WatchesAccess"/>. A matching breakpoint stops the console before the next instruction.</summary>
    public void Access(long address, int value, bool write) => Access(address, value, write, 0);

    /// <summary>As <see cref="Access(long, int, bool)"/>, with the access's width in bytes (0: not known, or one byte), for the
    /// observer's alignment checks.</summary>
    public void Access(long address, int value, bool write, int size)
    {
        _session.Observer?.Access(Index, Cpu, address, value, write, size);
        if (!write && _session.Cdl is { Logging: true } cdl) LogData(cdl, address, size);
        if (_accessHit != null || _access.Length == 0) return;
        var access = _access;
        for (int i = 0; i < access.Length; i++)
        {
            var b = access[i];
            if (address < b.Start || address > b.End || (b.Kind == CpuBreakKind.Write) != write) continue;
            if (b.Compiled != null && !b.Compiled.Holds(Cpu)) continue;
            if (!b.Pass()) continue;
            if (b.LogMessage != null) { b.Hits++; _session.AddLog(this, Cpu.Pc, b); continue; }
            _accessHit = b;
            _accessAddress = address;
            _accessWrite = write;
            return;
        }
    }

    void LogData(CodeDataLog cdl, long address, int size)
    {
        var map = _session.CdlMap;
        if (map == null) return;
        long mask = CpuDebugView.AddressMask(Cpu);
        for (int i = 0; i < Math.Max(1, size); i++)
        {
            long a = (address + i) & mask;
            // the instruction's own bytes (the SM83's, SPC700's and 6502's fetches go through the same funnel) are code, not data
            if (_insnPc >= 0 && ((a - _insnPc) & mask) < ((_insnNext - _insnPc) & mask)) continue;
            long off = map.CdlOffsetOf(Index, a);
            if (off >= 0) cdl.Mark(off, CodeDataLog.Data);
        }
    }
}
