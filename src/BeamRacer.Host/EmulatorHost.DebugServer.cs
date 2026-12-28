using System.Net.Sockets;
using NesCore.Inspect.Cpu;
using NesCore.Inspect.Strict;
using NesEmu.DebugServer;

namespace NesEmu;

// The IDE debug servers (NesEmu.DebugServer): the Debug Adapter Protocol for VS Code and other DAP clients, and the GDB remote
// serial protocol for GDB, Visual Studio's GDB attach, CLion, Ghidra and IDA. Off unless the user turns one on (a setting or
// --debug-server / --gdb-server); they listen on 127.0.0.1 only, are refused in RetroAchievements hardcore mode and netplay, and
// stop when either starts. A connected client holds the same debugger the debugger window uses (the NES's Debugger, or the
// processor debugger's session), so rewind and run-ahead are off while one is connected, as with the window.
public sealed partial class EmulatorHost
{
    LoopbackServer? _dapServer, _gdbServer;
    DebugHostBridge? _debugBridge;

    /// <summary>Raised (on any thread) when a server starts or stops, or a client comes or goes.</summary>
    public event Action? DebugServerChanged;

    /// <summary>Asks the front end to open a game for an IDE's launch request (on any thread); returns null when it opened, else
    /// the reason. Null: launch requests load nothing (attach only).</summary>
    public Func<string, string?>? DebugLaunch { get; set; }

    /// <summary>The DAP server's port, 0 when off.</summary>
    public int DapPort => _dapServer?.Port ?? 0;

    /// <summary>The GDB server's port, 0 when off.</summary>
    public int GdbPort => _gdbServer?.Port ?? 0;

    /// <summary>What the status line shows while a server is on ("IDE debug server 127.0.0.1:4711, connected"), or null.</summary>
    public string? DebugServerStatus
    {
        get
        {
            var parts = new List<string>();
            if (_dapServer is { } d) parts.Add($"IDE debug server 127.0.0.1:{d.Port}{(d.Connected ? ", connected" : "")}");
            if (_gdbServer is { } g) parts.Add($"GDB server 127.0.0.1:{g.Port}{(g.Connected ? ", connected" : "")}");
            return parts.Count == 0 ? null : string.Join(" | ", parts);
        }
    }

    /// <summary>Why the debug servers are refused now, or null.</summary>
    public string? DebugRefusal =>
        Hardcore ? "Debugging is off in RetroAchievements hardcore mode" : NetplayActive ? "Debugging is off in netplay" : null;

    DebugHostBridge Bridge => _debugBridge ??= new DebugHostBridge(this);

    /// <summary>Starts the DAP server on <paramref name="port"/> (127.0.0.1 only); false with <paramref name="error"/> when it is
    /// refused (hardcore mode, netplay) or the port is taken.</summary>
    public bool StartDebugServer(int port, out string? error) => Start(ref _dapServer, port, "DAP", s => new DapSession(Bridge, s), c => ((DapSession)c).Run(), out error);

    /// <summary>Starts the GDB remote serial protocol server on <paramref name="port"/> (127.0.0.1 only).</summary>
    public bool StartGdbServer(int port, out string? error) => Start(ref _gdbServer, port, "GDB", s => new GdbSession(Bridge, s), c => ((GdbSession)c).Run(), out error);

    bool Start(ref LoopbackServer? field, int port, string name, Func<Stream, IDisposable> make, Action<IDisposable> run, out string? error)
    {
        error = DebugRefusal;
        if (error != null) return false;
        if (field != null) return true;
        if (port is < 0 or > 65535) { error = "The port must be 1-65535"; return false; }
        try
        {
            field = new LoopbackServer(port, s =>
            {
                var c = make(s);
                DebugServerChanged?.Invoke();
                return c;
            }, c =>
            {
                try { run(c); }
                finally { DebugServerChanged?.Invoke(); }
            }, name);
        }
        catch (SocketException ex)
        {
            error = $"Port {port} could not be opened: {ex.Message}";
            return false;
        }
        DebugServerChanged?.Invoke();
        return true;
    }

    /// <summary>Stops the DAP server (a connected IDE is disconnected and the console runs on).</summary>
    public void StopDebugServer() { var s = _dapServer; _dapServer = null; s?.Dispose(); DebugServerChanged?.Invoke(); }

    /// <summary>Stops the GDB server.</summary>
    public void StopGdbServer() { var s = _gdbServer; _gdbServer = null; s?.Dispose(); DebugServerChanged?.Invoke(); }

    /// <summary>Emulation thread, under EmuLock, after a real frame: hardcore mode or netplay stops the servers (off the lock, as
    /// their sessions take it to give their debugger back); strict mode's per-frame checks run.</summary>
    void DebugServerFrame()
    {
        StrictFrame(); // EmulatorHost.Strict.cs
        if ((_dapServer != null || _gdbServer != null || StrictWatching) && DebugRefusal != null)
            ThreadPool.QueueUserWorkItem(_ =>
            {
                StopDebugServer();
                StopGdbServer();
                StopStrictAndProfiler();
                Notice?.Invoke("IDE debugging, strict mode and the profiler are off in hardcore mode and netplay");
            });
    }

    /// <summary>Opens a debug target on the running game for a server, strict mode or the profiler.</summary>
    internal DebugTarget? AcquireDebugTarget(out string? refusal)
    {
        refusal = DebugRefusal;
        if (refusal != null) return null;
        lock (EmuLock)
        {
            if (!_core.IsLoaded) { refusal = "No game is running"; return null; }
            if (NesActive)
            {
                var d = Viewers.DebuggerHub.Acquire(this);
                return new NesTarget(Nes, d, EmuLock, () => Viewers.DebuggerHub.Release(this));
            }
            var s = OpenCpuDebug(out refusal);
            if (s == null) return null;
            return new CpuSessionTarget(s, _core, () => CloseCpuDebug(s));
        }
    }

    /// <summary>Changes when another game starts (the servers then open a new target).</summary>
    internal long GameKey
    {
        get
        {
            var core = _core;
            return core.IsLoaded ? (long)core.System << 40 ^ core.ContentCrc ^ (long)(RomPath?.GetHashCode(StringComparison.OrdinalIgnoreCase) ?? 0) << 8 : -1;
        }
    }

    /// <summary>The app as the debug servers see it.</summary>
    sealed class DebugHostBridge(EmulatorHost h) : IDebugHost
    {
        public DebugTarget? Acquire(out string? refusal) => h.AcquireDebugTarget(out refusal);
        public string? RomPath => h.RomPath;
        public long GameKey => h.GameKey;
        public string? Refusal => h.DebugRefusal;
        public StrictLog? StrictLog => h.StrictWarnings;
        public bool SetStrict(bool on, out string? error) => h.SetStrictMode(on, out error);
        public string Profile(string command) => h.ProfileCommand(command);

        public bool LoadGame(string path, out string? error)
        {
            error = null;
            if (h.DebugLaunch is not { } launch) { error = "This app cannot open a game for the IDE: open it in BeamRacer and attach"; return false; }
            if (!File.Exists(path)) { error = "No such file: " + path; return false; }
            error = launch(path);
            return error == null;
        }
    }
}
