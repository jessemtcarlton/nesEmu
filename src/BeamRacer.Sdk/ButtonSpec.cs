namespace BeamRacer.Sdk;

/// <summary>One button of a port: its name (shown in controller setup and the input display, and used by scripts) and the
/// standard role that presses it.</summary>
public sealed record ButtonSpec(string Name, StandardButton Role = StandardButton.None);
