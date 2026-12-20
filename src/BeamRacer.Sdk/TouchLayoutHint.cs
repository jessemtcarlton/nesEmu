namespace BeamRacer.Sdk;

/// <summary>Hints for the Android app's on-screen controller (for builds that include the plugin, docs/PLUGINS.md).</summary>
public sealed record TouchLayoutHint
{
    /// <summary>The face buttons.</summary>
    public TouchStyle Style { get; init; } = TouchStyle.Auto;
    /// <summary>Show L / R (default: when the layout uses them).</summary>
    public bool? Shoulders { get; init; }
}
