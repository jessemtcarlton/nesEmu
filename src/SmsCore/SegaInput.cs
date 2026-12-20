using NesCore;
using NesCore.Systems;

namespace SmsCore;

/// <summary>
/// How the apps drive the Sega 8-bit consoles with their NES pad bindings: the NES pad's B (left button) is button 1, A (right
/// button) is button 2, Start is the console's Pause (Start on the Game Gear), Select also Pause; turbo A / B repeat 2 / 1. The
/// hosts' light gun aiming (the NES Zapper's mouse or touch) is the Light Phaser on port A when the user plugs it in (its aim
/// and trigger travel in the Zapper's frame bytes, <see cref="SmsInputLayout"/>).
/// </summary>
public static class SegaInput
{
    /// <summary>The core's model for a system.</summary>
    public static SmsModel ModelOf(ConsoleSystem system) => system switch
    {
        ConsoleSystem.Sg1000 => SmsModel.Sg1000,
        ConsoleSystem.GameGear => SmsModel.GameGear,
        _ => SmsModel.MasterSystem,
    };

    /// <summary>A Sega pad's bits from NES pad bits (<see cref="Controller"/>); <paramref name="first"/>: pad 1, which has Pause /
    /// Start.</summary>
    public static byte FromNesPad(int nes, bool first)
    {
        int b = 0;
        if ((nes & Controller.Up) != 0) b |= Sms.ButtonUp;
        if ((nes & Controller.Down) != 0) b |= Sms.ButtonDown;
        if ((nes & Controller.Left) != 0) b |= Sms.ButtonLeft;
        if ((nes & Controller.Right) != 0) b |= Sms.ButtonRight;
        if ((nes & Controller.B) != 0) b |= Sms.Button1;
        if ((nes & Controller.A) != 0) b |= Sms.Button2;
        if (first && (nes & (Controller.Start | Controller.Select)) != 0) b |= Sms.ButtonStart;
        return (byte)b;
    }

    /// <summary>The Sega core's frame from a NES-style sample (turbo already pressed into the pads): pads 1 and 2, reset / power,
    /// and the Light Phaser on port A when <paramref name="phaser"/>.</summary>
    public static PortInput FromNesPads(in PortInput q, bool phaser)
    {
        var r = new PortInput
        {
            Pad1 = FromNesPad(q.Pad1, true),
            Pad2 = FromNesPad(q.Pad2, false),
            Flags = (byte)(q.Flags & (PortInput.FlagReset | PortInput.FlagPower)),
        };
        if (phaser)
        {
            r.ZapperX = q.ZapperX;
            r.ZapperY = q.ZapperY;
            r.Flags |= (byte)(SmsInputLayout.FlagPhaser | (q.Flags & (PortInput.FlagTrigger | PortInput.FlagZapperAim)));
        }
        return r;
    }
}
