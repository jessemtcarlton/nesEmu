using NesCore;
using NesCore.Display;

namespace NesEmu;

/// <summary>
/// View > Display settings in both desktop apps (the Windows app's DisplayDialog, the cross-platform app's
/// DisplaySettingsWindow): every row's label, choices, range and tip, and how it reads and writes the display options or the
/// input display's look. The dialogs lay the rows out; this is the one place their wording and meaning live.
/// </summary>
public static class DisplaySettingsModel
{
    public enum Kind { Choice, Check, Slider, Crop }

    /// <summary>One row: a drop-down (<see cref="Choices"/>), a check box (<see cref="Text"/>), a slider (<see cref="Min"/> to
    /// <see cref="Max"/>, shown with <see cref="Unit"/>) or a crop edge (0 to <see cref="DisplayOptions.MaxCrop"/>).
    /// <see cref="Input"/> rows edit the input display's look, the rest the display options.</summary>
    public sealed record Row(string Key, string Label, Kind Kind, string Tip, string[]? Choices = null, string? Text = null, int Min = 0, int Max = 100, string Unit = "%", bool Input = false)
    {
        public Func<DisplayOptions, int>? Get { get; init; }
        public Action<DisplayOptions, int>? Set { get; init; }
        public Func<InputDisplayOptions, int>? GetInput { get; init; }
        public Func<InputDisplayOptions, int, InputDisplayOptions>? SetInput { get; init; }

        /// <summary>A slider's value as shown beside it ("40%", "+15°").</summary>
        public string ValueText(int v) => Unit == "°" ? (v > 0 ? "+" : "") + v + "°" : v + Unit;
    }

    public const string Title = "Display settings";
    public const string MenuText = "&Display settings (overscan, scanlines, Game Boy colours)…";
    public const string MenuDescription = "Aspect, signal, filter, frames, crop, CRT look, Game Boy colours and the input display.";
    public const string OkTip = "Keep these settings.";
    public const string CancelTip = "Put the settings back as they were when the window opened.";
    public const string CropLabel = "Overscan crop (px)";
    public const string CropTip = "Hide this edge of the picture, where many games draw garbage (pixels).";
    public const string InputTip = "Shown when View > On-screen display > Input display is on.";
    public static readonly (string Name, string Tip, int Top, int Bottom, int Left, int Right)[] CropPresets =
    [
        ("No crop", "Show every edge of the picture.", 0, 0, 0, 0),
        ("TV-like (8 top/bottom)", "Hide 8 pixels at the top and the bottom, as most TVs did.", 8, 8, 0, 0),
        ("8 on all sides", "Hide 8 pixels on every side.", 8, 8, 8, 8),
    ];

    /// <summary>The filter drop-down's choices in order (the screen stage; the old composite filter is the signal now).</summary>
    public static readonly FilterMode[] Filters = [FilterMode.Nearest, FilterMode.Smooth, FilterMode.Scanlines, FilterMode.Crt, FilterMode.SharpBilinear];
    const string TvKnob = "S-Video, composite and RF only: the TV's knob.";

    static Row Pick(string key, string label, string tip, string[] choices, Func<DisplayOptions, int> get, Action<DisplayOptions, int> set) =>
        new(key, label, Kind.Choice, tip, choices) { Get = get, Set = set };
    static Row Check(string key, string text, string tip, Func<DisplayOptions, bool> get, Action<DisplayOptions, bool> set) =>
        new(key, "", Kind.Check, tip, Text: text) { Get = o => get(o) ? 1 : 0, Set = (o, v) => set(o, v != 0) };
    static Row Slide(string key, string label, string tip, int min, int max, Func<DisplayOptions, int> get, Action<DisplayOptions, int> set, string unit = "%") =>
        new(key, label, Kind.Slider, tip, Min: min, Max: max, Unit: unit) { Get = get, Set = set };
    static Row Edge(string key, string label, Func<DisplayOptions, int> get, Action<DisplayOptions, int> set) =>
        new(key, label, Kind.Crop, CropTip, Max: DisplayOptions.MaxCrop) { Get = get, Set = set };

