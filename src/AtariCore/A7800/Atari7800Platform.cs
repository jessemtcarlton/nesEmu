using BeamRacer.Sdk;

namespace AtariCore;

/// <summary>The Atari 7800 as a BeamRacer platform.</summary>
public sealed class Atari7800Platform : IPlatform
{
    public const string Id = "atari.7800";
    public const string KeyRegion = "region", KeyLeftDifficulty = "leftdiff", KeyRightDifficulty = "rightdiff", KeyVolume = "volume";

    static readonly ButtonSpec[] PadButtons =
    [
        new("Up", StandardButton.Up), new("Down", StandardButton.Down), new("Left", StandardButton.Left), new("Right", StandardButton.Right),
        new("Left button", StandardButton.A), new("Right button", StandardButton.B), new("Select", StandardButton.Select),
        new("Reset", StandardButton.Start), new("Pause", StandardButton.X),
    ];

    public static readonly InputLayoutSpec Layout = new(
    [
        new PortSpec("Left joystick", 0, 2, PadButtons),
        new PortSpec("Right joystick", 2, 2, PadButtons),
    ]);

    public PlatformInfo Info { get; } = new()
    {
        Id = Id,
        Name = "Atari 7800",
        ShortName = "7800",
        Manufacturer = "Atari",
        SortName = "Atari 2 7800",
        Extensions = [".a78"],
        LibraryFolders = ["Atari - 7800"],
        ProbeBytes = 16,
        MaxRomBytes = 1024 * 1024 + Cart7800.HeaderSize,
        NominalFrameRate = 7159090.0 / 454 / 263,
        // the .a78 header (128 bytes, "ATARI7800" at offset 1) is not part of the game: netplay and RetroAchievements hash
        // without it (Platforms.SetContentHeaderRule below decides per file)
        ContentHeaderBytes = Cart7800.HeaderSize,
        Display = new DisplayInfo { Pixels = PixelShape.Television, Frame = FrameFamily.Television, CrtFilters = true },
        Input = Layout,
        Achievements = new AchievementsInfo(51),
        Icon = AtariIcons.Console7800(),
        Bios =
        [
            new BiosSpec("7800 BIOS (U).rom", "Atari 7800 BIOS (optional: the built-in start-up is used without it)")
            {
                Size = 4096, HasBuiltIn = true,
            },
        ],
    };

    public ProbeResult Probe(ReadOnlySpan<byte> head, string fileName, long fileSize) =>
        Cart7800.HasSignature(head) ? ProbeResult.ByContent
        : fileName.EndsWith(".a78", StringComparison.OrdinalIgnoreCase) ? ProbeResult.ByName : ProbeResult.No;

    public IPlatformCore CreateCore() => new Atari7800();

    public SettingsSchema Settings { get; } = new(
    [
        SettingDef.Choice(KeyRegion, "Video standard", "auto", new SettingChoice("auto", "Automatic (from the cartridge header)"),
            new SettingChoice("ntsc", "NTSC"), new SettingChoice("pal", "PAL")) with { Group = "Console", PerGame = true },
        SettingDef.Choice(KeyLeftDifficulty, "Left difficulty (player 1)", "b", new SettingChoice("b", "B (beginner)"), new SettingChoice("a", "A (expert)")) with
        {
            Group = "Switches", PerGame = true,
        },
        SettingDef.Choice(KeyRightDifficulty, "Right difficulty (player 2)", "b", new SettingChoice("b", "B (beginner)"), new SettingChoice("a", "A (expert)")) with
        {
            Group = "Switches", PerGame = true,
        },
        SettingDef.Int(KeyVolume, "Volume (%)", 100, 0, 100) with { Group = "Sound", Apply = SettingApply.Immediately },
    ]);

    public ControllerDrawing Controller { get; } = AtariDrawings.Joystick7800();

    public IReadOnlyList<PlatformCommand> Commands { get; } =
    [
        new("left-difficulty", "Flip the left difficulty switch", c => (c as Atari7800)?.ToggleLeftDifficulty())
        {
            Shortcut = "Ctrl+Shift+1", ChangesEmulation = true,
        },
        new("right-difficulty", "Flip the right difficulty switch", c => (c as Atari7800)?.ToggleRightDifficulty())
        {
            Shortcut = "Ctrl+Shift+2", ChangesEmulation = true,
        },
    ];
}
