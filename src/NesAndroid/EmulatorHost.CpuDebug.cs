using NesCore.Inspect.Cpu;
using NesCore.Inspect.Source;

namespace NesAndroid;

// The processor debugger of the systems other than the NES (NesCore.Inspect.Cpu; the NES keeps its own NesCore.Debugger, the
// Debug screen's NES Debugger tab). The session's sharing between the Debugger tab and strict mode is NesCore's CpuDebugOwner, the
// same as the desktop's. A stop parks the emulation thread inside the processor's instruction loop, waiting on EmuLock, so the Debug
// screen reads the console at that instruction. Rewind and run-ahead are off while a session is open; another game, hardcore mode
// and netplay close it.
public sealed partial class EmulatorHost
{
    readonly CpuDebugOwner _cpuDebugOwner;

    /// <summary>The open processor debugger session, or null.</summary>
    public CpuDebugSession? CpuDebug => _cpuDebugOwner.Session;

    /// <summary>The symbols the user opened for the running game (Debug screen > Debugger > Symbols), or null. Cleared when another
    /// game starts.</summary>
    public SourceMap? DebugSymbols { get; set; }

    /// <summary>Opens (or returns) the session on the running core; null with <paramref name="refusal"/> set when the core has none,
    /// no game runs, or hardcore mode or netplay applies.</summary>
    public CpuDebugSession? OpenCpuDebug(out string? refusal) =>
        _cpuDebugOwner.Open(_core, CpuDebugOwner.Refusal(Hardcore, NetplayActive), out refusal, ResetRewind);

    /// <summary>Gives back a session <see cref="OpenCpuDebug"/> returned (the last user closes it).</summary>
    public void CloseCpuDebug(CpuDebugSession session) => _cpuDebugOwner.Close(session);

    /// <summary>Another game, or the host stopping (EmuLock): the session ends and a stopped console runs on.</summary>
    void ReleaseCpuDebugLocked() { _cpuDebugOwner.ReleaseLocked(); DebugSymbols = null; }

    /// <summary>A stopped console runs on before a state load or a reset replaces its state (EmuLock).</summary>
    void ResumeCpuDebugLocked() => _cpuDebugOwner.ResumeLocked();
}
