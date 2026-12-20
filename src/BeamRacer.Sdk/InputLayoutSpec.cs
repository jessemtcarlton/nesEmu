namespace BeamRacer.Sdk;

/// <summary>
/// How one frame of input is laid out: <see cref="FrameSize"/> bytes, which movies store, netplay sends and rollback replays
/// without looking inside. Ports and controls may use bytes 0 to 10 and the bits of byte 11 other than <see cref="ResetFlag"/>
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
}
