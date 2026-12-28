using NesCore.Inspect.Cpu;

namespace NesEmu;

// The processor debugger of the systems other than the NES (NesCore.Inspect.Cpu; the NES keeps its own NesCore.Debugger). A
// session hooks the running core's processors; a stop parks the emulation thread inside the processor's instruction loop, waiting
// on EmuLock, so the viewers and the debugger read the console at that instruction while the window stays live. Rewind and
// run-ahead are off while a session is open (their re-run frames would stop at breakpoints), as for the NES debugger. The
// session's sharing (the window, the IDE servers, strict mode) is NesCore's CpuDebugOwner, the same as the Android app's.
public sealed partial class EmulatorHost
{
    CpuDebugOwner? _cpuDebugOwner;
    CpuDebugOwner DebugOwner => _cpuDebugOwner ?? LazyInitializer.EnsureInitialized(ref _cpuDebugOwner, () => new CpuDebugOwner(EmuLock));

    /// <summary>The open processor debugger session, or null.</summary>
    public CpuDebugSession? CpuDebug => _cpuDebugOwner?.Session;

    /// <summary>Opens (or returns) the session on the running core. Null with <paramref name="refusal"/> set when the core has no
    /// processor debugger, no game runs, or RetroAchievements hardcore mode or netplay applies.</summary>
    public CpuDebugSession? OpenCpuDebug(out string? refusal) =>
        DebugOwner.Open(_core, CpuDebugOwner.Refusal(Hardcore, NetplayActive), out refusal, ResetRewind);

    /// <summary>Gives back a session <see cref="OpenCpuDebug"/> returned: the last user closes it (the processors lose their hooks
    /// and a stopped console runs on). A session that already ended (another game) is left alone.</summary>
    public void CloseCpuDebug(CpuDebugSession session) => DebugOwner.Close(session);

    void ReleaseCpuDebugLocked() => _cpuDebugOwner?.ReleaseLocked();

    /// <summary>A stopped console runs on before something replaces its state (a state load, a reset): the stopped instruction
    /// then starts from the new state (EmuLock).</summary>
    void ResumeCpuDebugLocked() => _cpuDebugOwner?.ResumeLocked();

    /// <summary>Emulation thread, under EmuLock, after a real frame: hardcore mode or netplay closes the session.</summary>
    void EnforceCpuDebug() => _cpuDebugOwner?.Enforce(Hardcore, NetplayActive);
}
