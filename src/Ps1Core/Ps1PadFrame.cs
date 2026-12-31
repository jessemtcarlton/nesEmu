namespace Ps1Core;

/// <summary>
/// The apps' pads on the PlayStation: the input settings resolve the PlayStation's own rows (the face buttons on the Super NES
/// rows by position, L1-R3, Analog, the sticks) straight into the frame <see cref="Playstation.Layout"/> reads (NesCore's
/// InputSampler.Ps1Pads), so the host keeps bytes 0-10 as they are and only the reset / power flags of byte 11.
/// </summary>
public static class Ps1PadFrame
{
    /// <summary>The PlayStation frame of a sampled frame: pads 1-2, the Analog buttons, the sticks, the reset / power flags and
    /// the media tail.</summary>
    public static PortInput Frame(in PortInput q) => new()
    {
        Pad1 = q.Pad1, Pad2 = q.Pad2, Pad3 = q.Pad3, Pad4 = q.Pad4, Turbo = q.Turbo, TurboPeriod = q.TurboPeriod,
        ZapperX = q.ZapperX, ZapperY = q.ZapperY, Paddle = q.Paddle, PowerPad = q.PowerPad,
        Flags = (byte)(q.Flags & (PortInput.FlagReset | PortInput.FlagPower)), Tail = q.Tail,
    };
}
