namespace NesCore;

/// <summary>
/// Which kind of physical controller a pad is, for the names its buttons get on screen (Cross / Circle on a PlayStation
/// pad, A / B on an Xbox pad). Labels only: bindings are stored by normalized position and never depend on it.
/// </summary>
public enum PadFamily
{
    /// <summary>Unknown controller: positional names (A = bottom, Back / Start).</summary>
    Generic,
    /// <summary>Xbox and XInput-compatible pads (A / B / X / Y, LB / RB, View / Menu).</summary>
    Xbox,
    /// <summary>Sony DualShock 4 (Cross / Circle / Square / Triangle, L1 / R1, Share / Options, PS, touchpad).</summary>
    DualShock4,
    /// <summary>Sony DualSense and DualSense Edge (as DualShock 4, with Create instead of Share and a mute button).</summary>
    DualSense,
    /// <summary>Nintendo Switch Pro Controller and other Nintendo pads (B / A / Y / X in Nintendo positions, L / R / ZL / ZR, - / +).</summary>
    Nintendo,
}
