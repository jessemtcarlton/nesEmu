using NesCore;

namespace NesEmu;

/// <summary>
/// On-screen names of the normalized controller elements (<see cref="PadElem"/>) in each controller family's own terms:
/// Cross / Circle / Square / Triangle and L1 / R1 on a PlayStation pad, B / A / Y / X in Nintendo positions on a Switch pad,
/// View / Menu on an Xbox pad. Bindings are stored by element (<see cref="PadElem.Token"/>), so only what the user reads
/// changes. No WinForms here: NesTest links this file.
/// </summary>
public static class PadLabels
{
    /// <summary>
    /// Family used where no single controller is in question (hotkeys, conflict lines): the family every connected
    /// controller shares, else <see cref="PadFamily.Generic"/>. Written by the desktop InputDevices on hot-plug.
    /// </summary>
    public static PadFamily Default { get => (PadFamily)Volatile.Read(ref _default); set => Volatile.Write(ref _default, (int)value); }
    static int _default;

    /// <summary>The family all of <paramref name="families"/> share; <see cref="PadFamily.Generic"/> if none or mixed.</summary>
    public static PadFamily Common(IEnumerable<PadFamily> families)
    {
        PadFamily? f = null;
        foreach (var x in families)
        {
            if (f == null) f = x;
            else if (f != x) return PadFamily.Generic;
        }
        return f ?? PadFamily.Generic;
    }

    /// <summary>Display name of element <paramref name="e"/> on a controller of family <paramref name="f"/>.</summary>
    public static string Name(int e, PadFamily f) => f switch
    {
        PadFamily.DualShock4 or PadFamily.DualSense => PlayStation(e, f == PadFamily.DualSense) ?? PadElem.Name(e),
        PadFamily.Nintendo => Nintendo(e) ?? PadElem.Name(e),
        PadFamily.Xbox => e switch { PadElem.Back => "View", PadElem.Start => "Menu", _ => PadElem.Name(e) },
        _ => PadElem.Name(e),
    };

    /// <summary>Display name of element <paramref name="e"/> in the <see cref="Default"/> family.</summary>
    public static string Name(int e) => Name(e, Default);

    // HID button n is element ExtraBase + n - 1 when the family's table does not name it (HidLayout.Generic / SwitchPro):
    // on both Sony pads button 7 / 8 are the triggers' digital clicks and button 15 is the DualSense's mute button.
    const int Raw7 = PadElem.ExtraBase + 6, Raw8 = PadElem.ExtraBase + 7, Raw15 = PadElem.ExtraBase + 14;

    static string? PlayStation(int e, bool dualSense)
    {
        if (e == PadElem.LT) return "L2";
        if (e == PadElem.LT + 1) return "L2 (released)";
        if (e == PadElem.RT) return "R2";
        if (e == PadElem.RT + 1) return "R2 (released)";
        return e switch
        {
            PadElem.A => "Cross ✕", PadElem.B => "Circle ○", PadElem.X => "Square □", PadElem.Y => "Triangle △",
            PadElem.LB => "L1", PadElem.RB => "R1", PadElem.LS => "L3", PadElem.RS => "R3",
            PadElem.Back => dualSense ? "Create" : "Share", PadElem.Start => "Options", PadElem.Guide => "PS", PadElem.Misc => "Touchpad click",
            Raw7 => "L2 (click)", Raw8 => "R2 (click)",
            Raw15 when dualSense => "Mute",
            _ => null,
        };
    }

    // Positions stay Xbox-like (A = bottom), so the Switch pad's bottom button, labelled B, is element A.
    static string? Nintendo(int e)
    {
        if (e == PadElem.LT) return "ZL";
        if (e == PadElem.LT + 1) return "ZL (released)";
        if (e == PadElem.RT) return "ZR";
        if (e == PadElem.RT + 1) return "ZR (released)";
        return e switch
        {
            PadElem.A => "B", PadElem.B => "A", PadElem.X => "Y", PadElem.Y => "X",
            PadElem.LB => "L", PadElem.RB => "R", PadElem.Back => "− (Minus)", PadElem.Start => "+ (Plus)",
            PadElem.Guide => "Home", PadElem.Misc => "Capture", Raw7 => "ZL", Raw8 => "ZR",
            _ => null,
        };
    }

    /// <summary><see cref="Bind.Display"/> with the element names of family <paramref name="f"/>.</summary>
    public static string Display(Bind b, PadFamily f) => !b.IsPad
        ? b.Display
        : "Pad " + Name(b.Code, f) + (b.IsCombo ? " + " + Name(b.Second, f) : "");
}
