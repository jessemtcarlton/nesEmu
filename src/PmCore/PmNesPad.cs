using NesCore;

namespace PmCore;

/// <summary>
/// The Pokémon Mini's keys from the NES pad bindings, as the apps read them (the Pokémon Mini has no pad of its own to bind):
/// the d-pad is the d-pad, NES A = A, NES B = B, Select = C, Start = the power key; the shock sensor (Shake) comes from a host
/// input of its own (a hotkey on the desktop, phone motion or a touch button on Android).
/// </summary>
public static class PmNesPad
{
    /// <summary>The <see cref="PmInputLayout"/> port bits of NES <see cref="Controller"/> bits <paramref name="nes"/>, with
    /// <see cref="PmInputLayout.Shake"/> when <paramref name="shake"/>.</summary>
    public static ushort FromNesPad(int nes, bool shake)
    {
        int b = 0;
        if ((nes & Controller.A) != 0) b |= PmInputLayout.A;
        if ((nes & Controller.B) != 0) b |= PmInputLayout.B;
        if ((nes & Controller.Select) != 0) b |= PmInputLayout.C;
        if ((nes & Controller.Start) != 0) b |= PmInputLayout.Power;
        if ((nes & Controller.Up) != 0) b |= PmInputLayout.Up;
        if ((nes & Controller.Down) != 0) b |= PmInputLayout.Down;
        if ((nes & Controller.Left) != 0) b |= PmInputLayout.Left;
        if ((nes & Controller.Right) != 0) b |= PmInputLayout.Right;
        if (shake) b |= PmInputLayout.Shake;
        return (ushort)b;
    }

    /// <summary>The frame's port as <see cref="PortInput"/> bytes from NES pad 1 (<paramref name="q"/>, its turbo baked in
    /// already): pad 1 = bits 0-7, pad 2 = bit 8 (Shake); the reset / power flags kept.</summary>
    public static PortInput FromNesPads(in PortInput q, bool shake)
    {
        int b = FromNesPad(q.Pad1, shake);
        return new PortInput { Pad1 = (byte)b, Pad2 = (byte)(b >> 8), Flags = (byte)(q.Flags & (PortInput.FlagReset | PortInput.FlagPower)) };
    }
}
