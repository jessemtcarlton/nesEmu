namespace NesCore.Systems;

/// <summary>
/// What is plugged into one of a core's ports: <paramref name="Choices"/> (the first is the default, usually the pad) with a
/// 4-bit number at <paramref name="Shift"/> in frame byte <paramref name="Offset"/>. The plug travels in every frame, so movies,
/// netplay (the host's choice) and run-ahead play with the device the frame names. The apps offer the choices in the Input menu
/// and Settings &gt; Input, and set them from the game where a public list says which device it needs.
/// </summary>
public sealed record InputPlug(string Port, IReadOnlyList<string> Choices, int Offset, int Shift)
{
    /// <summary>The choice in a frame (a number past the list reads as the default).</summary>
    public int Read(in InputFrame frame)
    {
        int v = frame[Offset] >> Shift & 0xF;
        return v < Choices.Count ? v : 0;
    }

    /// <summary>Sets the choice in a frame.</summary>
    public void Write(ref InputFrame frame, int choice)
    {
        int v = (uint)choice < (uint)Choices.Count ? choice : 0;
        frame[Offset] = (byte)(frame[Offset] & ~(0xF << Shift) | v << Shift);
    }

    /// <summary>The index of a choice by its name (case ignored), or -1.</summary>
    public int IndexOf(string? name)
    {
        for (int i = 0; i < Choices.Count; i++) if (string.Equals(Choices[i], name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}
