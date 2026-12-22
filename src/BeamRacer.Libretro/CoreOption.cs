namespace BeamRacer.Libretro;

/// <summary>One core option (a libretro "variable"): its key, the label frontends show, and its values, the first being the
/// default. Written to the frontend as <c>"Label; a|b|c"</c> (RETRO_ENVIRONMENT_SET_VARIABLES).</summary>
public sealed record CoreOption(string Key, string Label, IReadOnlyList<string> Values)
{
    /// <summary>The default value.</summary>
    public string Default => Values[0];

    /// <summary>The value string of RETRO_ENVIRONMENT_SET_VARIABLES.</summary>
    public string Declaration => Label + "; " + string.Join('|', Values);
}
