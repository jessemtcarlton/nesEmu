namespace NesCore.Systems;

/// <summary>
/// One frame's report of a layered video chip (<see cref="ILayerStats"/>): for each layer the opaque pixels it drew before the
/// layers were mixed and how many of them reached the screen, the lines it was switched on, the "front" sprite pixels (opaque
/// pixels of a sprite whose own priority puts it in front of the layer that is shown instead) and how many of them show a
/// layer from behind (sprite-shaped holes), and the lines on which each rarely used priority, mixing, blending or window mode
/// was in effect. The core adds to it while it draws; the reader takes the counts after the frame and calls <see cref="Clear"/>.
/// Not emulated state: a debugging aid that observes the mixer and never changes what it draws.
/// </summary>
public sealed class LayerStats
{
    /// <summary>Most modes a core can name in one report.</summary>
    public const int MaxModes = 64;

    readonly string[] _modes = new string[MaxModes];
    readonly int[] _modeLines = new int[MaxModes];

    /// <summary>A report for the layers <paramref name="layers"/> (index order is the core's own).</summary>
    public LayerStats(IReadOnlyList<string> layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        Layers = layers;
        Drawn = new int[layers.Count];
        Shown = new int[layers.Count];
        EnabledLines = new int[layers.Count];
    }

    /// <summary>The layer names, front to back where the hardware has a fixed order.</summary>
    public IReadOnlyList<string> Layers { get; }
    /// <summary>Opaque pixels each layer produced this frame, before mixing (inside the picture, where the layer is switched on).</summary>
    public int[] Drawn { get; }
    /// <summary>Of <see cref="Drawn"/>, the pixels that reached the screen (as the winner, or blended into it).</summary>
    public int[] Shown { get; }
    /// <summary>Picture lines on which each layer was switched on.</summary>
    public int[] EnabledLines { get; }
    /// <summary>Opaque pixels of sprites whose priority puts them in front of the layer the picture shows there.</summary>
    public int Front;
    /// <summary>Of <see cref="Front"/>, the pixels where the picture shows a layer from behind instead (sprite-shaped holes).</summary>
    public int Holes;
    /// <summary>Picture lines and pixels reported this frame.</summary>
    public int Lines, Pixels;

    /// <summary>Modes named this frame (see <see cref="ModeName"/>).</summary>
    public int ModeCount { get; private set; }
    /// <summary>The name of mode <paramref name="i"/> (0 to <see cref="ModeCount"/> - 1).</summary>
    public string ModeName(int i) => _modes[i];
    /// <summary>Lines on which mode <paramref name="i"/> was in effect this frame.</summary>
    public int ModeLines(int i) => _modeLines[i];

    /// <summary>One picture line with <paramref name="pixels"/> pixels.</summary>
    public void Line(int pixels) { Lines++; Pixels += pixels; }

    /// <summary>Layer <paramref name="layer"/> was switched on for one line, drew <paramref name="drawn"/> opaque pixels, of which
    /// <paramref name="shown"/> reached the screen.</summary>
    public void Add(int layer, int drawn, int shown)
    {
        EnabledLines[layer]++;
        Drawn[layer] += drawn;
        Shown[layer] += shown;
    }

    /// <summary>Like <see cref="Add"/> for a layer the hardware has no switch for (Mega Drive planes and sprites, Master System
    /// layers, MARIA objects): its pixels are counted but it is not "switched on", so an unused one is not reported missing.</summary>
    public void Count(int layer, int drawn, int shown)
    {
        Drawn[layer] += drawn;
        Shown[layer] += shown;
    }

    /// <summary>Mode <paramref name="name"/> was in effect for one line. Pass string literals: names are matched by reference
    /// first, so the lookup is a few compares and never allocates.</summary>
    public void Mode(string name) => Mode(name, 1);

    /// <summary>Mode <paramref name="name"/> was in effect for <paramref name="lines"/> lines.</summary>
    public void Mode(string name, int lines)
    {
        int n = ModeCount;
        for (int i = 0; i < n; i++)
            if (ReferenceEquals(_modes[i], name)) { _modeLines[i] += lines; return; }
        for (int i = 0; i < n; i++)
            if (string.Equals(_modes[i], name, StringComparison.Ordinal)) { _modeLines[i] += lines; return; }
        if (n == MaxModes) return; // a core naming more modes than this loses the rest; the report is diagnostic only
        _modes[n] = name;
        _modeLines[n] = lines;
        ModeCount = n + 1;
    }

    /// <summary>Starts a new frame's counts (the layer names stay).</summary>
    public void Clear()
    {
        Array.Clear(Drawn);
        Array.Clear(Shown);
        Array.Clear(EnabledLines);
        Front = Holes = Lines = Pixels = 0;
        Array.Clear(_modeLines);
        Array.Clear(_modes);
        ModeCount = 0;
    }
}
