using BeamRacer.Sdk;

namespace AtariCore;

/// <summary>The Atari Jaguar as a BeamRacer platform.</summary>
public sealed class JaguarPlatform : IPlatform
{
    public const string Id = "atari.jaguar";
    public const string KeyRegion = "region", KeyBoot = "boot", KeyVolume = "volume";

    /// <summary>The buttons' bits in the input frame (the order of <see cref="PadButtons"/>).</summary>
    public const int BitUp = 0, BitDown = 1, BitLeft = 2, BitRight = 3, BitA = 4, BitB = 5, BitC = 6, BitPause = 7, BitOption = 8,
        Bit1 = 9, Bit2 = 10, Bit3 = 11, Bit4 = 12, Bit5 = 13, Bit6 = 14, Bit7 = 15, Bit8 = 16, Bit9 = 17, BitStar = 18, Bit0 = 19,
        BitHash = 20;

    static readonly ButtonSpec[] PadButtons =
    [
        new("Up", StandardButton.Up), new("Down", StandardButton.Down), new("Left", StandardButton.Left), new("Right", StandardButton.Right),
        new("A", StandardButton.Y), new("B", StandardButton.A), new("C", StandardButton.B), new("Pause", StandardButton.Select),
        new("Option", StandardButton.Start),
        new("1", StandardButton.L), new("2", StandardButton.R), new("3", StandardButton.X), new("4"), new("5"), new("6"), new("7"),
        new("8"), new("9"), new("*"), new("0"), new("#"),
    ];

    public static readonly InputLayoutSpec Layout = new(
    [
        new PortSpec("Controller 1", 0, 3, PadButtons),
        new PortSpec("Controller 2", 3, 3, PadButtons),
    ]);

    public PlatformInfo Info { get; } = new()
    {
        Id = Id,
        Name = "Atari Jaguar",
        ShortName = "Jaguar",
        Manufacturer = "Atari",
        SortName = "Atari 5 Jaguar",
        Extensions = [".j64", ".jag", ".abs"],
        LibraryFolders = ["Atari - Jaguar", "Atari - Jaguar (J64)", "Atari - Jaguar (ROM)"],
        ProbeBytes = 0x408,
        MaxRomBytes = JaguarCart.MaxCart,
        NominalFrameRate = Jaguar.ClockNtsc / 1690 / 262,
        Display = new DisplayInfo { Pixels = PixelShape.Television, Frame = FrameFamily.Television, CrtFilters = true },
        Input = Layout,
        Icon = AtariIcons.ConsoleJaguar(),
        Bios =
        [
            new BiosSpec("jagboot.rom", "Atari Jaguar boot ROM (optional: the built-in boot is used without it)")
            {
                Size = 0x20000, HasBuiltIn = true,
            },
        ],
    };

    /// <summary>A cartridge image (.j64, .jag: the start address at 404h), a header-stripped one (.rom of a whole number of
    /// megabytes less 8 KB, recognised by its size since nothing in it says what it is), or a program (.abs).</summary>
    public ProbeResult Probe(ReadOnlySpan<byte> head, string fileName, long fileSize)
    {
        string ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        switch (ext)
        {
            case ".j64":
            case ".jag":
                return fileSize is < 0 or (>= 0x408 and <= JaguarCart.MaxCart) ? ProbeResult.ByName : ProbeResult.No;
            case ".abs":
                return JaguarCart.IsProgram(head) ? ProbeResult.ByContent : ProbeResult.ByName;
            case ".rom":
                return JaguarCart.IsStrippedSize(fileSize) && !(head.Length >= 2 && head[0] == 'A' && head[1] == 'B')
                    ? ProbeResult.ByContent : ProbeResult.No;
            default:
                return ProbeResult.No;
        }
    }

    public IPlatformCore CreateCore() => new Jaguar();

    public SettingsSchema Settings { get; } = new(
    [
        SettingDef.Choice(KeyRegion, "Video standard", "auto", new SettingChoice("auto", "Automatic (from the file name)"),
            new SettingChoice("ntsc", "NTSC"), new SettingChoice("pal", "PAL")) with { Group = "Console", PerGame = true },
        SettingDef.Choice(KeyBoot, "Start-up", "auto", new SettingChoice("auto", "The boot ROM when it is installed"),
            new SettingChoice("builtin", "Always the built-in boot")) with { Group = "Console", PerGame = true },
        SettingDef.Int(KeyVolume, "Volume (%)", 100, 0, 100) with { Group = "Sound", Apply = SettingApply.Immediately },
    ]);

    public ControllerDrawing Controller { get; } = AtariDrawings.ControllerJaguar();

    public IReadOnlyList<PlatformCommand> Commands { get; } = [];
}
