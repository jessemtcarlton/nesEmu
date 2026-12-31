namespace BeamRacer.Sdk;

/// <summary>
/// How one frame of input is laid out: <see cref="FrameSize"/> bytes, which movies store, netplay sends and rollback replays
/// without looking inside (SDK 1.1: a platform may ask for up to <see cref="MaxFrameSize"/> bytes, <see cref="Bytes"/>, for its
/// devices and plugs). Ports and controls may use bytes 0 to 10 and the bits of byte 11 other than <see cref="ResetFlag"/>
/// and <see cref="PowerFlag"/>, which the app owns (a movie asks for a reset or power cycle before a frame with them). The app
/// checks the layout at registration: everything inside the frame, no two parts on the same bits.
/// <para>Netplay combines players' frames by port: the host's frame is the base and joining player k gives its first port's
/// buttons as port k. A frame of zeros is "nothing pressed".</para>
/// </summary>
public sealed record InputLayoutSpec(IReadOnlyList<PortSpec> Ports)
{
    /// <summary>Bytes in a frame.</summary>
    public const int FrameSize = 12;
    /// <summary>Byte 11's reset and power-cycle bits (app-owned).</summary>
    public const byte ResetFlag = 0x10, PowerFlag = 0x20;
    /// <summary>The byte that holds <see cref="ResetFlag"/> and <see cref="PowerFlag"/>.</summary>
    public const int FlagsOffset = 11;

    /// <summary>Devices other than the ports' buttons.</summary>
    public IReadOnlyList<ControlSpec> Controls { get; init; } = [];

    /// <summary>The largest frame a platform may ask for with <see cref="Bytes"/> (SDK 1.1); the app keeps the bytes after it.</summary>
    public const int MaxFrameSize = 62;

    /// <summary>Bytes of the frame the core is given (SDK 1.1): <see cref="FrameSize"/> by default, up to <see cref="MaxFrameSize"/>
    /// for a platform with <see cref="Devices"/> or <see cref="Plugs"/> after byte 11. Bytes 12 and on are the platform's own.</summary>
    public int Bytes { get; init; } = FrameSize;

    /// <summary>The devices the app fills (light guns, mice, paddles, dials, trackballs; SDK 1.1).</summary>
    public IReadOnlyList<DeviceSpec> Devices { get; init; } = [];

    /// <summary>What can be plugged into the ports (SDK 1.1).</summary>
    public IReadOnlyList<PlugSpec> Plugs { get; init; } = [];
}
