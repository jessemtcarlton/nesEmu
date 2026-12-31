using NesCore.Systems;

namespace NesCore;

/// <summary>
/// The NES's <see cref="InputFrame"/>: the bytes of <see cref="PortInput"/> (pads 1-4 one byte each at offsets 0-3, turbo,
/// light gun, paddle, Power Pad, flags at offset 11 with <see cref="PortInput.FlagReset"/> / <see cref="PortInput.FlagPower"/>).
/// Netplay: the host contributes every device and setting of its frame, a client only its pad 1 and that pad's turbo bits.
/// The light gun, Arkanoid paddle, Power Pad, Famicom microphone and Jissen Mahjong controller are <see cref="InputLayout.Controls"/>,
/// shown while plugged in.
/// </summary>
public sealed class NesInputLayout : InputLayout
{
    static readonly string[] PadButtons = { "A", "B", "Select", "Start", "Up", "Down", "Left", "Right" };

    /// <summary>The one instance (the layout has no per-console settings).</summary>
    public static readonly NesInputLayout Instance = new();

    NesInputLayout() : base(new[]
    {
        new InputPort("Player 1", PadButtons, 0, 1), new InputPort("Player 2", PadButtons, 1, 1),
        new InputPort("Player 3", PadButtons, 2, 1), new InputPort("Player 4", PadButtons, 3, 1),
    }, 11, PortInput.FlagReset, PortInput.FlagPower, DeviceControls()) { }

    /// <summary>The frame byte of the Vs. System's coin door (<see cref="Arcade.ArcadePanel"/>: coins 1 and 2, Service).</summary>
    public const int PanelByte = 12;

    public const string Zapper = "Zapper", Paddle = "Paddle", PowerPad = "Power Pad", Microphone = "Microphone", Mahjong = "Jissen Mahjong",
        FamilyTrainer = "Family Trainer", OekaKids = "Oeka Kids", PunchingBag = "Punching bag", PartyTap = "Party Tap", Pachinko = "Pachinko";

    static InputControl[] DeviceControls()
    {
        var c = new List<InputControl>
        {
            new(Zapper, "X", InputControlKind.Axis, 6, Max: 255), new(Zapper, "Y", InputControlKind.Axis, 7, Max: 239),
            new(Zapper, "Aim", InputControlKind.Valid, 11, PortInput.FlagZapperAim), new(Zapper, "Trigger", InputControlKind.Button, 11, PortInput.FlagTrigger),
            new(Paddle, "Position", InputControlKind.Axis, 8, Max: 255), new(Paddle, "Button", InputControlKind.Button, 11, PortInput.FlagPaddleButton),
        };
        for (int i = 0; i < 12; i++) c.Add(new(PowerPad, (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), InputControlKind.Button, i < 8 ? 9 : 10, (byte)(1 << (i & 7))));
        c.Add(new(Microphone, "Mic", InputControlKind.Button, 11, PortInput.FlagMic));
        // the Jissen Mahjong controller's buttons ride in pads 3 / 4 and the paddle byte (JissenMahjong.FromInput)
        for (int i = 0; i < JissenMahjong.Count; i++) c.Add(new(Mahjong, JissenMahjong.Names[i], InputControlKind.Button, i < 8 ? 2 : i < 16 ? 3 : 8, (byte)(1 << (i & 7))));
        // the Famicom expansion devices ride in the mat, light gun and paddle bytes (Nes.UpdateFamicomDevices)
        for (int i = 0; i < 12; i++) c.Add(new(FamilyTrainer, (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), InputControlKind.Button, i < 8 ? 9 : 10, (byte)(1 << (i & 7))));
        c.Add(new(OekaKids, "X", InputControlKind.Axis, 6, Max: 255)); c.Add(new(OekaKids, "Y", InputControlKind.Axis, 7, Max: 239));
        c.Add(new(OekaKids, "Aim", InputControlKind.Valid, 11, PortInput.FlagZapperAim));
        c.Add(new(OekaKids, "Touch", InputControlKind.Button, 11, PortInput.FlagPaddleButton)); c.Add(new(OekaKids, "Click", InputControlKind.Button, 11, PortInput.FlagTrigger));
        for (int i = 0; i < 8; i++) c.Add(new(PunchingBag, ExcitingBoxing.Names[i], InputControlKind.Button, 9, (byte)(1 << i)));
        for (int i = 0; i < 6; i++) c.Add(new(PartyTap, (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), InputControlKind.Button, 9, (byte)(1 << i)));
        c.Add(new(Pachinko, "Lever", InputControlKind.Axis, 8, Max: 255));
        c.AddRange(Arcade.ArcadePanel.Controls(PanelByte, 2, false, false)); // the Vs. System's coin door
        return [.. c];
    }

