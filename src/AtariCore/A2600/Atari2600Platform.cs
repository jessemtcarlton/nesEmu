using BeamRacer.Sdk;

namespace AtariCore;

/// <summary>The Atari 2600 as a BeamRacer platform: files, picture, controllers, switches, settings and the drawing of its
/// joystick.</summary>
public sealed class Atari2600Platform : IPlatform
{
    public const string Id = "atari.2600";
    public const string KeyRegion = "region", KeyLeft = "left", KeyRight = "right", KeyLeftDifficulty = "leftdiff",
        KeyRightDifficulty = "rightdiff", KeyColour = "colour", KeyScheme = "scheme", KeyVolume = "volume";

    static readonly ButtonSpec[] PadButtons =
    [
        new("Up", StandardButton.Up), new("Down", StandardButton.Down), new("Left", StandardButton.Left), new("Right", StandardButton.Right),
        new("Fire", StandardButton.A), new("Trigger", StandardButton.B), new("Select", StandardButton.Select), new("Reset", StandardButton.Start),
    ];

    static readonly string[] KeypadKeys = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "*", "0", "#"];

    /// <summary>The ports' choices: Automatic (the Controllers settings, else the game), then the controllers (Atari2600's order).</summary>
    public static readonly string[] PortChoices =
        ["Automatic", "Joystick", "Paddles", "Driving controller", "Keypad", "Booster grip", "Trak-Ball (joystick mode)", "Trak-Ball"];

    /// <summary>The input frame (see <see cref="Atari2600"/>'s input notes).</summary>
    public static readonly InputLayoutSpec Layout = new(
    [
        new PortSpec("Left controller", 0, 1, PadButtons),
        new PortSpec("Right controller", 1, 1, PadButtons),
    ])
    {
        Controls = MakeControls(),
        Bytes = Atari2600.FrameBytes,
        Plugs = [new PlugSpec("Left port", PortChoices, Atari2600.PlugByte, 0), new PlugSpec("Right port", PortChoices, Atari2600.PlugByte, 4)],
        Devices = MakeDevices(),
    };

    static DeviceSpec[] MakeDevices()
    {
        int paddles = 1 << Atari2600.PlugOf(Controller2600.Paddles), driving = 1 << Atari2600.PlugOf(Controller2600.Driving);
        int balls = 1 << Atari2600.PlugOf(Controller2600.Trackball) | 1 << Atari2600.PlugOf(Controller2600.TrackballJoystick);
        var list = new List<DeviceSpec>();
        for (int i = 0; i < 4; i++) list.Add(new DeviceSpec($"Paddle {i + 1} (knob)", DeviceKind.Axis, i, Atari2600.PaddleSlotBytes + i * 2, i / 2, paddles));
        for (int s = 0; s < 2; s++)
        {
            string side = s == 0 ? "left" : "right";
            list.Add(new DeviceSpec($"Driving controller ({side})", DeviceKind.Dial, s, Atari2600.DrivingSlotBytes + s * 2, s, driving));
            list.Add(new DeviceSpec($"Trak-Ball ({side})", DeviceKind.Trackball, s, Atari2600.TrackballSlotBytes + s * 3, s, balls));
        }
        return [.. list];
    }

    static ControlSpec[] MakeControls()
    {
        var list = new List<ControlSpec>();
        for (int i = 0; i < 4; i++)
        {
            list.Add(new ControlSpec($"Paddle {i + 1}", "Position", ControlKind.Axis, Atari2600.PaddleBytes + i));
            list.Add(new ControlSpec($"Paddle {i + 1}", "Given", ControlKind.Valid, Atari2600.ExtraByte, (byte)(1 << i)));
        }
        for (int k = 0; k < 12; k++)
        {
            list.Add(new ControlSpec("Left keypad", KeypadKeys[k], ControlKind.Button, Atari2600.KeypadLeftByte + k / 8, (byte)(1 << (k % 8))));
            list.Add(new ControlSpec("Right keypad", KeypadKeys[k], ControlKind.Button, Atari2600.KeypadRightByte + k / 8, (byte)(1 << (k % 8))));
        }
        list.Add(new ControlSpec("Left booster grip", "Booster", ControlKind.Button, Atari2600.ExtraByte, 0x10));
        list.Add(new ControlSpec("Right booster grip", "Booster", ControlKind.Button, Atari2600.ExtraByte, 0x20));
        return [.. list];
    }

    public PlatformInfo Info { get; } = new()
    {
        Id = Id,
        Name = "Atari 2600",
        ShortName = "2600",
        Manufacturer = "Atari",
        SortName = "Atari 1 2600",
        Extensions = [".a26"],
        LibraryFolders = ["Atari - 2600", "Atari - 2600 (Digital)"],
        ProbeBytes = 16,
        MaxRomBytes = 512 * 1024,
        NominalFrameRate = 3579545.0 / 228 / 262,
        Display = new DisplayInfo { Pixels = PixelShape.Television, Frame = FrameFamily.Television, CrtFilters = true },
        Input = Layout,
        Achievements = new AchievementsInfo(25),
        Icon = AtariIcons.Console2600(),
        Touch = new TouchLayoutHint { Style = TouchStyle.TwoButtons, Shoulders = false },
    };

    /// <summary>A .a26 file of a plausible size; a .bin is the 2600's only when it sits in a 2600 folder (the library's folder
    /// names), since nothing in a 2600 image says what it is.</summary>
    public ProbeResult Probe(ReadOnlySpan<byte> head, string fileName, long fileSize) =>
        fileName.EndsWith(".a26", StringComparison.OrdinalIgnoreCase) && (fileSize < 0 || Detect2600.PlausibleSize(fileSize)) ? ProbeResult.ByName : ProbeResult.No;

    public IPlatformCore CreateCore() => new Atari2600();

    static readonly SettingChoice[] ControllerChoices =
    [
        new("auto", "Automatic (from the game)"), new("joystick", "Joystick"), new("paddles", "Paddles"), new("driving", "Driving controller"),
        new("keypad", "Keypad"), new("booster", "Booster grip"), new("trakball-joystick", "Trak-Ball (joystick mode)"), new("trakball", "Trak-Ball (trackball mode)"),
    ];

    public SettingsSchema Settings { get; } = new(
    [
        SettingDef.Choice(KeyRegion, "Video standard", "auto", new SettingChoice("auto", "Automatic (from the file name)"),
            new SettingChoice("ntsc", "NTSC"), new SettingChoice("pal", "PAL"), new SettingChoice("secam", "SECAM")) with
        {
            Group = "Console", PerGame = true, Help = "The colours and the speed of the console. PAL and SECAM games run at 50 frames a second.",
        },
        SettingDef.Choice(KeyLeft, "Left controller", "auto", ControllerChoices) with { Group = "Controllers", PerGame = true },
        SettingDef.Choice(KeyRight, "Right controller", "auto", ControllerChoices) with { Group = "Controllers", PerGame = true },
        SettingDef.Choice(KeyLeftDifficulty, "Left difficulty (player 1)", "b", new SettingChoice("b", "B (beginner)"), new SettingChoice("a", "A (expert)")) with
        {
            Group = "Switches", PerGame = true, Help = "The switch's position at power on; Emulation > Platforms flips it while the game runs.",
        },
        SettingDef.Choice(KeyRightDifficulty, "Right difficulty (player 2)", "b", new SettingChoice("b", "B (beginner)"), new SettingChoice("a", "A (expert)")) with
        {
            Group = "Switches", PerGame = true,
        },
        SettingDef.Choice(KeyColour, "TV type switch", "colour", new SettingChoice("colour", "Colour"), new SettingChoice("bw", "Black and white")) with
        {
            Group = "Switches", PerGame = true,
        },
        SettingDef.Choice(KeyScheme, "Cartridge type", "auto",
        [
            new("auto", "Automatic"), new("2k", "2K"), new("4k", "4K"), new("cv", "Commavid (CV)"), new("f8", "F8 (8K)"), new("f8sc", "F8 with Superchip"),
            new("f6", "F6 (16K)"), new("f6sc", "F6 with Superchip"), new("f4", "F4 (32K)"), new("f4sc", "F4 with Superchip"), new("ef", "EF (64K)"),
            new("efsc", "EF with Superchip"), new("fa", "FA (CBS RAM Plus)"), new("fe", "FE (Activision)"), new("e0", "E0 (Parker Brothers)"),
            new("e7", "E7 (M Network)"), new("3f", "3F (Tigervision)"), new("3e", "3E"), new("ua", "UA"), new("0840", "0840"), new("sb", "SB (Superbanking)"),
            new("x07", "X07"), new("dpc", "DPC (Pitfall II)"), new("ar", "Supercharger (tape)"),
        ]) with
        {
            Group = "Cartridge", PerGame = true, Help = "How the cartridge switches its banks. Automatic recognises nearly every game.",
        },
        SettingDef.Int(KeyVolume, "Volume (%)", 100, 0, 100) with { Group = "Sound", Apply = SettingApply.Immediately },
    ]);

    public ControllerDrawing Controller { get; } = AtariDrawings.Joystick2600();

    public IReadOnlyList<PlatformCommand> Commands { get; } =
    [
        new("colour", "Flip the TV type switch (colour / black and white)", c => (c as Atari2600)?.ToggleColour())
        {
            Shortcut = "Ctrl+Shift+B", ChangesEmulation = true,
        },
        new("left-difficulty", "Flip the left difficulty switch", c => (c as Atari2600)?.ToggleLeftDifficulty())
        {
            Shortcut = "Ctrl+Shift+1", ChangesEmulation = true,
        },
        new("right-difficulty", "Flip the right difficulty switch", c => (c as Atari2600)?.ToggleRightDifficulty())
        {
            Shortcut = "Ctrl+Shift+2", ChangesEmulation = true,
        },
    ];

    // ---------------------------------------------------------------- load-time choices

    internal static Region2600 RegionOf(ISettingsView s, string fileName) => s.Get(KeyRegion) switch
    {
        "ntsc" => Region2600.Ntsc,
        "pal" => Region2600.Pal,
        "secam" => Region2600.Secam,
        _ => fileName.Contains("SECAM", StringComparison.OrdinalIgnoreCase) ? Region2600.Secam
            : NameSaysPal(fileName) ? Region2600.Pal : Region2600.Ntsc,
    };

    internal static bool NameSaysPal(string name) =>
        name.Contains("(Europe", StringComparison.OrdinalIgnoreCase) || name.Contains("PAL", StringComparison.Ordinal)
        || name.Contains("(Germany", StringComparison.OrdinalIgnoreCase) || name.Contains("(France", StringComparison.OrdinalIgnoreCase)
        || name.Contains("(Australia", StringComparison.OrdinalIgnoreCase) || name.Contains("(Brazil", StringComparison.OrdinalIgnoreCase);

    // games known to need another controller than the joystick (by title in the file name)
    static readonly string[] PaddleGames =
    [
        "Breakout", "Super Breakout", "Kaboom", "Warlords", "Circus Atari", "Video Olympics", "Night Driver", "Street Racer",
        "Canyon Bomber", "Demons to Diamonds", "Steeplechase", "Party Mix", "Tac-Scan", "Bachelor Party", "Bachelorette Party",
        "Beat 'Em & Eat 'Em", "Casino", "Blackjack", "Eggomania", "Picnic", "Solar Storm", "Music Machine", "Guardian", "Encounter at L-5",
        "Bugs (", "Mangia", "Philly Flasher", "Fireball", "Smurfs Save the Day", "Astroblast", "Duck Shoot", "Marble Craze",
        "Warplock", "Brick Kick", "Cosmic Corridor", "Lost Luggage", "Sweat", "Kung-Fu Superkicks",
    ];
    static readonly string[] KeypadGames =
    [
        "BASIC Programming", "Brain Games", "Codebreaker", "Hunt & Score", "Memory Match", "Oscar's Trash Race", "Alpha Beam with Ernie",
        "Big Bird's Egg Catch", "Cookie Monster Munch", "Grover's Music Maker", "Star Raiders",
    ];

    internal static Controller2600 ControllerOf(ISettingsView s, string key, string fileName, bool left)
    {
        switch (s.Get(key))
        {
            case "joystick": return Controller2600.Joystick;
            case "paddles": return Controller2600.Paddles;
            case "driving": return Controller2600.Driving;
            case "keypad": return Controller2600.Keypad;
            case "booster": return Controller2600.Booster;
            case "trakball-joystick": return Controller2600.TrackballJoystick;
            case "trakball": return Controller2600.Trackball;
            default: break;
        }
        if (left)
        {
            if (fileName.Contains("Indy 500", StringComparison.OrdinalIgnoreCase)) return Controller2600.Driving;
            if (fileName.Contains("Omega Race", StringComparison.OrdinalIgnoreCase)) return Controller2600.Booster;
            if (Array.Exists(PaddleGames, g => fileName.Contains(g, StringComparison.OrdinalIgnoreCase))) return Controller2600.Paddles;
            if (Array.Exists(KeypadGames, g => fileName.Contains(g, StringComparison.OrdinalIgnoreCase)) && !fileName.Contains("Star Raiders", StringComparison.OrdinalIgnoreCase)) return Controller2600.Keypad;
            return Controller2600.Joystick;
        }
        // Star Raiders: joystick on the left, its touch pad on the right; the two-keypad games use both
        if (Array.Exists(KeypadGames, g => fileName.Contains(g, StringComparison.OrdinalIgnoreCase))) return Controller2600.Keypad;
        if (fileName.Contains("Indy 500", StringComparison.OrdinalIgnoreCase)) return Controller2600.Driving;
        return Controller2600.Joystick;
    }

    internal static Scheme2600 SchemeSetting(ISettingsView s, Scheme2600 detected, ref bool superChip)
    {
        string v = s.Get(KeyScheme);
        if (v is "" or "auto") return detected;
        superChip = v.EndsWith("sc", StringComparison.Ordinal);
        return v switch
        {
            "2k" => Scheme2600.K2, "4k" => Scheme2600.K4, "cv" => Scheme2600.CV, "f8" or "f8sc" => Scheme2600.F8, "f6" or "f6sc" => Scheme2600.F6,
            "f4" or "f4sc" => Scheme2600.F4, "ef" or "efsc" => Scheme2600.EF, "fa" => Scheme2600.FA, "fe" => Scheme2600.FE, "e0" => Scheme2600.E0,
            "e7" => Scheme2600.E7, "3f" => Scheme2600.F3F, "3e" => Scheme2600.F3E, "ua" => Scheme2600.UA, "0840" => Scheme2600.E0840,
            "sb" => Scheme2600.SB, "x07" => Scheme2600.X07, "dpc" => Scheme2600.Dpc, "ar" => Scheme2600.AR, _ => detected,
        };
    }
}
