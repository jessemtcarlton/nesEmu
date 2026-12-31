namespace NesAndroid;

/// <summary>Settings > Input > Controller ports: what each port of the running game's system holds (pads, mice, light guns,
/// paddles, trackballs, multitaps; NesCore InputPlug), one list per port, saved per system with the desktop's keys ("snes:Port 2").
/// "Choose devices by the game" lets a game's own device win at load. A change applies from the next frame. The touch speed and
/// tilt options for paddles and the arcade 4-way joystick are here too (the shared settings model's Input rows).</summary>
public partial class MainActivity
{
    const string PrefPortPrefix = "port_device:", PrefPaddleTilt = "paddle_tilt", PrefDeviceSpeed = "device_speed", PrefArcade4Way = "arcade_4way";

    /// <summary>The saved port choices into the host (start-up and after a change).</summary>
    void LoadPortPrefs()
    {
        var p = Store;
        var choices = new Dictionary<string, string>();
        foreach (var kv in p.All ?? new Dictionary<string, object?>())
            if (kv.Key.StartsWith(PrefPortPrefix, StringComparison.Ordinal) && kv.Value is string v) choices[kv.Key[PrefPortPrefix.Length..]] = v;
        _host.PortDeviceChoices = choices;
        _host.PaddleTiltSetting = p.GetBoolean(PrefPaddleTilt, false);
        _host.Devices.AxisSpeed = _host.Devices.DialSpeed = p.GetInt(PrefDeviceSpeed, 4);
        _host.Arcade4Way = p.GetBoolean(PrefArcade4Way, false);
    }

    /// <summary>The Famicom expansion port's devices (NesCore ExpansionDevice's order).</summary>
    static readonly string[] ExpansionNames =
        ["None", "Famicom 4-player", "Arkanoid (FC)", "Family BASIC", "Hyper Shot", "Jissen Mahjong", "Family Trainer", "Oeka Kids", "Konami Hyper Shot",
         "Punching bag", "Party Tap", "Pachinko"];

    void BindPortRows()
    {
        Bind("ports", () =>
        {
            var plugs = _host.RunningPlugs;
            if (plugs.Count == 0)
            {
                Caption(() => _host.IsLoaded ? "This system's ports have nothing to choose." : "Open a game to choose what its system's ports hold.");
                return;
            }
            var system = _host.RunningSystem;
            for (int i = 0; i < plugs.Count; i++)
            {
                var plug = plugs[i];
                int index = i;
                string key = PrefPortPrefix + EmulatorHost.PlugKey(system, plug);
                Dropdown(plug.Port, [.. plug.Choices], () => _host.Devices.Plug(index), c =>
                {
                    var e = Store.Edit()!;
                    if (c <= 0) e.Remove(key); else e.PutString(key, plug.Choices[c]);
                    e.Apply();
                    LoadPortPrefs();
                    _host.ReloadDevices();
                    ApplyConsoleControls(); // the touches follow the device (a gun, a mouse, a paddle)
                });
            }
            Caption(() => "A game known to need a device gets it at load while \"Choose devices by the game\" is on.");
        });
        Bind("touch-tilt", () => Toggle(RL, () => _host.PaddleTiltSetting, on =>
        {
            Store.Edit()!.PutBoolean(PrefPaddleTilt, on)!.Apply();
            _host.PaddleTiltSetting = on;
        }, help: RT), [PrefPaddleTilt]);
        Bind("device-speed", () => Slider(RL, () => _host.Devices.AxisSpeed, v =>
        {
            Store.Edit()!.PutInt(PrefDeviceSpeed, v)!.Apply();
            _host.Devices.AxisSpeed = _host.Devices.DialSpeed = v;
        }, 1, 32, "", RT), [PrefDeviceSpeed]);
        Bind("arcade-4way", () => Toggle(RL, () => _host.Arcade4Way, on =>
        {
            Store.Edit()!.PutBoolean(PrefArcade4Way, on)!.Apply();
            _host.Arcade4Way = on;
        }, help: RT), [PrefArcade4Way]);
    }
}
