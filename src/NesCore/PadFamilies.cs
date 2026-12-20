namespace NesCore;

/// <summary>Controller family from USB / Bluetooth vendor and product ids (both apps; Android also has the device name).</summary>
public static class PadFamilies
{
    /// <summary>Sony's USB vendor id.</summary>
    public const int SonyVendor = 0x054C;
    /// <summary>Valve's vendor id: Steam Input's virtual Xbox pads use it.</summary>
    public const int ValveVendor = 0x28DE;

    /// <summary>Family of a controller by vendor / product id; <see cref="PadFamily.Generic"/> when unknown.</summary>
    public static PadFamily Of(int vendor, int product) => (vendor, product) switch
    {
        // DualShock 4 (first and second revision) and Sony's wireless adapter
        (SonyVendor, 0x05C4 or 0x09CC or 0x0BA0) => PadFamily.DualShock4,
        // DualSense and DualSense Edge
        (SonyVendor, 0x0CE6 or 0x0DF2) => PadFamily.DualSense,
        (0x057E, _) => PadFamily.Nintendo,
        (0x045E, _) => PadFamily.Xbox,
        _ => PadFamily.Generic,
    };

    /// <summary>Family by vendor / product id, falling back on the device name (Android reports both; some Bluetooth stacks
    /// report no ids).</summary>
    public static PadFamily Of(int vendor, int product, string? name)
    {
        var f = Of(vendor, product);
        if (f != PadFamily.Generic || string.IsNullOrEmpty(name)) return f;
        if (name.Contains("DualSense", StringComparison.OrdinalIgnoreCase)) return PadFamily.DualSense;
        if (name.Contains("Wireless Controller", StringComparison.OrdinalIgnoreCase) && vendor == SonyVendor) return PadFamily.DualShock4;
        if (name.Contains("DualShock", StringComparison.OrdinalIgnoreCase)) return PadFamily.DualShock4;
        if (name.Contains("Pro Controller", StringComparison.OrdinalIgnoreCase)) return PadFamily.Nintendo;
        if (name.Contains("Xbox", StringComparison.OrdinalIgnoreCase)) return PadFamily.Xbox;
        return PadFamily.Generic;
    }

    /// <summary>Whether a family is a Sony pad (DualShock 4 or DualSense).</summary>
    public static bool IsPlayStation(PadFamily f) => f is PadFamily.DualShock4 or PadFamily.DualSense;
}