    /// <summary>Pads 1 and 2 unless a light gun, paddle or mat takes their port; pads 3 and 4 on a Four Score or Famicom adapter.</summary>
    public override bool PortConnected(IConsoleCore core, int port)
    {
        if (core is not Nes nes) return true;
        var cfg = nes.InputConfig;
        if ((uint)port >= (uint)cfg.PlayerCount) return false;
        if (cfg.FourScore || port >= 2) return true;
        return (port == 0 ? cfg.Port1 : cfg.Port2) == PortDevice.Controller;
    }

    /// <summary>The devices of the input setup; the microphone (on every Famicom's second pad) only while it is blown into.</summary>
    public override bool DeviceConnected(IConsoleCore core, string device)
    {
        if (core is not Nes nes) return false;
        var cfg = nes.InputConfig;
        bool On(PortDevice d) => !cfg.FourScore && (cfg.Port1 == d || cfg.Port2 == d);
        return device switch
        {
            Zapper => On(PortDevice.Zapper),
            Paddle => On(PortDevice.Arkanoid) || cfg.Expansion == ExpansionDevice.ArkanoidFamicom,
            PowerPad => On(PortDevice.PowerPadA) || On(PortDevice.PowerPadB),
            Microphone => nes.LastInput.Has(PortInput.FlagMic),
            Mahjong => cfg.Expansion == ExpansionDevice.JissenMahjong,
            FamilyTrainer => cfg.Expansion == ExpansionDevice.FamilyTrainer,
            OekaKids => cfg.Expansion == ExpansionDevice.OekaKids,
            PunchingBag => cfg.Expansion == ExpansionDevice.ExcitingBoxing,
            PartyTap => cfg.Expansion == ExpansionDevice.PartyTap,
            Pachinko => cfg.Expansion == ExpansionDevice.Pachinko,
            Arcade.ArcadePanel.Device => nes.Vs != null,
            _ => false,
        };
    }

    /// <summary>What a player contributes: the host everything its sampler produced; a client only its Pad1 and its turbo bits.</summary>
    public static PortInput ForPlayer(int player, in PortInput live) =>
        player == 0 ? live : new PortInput { Pad1 = live.Pad1, Turbo = (byte)(live.Turbo & 3) };

    /// <summary>All sides compute this from identical inputs: player 1 = the host's input (every device), player k+1 = client k's
    /// Pad1 and turbo.</summary>
    public static PortInput Merge(ReadOnlySpan<PortInput> perPlayer)
    {
        var m = perPlayer[0];
        for (int k = 1; k < perPlayer.Length && k < 4; k++)
        {
            m[k] = perPlayer[k].Pad1;
            m.Turbo = (byte)((m.Turbo & ~(3 << (2 * k))) | ((perPlayer[k].Turbo & 3) << (2 * k)));
        }
        return m;
    }

    public override InputFrame ForPlayer(int player, in InputFrame live) => ForPlayer(player, PortInput.FromFrame(live)).ToFrame();

    public override InputFrame Merge(ReadOnlySpan<InputFrame> perPlayer)
    {
        Span<PortInput> pp = stackalloc PortInput[Math.Min(perPlayer.Length, 4)];
        for (int i = 0; i < pp.Length; i++) pp[i] = PortInput.FromFrame(perPlayer[i]);
        return Merge(pp).ToFrame();
    }
}
