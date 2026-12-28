using System.Text;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The debugger of one running console: a hook per processor (<see cref="CpuDebugHook"/>), the stop and resume, and the trace log.
/// A stop happens on the emulation thread inside the processor's instruction loop: the thread waits there, giving up the host's
/// emulation lock (<see cref="Monitor.Wait(object)"/> on <see cref="Lock"/>), so the debugger and the viewers read the console at
/// that instruction; <see cref="Continue"/> and the steps wake it. Nothing here is console state, and a console with no session
/// runs exactly as without the debugger.
/// </summary>
public sealed class CpuDebugSession : IDisposable
{
    readonly CpuDebugHook[] _hooks;
    readonly object _ownLock = new();
    volatile bool _broken, _breakRequest, _released;
    StreamWriter? _traceFile;
    readonly Queue<string> _traceTail = new();
    readonly StringBuilder _line = new();

    /// <summary>Opens a session on <paramref name="core"/> and hooks every processor. <paramref name="emuLock"/> is the lock the
    /// emulation thread holds while it runs frames (the host's EmuLock); a stop waits on it.</summary>
    public CpuDebugSession(ICpuDebugger core, object? emuLock)
    {
        ArgumentNullException.ThrowIfNull(core);
        Lock = emuLock ?? _ownLock;
        var cpus = core.DebugCpus;
        _hooks = new CpuDebugHook[cpus.Count];
        for (int i = 0; i < cpus.Count; i++)
        {
            _hooks[i] = new CpuDebugHook(this, cpus[i], i);
            cpus[i].SetHook(_hooks[i]);
        }
    }

    /// <summary>The lock a stop waits on.</summary>
    public object Lock { get; }

    /// <summary>One hook per processor, in the core's order.</summary>
    public IReadOnlyList<CpuDebugHook> Hooks => _hooks;

    /// <summary>True once <see cref="Release"/> has run: the session no longer stops anything.</summary>
    public bool Released => _released;

    /// <summary>True while the console is stopped.</summary>
    public bool Broken => _broken;

    /// <summary>The processor of the last stop, its PC, and why.</summary>
    public CpuDebugHook? StoppedOn { get; private set; }
    public long StoppedPc { get; private set; }
    public string Reason { get; private set; } = "";

    /// <summary>The breakpoint that made the last stop, or null (a step, a break request).</summary>
    public CpuBreakpoint? StoppedBreakpoint { get; private set; }

    /// <summary>Incremented on every stop (a window sees a new stop).</summary>
    public int StopCount { get; private set; }

    ICpuObserver? _observer;

    /// <summary>Sees every instruction (and, when it wants them, every access) of every processor: the strict-hardware checks and the
    /// profiler. Null: none (the processors then pay nothing for it). Set under <see cref="Lock"/>.</summary>
    public ICpuObserver? Observer
    {
        get => _observer;
        set
        {
            _observer = value;
            foreach (var h in _hooks) h.Rebuild();
        }
    }

    /// <summary>Raised on the emulation thread, under <see cref="Lock"/>, when the console stops (before it waits).</summary>
    public event Action<CpuDebugSession>? Stopped;

    internal bool BreakRequested => _breakRequest;

    /// <summary>Stops the console at the next instruction of any processor (any thread).</summary>
    public void RequestBreak() => _breakRequest = true;

    internal void Stop(CpuDebugHook hook, long pc, string reason, CpuBreakpoint? breakpoint = null)
    {
        if (_released) return;
        _breakRequest = false;
        foreach (var h in _hooks) h.ClearStep();
        StoppedOn = hook;
        StoppedPc = pc;
        Reason = reason;
        StoppedBreakpoint = breakpoint;
        StopCount++;
        _broken = true;
        bool held = Monitor.IsEntered(Lock);
        if (!held) Monitor.Enter(Lock);
        try
        {
            Stopped?.Invoke(this);
            Monitor.PulseAll(Lock);
            while (_broken && !_released) Monitor.Wait(Lock);
        }
        finally
        {
            if (!held) Monitor.Exit(Lock);
        }
    }

    /// <summary>Waits up to <paramref name="timeoutMs"/> for the console to stop; true when it is stopped (tests and hosts that
    /// run the console on another thread).</summary>
    public bool WaitForStop(int timeoutMs)
    {
        lock (Lock)
        {
            var until = Environment.TickCount64 + timeoutMs;
            while (!_broken)
            {
                long left = until - Environment.TickCount64;
                if (left <= 0) return false;
                Monitor.Wait(Lock, (int)left);
            }
            return true;
        }
    }

