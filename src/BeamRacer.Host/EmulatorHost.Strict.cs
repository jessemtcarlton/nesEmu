using System.Globalization;
using NesCore.Inspect.Source;
using NesCore.Inspect.Strict;
using NesEmu.DebugServer;

namespace NesEmu;

// Strict-hardware mode and the cycle profiler (NesCore.Inspect.Strict): both watch the running game through a debug target of
// their own (the same debugger the window and the IDE servers share), so they cost nothing while off; while on, rewind and run-ahead
// are off as with the debugger. Refused in RetroAchievements hardcore mode and netplay. Another game gets a new monitor (and,
// while strict mode stays on, a new target) on the next frame.
public sealed partial class EmulatorHost
{
    DebugTarget? _strictTarget;
    StrictMonitor? _strict;
    CycleProfiler? _profiler;
    long _strictGame = long.MinValue;
    bool _strictWanted;
    readonly StrictLog _strictLog = new();
    SourceMap? _profileSymbols;

    /// <summary>The strict-hardware warnings while strict mode is on, else null.</summary>
    public StrictLog? StrictWarnings => _strictWanted ? _strictLog : null;

    /// <summary>True while strict mode is on (it stays on across games until turned off).</summary>
    public bool StrictMode => _strictWanted;

    /// <summary>Turns strict-hardware mode on or off; false with <paramref name="error"/> when refused.</summary>
    public bool SetStrictMode(bool on, out string? error)
    {
        error = null;
        if (!on)
        {
            _strictWanted = false;
            lock (EmuLock) { _strict?.Detach(); _strict = null; ApplyObserver(); }
            ReleaseStrictTargetIfIdle();
            return true;
        }
        if (DebugRefusal is { } r) { error = r; return false; }
        _strictWanted = true;
        _strictLog.Clear();
        _strictGame = long.MinValue; // made on the next frame, for whatever game runs then
        return true;
    }

    /// <summary>The profiler's commands: "start", "stop", "reset", "report [lines] [processor]".</summary>
    public string ProfileCommand(string command)
    {
        var parts = (command ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string verb = parts.Length > 0 ? parts[0].ToLowerInvariant() : "report";
        switch (verb)
        {
            case "start":
            {
                if (DebugRefusal is { } r) return r;
                var t = StrictTarget(out string? refusal);
                if (t == null) return "Profiler: " + refusal;
                lock (EmuLock)
                {
                    _profiler = new CycleProfiler(t.Cpus.Count, _core as NesCore.Inspect.Cpu.IRomMapping);
                    ApplyObserver();
                }
                _profileSymbols = null;
                return "Profiler started: !profile report to see the clocks by function";
            }
            case "stop":
                lock (EmuLock) { if (_profiler == null) return "The profiler is not running"; ApplyObserver(stopProfiler: true); }
                ReleaseStrictTargetIfIdle();
                return "Profiler stopped (the counts are kept for !profile report)";
            case "reset":
                lock (EmuLock) _profiler?.Reset();
                return "Profiler counts cleared";
            default:
            {
                var p = _profiler ?? _stoppedProfiler;
                if (p == null) return "The profiler has not run: !profile start";
                int lines = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int l) ? Math.Clamp(l, 1, 1000) : 40;
                int cpu = parts.Length > 2 && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int c) ? c : 0;
                _profileSymbols ??= SourceMapLoader.LoadForRom(RomPath, NesActive ? SymbolSystem.Nes : SymbolSystem.Generic);
                lock (EmuLock) return $"{p.Instructions} instructions counted\n" + p.ReportText(cpu, _profileSymbols, lines);
            }
        }
    }

    CycleProfiler? _stoppedProfiler;

    DebugTarget? StrictTarget(out string? refusal)
    {
        refusal = null;
        if (_strictTarget is { Alive: true } t && _strictGame == GameKey) return t;
        _strictTarget?.Release();
        _strictTarget = AcquireDebugTarget(out refusal);
        _strictGame = GameKey;
        return _strictTarget;
    }

    /// <summary>The observer on the target: strict mode, the profiler, both or none (EmuLock).</summary>
    void ApplyObserver(bool stopProfiler = false)
    {
        if (stopProfiler) { _stoppedProfiler = _profiler; _profiler = null; }
        if (_strictTarget is { Alive: true } t) t.Observer = ObserverPair.Of(_strict, _profiler);
    }

    void ReleaseStrictTargetIfIdle()
    {
        DebugTarget? t;
        lock (EmuLock)
        {
            if (_strict != null || _profiler != null || _strictWanted) return;
            t = _strictTarget;
            _strictTarget = null;
            if (t is { Alive: true }) t.Observer = null;
        }
        t?.Release();
    }

    /// <summary>Strict mode and the profiler off (hardcore mode, netplay, the app closing).</summary>
    void StopStrictAndProfiler()
    {
        _strictWanted = false;
        lock (EmuLock) { _strict?.Detach(); _strict = null; _profiler = null; ApplyObserver(); }
        ReleaseStrictTargetIfIdle();
    }

    /// <summary>Emulation thread, under EmuLock, after a real frame: strict mode's per-frame checks, and a new monitor for another game.</summary>
    void StrictFrame()
    {
        if (!_strictWanted && _profiler == null) return;
        if (DebugRefusal != null) return; // DebugServerFrame turns everything off
        if (_strictTarget is not { Alive: true } || _strictGame != GameKey || (_strictWanted && _strict == null))
        {
            if (!_core.IsLoaded) return;
            var t = StrictTarget(out _);
            if (t == null) return;
            if (_strictWanted)
            {
                var rules = _core is IStrictHardware sh ? sh.CreateStrictRules() : new DefaultStrictRules();
                _strict?.Detach();
                _strict = new StrictMonitor(rules, t.Cpus, _strictLog);
            }
            if (_profiler != null) _profiler = new CycleProfiler(t.Cpus.Count, _core as NesCore.Inspect.Cpu.IRomMapping);
            ApplyObserver();
            return;
        }
        _strict?.EndFrame();
    }

    /// <summary>Strict mode watches a state that was just loaded: what was written before it is not known.</summary>
    void StrictAfterStateLoad()
    {
        if (_strict != null) _strict.CheckUninitialised = false;
    }

    /// <summary>The rules of a system with none of its own: undefined opcodes only.</summary>
    sealed class DefaultStrictRules : StrictRules;
}
