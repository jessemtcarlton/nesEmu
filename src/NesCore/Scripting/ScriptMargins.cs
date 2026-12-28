namespace NesCore.Scripting;

/// <summary>
/// The space beside the picture for scripts (gui.margin, gui.reserve). The bars are the parts of the view the picture does
/// not cover: left and right of it (full height), above and below it (full width); with a TV or handheld frame they lie over
/// the artwork. The front ends report the live view each time they draw (<see cref="Report"/>), so a script can read the bars'
/// size; commands in a margin space are placed and clipped at draw time, so they follow a resized window at once.
/// <see cref="Reserve"/> (gui.reserve) shrinks the picture to make room: <see cref="Display.DisplayGeometry.ComputeDestRect"/>
/// fits the picture into the view less the reserved pixels (not with a TV or handheld frame, whose artwork fixes the picture).
/// One script host runs per app, so the state is process-wide; values are swapped whole (no torn reads across threads).
/// </summary>
public static class ScriptMargins
{
    sealed record Sides(int Left, int Top, int Right, int Bottom);
    static Sides _reserve = new(0, 0, 0, 0);
    static OverlayView _last;
    static readonly object Gate = new();

    /// <summary>Output pixels reserved on each side (0 when no script asks).</summary>
    public static (int Left, int Top, int Right, int Bottom) Reserve
    {
        get { var r = Volatile.Read(ref _reserve); return (r.Left, r.Top, r.Right, r.Bottom); }
    }

    /// <summary>True when a script reserved room on any side.</summary>
    public static bool Any { get { var r = Volatile.Read(ref _reserve); return (r.Left | r.Top | r.Right | r.Bottom) != 0; } }

    /// <summary>Sets one side's reserve (output pixels, clamped to 0..4096).</summary>
    public static void SetReserve(OverlaySpace side, int px)
    {
        px = Math.Clamp(px, 0, 4096);
        var r = Volatile.Read(ref _reserve);
        r = side switch
        {
            OverlaySpace.MarginLeft => r with { Left = px },
            OverlaySpace.MarginRight => r with { Right = px },
            OverlaySpace.MarginTop => r with { Top = px },
            OverlaySpace.MarginBottom => r with { Bottom = px },
            _ => r,
        };
        Volatile.Write(ref _reserve, r);
    }

    /// <summary>No room reserved (the script stopped).</summary>
    public static void ClearReserve() => Volatile.Write(ref _reserve, new Sides(0, 0, 0, 0));

    /// <summary>The front end drew the live view (call once per present, also when nothing is drawn over it).</summary>
    public static void Report(in OverlayView v) { lock (Gate) _last = v; }

    /// <summary>The last live view reported (all zero before the first).</summary>
    public static OverlayView LastView { get { lock (Gate) return _last; } }

    /// <summary>Forgets the reported view (tests, a closed window).</summary>
    public static void ResetView() { lock (Gate) _last = default; }

    /// <summary>A margin's rectangle in a view: the bar beside the picture (empty when the picture touches that edge).</summary>
    public static Display.IntRect Bar(in OverlayView v, OverlaySpace side)
    {
        int right = v.DestX + v.DestW, bottom = v.DestY + v.DestH;
        return side switch
        {
            OverlaySpace.MarginLeft => new(0, 0, Math.Max(0, v.DestX), v.ViewH),
            OverlaySpace.MarginRight => new(Math.Min(v.ViewW, right), 0, Math.Max(0, v.ViewW - right), v.ViewH),
            OverlaySpace.MarginTop => new(0, 0, v.ViewW, Math.Max(0, v.DestY)),
            OverlaySpace.MarginBottom => new(0, Math.Min(v.ViewH, bottom), v.ViewW, Math.Max(0, v.ViewH - bottom)),
            _ => new(0, 0, v.ViewW, v.ViewH),
        };
    }

    /// <summary>The space a margin name means ("left", "right", "top", "bottom"), or null.</summary>
    public static OverlaySpace? Parse(string side) => side.Trim().ToLowerInvariant() switch
    {
        "left" or "l" => OverlaySpace.MarginLeft,
        "right" or "r" => OverlaySpace.MarginRight,
        "top" or "t" => OverlaySpace.MarginTop,
        "bottom" or "b" => OverlaySpace.MarginBottom,
        _ => null,
    };

    /// <summary>True for the four margin spaces.</summary>
    public static bool IsMargin(OverlaySpace s) => s is OverlaySpace.MarginLeft or OverlaySpace.MarginRight or OverlaySpace.MarginTop or OverlaySpace.MarginBottom;
}