    void Resume()
    {
        lock (Lock)
        {
            _broken = false;
            Monitor.PulseAll(Lock);
        }
    }

    /// <summary>Runs on until the next breakpoint.</summary>
    public void Continue() => Resume();

    /// <summary>Runs one instruction of <paramref name="hook"/>'s processor (the others run alongside as they do).</summary>
    public void StepInto(CpuDebugHook hook) { ArgumentNullException.ThrowIfNull(hook); hook.StepInto(); Resume(); }

    /// <summary>Step over on <paramref name="hook"/>'s processor (<see cref="CpuDebugHook.StepOver"/>).</summary>
    public void StepOver(CpuDebugHook hook) { ArgumentNullException.ThrowIfNull(hook); hook.StepOver(); Resume(); }

    /// <summary>Step out on <paramref name="hook"/>'s processor.</summary>
    public void StepOut(CpuDebugHook hook) { ArgumentNullException.ThrowIfNull(hook); hook.StepOut(); Resume(); }

    /// <summary>Runs while <paramref name="keepGoing"/> holds (asked before each of <paramref name="hook"/>'s instructions from the next
    /// one on, on the emulation thread).</summary>
    public void StepUntil(CpuDebugHook hook, Func<bool> keepGoing)
    {
        ArgumentNullException.ThrowIfNull(hook);
        ArgumentNullException.ThrowIfNull(keepGoing);
        hook.StepUntil(keepGoing);
        Resume();
    }

    /// <summary>Runs until <paramref name="hook"/>'s processor reaches <paramref name="address"/>.</summary>
    public void RunTo(CpuDebugHook hook, long address) { ArgumentNullException.ThrowIfNull(hook); hook.RunTo(address); Resume(); }

    /// <summary>Same as <see cref="Release"/>.</summary>
    public void Dispose() => Release();

    /// <summary>Ends the session: every processor loses its hook and a stopped console runs on. Call before the game changes
    /// (another game, a state load, a reset) or the host stops.</summary>
    public void Release()
    {
        foreach (var h in _hooks) h.Cpu.SetHook(null);
        _observer = null;
        _released = true;
        StopTrace();
        Resume();
    }

    // ---------------------------------------------------------------- trace

    /// <summary>True while every instruction is logged.</summary>
    public bool Tracing { get; private set; }

    /// <summary>Lines kept in memory for the window (the newest <see cref="TraceTailSize"/>).</summary>
    public const int TraceTailSize = 2000;

    /// <summary>Starts the trace log: each instruction of every processor as "processor  address  instruction  registers"; to
    /// <paramref name="file"/> when given (every line), and in memory (the newest lines).</summary>
    public void StartTrace(string? file)
    {
        StopTrace();
        if (file != null) _traceFile = new StreamWriter(file, false, Encoding.UTF8, 1 << 16);
        Tracing = true;
    }

    public void StopTrace()
    {
        Tracing = false;
        _traceFile?.Dispose();
        _traceFile = null;
    }

    /// <summary>The newest lines of the trace, oldest first.</summary>
    public string[] TraceTail() { lock (_traceTail) return [.. _traceTail]; }

    internal void Trace(CpuDebugHook hook, long pc)
    {
        var cpu = hook.Cpu;
        var line = cpu.Disassemble(pc);
        _line.Clear();
        _line.Append(cpu.Name).Append("  ").Append(pc.ToString("X" + ((cpu.AddressBits + 3) / 4), System.Globalization.CultureInfo.InvariantCulture))
            .Append("  ").Append(line.Text.PadRight(28));
        var names = cpu.RegisterNames;
        for (int i = 0; i < names.Count; i++)
            _line.Append(' ').Append(names[i]).Append('=').Append(cpu.GetRegister(i).ToString("X" + cpu.RegisterDigits(i), System.Globalization.CultureInfo.InvariantCulture));
        string text = _line.ToString();
        _traceFile?.WriteLine(text);
        lock (_traceTail)
        {
            _traceTail.Enqueue(text);
            while (_traceTail.Count > TraceTailSize) _traceTail.Dequeue();
        }
    }
}
