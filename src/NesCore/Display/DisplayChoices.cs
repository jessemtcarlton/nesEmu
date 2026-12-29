namespace NesCore.Display;

/// <summary>
/// The quick picks of View &gt; Filter, Video signal, Aspect ratio, TV frame and Palette, with one name for each choice in both
/// desktop apps' menus, Display settings and the on-screen message of the cycle hotkeys (Next filter, Previous video
/// signal...). Android's Display screen uses the same order with shorter button labels.
/// </summary>
public static class DisplayChoices
{
    /// <summary>The filters in menu order (the old composite filter is the video signal now, never listed).</summary>
    public static readonly FilterMode[] Filters = [FilterMode.Nearest, FilterMode.SharpBilinear, FilterMode.Smooth, FilterMode.Scanlines, FilterMode.Crt];

    /// <summary>The video signals in menu order, cleanest first.</summary>
    public static readonly SignalMode[] Signals = [SignalMode.Rgb, SignalMode.SVideo, SignalMode.Composite, SignalMode.Rf];

    /// <summary>The aspect ratios in menu order.</summary>
    public static readonly AspectMode[] Aspects = [AspectMode.Square, AspectMode.Ntsc87, AspectMode.Stretch43];

    /// <summary>The TV frames a user can choose, in menu order (a plugin platform's own frame is never a setting).</summary>
    public static readonly TvFrameStyle[] TvFrames =
    [
        TvFrameStyle.None, TvFrameStyle.WoodConsole, TvFrameStyle.SilverPortable, TvFrameStyle.BlackTv, TvFrameStyle.Arcade,
        TvFrameStyle.HandheldBrick, TvFrameStyle.HandheldPocket, TvFrameStyle.HandheldWide, TvFrameStyle.HandheldTiny,
    ];

    /// <summary>A filter's name.</summary>
    public static string FilterName(FilterMode m) => m switch
    {
        FilterMode.Nearest => "Nearest (sharp)",
        FilterMode.SharpBilinear => "Sharp bilinear (clean, even pixels)",
        FilterMode.Smooth => "Smooth (bilinear)",
        FilterMode.Scanlines => "Scanlines",
        FilterMode.Crt => "CRT (scanlines + bloom + phosphor mask)",
        _ => "Nearest (sharp)",
    };

    /// <summary>A video signal's name.</summary>
    public static string SignalName(SignalMode m) => m switch
    {
        SignalMode.SVideo => "S-Video (soft colour)",
        SignalMode.Composite => "Composite (colour bleed, artifacts, dot crawl)",
        SignalMode.Rf => "RF (composite with aerial noise)",
        _ => "RGB (the console's pixels)",
    };

    /// <summary>An aspect ratio's name.</summary>
    public static string AspectName(AspectMode m) => m switch
    {
        AspectMode.Ntsc87 => "NTSC pixel aspect (8:7)",
        AspectMode.Stretch43 => "4:3 stretch",
        _ => "Square pixels (1:1)",
    };

    /// <summary>The choice <paramref name="step"/> places after <paramref name="now"/> in <paramref name="list"/> (negative: before),
    /// wrapping round at either end. A value not in the list moves to the first choice (or the last, going back).</summary>
    public static T Next<T>(T[] list, T now, int step) where T : struct, Enum
    {
        ArgumentNullException.ThrowIfNull(list);
        int i = Array.IndexOf(list, now);
        if (i < 0) return list[step >= 0 ? 0 : list.Length - 1];
        int n = list.Length;
        return list[((i + step) % n + n) % n];
    }

    /// <summary>The NES palette after <paramref name="now"/> (<see cref="Palettes"/> ids), wrapping round; the custom .pal file
    /// is a stop only once one is loaded.</summary>
    public static int NextPalette(int now, int step, bool hasCustom)
    {
        int n = hasCustom ? Palettes.Custom + 1 : Palettes.Custom;
        if (now < 0 || now >= n) return step >= 0 ? 0 : n - 1;
        return ((now + step) % n + n) % n;
    }

    /// <summary>The on-screen message after a cycle hotkey: "Filter: Scanlines".</summary>
    public static string Message(string what, string choice) => what + ": " + choice;
}
