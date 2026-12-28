using NesCore.Inspect.Cpu;
using NesCore.Inspect.Source;
using NesCore.Inspect.Strict;

namespace NesAndroid;

// Strict-hardware mode and the cycle profiler (NesCore.Inspect.Strict.StrictTools, the same as the desktop's): they watch the
// running game through a debug target of their own (the NES's debugger, or the processor debugger's session), so they cost nothing
// while off. Refused in RetroAchievements hardcore mode and netplay, and turned off when either starts.
public sealed partial class EmulatorHost
{
    readonly StrictTools _strictTools;
    volatile bool _toolsStopping; // set by DebugToolsFrame (emulation thread), cleared by its worker

    /// <summary>The strict-hardware warnings while strict mode is on, else null.</summary>
    public StrictLog? StrictWarnings => _strictTools.Warnings;

    /// <summary>True while strict mode is on (it stays on across games until turned off).</summary>
    public bool StrictMode => _strictTools.On;

    /// <summary>The strict tools (the profiler's report for the Debug screen's table).</summary>
    public StrictTools StrictTools => _strictTools;

    /// <summary>Why debugging tools are refused now, or null.</summary>
    public string? DebugRefusal =>
        Hardcore ? "Debugging is off in RetroAchievements hardcore mode" : NetplayActive ? "Debugging is off in netplay" : null;

    /// <summary>Turns strict-hardware mode on or off; false with <paramref name="error"/> when refused.</summary>
    public bool SetStrictMode(bool on, out string? error) => _strictTools.SetStrict(on, out error);

    /// <summary>The profiler's commands: "start", "stop", "reset", "report [lines] [processor]".</summary>
    public string ProfileCommand(string command) => _strictTools.Command(command);

    StrictTools MakeStrictTools() => new(new StrictToolsHost
    {
        Lock = EmuLock,
        Refusal = () => DebugRefusal,
        Acquire = AcquireDebugTarget,
        GameKey = () => GameKey,
        Core = () => _core,
        Symbols = () => DebugSymbols ?? new SourceMap(),
    });

    /// <summary>Changes when another game starts.</summary>
    long GameKey
    {
        get
        {
            var core = _core;
            return core.IsLoaded ? (long)core.System << 40 ^ core.ContentCrc ^ (long)(RomName?.GetHashCode(StringComparison.Ordinal) ?? 0) << 8 : -1;
        }
    }

    /// <summary>A debug target on the running game for strict mode and the profiler: the NES's debugger (held, so leaving the
    /// Debug screen does not take it off), or the processor debugger's session.</summary>
    DebugTarget? AcquireDebugTarget(out string? refusal)
    {
        refusal = DebugRefusal;
        if (refusal != null) return null;
        lock (EmuLock)
        {
            if (!_core.IsLoaded) { refusal = "No game is running"; return null; }
            if (NesActive)
            {
                var d = Debug.DebugSession.Hold(this);
                return new NesTarget(Nes, d, EmuLock, () => Debug.DebugSession.Unhold(this));
            }
            var s = OpenCpuDebug(out refusal);
            if (s == null) return null;
            return new CpuSessionTarget(s, _core, () => CloseCpuDebug(s));
        }
    }

    /// <summary>Emulation thread, under EmuLock, after a real frame: hardcore mode or netplay closes the processor debugger and turns
    /// strict mode and the profiler off (off the lock, as they give their debugger back); else strict mode's frame checks.</summary>
    void DebugToolsFrame()
    {
        _cpuDebugOwner.Enforce(Hardcore, NetplayActive);
        _strictTools.Frame();
        if (DebugRefusal != null && (_strictTools.Watching || _strictTools.On) && !_toolsStopping)
        {
            _toolsStopping = true;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { _strictTools.StopAll(); }
                finally { _toolsStopping = false; }
                Notice?.Invoke("Strict mode and the profiler are off in hardcore mode and netplay");
            });
        }
    }
}
