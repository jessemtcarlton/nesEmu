namespace Ps1Core;

/// <summary>
/// The apps' pads on the PlayStation: the Super NES rows the input settings resolve (ConsoleSystems.InputFamily) put on the
/// PlayStation pad's buttons in the same places: Cross on B, Circle on A, Square on Y, Triangle on X, L1 / R1 on L / R, Select
/// and Start. L2, R2, L3, R3 and the sticks have no Super NES row yet.
/// </summary>
public static class Ps1SnesPad
{
    /// <summary>A Super NES pad (bits B Y Select Start Up Down Left Right A X L R) as <see cref="Playstation.PadButtons"/> bits.</summary>
    public static int FromSnes(int snes)
    {
        int p = 0;
        if ((snes & 1 << 4) != 0) p |= 1 << 0; // Up
        if ((snes & 1 << 5) != 0) p |= 1 << 1; // Down
        if ((snes & 1 << 6) != 0) p |= 1 << 2; // Left
        if ((snes & 1 << 7) != 0) p |= 1 << 3; // Right
        if ((snes & 1 << 0) != 0) p |= 1 << 4; // B: Cross
        if ((snes & 1 << 8) != 0) p |= 1 << 5; // A: Circle
        if ((snes & 1 << 1) != 0) p |= 1 << 6; // Y: Square
        if ((snes & 1 << 9) != 0) p |= 1 << 7; // X: Triangle
        if ((snes & 1 << 3) != 0) p |= 1 << 8; // Start
        if ((snes & 1 << 2) != 0) p |= 1 << 9; // Select
        if ((snes & 1 << 10) != 0) p |= 1 << 10; // L: L1
        if ((snes & 1 << 11) != 0) p |= 1 << 11; // R: R1
        return p;
    }

    /// <summary>The PlayStation frame of the apps' Super NES pads (pad 1 in Pad1-Pad2, pad 2 in Pad3-Pad4): pads 1-2 in bytes
    /// 0-3, the reset / power flags and the media tail.</summary>
    public static PortInput Frame(in PortInput q)
    {
        int p1 = FromSnes(q.Pad1 | q.Pad2 << 8), p2 = FromSnes(q.Pad3 | q.Pad4 << 8);
        return new PortInput
        {
            Pad1 = (byte)p1, Pad2 = (byte)(p1 >> 8), Pad3 = (byte)p2, Pad4 = (byte)(p2 >> 8),
            Flags = (byte)(q.Flags & (PortInput.FlagReset | PortInput.FlagPower)), Tail = q.Tail,
        };
    }
}
