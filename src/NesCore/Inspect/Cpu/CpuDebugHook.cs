namespace NesCore.Inspect.Cpu;

/// <summary>
/// The debugger's hook on one processor (<see cref="DebugCpu"/>): its breakpoints, its step request and its share of the trace
/// log. The processor calls <see cref="Exec"/> before each instruction and, while <see cref="WatchesAccess"/> is set,
/// <see cref="Access(long, int, bool)"/> for each read and write. A processor with no hook spends one null test an instruction; a hook with no
/// breakpoints, no step and no trace returns at once. Nothing here is console state.
/// </summary>
public sealed class CpuDebugHook
{
    enum StepMode : byte { None, Into, Over, Out, ToAddress, Until }

    readonly CpuDebugSession _session;
    readonly List<CpuBreakpoint> _breakpoints = [];
    CpuBreakpoint[] _exec = [], _access = [];
    StepMode _step;
    long _stepTarget, _stepSp;
    bool _returned;
    Func<bool>? _until;
    CpuBreakpoint? _accessHit;
    long _accessAddress;
    bool _accessWrite;

    internal CpuDebugHook(CpuDebugSession session, DebugCpu cpu, int index)
    {
        _session = session;
        Cpu = cpu;
        Index = index;
    }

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
    internal bool Idle => _exec.Length == 0 && _step == StepMode.None && !_session.Tracing && !_session.BreakRequested && _accessHit == null && _session.Observer == null;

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
        WatchesAccess = _access.Length > 0 || _session.Observer is { WantsAccess: true };
    }

    internal void StepInto() => _step = StepMode.Into;

    /// <summary>Step over: a call runs whole and the stop comes at the instruction after it (with the stack back where it was);
    /// any other instruction is a step into.</summary>
    internal void StepOver()
    {
        var line = Cpu.Disassemble(Cpu.Pc);
        if ((line.Flow & DisasmFlow.Call) == 0) { _step = StepMode.Into; return; }
        _step = StepMode.Over;
        _stepTarget = Cpu.Pc + line.Length;
        _stepSp = Cpu.StackPointer;
    }

    /// <summary>Step out: runs until a return leaves the stack above where it is now.</summary>
    internal void StepOut()
    {
        _step = StepMode.Out;
        _stepSp = Cpu.StackPointer;
        _returned = false;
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

    internal void ClearStep() { _step = StepMode.None; _until = null; }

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
        if (_session.Tracing) _session.Trace(this, pc);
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
            return b;
        }
        return null;
    }

    bool StepDone(long pc)
    {
        switch (_step)
        {
            case StepMode.Into: return true;
            case StepMode.ToAddress: return pc == _stepTarget;
            case StepMode.Over: return pc == _stepTarget && Cpu.StackPointer >= _stepSp;
            case StepMode.Until: return _until == null || !_until();
            default:
                // out: the previous instruction was a return that left the stack above the starting point
                if (_returned && Cpu.StackPointer > _stepSp) return true;
                _returned = (Cpu.Disassemble(pc).Flow & DisasmFlow.Return) != 0;
                return false;
        }
    }

    /// <summary>The processor reads (<paramref name="write"/> false) or writes <paramref name="address"/>; called only while
    /// <see cref="WatchesAccess"/>. A matching breakpoint stops the console before the next instruction.</summary>
    public void Access(long address, int value, bool write) => Access(address, value, write, 0);

    /// <summary>As <see cref="Access(long, int, bool)"/>, with the access's width in bytes (0: not known, or one byte), for the
    /// observer's alignment checks.</summary>
    public void Access(long address, int value, bool write, int size)
    {
        _session.Observer?.Access(Index, Cpu, address, value, write, size);
        if (_accessHit != null || _access.Length == 0) return;
        var access = _access;
        for (int i = 0; i < access.Length; i++)
        {
            var b = access[i];
            if (address < b.Start || address > b.End || (b.Kind == CpuBreakKind.Write) != write) continue;
            if (b.Compiled != null && !b.Compiled.Holds(Cpu)) continue;
            if (!b.Pass()) continue;
            _accessHit = b;
            _accessAddress = address;
            _accessWrite = write;
            return;
        }
    }
}
