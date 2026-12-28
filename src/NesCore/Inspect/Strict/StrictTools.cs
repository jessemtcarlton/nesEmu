using System.Globalization;
using NesCore.Inspect.Cpu;
using NesCore.Inspect.Source;
using NesCore.Systems;

namespace NesCore.Inspect.Strict;

/// <summary>
/// Strict-hardware mode and the cycle profiler of one host (the desktop's and the Android app's <c>EmulatorHost</c>): both watch the
/// running game through a debug target of their own (the same debugger the debugger window and the IDE servers share), so they
/// cost nothing while off. Refused while <see cref="StrictToolsHost.Refusal"/> says so (RetroAchievements hardcore mode, netplay).
/// Another game gets a new monitor (and, while strict mode stays on, a new target) on the next frame. The members that change the
/// observer take the host's lock themselves; <see cref="Frame"/> and <see cref="AfterStateLoad"/> run under it.
/// </summary>
public sealed class StrictTools
{
    readonly StrictToolsHost _host;
    readonly StrictLog _log = new();
    DebugTarget? _target;
    StrictMonitor? _strict;
    CycleProfiler? _profiler, _stoppedProfiler;
    long _game = long.MinValue;
    volatile bool _wanted;
    SourceMap? _symbols;

    /// <param name="host">What the tools need of the host.</param>
    public StrictTools(StrictToolsHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
    }

    /// <summary>The warnings while strict mode is on, else null.</summary>
    public StrictLog? Warnings => _wanted ? _log : null;

    /// <summary>True while strict mode is on (it stays on across games until turned off).</summary>
    public bool On => _wanted;

    /// <summary>True while strict mode's monitor or the profiler watches the game.</summary>
    public bool Watching => _strict != null || _profiler != null;

    /// <summary>True while the profiler counts.</summary>
    public bool Profiling => _profiler != null;

    /// <summary>The running profiler, else the last one stopped, else null.</summary>
    public CycleProfiler? Profiler => _profiler ?? _stoppedProfiler;

    /// <summary>The processors' names of the game watched (empty when none).</summary>
    public IReadOnlyList<string> CpuNames { get; private set; } = [];

    /// <summary>Turns strict-hardware mode on or off; false with <paramref name="error"/> when refused.</summary>
    public bool SetStrict(bool on, out string? error)
    {
        error = null;
        if (!on)
        {
            _wanted = false;
            lock (_host.Lock) { _strict?.Detach(); _strict = null; ApplyObserver(); }
            ReleaseTargetIfIdle();
            return true;
        }
        if (_host.Refusal() is { } r) { error = r; return false; }
        _wanted = true;
        _log.Clear();
        _game = long.MinValue; // made on the next frame, for whatever game runs then
        return true;
    }

