namespace BeamRacer.Sdk;

/// <summary>What a <see cref="ControlSpec"/> is.</summary>
public enum ControlKind
{
    /// <summary>On / off: one bit (<see cref="ControlSpec.Mask"/>) of a byte.</summary>
    Button,
    /// <summary>A number of 1 or 2 bytes.</summary>
    Axis,
    /// <summary>The bit that says the device's axes mean something this frame (a light gun aimed at the screen).</summary>
    Valid,
}
