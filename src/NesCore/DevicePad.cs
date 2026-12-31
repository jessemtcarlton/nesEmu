namespace NesCore;

/// <summary>The pad actions that drive a player's light gun, mouse, axis or dial (<see cref="DeviceSampler.SetPad"/>): the
/// d-pad aims or moves, the face buttons are the device's buttons.</summary>
[Flags]
public enum DevicePad
{
    None = 0, Up = 1, Down = 2, Left = 4, Right = 8,
    /// <summary>Trigger, left mouse button, the dial's button (the pad's B, Super NES B, Mega Drive A position).</summary>
    Fire = 0x10,
    /// <summary>The gun's A button, the right mouse button (the pad's A).</summary>
    Second = 0x20,
    /// <summary>The gun's B button, the middle mouse button.</summary>
    Third = 0x40,
    /// <summary>The gun's C button.</summary>
    Fourth = 0x80,
    /// <summary>Start / pause.</summary>
    Start = 0x100,
    /// <summary>Shoot off the screen (the pad's Select): the trigger with the gun pointing away.</summary>
    OffScreen = 0x200,
}
