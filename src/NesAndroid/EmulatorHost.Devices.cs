using NesCore;
using NesCore.Arcade;
using NesCore.Systems;

namespace NesAndroid;

// The shared devices of the consoles other than the NES (light guns, mice, multitaps; NesCore DeviceSampler, InputDeviceSlot,
// InputPlug), as the desktop's EmulatorHost.Devices.cs: what the ports hold comes from the game (the "Choose devices by the game"
// switch) or from the user's choice (☰ > Settings > Input > Controller ports, saved per system as the desktop's "snes:Port 2"),
// and the devices' aim and movement go into every frame after the pads and the keyboard, so movies, netplay, rewind and scripts
// see them. A tap on the picture aims and fires a gun; a drag moves a mouse, a trackball or a dial, or sets a paddle; tilting the
// phone turns a paddle when "Tilt turns paddles" is on (TouchControlsView).
public sealed partial class EmulatorHost
{
    /// <summary>The touches' and the pads' share of the devices.</summary>
    public readonly DeviceSampler Devices = new();

    /// <summary>Choose devices by the game (Settings &gt; Input).</summary>
    public volatile bool AutoDevicesSetting = true;

    /// <summary>The user's port choices by <see cref="PlugKey"/> (the activity loads them from the preferences).</summary>
    public volatile IReadOnlyDictionary<string, string>? PortDeviceChoices;

    /// <summary>Tilting the phone turns player 1's paddle (Settings &gt; Input).</summary>
    public volatile bool PaddleTiltSetting;

    /// <summary>Arcade games' joystick takes 4 ways (Settings &gt; Input).</summary>
    public volatile bool Arcade4Way;
    readonly int[] _arcadeSticks = new int[4];

    /// <summary>The preferences key of a plug of a system ("snes:Port 2", as the desktop's settings).</summary>
    public static string PlugKey(ConsoleSystem system, InputPlug plug) => NesCore.Scripting.LuaHost.SystemId(system switch
    {
        ConsoleSystem.Sega32X or ConsoleSystem.SegaCd => ConsoleSystem.MegaDrive,
        ConsoleSystem.Sg1000 => ConsoleSystem.MasterSystem,
        ConsoleSystem.SuperGrafx or ConsoleSystem.PcEngineCd => ConsoleSystem.PcEngine,
        _ => system,
    }) + ":" + plug.Port;

    /// <summary>The running core's pad ports (players), with a multitap's.</summary>
    public int CorePorts => NesActive ? Nes.InputConfig.PlayerCount : _core.Input.Ports.Count;

    /// <summary>The running core's plugs (empty for the NES and systems with nothing to choose).</summary>
    public IReadOnlyList<InputPlug> RunningPlugs => NesActive ? [] : _core.Input.Plugs;

    /// <summary>A core came in (EmuLock): its devices start released, its plugs from the user's choices and the game.</summary>
    void AttachDevices()
    {
        Devices.Clear();
        Devices.PortBits = _core is Ps1Core.Playstation ? Ps1PadBits : null; // the PlayStation's pads come as Super NES pads
        ApplyPlugs(true);
    }

    /// <summary>The running core's pad ports (players), with a multitap's.</summary>
    public int CorePorts => NesActive ? Nes.InputConfig.PlayerCount : _core.Input.Ports.Count;

    /// <summary>The running core's plugs from the user's choices; <paramref name="byGame"/>: the game's own devices win.</summary>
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

    /// <summary>The port choices changed (the Controller ports screen): the running core's plugs follow from the next frame.</summary>
    public void ReloadDevices() { lock (EmuLock) if (!NesActive) ApplyPlugs(false); }

    static readonly Func<uint, uint> Ps1PadBits = b => (uint)Ps1Core.Ps1SnesPad.FromSnes((int)b);

    /// <summary>The frame with the devices of the running core filled in.</summary>
    PortInput WithDevices(in PortInput q)
    {
        var layout = _core.Input;
        bool restrict = Arcade4Way && layout is JammaInputLayout;
        if (layout.Plugs.Count == 0 && layout.Slots.Count == 0 && !restrict) return q;
        if (PaddleTiltSetting && TiltSensor is { } t && layout.Slots.Count > 0)
            Devices.SetAxis(0, 0, Math.Clamp(128 + (int)(t.Read().X * 160), 0, 255)); // about 50 degrees from level turns it all the way
        var f = q.ToFrame();
        Devices.Fill(ref f, layout);
        if (restrict) ((JammaInputLayout)layout).RestrictSticks(ref f, _arcadeSticks);
        return PortInput.FromFrame(f);
    }

    /// <summary>The running core has a live device of <paramref name="kind"/> (touches drive it).</summary>
    public bool TouchDrives(InputDeviceKind kind)
    {
        if (NesActive) return false;
        var layout = _core.Input;
        if (layout.Slots.Count == 0) return false;
        var f = new InputFrame();
        for (int i = 0; i < layout.Plugs.Count; i++) layout.Plugs[i].Write(ref f, Devices.Plug(i));
        foreach (var s in layout.Slots)
            if (s.Kind == kind && s.Live(layout, f)) return true;
        return false;
    }
}
