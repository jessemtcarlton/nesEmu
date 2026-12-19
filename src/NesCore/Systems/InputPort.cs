namespace NesCore.Systems;

/// <summary>
/// One controller port of a system's <see cref="InputLayout"/>: its name, the name of each button (bit n of the port's mask is
/// <c>Buttons[n]</c>, so a mapping screen can be generated from it) and where the mask sits in an <see cref="InputFrame"/>
/// (<paramref name="Offset"/>, <paramref name="Width"/> bytes, little endian).
/// </summary>
public sealed record InputPort(string Name, IReadOnlyList<string> Buttons, int Offset, int Width);