    /// <summary>The profiler's commands: "start", "stop", "reset", "report [lines] [processor]".</summary>
    public string Command(string command)
    {
        var parts = (command ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string verb = parts.Length > 0 ? parts[0].ToLowerInvariant() : "report";
        switch (verb)
        {
            case "start":
            {
                if (_host.Refusal() is { } r) return r;
                var t = Target(out string? refusal);
                if (t == null) return "Profiler: " + refusal;
                lock (_host.Lock)
                {
                    _profiler = new CycleProfiler(t.Cpus.Count, _host.Core() as IRomMapping);
                    ApplyObserver();
                }
                _symbols = null;
                return "Profiler started: !profile report to see the clocks by function";
            }
            case "stop":
                lock (_host.Lock) { if (_profiler == null) return "The profiler is not running"; ApplyObserver(stopProfiler: true); }
                ReleaseTargetIfIdle();
                return "Profiler stopped (the counts are kept for !profile report)";
            case "reset":
                lock (_host.Lock) _profiler?.Reset();
                return "Profiler counts cleared";
            default:
            {
                var p = Profiler;
                if (p == null) return "The profiler has not run: !profile start";
                int lines = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int l) ? Math.Clamp(l, 1, 1000) : 40;
                int cpu = parts.Length > 2 && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int c) ? c : 0;
                var symbols = Symbols();
                lock (_host.Lock) return $"{p.Instructions} instructions counted\n" + p.ReportText(cpu, symbols, lines);
            }
        }
    }

    /// <summary>The profiler's report of processor <paramref name="cpu"/> by function (empty when it has not run), for a table.</summary>
    public List<CycleProfiler.Entry> Report(int cpu)
    {
        var p = Profiler;
        if (p == null) return [];
        var symbols = Symbols();
        lock (_host.Lock) return p.Report(cpu, symbols);
    }

    /// <summary>The game's symbols, read once a profiler run (off the lock: they come from files).</summary>
    SourceMap Symbols() => _symbols ??= _host.Symbols();

    DebugTarget? Target(out string? refusal)
    {
        refusal = null;
        if (_target is { Alive: true } t && _game == _host.GameKey()) return t;
        _target?.Release();
        _target = _host.Acquire(out refusal);
        _game = _host.GameKey();
        CpuNames = _target == null ? [] : [.. _target.Cpus.Select(c => c.Name)];
        return _target;
    }

    /// <summary>The observer on the target: strict mode, the profiler, both or none (under the lock).</summary>
    void ApplyObserver(bool stopProfiler = false)
    {
        if (stopProfiler) { _stoppedProfiler = _profiler; _profiler = null; }
        if (_target is { Alive: true } t) t.Observer = ObserverPair.Of(_strict, _profiler);
    }

    void ReleaseTargetIfIdle()
    {
        DebugTarget? t;
        lock (_host.Lock)
        {
            if (_strict != null || _profiler != null || _wanted) return;
            t = _target;
            _target = null;
            if (t is { Alive: true }) t.Observer = null;
        }
        t?.Release();
    }

    /// <summary>Strict mode and the profiler off (hardcore mode, netplay, the app closing). Off the lock.</summary>
    public void StopAll()
    {
        _wanted = false;
        lock (_host.Lock) { _strict?.Detach(); _strict = null; _profiler = null; ApplyObserver(); }
        ReleaseTargetIfIdle();
    }

    /// <summary>Emulation thread, under the lock, after a real frame: strict mode's per-frame checks, and a new monitor for another
    /// game. Does nothing while refused (the host turns everything off with <see cref="StopAll"/>).</summary>
    public void Frame()
    {
        if (!_wanted && _profiler == null) return;
        if (_host.Refusal() != null) return;
        if (_target is not { Alive: true } || _game != _host.GameKey() || (_wanted && _strict == null))
        {
            var core = _host.Core();
            if (!core.IsLoaded) return;
            var t = Target(out _);
            if (t == null) return;
            if (_wanted)
            {
                var rules = core is IStrictHardware sh ? sh.CreateStrictRules() : new DefaultStrictRules();
                _strict?.Detach();
                _strict = new StrictMonitor(rules, t.Cpus, _log);
            }
            if (_profiler != null) _profiler = new CycleProfiler(t.Cpus.Count, core as IRomMapping);
            ApplyObserver();
            return;
        }
        _strict?.EndFrame();
    }

    /// <summary>A power cycle: strict mode's record of what was written starts again (under the lock).</summary>
    public void PowerOn() => _strict?.PowerOn();

    /// <summary>Strict mode watches a state that was just loaded: what was written before it is not known (under the lock).</summary>
    public void AfterStateLoad()
    {
        if (_strict != null) _strict.CheckUninitialised = false;
    }

    /// <summary>The rules of a system with none of its own: undefined opcodes only.</summary>
    sealed class DefaultStrictRules : StrictRules;
}

/// <summary>What <see cref="StrictTools"/> needs of its host.</summary>
public sealed class StrictToolsHost
{
    /// <summary>Opens a debug target on the running game for the tools (null with the refusal).</summary>
    public delegate DebugTarget? AcquireTarget(out string? refusal);

    /// <summary>The host's emulation lock.</summary>
    public required object Lock { get; init; }
    /// <summary>Why the tools are refused now (hardcore mode, netplay), or null.</summary>
    public required Func<string?> Refusal { get; init; }
    /// <summary>Opens a debug target (the NES's debugger, or the processor debugger's session).</summary>
    public required AcquireTarget Acquire { get; init; }
    /// <summary>Changes when another game starts.</summary>
    public required Func<long> GameKey { get; init; }
    /// <summary>The running core.</summary>
    public required Func<IConsoleCore> Core { get; init; }
    /// <summary>The game's symbols for the profiler's report (an empty map when there are none).</summary>
    public required Func<SourceMap> Symbols { get; init; }
}
