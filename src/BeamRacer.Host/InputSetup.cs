using NesCore;

namespace NesEmu;

/// <summary>
/// The NES's input setup (the devices in the ports and the expansion port, the Four Score) as both desktop apps keep it: the
/// manual choice in the settings, the per-game suggestion of the game database (Input &gt; Auto-select devices), and the turbo rate.
/// </summary>
public static class InputSetup
{
    /// <summary>Port 1 / Port 2 device names, in <see cref="PortDevice"/> order.</summary>
    public static readonly string[] DeviceNames = ["Controller", "Zapper (mouse: left = shoot, right = shoot off-screen)", "Arkanoid paddle (mouse X, left click = button)",
        "Power Pad side A (keys 1-4 / Q-R / A-F)", "Power Pad side B (keys 1-4 / Q-R / A-F)"];

    /// <summary>The Famicom expansion port's devices, in <see cref="ExpansionDevice"/> order.</summary>
    public static readonly (ExpansionDevice Device, string Name)[] ExpansionNames =
        [(ExpansionDevice.None, "None"), (ExpansionDevice.Famicom4Player, "Famicom 4-player adapter (players 3/4)"), (ExpansionDevice.ArkanoidFamicom, "Arkanoid paddle (Famicom)"),
         (ExpansionDevice.FamilyBasicKeyboard, "Family BASIC keyboard and Data Recorder"), (ExpansionDevice.HyperShot, "Bandai Hyper Shot (with the Zapper in port 2)"),
         (ExpansionDevice.JissenMahjong, "Jissen Mahjong controller"), (ExpansionDevice.FamilyTrainer, "Family Trainer mat (keys 1-4 / Q-R / A-F)"),
         (ExpansionDevice.OekaKids, "Oeka Kids tablet (mouse: left = pen down, right = click)"), (ExpansionDevice.KonamiHyperShot, "Konami Hyper Shot (B = run, A = jump)"),
         (ExpansionDevice.ExcitingBoxing, "Exciting Boxing punching bag (keys 1-4 / Q-R)"), (ExpansionDevice.PartyTap, "Party Tap (keys 1-4 / Q-W)"),
         (ExpansionDevice.Pachinko, "Pachinko controller (mouse X = lever)")];

    /// <summary>The turbo rates offered (presses per second).</summary>
    public static readonly int[] TurboRates = [30, 20, 15, 10];

    /// <summary>The setup the user chose (the settings), with the old single Zapper setting moved into its port.</summary>
    public static InputConfig Manual(Settings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.ZapperPort != 0 && s.Port1 == 0 && s.Port2 == 0)
        {
            if (s.ZapperPort == 1) s.Port1 = (int)PortDevice.Zapper; else s.Port2 = (int)PortDevice.Zapper;
            s.ZapperPort = 0;
        }
        return new InputConfig { Port1 = (PortDevice)s.Port1, Port2 = (PortDevice)s.Port2, Expansion = (ExpansionDevice)s.Expansion, FourScore = s.FourScore };
    }

    /// <summary>Keeps a setup the user chose in a menu or the Controllers dialog.</summary>
    public static void Store(Settings s, InputConfig c)
    {
        ArgumentNullException.ThrowIfNull(s);
        s.Port1 = (int)c.Port1; s.Port2 = (int)c.Port2; s.Expansion = (int)c.Expansion; s.FourScore = c.FourScore;
    }

    /// <summary>The setup for the NES game just opened: the game database's suggestion when Auto-select devices is on (the
    /// Zapper for a light-gun game, the Family BASIC keyboard...), else the manual one; <paramref name="suggested"/> says which.</summary>
    public static InputConfig ForGame(EmulatorHost host, Settings s, out bool suggested)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(s);
        var c = host.Nes.Cart is { } cart && s.AutoDevices ? InputDb.Suggest(cart) : null;
        suggested = c != null;
        return c ?? Manual(s);
    }

    /// <summary>Sets the turbo rate (presses per second) on the host and in the settings.</summary>
    public static void SetTurbo(EmulatorHost host, Settings s, int hz)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(s);
        s.TurboRate = hz;
        host.Sampler.TurboPeriod = Math.Max(2, 60 / Math.Max(1, hz));
    }
}
