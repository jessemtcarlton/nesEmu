namespace BeamRacer.Sdk;

/// <summary>Where a button sits on a <see cref="ControllerDrawing"/>: <paramref name="Button"/> is a name from the platform's
/// <see cref="PortSpec.Buttons"/> (case-insensitive). <paramref name="Color"/>: the button's own colour, 0xAARRGGBB, 0 = the
/// theme's outline colour. Pure red is reserved by the app and is drawn magenta.</summary>
public sealed record ButtonPlace(string Button, ButtonShape Shape, float X, float Y, float W, float H, string? Label = null, uint Color = 0);
