namespace BeamRacer.Sdk;

/// <summary>
/// What is plugged into one of the platform's ports (SDK 1.1): <paramref name="Choices"/> (the first is the default) as a 4-bit
/// number at bit <paramref name="Shift"/> (0 or 4) of frame byte <paramref name="Offset"/>. The app offers the choices in the
/// platform's Controller ports menu, writes the user's (or the game's, <see cref="IPlatformCore.SuggestedPlugs"/>) into every
/// frame, so movies, netplay and run-ahead play with the device the frame names, and a number past the list reads as the default.
/// </summary>
public sealed record PlugSpec(string Port, IReadOnlyList<string> Choices, int Offset, int Shift);
