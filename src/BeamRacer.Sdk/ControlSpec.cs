namespace BeamRacer.Sdk;

/// <summary>
/// A part of an input device that is not a port's button mask: a paddle's position, a light gun's aim and trigger, a tilt
/// sensor. Controls that share a <paramref name="Device"/> name are one device, drawn as a plot by the input display. They are
/// recorded by movies, sent by netplay and set by scripts; in SDK 1.0 no host input drives them.
/// </summary>
/// <param name="Device">The device's name ("Paddle").</param>
/// <param name="Name">The control's name ("Position").</param>
/// <param name="Kind">Button, axis or valid bit.</param>
/// <param name="Offset">Byte of the input frame.</param>
/// <param name="Mask">The bit of a button or valid control.</param>
/// <param name="Width">Bytes of an axis (1 or 2, little endian).</param>
/// <param name="Signed">The axis is signed.</param>
/// <param name="Min">Smallest value of an axis, for display.</param>
/// <param name="Max">Largest value of an axis, for display.</param>
public sealed record ControlSpec(string Device, string Name, ControlKind Kind, int Offset, byte Mask = 0, int Width = 1,
    bool Signed = false, int Min = 0, int Max = 255);
