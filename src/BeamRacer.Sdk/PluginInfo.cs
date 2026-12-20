namespace BeamRacer.Sdk;

/// <summary>What Help &gt; Plugins shows about a plugin.</summary>
/// <param name="Name">The plugin's name ("Glimmer fantasy console").</param>
/// <param name="Version">Its own version ("1.2.0"); semantic versioning recommended. Save states record it.</param>
/// <param name="Author">Who made it.</param>
public sealed record PluginInfo(string Name, string Version, string Author)
{
    /// <summary>One or two sentences.</summary>
    public string Description { get; init; } = "";
    /// <summary>Where users find updates and report problems.</summary>
    public string Website { get; init; } = "";
    /// <summary>The plugin's licence ("MIT", "GPL-3.0-or-later").</summary>
    public string License { get; init; } = "";
}
