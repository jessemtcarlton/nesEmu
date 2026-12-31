using BeamRacer.Sdk;

namespace AtariCore;

/// <summary>The Atari 5200 as a BeamRacer platform.</summary>
public sealed class Atari5200Platform : IPlatform
{
    public const string Id = "atari.5200";
    public const string KeyRegion = "region", KeyLayout = "layout", KeyVolume = "volume";

    static readonly ButtonSpec[] PadButtons =
    [
        new("Up", StandardButton.Up), new("Down", StandardButton.Down), new("Left", StandardButton.Left), new("Right", StandardButton.Right),
        new("Bottom button", StandardButton.A), new("Top button", StandardButton.B), new("Start", StandardButton.Start),
        new("Pause", StandardButton.Select), new("Reset", StandardButton.X),
        new("1", StandardButton.Y), new("2", StandardButton.L), new("3", StandardButton.R), new("4"), new("5"), new("6"), new("7"), new("8"),
        new("9"), new("*"), new("0"), new("#"),
    ];

    /// <summary>A controller port's choices.</summary>
    public static readonly string[] PortChoices = ["Controller", "Trak-Ball"];

    public static readonly InputLayoutSpec Layout = new(
    [
        new PortSpec("Controller 1", 0, 3, PadButtons),
        new PortSpec("Controller 2", 3, 3, PadButtons),
        // controllers 3 and 4 have two bytes (the input frame's twelve): their keypads stop at 7
        new PortSpec("Controller 3", 6, 2, PadButtons[..16]),
        new PortSpec("Controller 4", 8, 2, PadButtons[..16]),
    ])
    {
        // SDK 1.1: what each controller port holds (bytes 12-13) and the Trak-Balls (bytes 14-25)
        Bytes = Atari5200.TailEnd,
        Plugs =
        [
            new PlugSpec("Controller 1", PortChoices, Atari5200.PlugByte, 0), new PlugSpec("Controller 2", PortChoices, Atari5200.PlugByte, 4),
            new PlugSpec("Controller 3", PortChoices, Atari5200.PlugByte + 1, 0), new PlugSpec("Controller 4", PortChoices, Atari5200.PlugByte + 1, 4),
        ],
        Devices =
        [
            new DeviceSpec("Trak-Ball 1", DeviceKind.Trackball, 0, Atari5200.BallBytes, 0, 1 << Atari5200.PortTrackball),
            new DeviceSpec("Trak-Ball 2", DeviceKind.Trackball, 1, Atari5200.BallBytes + 3, 1, 1 << Atari5200.PortTrackball),
            new DeviceSpec("Trak-Ball 3", DeviceKind.Trackball, 2, Atari5200.BallBytes + 6, 2, 1 << Atari5200.PortTrackball),
            new DeviceSpec("Trak-Ball 4", DeviceKind.Trackball, 3, Atari5200.BallBytes + 9, 3, 1 << Atari5200.PortTrackball),
        ],
    };

    public PlatformInfo Info { get; } = new()
    {
        Id = Id,
        Name = "Atari 5200",
        ShortName = "5200",
        Manufacturer = "Atari",
        SortName = "Atari 2 5200",
        Extensions = [".a52"],
        LibraryFolders = ["Atari - 5200"],
        ProbeBytes = 16,
        MaxRomBytes = 64 * 1024,
        NominalFrameRate = 1789773.0 / 114 / 262,
        Display = new DisplayInfo { Pixels = PixelShape.Television, Frame = FrameFamily.Television, CrtFilters = true },
        Input = Layout,
        Achievements = new AchievementsInfo(50),
        Icon = AtariIcons.Console5200(),
        Bios =
        [
            new BiosSpec("5200.rom", "Atari 5200 BIOS (optional: the built-in firmware is used without it)")
            {
                Size = 2048, HasBuiltIn = true,
            },
        ],
    };

    /// <summary>A .a52 file of a size a 5200 cartridge has (nothing in the image says what it is).</summary>
    public ProbeResult Probe(ReadOnlySpan<byte> head, string fileName, long fileSize) =>
        fileName.EndsWith(".a52", StringComparison.OrdinalIgnoreCase) && (fileSize < 0 || fileSize is 4096 or 8192 or 16384 or 32768 or 40960)
            ? ProbeResult.ByName : ProbeResult.No;

    public IPlatformCore CreateCore() => new Atari5200();

    public SettingsSchema Settings { get; } = new(
    [
        SettingDef.Choice(KeyRegion, "Video standard", "auto", new SettingChoice("auto", "Automatic (from the file name)"),
            new SettingChoice("ntsc", "NTSC"), new SettingChoice("pal", "PAL")) with { Group = "Console", PerGame = true },
        SettingDef.Choice(KeyLayout, "16 KB cartridge board", "auto", new SettingChoice("auto", "Automatic (from the game's code)"),
            new SettingChoice("mirrored", "One chip (mirrored)"), new SettingChoice("twochip", "Two 8 KB chips")) with
        {
            Group = "Console", PerGame = true,
        },
        SettingDef.Int(KeyVolume, "Volume (%)", 100, 0, 100) with { Group = "Sound", Apply = SettingApply.Immediately },
    ]);

    public ControllerDrawing Controller { get; } = AtariDrawings.Controller5200();

    public IReadOnlyList<PlatformCommand> Commands { get; } = [];
}
