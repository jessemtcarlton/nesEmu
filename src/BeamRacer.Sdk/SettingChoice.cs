namespace BeamRacer.Sdk;

/// <summary>One choice of a <see cref="SettingKind.Choice"/> setting: the stored value and the label shown.</summary>
public sealed record SettingChoice(string Value, string Label);
