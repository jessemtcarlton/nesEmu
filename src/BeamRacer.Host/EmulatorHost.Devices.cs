using NesCore;
using NesCore.Arcade;
using NesCore.Systems;

namespace NesEmu;

// The shared devices of the consoles other than the NES (light guns, mice, paddles, dials, trackballs, multitaps; NesCore
// DeviceSampler, InputDeviceSlot, InputPlug): what is plugged into each port comes from Settings (Emulation > the system >
// Controller ports, Settings > Input) or from the game, and travels in every frame with the devices' aim and movement, filled
// after the pads and the keyboard so movies, netplay, rewind and scripts see them.
public sealed partial class EmulatorHost
{
    /// <summary>The pointer and the pads' share of the devices (the window and the input thread fill it).</summary>
    public readonly DeviceSampler Devices = new();

    /// <summary>The user's port choices ("snes:Port 2" = "Super Scope"; <see cref="PlugKey"/>), set by the window from the settings.</summary>
    public volatile IReadOnlyDictionary<string, string>? PortDeviceChoices;

    /// <summary>Choose devices by the game (Settings &gt; Input): a game that a public list or its header ties to a device gets it.</summary>
    public volatile bool AutoDevicesSetting = true;

    /// <summary>Arcade games' joystick takes 4 ways (Settings &gt; Input).</summary>
    public volatile bool Arcade4Way;
    readonly int[] _arcadeSticks = new int[4];

    /// <summary>The settings key of a plug of a system ("snes:Port 2").</summary>
    public static string PlugKey(ConsoleSystem system, InputPlug plug)
    {
        ArgumentNullException.ThrowIfNull(plug);
        return PortFamily(system) + ":" + plug.Port;
    }

    /// <summary>The settings name of a system's ports: one for a family that shares them (the Mega Drive with the Sega CD and the
    /// 32X, the PC Engine with its CD and the SuperGrafx).</summary>
    public static string PortFamily(ConsoleSystem system) => system switch
    {
        ConsoleSystem.Sega32X or ConsoleSystem.SegaCd => SystemIdOf(ConsoleSystem.MegaDrive),
        ConsoleSystem.Sg1000 => SystemIdOf(ConsoleSystem.MasterSystem),
        ConsoleSystem.SuperGrafx or ConsoleSystem.PcEngineCd => SystemIdOf(ConsoleSystem.PcEngine),
        _ => SystemIdOf(system),
    };

    /// <summary>What a plug of the running core holds now (the setting, or the game's own device), as an index of its choices.</summary>
    public int PlugChoice(int plug) => Devices.Plug(plug);

    /// <summary>A core came in (EmuLock): its devices start released, its plugs from the settings and, with
    /// <see cref="AutoDevicesSetting"/>, from the game.</summary>
    void AttachDevices()
    {
        Devices.Clear();
        Devices.PortBits = _core is Ps1Core.Playstation ? Ps1PadBits : null; // the PlayStation's pads come as Super NES pads
        ApplyPlugs(true);
    }

    /// <summary>The running core's plugs from the user's choices; <paramref name="byGame"/>: the game's own devices win (at load;
    /// a choice made afterwards in the menu is the user's).</summary>
    void ApplyPlugs(bool byGame)
    {
        var layout = _core.Input;
        if (layout.Plugs.Count == 0) return;
        var suggested = byGame && AutoDevicesSetting && _core is IDevicePlugCore d ? d.SuggestedPlugs() : null;
        var choices = PortDeviceChoices;
        for (int i = 0; i < layout.Plugs.Count; i++)
        {
            var plug = layout.Plugs[i];
            int c = choices != null && choices.TryGetValue(PlugKey(_core.System, plug), out var name) ? Math.Max(0, plug.IndexOf(name)) : 0;
            if (suggested != null && i < suggested.Count && suggested[i] >= 0) c = suggested[i];
            Devices.SetPlug(i, c);
        }
    }

    static readonly Func<uint, uint> Ps1PadBits = b => (uint)Ps1Core.Ps1SnesPad.FromSnes((int)b);

    /// <summary>The settings changed the port choices: the running core's plugs follow (from the next frame).</summary>
    public void ReloadDevices() { lock (EmuLock) ApplyPlugs(false); }

    /// <summary>The frame with the devices of the running core filled in (made after the pads, the keys and the media command).</summary>
    PortInput WithDevices(in PortInput q)
    {
        var layout = _core.Input;
        bool restrict = Arcade4Way && layout is JammaInputLayout;
        if (layout.Plugs.Count == 0 && layout.Slots.Count == 0 && !restrict) return q;
        var f = q.ToFrame();
        Devices.Fill(ref f, layout);
        if (restrict) ((JammaInputLayout)layout).RestrictSticks(ref f, _arcadeSticks);
        return PortInput.FromFrame(f);
    }

    /// <summary>The running core has a live device of <paramref name="kind"/> (the pointer drives player 1's, or the first one
    /// when player 1 has none: DeviceSampler.Fill).</summary>
    public bool PointerDrives(InputDeviceKind kind)
    {
        var layout = _core.Input;
        if (layout.Slots.Count == 0) return false;
        var f = new InputFrame();
        for (int i = 0; i < layout.Plugs.Count; i++) layout.Plugs[i].Write(ref f, Devices.Plug(i));
        foreach (var s in layout.Slots)
            if (s.Kind == kind && s.Live(layout, f)) return true;
        return false;
    }

    /// <summary>The picture size the light gun's aim is a fraction of (the running core's picture).</summary>
    public (int W, int H) PictureSize => (Math.Max(1, _core.FrameWidth), Math.Max(1, _core.FrameHeight));
}
