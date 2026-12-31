namespace BeamRacer.Sdk;

/// <summary>
/// A device the app fills in the frame (SDK 1.1): a light gun, a mouse, a paddle, a dial or a trackball at byte
/// <paramref name="Offset"/>, in the encoding of its <paramref name="Kind"/>. <paramref name="Player"/> (0 = player 1) is whose
/// pointer, stick or pad drives it: the app's mouse or touch drives player 1's (or the first live one when player 1 has none),
/// each player's pad its own, and netplay puts a joining player's device in that player's slots. The device is live when plug
/// <paramref name="Plug"/> of <see cref="InputLayoutSpec.Plugs"/> holds one of <paramref name="Choices"/> (bit n = choice n), or
/// always with no plug (-1); a device that is not live is left zero. The input display and scripts show its parts.
/// </summary>
public sealed record DeviceSpec(string Device, DeviceKind Kind, int Player, int Offset, int Plug = -1, int Choices = 0)
{
    /// <summary>Light gun buttons (the last byte).</summary>
    public const byte GunTrigger = 0x01, GunOnScreen = 0x02, GunA = 0x04, GunB = 0x08, GunC = 0x10, GunStart = 0x20;
    /// <summary>Mouse, trackball, axis and dial buttons (the last byte).</summary>
    public const byte Left = 0x01, Right = 0x02, Middle = 0x04, Start = 0x08;

    /// <summary>Bytes the device takes.</summary>
    public int Bytes => Kind switch { DeviceKind.LightGun => 5, DeviceKind.Mouse or DeviceKind.Trackball => 3, _ => 2 };
}
