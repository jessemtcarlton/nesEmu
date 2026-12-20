namespace BeamRacer.Sdk;

/// <summary>A platform's settings, in the order they are drawn.</summary>
public sealed record SettingsSchema(IReadOnlyList<SettingDef> Items)
{
    /// <summary>No settings.</summary>
    public static readonly SettingsSchema Empty = new([]);
}
