using NesCore.Systems;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The one processor debugger session of a host (the desktop's and the Android app's <c>EmulatorHost</c>): opened by the first user
/// (the debugger window or tab, the IDE servers, strict mode), shared by the rest, closed by the last. Every member is called with
/// <see cref="Lock"/> held or takes it; the lock is the host's EmuLock, which the session's stops wait on.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001", Justification = "the session is ended by Close or ReleaseLocked, which the hosts call when a game changes and when they stop; Dispose is only another name for its Release")]
public sealed class CpuDebugOwner
{
    CpuDebugSession? _session;
    int _users;

    /// <param name="emuLock">The host's emulation lock.</param>
    public CpuDebugOwner(object emuLock)
    {
        ArgumentNullException.ThrowIfNull(emuLock);
        Lock = emuLock;
    }

    /// <summary>The host's emulation lock.</summary>
    public object Lock { get; }

    /// <summary>The open session, or null (any thread: the field is read whole).</summary>
    public CpuDebugSession? Session => Volatile.Read(ref _session);

    /// <summary>How many users hold the session.</summary>
    public int Users => _users;

    /// <summary>The processor debugger of <paramref name="core"/>: the core itself, or the platform core inside a plugin's wrapper
    /// (the Atari machines); null when it has none.</summary>
    public static ICpuDebugger? DebuggerOf(IConsoleCore? core) =>
        core as ICpuDebugger ?? (core as PluginConsoleCore)?.Inner as ICpuDebugger;

    /// <summary>Why a debugger is refused on a host where <paramref name="hardcore"/> or <paramref name="netplay"/> applies, or null.</summary>
    public static string? Refusal(bool hardcore, bool netplay) =>
        hardcore ? "The debugger is disabled in RetroAchievements hardcore mode" : netplay ? "The debugger is not available during netplay" : null;

    /// <summary>Opens (or returns) the session on <paramref name="core"/>. Null with <paramref name="refusal"/> set when
    /// <paramref name="hostRefusal"/> is given (hardcore mode, netplay), no game runs or the core has no processor debugger.
    /// <paramref name="opened"/> runs once when a new session starts (the host turns rewind off).</summary>
    public CpuDebugSession? Open(IConsoleCore core, string? hostRefusal, out string? refusal, Action? opened = null)
    {
        ArgumentNullException.ThrowIfNull(core);
        refusal = hostRefusal;
        if (refusal != null) return null;
        lock (Lock)
        {
            if (_session != null) { _users++; return _session; }
            if (!core.IsLoaded) { refusal = "No game is running"; return null; }
            if (DebuggerOf(core) is not { } dbg) { refusal = "This system has no processor debugger yet"; return null; }
            _session = new CpuDebugSession(dbg, Lock); // under the lock; readers off it use Volatile.Read
            _users = 1;
            opened?.Invoke();
            return _session;
        }
    }

    /// <summary>Gives back a session <see cref="Open"/> returned: the last user closes it (the processors lose their hooks and a
    /// stopped console runs on). A session that already ended (another game) is left alone.</summary>
    public void Close(CpuDebugSession session)
    {
        lock (Lock)
        {
            if (!ReferenceEquals(session, _session)) return;
            if (--_users > 0) return;
            ReleaseLocked();
        }
    }

    /// <summary>Ends the session whoever holds it: another game, hardcore mode, netplay, the host stopping (under the lock).</summary>
    public void ReleaseLocked()
    {
        var s = _session;
        Volatile.Write(ref _session, null);
        _users = 0;
        s?.Release();
    }

    /// <summary>A stopped console runs on before something replaces its state (a state load, a reset): the stopped instruction then
    /// starts from the new state (under the lock).</summary>
    public void ResumeLocked()
    {
        if (_session is { Broken: true } s) s.Continue();
    }

    /// <summary>After a real frame (under the lock): hardcore mode or netplay closes the session.</summary>
    public void Enforce(bool hardcore, bool netplay)
    {
        if (_session != null && (hardcore || netplay)) ReleaseLocked();
    }
}
