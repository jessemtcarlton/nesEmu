using NesCore.Inspect.Cpu;
using NesCore.Inspect.Strict;

namespace NesEmu.DebugServer;

/// <summary>
/// What the debug servers need from the app: open and give back a <see cref="DebugTarget"/> on the running game, load a game, say
/// when debugging is not allowed. <see cref="EmulatorHost"/> provides it; the tests give their own on a console they run.
/// </summary>
public interface IDebugHost
{
    /// <summary>Opens a target on the running game, or null with <paramref name="refusal"/> set (no game, a system without a
    /// debugger, RetroAchievements hardcore mode, netplay). Any thread.</summary>
    DebugTarget? Acquire(out string? refusal);

    /// <summary>The running game's file, or null.</summary>
    string? RomPath { get; }

    /// <summary>Changes whenever another game starts (the servers then open a new target and read its symbols).</summary>
    long GameKey { get; }

    /// <summary>Loads and starts a game (an IDE's launch request); false with <paramref name="error"/> when it cannot.</summary>
    bool LoadGame(string path, out string? error);

    /// <summary>Why debugging is refused now (hardcore mode, netplay), or null when it is allowed.</summary>
    string? Refusal { get; }

    /// <summary>The strict-hardware warnings while strict mode is on, or null.</summary>
    StrictLog? StrictLog { get; }

    /// <summary>Turns strict mode on or off for the running game; false with <paramref name="error"/> when it cannot.</summary>
    bool SetStrict(bool on, out string? error);

    /// <summary>Starts (true) or stops the cycle profiler; the report of what it counted, or an error.</summary>
    string Profile(string command);
}
