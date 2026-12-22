using BeamRacer.Sdk;

namespace AtariCore;

/// <summary>The Atari Lynx as a BeamRacer platform.</summary>
public sealed class LynxPlatform : IPlatform
{
    public const string Id = "atari.lynx";
    public const string KeyVolume = "volume";

    public static readonly InputLayoutSpec Layout = new(
    [
        new PortSpec("Lynx", 0, 2,
        [
            new("Up", StandardButton.Up), new("Down", StandardButton.Down), new("Left", StandardButton.Left), new("Right", StandardButton.Right),
            new("A", StandardButton.A), new("B", StandardButton.B), new("Option 1", StandardButton.Select), new("Option 2", StandardButton.X),
            new("Pause", StandardButton.Start),
        ]),
    ]);

    public PlatformInfo Info { get; } = new()
    {
        Id = Id,
        Name = "Atari Lynx",
        ShortName = "Lynx",
        Manufacturer = "Atari",
        SortName = "Atari 5 Lynx",
        Extensions = [".lnx", ".lyx"],
        LibraryFolders = ["Atari - Lynx", "Atari - Lynx (LYX)", "Atari - Lynx (LNX)"],
        ProbeBytes = 16,
        MaxRomBytes = 1024 * 1024 + LynxCart.HeaderSize,
        NominalFrameRate = 1e6 / 159 / 105,
        // the .lnx header (64 bytes, "LYNX") is not part of the game: netplay and RetroAchievements hash without it
        ContentHeaderBytes = LynxCart.HeaderSize,
        Display = new DisplayInfo { Pixels = PixelShape.Square, Frame = FrameFamily.Handheld, CrtFilters = false },
        Input = Layout,
        Achievements = new AchievementsInfo(13),
        Icon = AtariIcons.Lynx(),
        Bios =
        [
            new BiosSpec("lynxboot.img", "Atari Lynx boot ROM (optional: the built-in start-up is used without it)")
            {
                Size = 512, HasBuiltIn = true,
            },
        ],
    };

    public ProbeResult Probe(ReadOnlySpan<byte> head, string fileName, long fileSize) =>
        LynxCart.HasSignature(head) ? ProbeResult.ByContent
        : fileName.EndsWith(".lyx", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".lnx", StringComparison.OrdinalIgnoreCase) ? ProbeResult.ByName
        : ProbeResult.No;

    public IPlatformCore CreateCore() => new Lynx();

    public SettingsSchema Settings { get; } = new(
    [
        SettingDef.Int(KeyVolume, "Volume (%)", 100, 0, 100) with { Group = "Sound", Apply = SettingApply.Immediately },
    ]);

    public ControllerDrawing Controller { get; } = AtariDrawings.Lynx();

    public IFramePainter? Frame { get; } = new LynxFrame();
}
