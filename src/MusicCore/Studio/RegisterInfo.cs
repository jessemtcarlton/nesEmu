namespace MusicCore.Studio;

/// <summary>One register of a <see cref="RegisterFile"/>: its number (the chip's numbering or a logical one where the chip
/// goes through an address latch), how it is shown ("$4000", "R7"), what it is, and how many bits it holds.</summary>
public readonly record struct RegisterInfo(int Id, string Label, string Name, int Bits = 8);
