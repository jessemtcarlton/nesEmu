namespace BeamRacer.Sdk;

/// <summary>
/// One controller port: its name ("Pad 1"), and its buttons as a bit mask of <paramref name="Width"/> bytes (1 to 4, little
/// endian) at byte <paramref name="Offset"/> of the input frame: bit n is <c>Buttons[n]</c>. Port k is player k+1: the app's
/// player 1 and 2 bindings drive ports 0 and 1, netplay gives each joining player the next port.
/// </summary>
public sealed record PortSpec(string Name, int Offset, int Width, IReadOnlyList<ButtonSpec> Buttons);
