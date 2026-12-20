namespace BeamRacer.Sdk;

/// <summary>The kind of a <see cref="SettingDef"/>, which decides how the app draws and stores it.</summary>
public enum SettingKind
{
    /// <summary>A check box: "true" / "false".</summary>
    Bool,
    /// <summary>One of <see cref="SettingDef.Choices"/> (a drop-down list): the choice's value.</summary>
    Choice,
    /// <summary>A whole number between <see cref="SettingDef.Min"/> and <see cref="SettingDef.Max"/>: invariant culture digits.</summary>
    Int,
    /// <summary>A file path chosen with a file dialog ("" = none).</summary>
    File,
    /// <summary>A folder path ("" = none).</summary>
    Folder,
    /// <summary>A colour: "#RRGGBB".</summary>
    Colour,
}
