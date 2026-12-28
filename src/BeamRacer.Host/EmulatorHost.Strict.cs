using NesCore.Inspect.Source;
using NesCore.Inspect.Strict;

namespace NesEmu;

// Strict-hardware mode and the cycle profiler (NesCore.Inspect.Strict): NesCore's StrictTools, the same as the Android app's. Both
// watch the running game through a debug target of their own (the same debugger the window and the IDE servers share), so they
// cost nothing while off; while on, rewind and run-ahead are off as with the debugger. Refused in RetroAchievements hardcore mode
// and netplay.
public sealed partial class EmulatorHost
{
    StrictTools? _strictTools;

    StrictTools Strict => _strictTools ?? LazyInitializer.EnsureInitialized(ref _strictTools, () => new StrictTools(new StrictToolsHost
    {
        Lock = EmuLock,
        Refusal = () => DebugRefusal,
        Acquire = AcquireDebugTarget,
        GameKey = () => GameKey,
        Core = () => _core,
        Symbols = () => SourceMapLoader.LoadForRom(RomPath, NesActive ? SymbolSystem.Nes : SymbolSystem.Generic),
    }));

    /// <summary>The strict-hardware warnings while strict mode is on, else null.</summary>
    public StrictLog? StrictWarnings => _strictTools?.Warnings;

    /// <summary>True while strict mode is on (it stays on across games until turned off).</summary>
    public bool StrictMode => _strictTools?.On == true;

    /// <summary>Turns strict-hardware mode on or off; false with <paramref name="error"/> when refused.</summary>
    public bool SetStrictMode(bool on, out string? error) => Strict.SetStrict(on, out error);

    /// <summary>The profiler's commands: "start", "stop", "reset", "report [lines] [processor]".</summary>
    public string ProfileCommand(string command) => Strict.Command(command);

    /// <summary>True while strict mode's monitor or the profiler watches the game.</summary>
    bool StrictWatching => _strictTools?.Watching == true;

    /// <summary>Strict mode and the profiler off (hardcore mode, netplay, the app closing).</summary>
    void StopStrictAndProfiler() => _strictTools?.StopAll();

    /// <summary>Emulation thread, under EmuLock, after a real frame: strict mode's per-frame checks, and a new monitor for another game.</summary>
    void StrictFrame() => _strictTools?.Frame();

    /// <summary>Strict mode watches a state that was just loaded: what was written before it is not known.</summary>
    void StrictAfterStateLoad() => _strictTools?.AfterStateLoad();
}
