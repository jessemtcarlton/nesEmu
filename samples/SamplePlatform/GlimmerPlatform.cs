using BeamRacer.Sdk;

namespace Glimmer;

/// <summary>
/// What BeamRacer knows about Glimmer: its id and names, files, library folder, picture, pad, BIOS, saves, settings, controller
/// drawing, its own handheld frame and a menu command. Everything here is read once, when the plugin is loaded.
/// </summary>
public sealed class GlimmerPlatform : IPlatform
{
    public const string KeyGhosting = "ghosting", KeyVolume = "volume", KeyPalette = "palette", KeyBackdrop = "backdrop";
    public const int BiosSize = 64;

    public PlatformInfo Info { get; } = new()
    {
        Id = "sample.glimmer",
        Name = "Glimmer",
        ShortName = "Glimmer",
        Manufacturer = "BeamRacer sample",
        Extensions = [".glim"],
        LibraryFolders = ["Glimmer"],
        ProbeBytes = 64,
        MaxRomBytes = 256 * 1024,
        NominalFrameRate = 60,
        Display = new DisplayInfo { Pixels = PixelShape.Square, Frame = FrameFamily.Handheld, CrtFilters = false },
        Input = new InputLayoutSpec(
        [
            new PortSpec("Pad", 0, 1,
            [
                new ButtonSpec("Up", StandardButton.Up), new ButtonSpec("Down", StandardButton.Down),
                new ButtonSpec("Left", StandardButton.Left), new ButtonSpec("Right", StandardButton.Right),
                new ButtonSpec("A", StandardButton.A), new ButtonSpec("B", StandardButton.B),
                new ButtonSpec("Start", StandardButton.Start), new ButtonSpec("Select", StandardButton.Select),
            ]),
        ]),
        Bios =
        [
            new BiosSpec("glimmer.bin", "Glimmer BIOS (its colours)") { Size = BiosSize, HasBuiltIn = true },
        ],
        Saves = new SaveInfo { Extension = ".sav", ValidSizes = [GlimmerCore.SaveBytes] },
        Icon = MakeIcon(),
        Touch = new TouchLayoutHint { Style = TouchStyle.TwoButtons, Shoulders = false },
    };

    /// <summary>A game is a Glimmer cartridge when it starts with the magic line; the extension alone is only a guess.</summary>
    public ProbeResult Probe(ReadOnlySpan<byte> head, string fileName, long fileSize)
    {
        if (GlimmerScript.HasMagic(head)) return ProbeResult.ByContent;
        return fileName.EndsWith(".glim", StringComparison.OrdinalIgnoreCase) && fileSize is < 0 or <= 256 * 1024 ? ProbeResult.ByName : ProbeResult.No;
    }

    public IPlatformCore CreateCore() => new GlimmerCore();

    public SettingsSchema Settings { get; } = new(
    [
        SettingDef.Choice(KeyPalette, "Colours", "classic", new SettingChoice("classic", "Classic (cool)"), new SettingChoice("warm", "Warm"), new SettingChoice("mono", "Grey")) with
        {
            Group = "Picture", Help = "The built-in colours, when no Glimmer BIOS is used.", Apply = SettingApply.Immediately,
        },
        SettingDef.Colour(KeyBackdrop, "Backdrop (colour 0)", 0x102030) with { Group = "Picture", Apply = SettingApply.Immediately, PerGame = true },
        SettingDef.Bool(KeyGhosting, "LCD ghosting", false) with
        {
            Group = "Picture", Help = "Moving things leave a short trail, as on a slow handheld screen.", Apply = SettingApply.Immediately,
        },
        SettingDef.Int(KeyVolume, "Volume (%)", 100, 0, 100) with { Group = "Sound", Apply = SettingApply.Immediately, PerGame = true },
    ]);

    public ControllerDrawing Controller { get; } = new(84, 40,
        [
            new DrawingPart(DrawingPartKind.Case, 0, 0, 84, 40, 10),
            new DrawingPart(DrawingPartKind.Cross, 18, 20, 7, 7),
        ],
        [
            new ButtonPlace("Up", ButtonShape.Arm, 14.5f, 9, 7, 7), new ButtonPlace("Down", ButtonShape.Arm, 14.5f, 24, 7, 7),
            new ButtonPlace("Left", ButtonShape.Arm, 7, 16.5f, 7, 7), new ButtonPlace("Right", ButtonShape.Arm, 22, 16.5f, 7, 7),
            new ButtonPlace("B", ButtonShape.Face, 58, 20, 9, 9, null, 0xFF3070C0), new ButtonPlace("A", ButtonShape.Face, 70, 14, 9, 9, null, 0xFF30A060),
            new ButtonPlace("Select", ButtonShape.Pill, 32, 31, 8, 3.5f), new ButtonPlace("Start", ButtonShape.Pill, 44, 31, 8, 3.5f),
        ])
    {
        LabelX = 36, LabelY = 4,
    };

    public IFramePainter Frame { get; } = new GlimmerFrame();

    public IReadOnlyList<PlatformCommand> Commands { get; } =
    [
        new("clear-save", "Clear the high score", core => core.SaveRam?.AsSpan().Clear())
        {
            Help = "Empties the cartridge's battery RAM (the demo keeps its best score there).", Shortcut = "Ctrl+Shift+G", ChangesEmulation = true,
        },
    ];

    /// <summary>A few strings in French, to show how a plugin's text follows the app's language.</summary>
    public string? Translate(string text, string language) => language.StartsWith("fr", StringComparison.OrdinalIgnoreCase)
        ? text switch
        {
            "Colours" => "Couleurs", "Picture" => "Image", "Sound" => "Son", "Volume (%)" => "Volume (%)",
            "LCD ghosting" => "Rémanence LCD", "Clear the high score" => "Effacer le meilleur score",
            _ => null,
        }
        : null;

    /// <summary>The library icon: 16 x 16, a little teal handheld with a cream screen.</summary>
    static uint[] MakeIcon()
    {
        var px = new uint[256];
        for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
            {
                bool body = x is >= 3 and <= 12 && y is >= 1 and <= 14 && !((x is 3 or 12) && (y is 1 or 14));
                bool screen = x is >= 5 and <= 10 && y is >= 3 and <= 7;
                bool button = (x, y) is (9, 11) or (10, 10) or (5, 10) or (5, 11) or (6, 10);
                px[y * 16 + x] = !body ? 0u : screen ? 0xFFF0E6C0 : button ? 0xFF203040 : 0xFF2A9D8F;
            }
        return px;
    }
}
