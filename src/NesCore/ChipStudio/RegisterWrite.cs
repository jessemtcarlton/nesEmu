namespace NesCore.ChipStudio;

/// <summary>One register write of a <see cref="RegisterLog"/>: when (in the log's ticks), which register, which value.</summary>
public readonly record struct RegisterWrite(long Time, int Register, byte Value);
