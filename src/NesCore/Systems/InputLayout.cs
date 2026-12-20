namespace NesCore.Systems;

/// <summary>
/// What the bytes of a system's <see cref="InputFrame"/> mean: the controller ports with their buttons, and the byte and bits
/// that ask for a soft reset or power cycle before the frame (only movies set those, so a reset replays on the same frame).
/// Netplay asks the layout how players' frames combine (<see cref="ForPlayer"/>, <see cref="Merge"/>): by default the host
/// (player 1) contributes its whole frame, and player k+1 the first port of its own frame, which becomes port k.
/// A system with special rules (the NES's turbo bits) derives from this class. Devices that are not a port's buttons (the
/// NES light gun, paddle and mat) are <see cref="Controls"/>; the input display and scripts find them there. A computer's
/// keyboard is <see cref="Keyboard"/> (a bit per key; every player's keys are combined in netplay).
/// </summary>
public class InputLayout
{
    public InputLayout(IReadOnlyList<InputPort> ports, int flagsOffset, byte resetFlag, byte powerFlag, IReadOnlyList<InputControl>? controls = null,
        InputKeyboard? keyboard = null)
    {
        ArgumentNullException.ThrowIfNull(ports);
        foreach (var p in ports)
            if (p.Width is < 1 or > 4 || p.Offset < 0 || p.Offset + p.Width > InputFrame.PadBytes || p.Buttons.Count > 8 * p.Width)
                throw new ArgumentException($"Input port {p.Name} does not fit an input frame", nameof(ports));
        if ((uint)flagsOffset >= InputFrame.PadBytes) throw new ArgumentOutOfRangeException(nameof(flagsOffset));
        controls ??= [];
        var devices = new List<string>();
        foreach (var c in controls)
        {
            if (c.Width is < 1 or > 2 || c.Offset < 0 || c.Offset + (c.Kind == InputControlKind.Axis ? c.Width : 1) > InputFrame.PadBytes
                || (c.Kind != InputControlKind.Axis && c.Mask == 0) || c.Max <= c.Min)
                throw new ArgumentException($"Input control {c.Device} {c.Name} does not fit an input frame", nameof(controls));
            if (!devices.Contains(c.Device)) devices.Add(c.Device);
        }
        if (keyboard != null)
        {
            foreach (var p in ports)
                if (p.Offset < keyboard.Offset + keyboard.Bytes && keyboard.Offset < p.Offset + p.Width)
                    throw new ArgumentException($"The keyboard overlaps input port {p.Name}", nameof(keyboard));
            if (flagsOffset >= keyboard.Offset && flagsOffset < keyboard.Offset + keyboard.Bytes)
                throw new ArgumentException("The keyboard overlaps the reset / power flags", nameof(keyboard));
        }
        Ports = ports; FlagsOffset = flagsOffset; ResetFlag = resetFlag; PowerFlag = powerFlag; Controls = controls; Devices = devices;
        Keyboard = keyboard;
    }

    /// <summary>The system's keyboard, or null (the consoles).</summary>
    public InputKeyboard? Keyboard { get; }

    public IReadOnlyList<InputPort> Ports { get; }
    /// <summary>Byte of the frame that holds <see cref="ResetFlag"/> and <see cref="PowerFlag"/>.</summary>
    public int FlagsOffset { get; }
    public byte ResetFlag { get; }
    public byte PowerFlag { get; }
    /// <summary>Devices other than the ports' buttons (empty for most systems).</summary>
    public IReadOnlyList<InputControl> Controls { get; }
    /// <summary>The names of the devices in <see cref="Controls"/>, in order of first appearance.</summary>
    public IReadOnlyList<string> Devices { get; }

    /// <summary>A controller is plugged into port <paramref name="port"/> of <paramref name="core"/> now (the NES: the Four Score
    /// or Famicom adapter for ports 3 and 4, no light gun in its place). Read without the emulation lock by the input display.</summary>
    public virtual bool PortConnected(IConsoleCore core, int port) => true;

    /// <summary>The device <paramref name="device"/> (a name from <see cref="Devices"/>) is plugged in on <paramref name="core"/> now.</summary>
    public virtual bool DeviceConnected(IConsoleCore core, string device) => true;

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
        Keyboard?.CopyKeys(live, ref f, false); // a shared keyboard: anyone may type
        return f;
    }

    /// <summary>Netplay: the frame every peer applies, from each player's contribution (index = player).</summary>
    public virtual InputFrame Merge(ReadOnlySpan<InputFrame> perPlayer)
    {
        var m = perPlayer[0];
        for (int k = 1; k < perPlayer.Length && k < Ports.Count; k++) SetButtons(ref m, k, GetButtons(perPlayer[k], 0));
        if (Keyboard is { } kb) for (int k = 1; k < perPlayer.Length; k++) kb.CopyKeys(perPlayer[k], ref m, true);
        return m;
    }
}