    /// <summary>The rows in order. The crop edges come after "backlight" and before "scanlines" (the dialogs put the presets
    /// under them); the input display rows last.</summary>
    public static readonly Row[] Rows =
    [
        Pick("aspect", "Aspect ratio", "The NES's own pixel shape is 8:7; 4:3 fills a TV-shaped picture.",
            ["Square pixels (1:1)", "NTSC pixel aspect (8:7)", "4:3 stretch"], o => (int)o.Aspect, (o, v) => o.Aspect = (AspectMode)v),
        Pick("signal", "Video signal", "The cable between the console and the TV; the same choice as View > Video signal. Works with any filter.",
            ["RGB (the console's pixels)", "S-Video (soft colour)", "Composite (colour bleed, dot crawl)", "RF (composite with aerial noise)"], o => (int)o.Signal, (o, v) => o.Signal = (SignalMode)v),
        Pick("filter", "Filter", "How the screen draws the picture; the same choice as View > Filter. Works with any video signal.",
            ["Nearest (sharp)", "Smooth (bilinear)", "Scanlines", "CRT (scanlines + bloom + phosphor mask)", "Sharp bilinear (clean, even pixels)"],
            o => Math.Max(0, Array.IndexOf(Filters, o.Filter)), (o, v) => o.Filter = Filters[Math.Clamp(v, 0, Filters.Length - 1)]),
        Check("integer", "Integer scaling (largest whole multiple, black bars)", "Scale the picture by the largest whole number that fits; black bars fill the rest.", o => o.IntegerScaling, (o, v) => o.IntegerScaling = v),
        Pick("rotation", "Rotation", "Turn the picture a quarter, half or three quarters round, for games made for a screen on its side.",
            ["None", "90\u00b0 clockwise (vertical arcade games)", "180\u00b0 (upside down)", "270\u00b0 clockwise (90\u00b0 anticlockwise)"], o => (int)o.Rotation, (o, v) => o.Rotation = (PictureRotation)v),
        Pick("tube", "CRT mounting", "Scanlines and CRT filters only: the tube on its side, for vertical arcade games.",
            ["Standing (scanlines across the screen)", "On its side (scanlines down the screen)"], o => (int)o.Tube, (o, v) => o.Tube = (TubeOrientation)v),
        Pick("tvframe", "TV frame", "A TV around the picture; works with any filter.",
            [.. Enum.GetValues<TvFrameStyle>().Select(TvFrame.Name)], o => (int)o.TvFrame, (o, v) => o.TvFrame = (TvFrameStyle)v),
        Check("glass", "Glass over the picture (reflections, LCD grid; off = pure pixels)", "Reflections and the LCD grid over the picture. Off: pure pixels.", o => o.TvGlass, (o, v) => o.TvGlass = v),
        Pick("handheld", "Handheld games' frame", "Which handheld frames Game Boy, Color and Advance games.",
            [.. SystemFrames.ChoiceNames], o => (int)o.HandheldFrame, (o, v) => o.HandheldFrame = (HandheldFrameChoice)v),
        Pick("shell", "Handheld shell", "Pocket and wide handhelds only.", [.. SystemFrames.ShellNames], o => (int)o.HandheldShell, (o, v) => o.HandheldShell = (HandheldShell)v),
        Check("backlight", "Backlit screen (pocket and wide handhelds)", "Pocket and wide handhelds: a lit screen. The brick and tiny handhelds are never lit.", o => o.HandheldBacklight, (o, v) => o.HandheldBacklight = v),
        Edge("top", "Top", o => o.CropTop, (o, v) => o.CropTop = v),
        Edge("bottom", "Bottom", o => o.CropBottom, (o, v) => o.CropBottom = v),
        Edge("left", "Left", o => o.CropLeft, (o, v) => o.CropLeft = v),
        Edge("right", "Right", o => o.CropRight, (o, v) => o.CropRight = v),
        Slide("scanlines", "Scanline darkness", "Scanlines and CRT filters only.", 0, 100, o => o.ScanlineStrength, (o, v) => o.ScanlineStrength = v),
        Slide("bloom", "CRT glow (bloom)", "CRT filter only.", 0, 100, o => o.CrtBloom, (o, v) => o.CrtBloom = v),
        Slide("mask", "CRT mask strength", "CRT filter only.", 0, 100, o => o.CrtMaskStrength, (o, v) => o.CrtMaskStrength = v),
        Pick("masktype", "CRT phosphor mask", "CRT filter only. Auto follows the TV frame's era.",
            ["Auto (the TV frame's era)", "Aperture grille", "Slot mask", "Dot (shadow mask)", "None"], o => (int)o.CrtMaskType, (o, v) => o.CrtMaskType = (CrtMaskChoice)v),
        Slide("hue", "TV tint", TvKnob, -45, 45, o => o.SignalHue, (o, v) => o.SignalHue = v, "°"),
        Slide("saturation", "TV colour", TvKnob, 0, 200, o => o.SignalSaturation, (o, v) => o.SignalSaturation = v),
        Slide("sharpness", "TV sharpness", TvKnob, 0, 100, o => o.SignalSharpness, (o, v) => o.SignalSharpness = v),
        Check("merge", "Blend alternate fields (as seen on a CRT; off = stronger dot crawl)", "Composite and RF only.", o => o.NtscMergeFields, (o, v) => o.NtscMergeFields = v),
        Pick("gbpalette", "Game Boy colours", "Original Game Boy games: grey or the green of its screen.",
            ["Greyscale", "Classic green (the original screen)"], o => (int)o.GameBoyPalette, (o, v) => o.GameBoyPalette = (GameBoyPalette)v),
        new("idmode", "Input display", Kind.Choice, InputTip, ["Text (button names in a line)", "Diagram (a drawing of each controller)"], Input: true)
            { GetInput = i => (int)i.Mode, SetInput = (i, v) => i with { Mode = (InputDisplayMode)v } },
        new("idcorner", "Input display corner", Kind.Choice, InputTip, ["Top left", "Top right", "Bottom left", "Bottom right"], Input: true)
            { GetInput = i => (int)i.Corner, SetInput = (i, v) => i with { Corner = (InputDisplayCorner)v } },
        new("idsize", "Input display size", Kind.Choice, InputTip, ["Small", "Medium", "Large"], Input: true)
            { GetInput = i => (int)i.Size, SetInput = (i, v) => i with { Size = (InputDisplaySize)v } },
        new("idopacity", "Input display opacity", Kind.Slider, InputTip, Min: 10, Max: 100, Input: true)
            { GetInput = i => Math.Clamp(i.Opacity, 10, 100), SetInput = (i, v) => i with { Opacity = v } },
    ];

    /// <summary>The row with this key.</summary>
    public static Row Find(string key) => Rows.First(r => r.Key == key);

    /// <summary>A row's value in <paramref name="o"/> or <paramref name="input"/>.</summary>
    public static int Value(Row row, DisplayOptions o, InputDisplayOptions input)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Input ? row.GetInput!(input) : row.Get!(o);
    }
}
