namespace BeamRacer.Sdk;

/// <summary>Read-only values of a platform's settings (<see cref="SettingsSchema"/>), as the app stores them. A key the schema
/// does not declare reads as "" / false / 0.</summary>
public interface ISettingsView
{
    /// <summary>The raw value: "true" / "false", a choice's value, a number in invariant culture, a path, a colour "#RRGGBB".</summary>
    string Get(string key);

    /// <summary>A <see cref="SettingKind.Bool"/> setting.</summary>
    bool GetBool(string key);

    /// <summary>An <see cref="SettingKind.Int"/> setting, within its range.</summary>
    int GetInt(string key);

    /// <summary>A <see cref="SettingKind.Colour"/> setting as 0xFFRRGGBB.</summary>
    uint GetColour(string key);
}
