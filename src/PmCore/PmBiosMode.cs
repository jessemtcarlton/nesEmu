namespace PmCore;

/// <summary>Which BIOS Pokémon Mini games run on (the host's setting).</summary>
public enum PmBiosMode
{
    /// <summary>The user's original BIOS when one is found, else the built-in one.</summary>
    Auto,
    /// <summary>Always BeamRacer's built-in BIOS.</summary>
    BuiltIn,
    /// <summary>Only the user's original; loading fails without one.</summary>
    Original,
    /// <summary>Only the copy found in the library folders (NesCore.Firmware.FirmwareIndex); loading fails without one.</summary>
    Library,
}
