namespace BeamRacer.Sdk;

/// <summary>
/// One setting of a platform. The app draws it (no UI code in the plugin), stores it under the platform's id and the
/// <see cref="Key"/>, validates it (a stored value that no longer fits reads as <see cref="Default"/>), and hands the values to
/// the core in <see cref="LoadRequest.Settings"/>. Use the static helpers to make one.
/// </summary>
/// <param name="Key">Stable key, lower case ("region", "sound.lowpass"). Keys starting with "bios." are the app's.</param>
/// <param name="Kind">How it is drawn and stored.</param>
/// <param name="Label">The label ("Console region").</param>
public sealed record SettingDef(string Key, SettingKind Kind, string Label)
{
    /// <summary>The value when the user has not set one (as stored: "true", a choice's value, a number, "#RRGGBB", a path).</summary>
    public string Default { get; init; } = "";
    /// <summary>A sentence or two shown as the tooltip / help line.</summary>
    public string Help { get; init; } = "";
    /// <summary>Settings with the same group are drawn together under its name ("Sound").</summary>
    public string Group { get; init; } = "";
    /// <summary>The choices of a <see cref="SettingKind.Choice"/> setting.</summary>
    public IReadOnlyList<SettingChoice> Choices { get; init; } = [];
    /// <summary>Range of an <see cref="SettingKind.Int"/> setting.</summary>
    public int Min { get; init; }
    public int Max { get; init; } = 100;
    /// <summary>File dialog filter of a <see cref="SettingKind.File"/> setting ("Palette files|*.pal").</summary>
    public string FileFilter { get; init; } = "";
    /// <summary>The user may set a value for one game that wins over the platform-wide one.</summary>
    public bool PerGame { get; init; }
    /// <summary>When a change takes effect.</summary>
    public SettingApply Apply { get; init; } = SettingApply.NextLoad;

    public static SettingDef Bool(string key, string label, bool defaultValue) =>
        new(key, SettingKind.Bool, label) { Default = defaultValue ? "true" : "false" };

    public static SettingDef Choice(string key, string label, string defaultValue, params SettingChoice[] choices) =>
        new(key, SettingKind.Choice, label) { Default = defaultValue, Choices = choices };

    public static SettingDef Int(string key, string label, int defaultValue, int min, int max) =>
        new(key, SettingKind.Int, label) { Default = defaultValue.ToString(System.Globalization.CultureInfo.InvariantCulture), Min = min, Max = max };

    public static SettingDef File(string key, string label, string filter = "") => new(key, SettingKind.File, label) { FileFilter = filter };

    public static SettingDef Folder(string key, string label) => new(key, SettingKind.Folder, label);

    public static SettingDef Colour(string key, string label, uint defaultRgb) =>
        new(key, SettingKind.Colour, label) { Default = "#" + (defaultRgb & 0xFFFFFF).ToString("X6", System.Globalization.CultureInfo.InvariantCulture) };
}
