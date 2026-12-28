using NesCore.Inspect.Cpu;

namespace NesEmu;

// The processor debugger of the systems other than the NES (NesCore.Inspect.Cpu; the NES keeps its own NesCore.Debugger). A
// session hooks the running core's processors; a stop parks the emulation thread inside the processor's instruction loop, waiting
// on EmuLock, so the viewers and the debugger read the console at that instruction while the window stays live. Rewind and
// run-ahead are off while a session is open (their re-run frames would stop at breakpoints), as for the NES debugger.
public sealed partial class EmulatorHost
{
    volatile CpuDebugSession? _cpuDebug;
    int _cpuDebugUsers; // the debugger window, the IDE servers and strict mode share one session (EmuLock)

    /// <summary>The open processor debugger session, or null.</summary>
    public CpuDebugSession? CpuDebug => _cpuDebug;

    /// <summary>Opens (or returns) the session on the running core. Null with <paramref name="refusal"/> set when the core has no
    /// processor debugger, no game runs, or RetroAchievements hardcore mode or netplay applies.</summary>
    public CpuDebugSession? OpenCpuDebug(out string? refusal)
    {
        refusal = null;
        if (Hardcore) { refusal = "The debugger is disabled in RetroAchievements hardcore mode"; return null; }
        if (NetplayActive) { refusal = "The debugger is not available during netplay"; return null; }
        lock (EmuLock)
        {
            if (_cpuDebug != null) { _cpuDebugUsers++; return _cpuDebug; }
            if (!_core.IsLoaded) { refusal = "No game is running"; return null; }
            if (_core is not ICpuDebugger dbg) { refusal = "This system has no processor debugger yet"; return null; }
            _cpuDebug = new CpuDebugSession(dbg, EmuLock);
            _cpuDebugUsers = 1;
            ResetRewind();
            return _cpuDebug;
        }
    }

    /// <summary>Gives back a session <see cref="OpenCpuDebug"/> returned: the last user closes it (the processors lose their hooks
    /// and a stopped console runs on). A session that already ended (another game) is left alone.</summary>
    public void CloseCpuDebug(CpuDebugSession session)
    {
        lock (EmuLock)
        {
            if (!ReferenceEquals(session, _cpuDebug)) return;
            if (--_cpuDebugUsers > 0) return;
            ReleaseCpuDebugLocked();
        }
    }

    void ReleaseCpuDebugLocked()
    {
        var s = _cpuDebug;
        _cpuDebug = null;
        _cpuDebugUsers = 0;
        s?.Release();
    }

    /// <summary>A stopped console runs on before something replaces its state (a state load, a reset): the stopped instruction
    /// then starts from the new state (EmuLock).</summary>
    void ResumeCpuDebugLocked()
    {
        if (_cpuDebug is { Broken: true } s) s.Continue();
    }

    /// <summary>Emulation thread, under EmuLock, after a real frame: hardcore mode or netplay closes the session.</summary>
    void EnforceCpuDebug()
    {
        if (_cpuDebug != null && (Hardcore || NetplayActive)) ReleaseCpuDebugLocked();
    }
}
