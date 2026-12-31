using NesCore;
using NesCore.Systems;

namespace NesAndroid;

// The shared devices of the consoles other than the NES (light guns, mice, multitaps; NesCore DeviceSampler, InputDeviceSlot,
// InputPlug), as the desktop's EmulatorHost.Devices.cs: what the ports hold comes from the game (the "Choose devices by the game"
// switch), and the devices' aim and movement go into every frame after the pads and the keyboard, so movies, netplay, rewind and
// scripts see them. A tap on the picture aims and fires a gun; a drag moves a mouse (TouchControlsView).
public sealed partial class EmulatorHost
{
    /// <summary>The touches' and the pads' share of the devices.</summary>
    public readonly DeviceSampler Devices = new();

    /// <summary>Choose devices by the game (Settings &gt; Input).</summary>
    public volatile bool AutoDevicesSetting = true;

    /// <summary>A core came in (EmuLock): its devices start released, its plugs from the game.</summary>
    void AttachDevices()
    {
        Devices.Clear();
        Devices.PortBits = _core is Ps1Core.Playstation ? Ps1PadBits : null; // the PlayStation's pads come as Super NES pads
        var layout = _core.Input;
        if (layout.Plugs.Count == 0) return;
        var suggested = AutoDevicesSetting && _core is IDevicePlugCore d ? d.SuggestedPlugs() : null;
        for (int i = 0; i < layout.Plugs.Count; i++) Devices.SetPlug(i, suggested != null && i < suggested.Count && suggested[i] >= 0 ? suggested[i] : 0);
    }

    static readonly Func<uint, uint> Ps1PadBits = b => (uint)Ps1Core.Ps1SnesPad.FromSnes((int)b);

    /// <summary>The frame with the devices of the running core filled in.</summary>
    PortInput WithDevices(in PortInput q)
    {
        var layout = _core.Input;
        if (layout.Plugs.Count == 0 && layout.Slots.Count == 0) return q;
        var f = q.ToFrame();
        Devices.Fill(ref f, layout);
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
