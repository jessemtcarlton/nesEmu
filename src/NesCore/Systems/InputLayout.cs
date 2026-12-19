namespace NesCore.Systems;

/// <summary>
/// What the bytes of a system's <see cref="InputFrame"/> mean: the controller ports with their buttons, and the byte and bits
/// that ask for a soft reset or power cycle before the frame (only movies set those, so a reset replays on the same frame).
/// Netplay asks the layout how players' frames combine (<see cref="ForPlayer"/>, <see cref="Merge"/>): by default the host
/// (player 1) contributes its whole frame, and player k+1 the first port of its own frame, which becomes port k.
/// A system with special rules (the NES's turbo bits) derives from this class.
/// </summary>
public class InputLayout
{
    public InputLayout(IReadOnlyList<InputPort> ports, int flagsOffset, byte resetFlag, byte powerFlag)
    {
        ArgumentNullException.ThrowIfNull(ports);
        foreach (var p in ports)
            if (p.Width is < 1 or > 4 || p.Offset < 0 || p.Offset + p.Width > InputFrame.Size || p.Buttons.Count > 8 * p.Width)
                throw new ArgumentException($"Input port {p.Name} does not fit an input frame", nameof(ports));
        if ((uint)flagsOffset >= InputFrame.Size) throw new ArgumentOutOfRangeException(nameof(flagsOffset));
        Ports = ports; FlagsOffset = flagsOffset; ResetFlag = resetFlag; PowerFlag = powerFlag;
    }

    public IReadOnlyList<InputPort> Ports { get; }
    /// <summary>Byte of the frame that holds <see cref="ResetFlag"/> and <see cref="PowerFlag"/>.</summary>
    public int FlagsOffset { get; }
    public byte ResetFlag { get; }
    public byte PowerFlag { get; }

    /// <summary>The button mask of a port in a frame.</summary>
    public uint GetButtons(in InputFrame frame, int port)
    {
        var p = Ports[port];
        uint m = 0;
        for (int i = 0; i < p.Width; i++) m |= (uint)frame[p.Offset + i] << (8 * i);
        return m;
    }

    /// <summary>Sets the button mask of a port in a frame (bits above the port's width are dropped).</summary>
    public void SetButtons(ref InputFrame frame, int port, uint buttons)
    {
        var p = Ports[port];
        for (int i = 0; i < p.Width; i++) frame[p.Offset + i] = (byte)(buttons >> (8 * i));
    }

    /// <summary>The frame with a soft reset (or, with <paramref name="power"/>, a power cycle) requested before it.</summary>
    public InputFrame WithReset(in InputFrame frame, bool power)
    {
        var f = frame;
        f[FlagsOffset] |= power ? PowerFlag : ResetFlag;
        return f;
    }

    /// <summary>Netplay: what player <paramref name="player"/> (0 = host) contributes from its own sampled frame.</summary>
    public virtual InputFrame ForPlayer(int player, in InputFrame live)
    {
        if (player == 0) return live;
        var f = new InputFrame();
        SetButtons(ref f, 0, GetButtons(live, 0));
        return f;
    }

    /// <summary>Netplay: the frame every peer applies, from each player's contribution (index = player).</summary>
    public virtual InputFrame Merge(ReadOnlySpan<InputFrame> perPlayer)
    {
        var m = perPlayer[0];
        for (int k = 1; k < perPlayer.Length && k < Ports.Count; k++) SetButtons(ref m, k, GetButtons(perPlayer[k], 0));
        return m;
    }
}
