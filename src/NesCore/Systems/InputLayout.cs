namespace NesCore.Systems;

/// <summary>
/// What the bytes of a system's <see cref="InputFrame"/> mean: the controller ports with their buttons, and the byte and bits
/// that ask for a soft reset or power cycle before the frame (only movies set those, so a reset replays on the same frame).
/// Netplay asks the layout how players' frames combine (<see cref="ForPlayer"/>, <see cref="Merge"/>): by default the host
/// (player 1) contributes its whole frame, and player k+1 the first port of its own frame, which becomes port k.
/// A system with special rules (the NES's turbo bits) derives from this class. Devices that are not a port's buttons (the
/// NES light gun, paddle and mat) are <see cref="Controls"/>; the input display and scripts find them there. A computer's
/// keyboard is <see cref="Keyboard"/> (a bit per key; every player's keys are combined in netplay). Light guns, mice, axes,
/// dials and trackballs are <see cref="Slots"/> (one encoding per kind, filled by the apps' shared device sampler), and what is
/// plugged into each port is a <see cref="InputPlug"/> in the frame.
/// </summary>
public class InputLayout
{
    public InputLayout(IReadOnlyList<InputPort> ports, int flagsOffset, byte resetFlag, byte powerFlag, IReadOnlyList<InputControl>? controls = null,
        InputKeyboard? keyboard = null, IReadOnlyList<InputDeviceSlot>? slots = null, IReadOnlyList<InputPlug>? plugs = null)
    {
        ArgumentNullException.ThrowIfNull(ports);
        // pads, devices and plugs may sit anywhere before the media command (a multitap's pads and the guns in the tail)
        const int End = InputFrame.MediaOffset;
        foreach (var p in ports)
            if (p.Width is < 1 or > 4 || p.Offset < 0 || p.Offset + p.Width > End || p.Buttons.Count > 8 * p.Width)
                throw new ArgumentException($"Input port {p.Name} does not fit an input frame", nameof(ports));
        if ((uint)flagsOffset >= InputFrame.PadBytes) throw new ArgumentOutOfRangeException(nameof(flagsOffset));
        plugs ??= [];
        foreach (var g in plugs)
            if (g.Offset is < 0 or >= End || g.Shift is not (0 or 4) || g.Choices.Count is < 1 or > 16)
                throw new ArgumentException($"Input plug {g.Port} does not fit an input frame", nameof(plugs));
        slots ??= [];
        var all = new List<InputControl>(controls ?? []);
        foreach (var d in slots)
        {
            if (d.Offset < 0 || d.Offset + d.Bytes > End || d.Player is < 0 or > 7 || d.Plug >= plugs.Count || (d.Plug >= 0 && d.Choices == 0))
                throw new ArgumentException($"Input device {d.Device} does not fit an input frame", nameof(slots));
            all.AddRange(d.Controls());
        }
        var devices = new List<string>();
        foreach (var c in all)
        {
            if (c.Width is < 1 or > 2 || c.Offset < 0 || c.Offset + (c.Kind == InputControlKind.Axis ? c.Width : 1) > End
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
            foreach (var d in slots)
                if (d.Offset < keyboard.Offset + keyboard.Bytes && keyboard.Offset < d.Offset + d.Bytes)
                    throw new ArgumentException($"The keyboard overlaps input device {d.Device}", nameof(keyboard));
        }
        Ports = ports; FlagsOffset = flagsOffset; ResetFlag = resetFlag; PowerFlag = powerFlag; Controls = all; Devices = devices;
        Keyboard = keyboard; Slots = slots; Plugs = plugs;
    }

    /// <summary>The devices besides the pads that the apps fill (light guns, mice, axes, dials, trackballs); empty for most systems.</summary>
    public IReadOnlyList<InputDeviceSlot> Slots { get; }

    /// <summary>What can be plugged into the ports (the pad, a light gun, a mouse, a multitap); empty for most systems.</summary>
    public IReadOnlyList<InputPlug> Plugs { get; }

    /// <summary>The live slot of a kind that player <paramref name="player"/> drives in a frame, or null.</summary>
    public InputDeviceSlot? LiveSlot(in InputFrame frame, int player, InputDeviceKind kind)
    {
        foreach (var d in Slots) if (d.Player == player && d.Kind == kind && d.Live(this, frame)) return d;
        return null;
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

    /// <summary>A pad answers as port <paramref name="port"/> (a player) with the plugs of <paramref name="plugs"/> (only its
    /// <see cref="Plugs"/> are read): a multitap's sockets only with the multitap plugged in. Every port by default.</summary>
    public virtual bool PortPlugged(in InputFrame plugs, int port) => true;

    /// <summary>The players the plugs of <paramref name="plugs"/> give pads to: one past the last port with a pad (0 when none
    /// has). The apps size their player list by it, so a console without a multitap has two players.</summary>
    public int PlayersPlugged(in InputFrame plugs)
    {
        for (int p = Ports.Count - 1; p >= 0; p--) if (PortPlugged(plugs, p)) return p + 1;
        return 0;
    }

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
        CopyOwnDevices(live, ref f);
        return f;
    }

    /// <summary>Netplay: a joiner's own devices are the slots of player 1 in its frame (its mouse, its aim).</summary>
    protected void CopyOwnDevices(in InputFrame live, ref InputFrame contribution)
    {
        foreach (var d in Slots)
            if (d.Player == 0)
                for (int i = 0; i < d.Bytes; i++) contribution[d.Offset + i] = live[d.Offset + i];
    }

    /// <summary>Netplay: player <paramref name="player"/>'s slots in the merged frame get the devices of player 1's slots of the same
    /// kind in that player's contribution.</summary>
    protected void MergeDevices(ref InputFrame merged, int player, in InputFrame contribution)
    {
        foreach (var d in Slots)
        {
            if (d.Player != player) continue;
            foreach (var own in Slots)
            {
                if (own.Player != 0 || own.Kind != d.Kind) continue;
                for (int i = 0; i < d.Bytes; i++) merged[d.Offset + i] = contribution[own.Offset + i];
                break;
            }
        }
    }

    /// <summary>Netplay: the frame every peer applies, from each player's contribution (index = player).</summary>
    public virtual InputFrame Merge(ReadOnlySpan<InputFrame> perPlayer)
    {
        var m = perPlayer[0];
        for (int k = 1; k < perPlayer.Length && k < Ports.Count; k++) SetButtons(ref m, k, GetButtons(perPlayer[k], 0));
        if (Keyboard is { } kb) for (int k = 1; k < perPlayer.Length; k++) kb.CopyKeys(perPlayer[k], ref m, true);
        for (int k = 1; k < perPlayer.Length; k++) MergeDevices(ref m, k, perPlayer[k]);
        return m;
    }
}
