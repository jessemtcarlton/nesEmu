using NesCore.Systems;

namespace N64Core;

/// <summary>
/// The Nintendo 64 input frame: pads 1 and 2 at bytes 0-3 (<see cref="Nintendo64.PadButtons"/>), their sticks in 4-7 (signed, 0
/// the centre, up positive: pad 1's X, Y, then pad 2's), the flags in 11; pads 3 and 4 at bytes 12-15 and their sticks in 16-19.
/// Pads 1 and 2 keep the bytes of the frame before four controllers, so movies of two pads read the same.
/// </summary>
public sealed class N64InputLayout : InputLayout
{
    /// <summary>The first stick byte of pads 1-2 and of pads 3-4.</summary>
    public const int StickByte = 4, StickByte34 = 16;
    /// <summary>The flags byte (reset, power).</summary>
    public const int FlagsByte = 11;

    /// <summary>The frame byte of pad <paramref name="pad"/>'s stick X (Y follows it).</summary>
    public static int StickOf(int pad) => pad < 2 ? StickByte + pad * 2 : StickByte34 + (pad - 2) * 2;

    /// <summary>The one instance.</summary>
    public static readonly N64InputLayout Instance = new();

    N64InputLayout() : base(
        [
            new InputPort("Pad 1", Nintendo64.PadButtons, 0, 2), new InputPort("Pad 2", Nintendo64.PadButtons, 2, 2),
            new InputPort("Pad 3", Nintendo64.PadButtons, 12, 2), new InputPort("Pad 4", Nintendo64.PadButtons, 14, 2),
        ], FlagsByte, PortInput.FlagReset, PortInput.FlagPower, [.. Sticks()]) { }

    static IEnumerable<InputControl> Sticks()
    {
        for (int p = 0; p < 4; p++)
        {
            yield return new InputControl($"Pad {p + 1}", "Stick X", InputControlKind.Axis, StickOf(p), Signed: true, Min: -128, Max: 127);
            yield return new InputControl($"Pad {p + 1}", "Stick Y", InputControlKind.Axis, StickOf(p) + 1, Signed: true, Min: -128, Max: 127);
        }
    }

    /// <summary>The controllers plugged in (Settings &gt; Nintendo 64: the number of controllers).</summary>
    public override bool PortConnected(IConsoleCore core, int port) => core is not Nintendo64 n || port < n.Controllers;

    /// <summary>A pad's stick is there while its pad is.</summary>
    public override bool DeviceConnected(IConsoleCore core, string device) =>
        core is not Nintendo64 n || device.Length < 5 || device[4] - '1' < n.Controllers;
}
