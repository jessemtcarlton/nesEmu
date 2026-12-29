using NesCore.Systems;

namespace NesCore.Inspect;

/// <summary>
/// The object the viewers read for a running console: the core itself, or for a plugin platform (the Atari consoles) the plugin's
/// own core behind <see cref="PluginConsoleCore"/>, which is where a plugin implements the viewer interfaces. Every host and test
/// asks <c>InspectTarget.Of(core) is ITileInspector</c> rather than the console adapter.
/// </summary>
public static class InspectTarget
{
    /// <summary>The object that implements the running console's viewer interfaces (or none of them); null for null.</summary>
    public static object? Of(IConsoleCore? core) =>
        core is PluginConsoleCore { Inner: { } inner, Faulted: false } ? inner : core;
}
