using NesCore;

namespace GwCore;

/// <summary>
/// The Game &amp; Watch's buttons from the NES pad bindings, as the apps read them (a unit has no pad of its own to bind): the
/// d-pad is the movement keys, NES A = Action, NES B = Time, Start = Game A, Select = Game B, Turbo A = Action with autofire and
/// Turbo B = Alarm (held, never autofire: a Game &amp; Watch has nothing to autofire on B, so its turbo row carries the fourth
/// mode key). The ACL button is the host's reset.
/// </summary>
public static class GwNesPad
{
    /// <summary>The <see cref="GwInputLayout"/> bits of NES <see cref="Controller"/> bits <paramref name="nes"/>, with
    /// <see cref="GwInputLayout.Alarm"/> when <paramref name="alarm"/>.</summary>
    public static int FromNesPad(int nes, bool alarm)
    {
        int b = 0;
        if ((nes & Controller.Left) != 0) b |= GwInputLayout.Left;
        if ((nes & Controller.Right) != 0) b |= GwInputLayout.Right;
        if ((nes & Controller.Up) != 0) b |= GwInputLayout.Up;
        if ((nes & Controller.Down) != 0) b |= GwInputLayout.Down;
        if ((nes & Controller.Start) != 0) b |= GwInputLayout.GameA;
        if ((nes & Controller.Select) != 0) b |= GwInputLayout.GameB;
        if ((nes & Controller.B) != 0) b |= GwInputLayout.Time;
        if ((nes & Controller.A) != 0) b |= GwInputLayout.Action;
        if (alarm) b |= GwInputLayout.Alarm;
        return b;
    }

    /// <summary>The frame's port as <see cref="PortInput"/> bytes from NES pad 1 of <paramref name="q"/> (turbo not yet baked):
    /// player 1's Turbo B is Alarm, Turbo A autofires Action on the frames <paramref name="frameCount"/> says; the reset / power
    /// flags kept.</summary>
    public static PortInput FromNesPads(in PortInput q, long frameCount)
    {
        var t = q;
        bool alarm = (t.Turbo & PortInput.TurboB) != 0;
        t.Turbo &= unchecked((byte)~PortInput.TurboB);
        t.BakeTurbo(frameCount);
        int b = FromNesPad(t.Pad1, alarm);
        return new PortInput { Pad1 = (byte)b, Pad2 = (byte)(b >> 8), Flags = (byte)(q.Flags & (PortInput.FlagReset | PortInput.FlagPower)) };
    }
}
