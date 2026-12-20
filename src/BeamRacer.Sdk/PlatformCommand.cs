namespace BeamRacer.Sdk;

/// <summary>
/// A menu command of a platform, shown while one of its games runs. <see cref="Execute"/> runs on the emulation thread between
/// frames, with the running core. A command that changes emulated state (<see cref="ChangesEmulation"/>) is refused by the app
/// during netplay, movie recording and playback, and in RetroAchievements hardcore mode, because it is not part of the input:
/// prefer a button of the input layout for anything a game reacts to.
/// </summary>
/// <param name="Id">Stable id, unique in the platform ("swap-disk").</param>
/// <param name="Label">Menu text ("Swap disk").</param>
/// <param name="Execute">What it does.</param>
public sealed record PlatformCommand(string Id, string Label, Action<IPlatformCore> Execute)
{
    /// <summary>Tooltip text.</summary>
    public string Help { get; init; } = "";
    /// <summary>A default shortcut ("Ctrl+Shift+D"); the app ignores one that clashes with its own.</summary>
    public string? Shortcut { get; init; }
    /// <summary>The command changes emulated state (see the type's remarks).</summary>
    public bool ChangesEmulation { get; init; }
}
