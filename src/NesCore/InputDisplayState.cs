using NesCore.Systems;

namespace NesCore;

/// <summary>
/// What the input display shows for one frame: the input the console applied (<see cref="Frame"/>, with each port's buttons as the
/// console sees them after turbo), which ports have a controller (bit n = port n) and which of the layout's devices are plugged in
/// (bit n = <see cref="InputLayout.Devices"/>[n]). A value type with equality, so drawings can be cached per state.
/// </summary>
public readonly record struct InputDisplayState(InputFrame Frame, int Ports, int Devices)
{
    /// <summary>The state of <paramref name="core"/> now. <paramref name="applied"/>: the last frame the host applied to a core other
    /// than the NES (the NES keeps its own, <see cref="Nes.LastInput"/>). Reads without the emulation lock; a value may be a
    /// frame apart, which is harmless for a display.</summary>
    public static InputDisplayState Capture(IConsoleCore core, in InputFrame applied)
    {
        ArgumentNullException.ThrowIfNull(core);
        var layout = core.Input;
        var f = core is Nes nes ? nes.LastInput.ToFrame() : applied;
        int ports = 0, devices = 0;
        for (int i = 0; i < layout.Ports.Count && i < 31; i++)
        {
            layout.SetButtons(ref f, i, core.GetPortButtons(i));
            if (layout.PortConnected(core, i)) ports |= 1 << i;
        }
        for (int i = 0; i < layout.Devices.Count && i < 31; i++)
            if (layout.DeviceConnected(core, layout.Devices[i])) devices |= 1 << i;
        return new InputDisplayState(f, ports, devices);
    }
}
