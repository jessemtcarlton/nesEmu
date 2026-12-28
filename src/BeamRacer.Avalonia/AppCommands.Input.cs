using NesCore;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// Input: the NES's devices (ports, expansion port, Four Score), the game database's suggestion, the turbo rate, and the mouse's
// devices that follow them (NesEmu.PointerDevices), as the Windows app's MainForm.cs input menu (shared logic: NesEmu.InputSetup).
sealed partial class AppCommands
{
    /// <summary>Raised when the mouse starts or stops aiming a light gun (the view's cursor follows).</summary>
    public event Action? PointerChanged;

    /// <summary>Plugs in devices; <paramref name="persist"/>: the user's choice (kept), not a game's suggestion.</summary>
    public void SetInputConfig(InputConfig c, bool persist)
    {
        if (persist)
        {
            Session.ManualInput = c;
            Set(s => InputSetup.Store(s, c));
        }
        Host.SetInputConfig(c);
        if (Host.Pointer.Refresh()) PointerChanged?.Invoke();
    }

    /// <summary>After a game opens: the game database's devices for it (Auto-select devices), else the user's; the mouse's devices follow.</summary>
    public void AutoSelectDevices()
    {
        if (Host.Nes.Cart == null) { if (Host.Pointer.Refresh()) PointerChanged?.Invoke(); return; } // another system: its own devices (the Light Phaser)
        var c = InputSetup.ForGame(Host, Session.Settings, out bool suggested);
        SetInputConfig(suggested ? c : Session.ManualInput, false);
        if (suggested) Ui.Status("Input devices: " + c);
        if (suggested && c.Expansion == NesCore.ExpansionDevice.FamilyBasicKeyboard) Ui.Status(KeyboardMenuModel.PluggedText(Session.Map));
    }

    /// <summary>Which devices the mouse drives, after a setting that changes them (the Master System's Light Phaser).</summary>
    public void RefreshPointer() { if (Host.Pointer.Refresh()) PointerChanged?.Invoke(); }

    /// <summary>Input &gt; Port 1 / Port 2: the device in a port (the Four Score comes out).</summary>
    public void SetPortDevice(int port, PortDevice d)
    {
        var c = Host.Nes.InputConfig;
        if (port == 0) c.Port1 = d; else c.Port2 = d;
        c.FourScore = false;
        SetInputConfig(c, true);
    }

    /// <summary>Input &gt; Expansion port (Famicom).</summary>
    public void SetExpansion(ExpansionDevice d)
    {
        var c = Host.Nes.InputConfig;
        c.Expansion = d;
        SetInputConfig(c, true);
    }

    /// <summary>Input &gt; Four Score (four players on the NES).</summary>
    public void ToggleFourScore()
    {
        var c = Host.Nes.InputConfig;
        c.FourScore = !c.FourScore;
        SetInputConfig(c, true);
    }

    /// <summary>The Controllers window's OK: its bindings, devices and auto-select choice take effect and are kept.</summary>
    public void ApplyControllers(InputMap map, InputConfig config, bool autoDevices)
    {
        Session.SetMap(map);
        Session.Settings.AutoDevices = autoDevices;
        if (!config.Equals(Host.Nes.InputConfig)) SetInputConfig(config, true);
        Session.Settings.Save();
        Ui.Status("Controllers: the bindings are saved");
    }

    /// <summary>The Controllers window's Keyboard tab: the running machine's PC keys (defaults are not stored); null = no tab.</summary>
    public void ApplyKeyboard(NesCore.KeyboardBindings? kb)
    {
        if (kb == null) return;
        string id = EmulatorHost.SystemIdOf(Host.RunningSystem);
        if (kb.IsDefault) Session.Settings.KeyboardMaps.Remove(id); else Session.Settings.KeyboardMaps[id] = kb.ToString();
        Host.ReloadKeyboardBindings();
    }

    /// <summary>Input &gt; Turbo rate.</summary>
    public void SetTurbo(int hz)
    {
        InputSetup.SetTurbo(Host, Session.Settings, hz);
        Session.Settings.Save();
        Ui.Status($"Turbo: {hz} presses / second");
    }
}
