namespace NesCore.Scripting;

public enum OverlayKind : byte { Rect, Line, Pixel, Circle, Text, Image }

/// <summary>Coordinate space of an overlay command: NES pixels (follow crop/scale), view pixels (negative = from the right/bottom edge), or an anchor inside the picture.</summary>
/// <summary>Where a command's coordinates are: the console's picture, the whole view (output pixels), the HUD anchors, or one
/// of the bars beside the picture (output pixels from the bar's top-left; <see cref="ScriptMargins"/>).</summary>
public enum OverlaySpace : byte { Nes, Screen, Hud, MarginLeft, MarginRight, MarginTop, MarginBottom }

/// <summary>Hud anchors (<see cref="OverlayCmd.Anchor"/>): consecutive commands with the same anchor stack automatically.</summary>
public enum HudAnchor : byte { None, TopLeft, TopRight, BottomLeft, BottomRight, Top, Bottom, Center }

/// <summary>One immutable overlay drawing primitive. Colors are straight 0xAARRGGBB.</summary>
public struct OverlayCmd
{
    public OverlayKind Kind;
    public OverlaySpace Space;
    public HudAnchor Anchor;
    /// <summary>Rect: x1,y1,x2,y2 (inclusive corners). Line: endpoints. Pixel/Text: X1,Y1 (+ text origin). Circle: center X1,Y1 and radius X2.</summary>
    public float X1, Y1, X2, Y2;
    /// <summary>Rect fill / line color / text color.</summary>
    public uint Color;
    /// <summary>Rect and circle outline / text outline.</summary>
    public uint Outline;
    /// <summary>Text background box.</summary>
    public uint Back;
    /// <summary>Line/outline thickness, or text size multiplier (1 = one font pixel per NES pixel).</summary>
    public float Size;
    public string? Text;
    /// <summary>Text layout: 0 = fixed 5x7 cells (advance 6, line 8), 1 = Mesen's proportional metrics (<see cref="MesenText"/>: emu.drawString;
    /// the background box hugs each line, from one pixel above the text to one below, as in Mesen), 2 = smooth text from a
    /// bundled TrueType font (<see cref="SmoothFont"/>, <see cref="Face"/>) drawn at the view's resolution: <see cref="Size"/> is
    /// the em in the command's units, <see cref="Outline"/> a ring around each glyph, <see cref="Shadow"/> a drop shadow.</summary>
    public byte Font;
    /// <summary>Smooth text (<see cref="Font"/> 2): the face.</summary>
    public SmoothFace Face;
    /// <summary>Smooth text: X1 is the text's left edge (0), centre (1) or right edge (2).</summary>
    public byte Align;
    /// <summary>Smooth text: drop shadow colour (0 = none).</summary>
    public uint Shadow;
    /// <summary>Image: straight 0xAARRGGBB pixels, <see cref="ImageW"/> x <see cref="ImageH"/>, drawn with its top-left corner at X1,Y1 and
    /// scaled to X2 x Y2 units (nearest neighbour). The array must not change after the command was added.</summary>
    public uint[]? Pixels;
    public int ImageW, ImageH;
}

/// <summary>An immutable snapshot of everything a script wants drawn over one emulated frame.</summary>
public sealed class OverlayFrame
{
    public static readonly OverlayFrame Empty = new(Array.Empty<OverlayCmd>(), 0);
    public readonly OverlayCmd[] Cmds;
    /// <summary>Emulated frame number the list belongs to.</summary>
    public readonly long Frame;
    public OverlayFrame(OverlayCmd[] cmds, long frame) { Cmds = cmds; Frame = frame; }
    public bool IsEmpty => Cmds.Length == 0;
}

/// <summary>Where the picture is inside the view (same geometry the display uses): drives NES-to-view mapping and clipping.</summary>
public readonly struct OverlayView
{
    public readonly int ViewW, ViewH, DestX, DestY, DestW, DestH, CropLeft, CropTop, CropW, CropH;
    public OverlayView(int viewW, int viewH, int destX, int destY, int destW, int destH, int cropLeft, int cropTop, int cropW, int cropH)
    { ViewW = viewW; ViewH = viewH; DestX = destX; DestY = destY; DestW = destW; DestH = destH; CropLeft = cropLeft; CropTop = cropTop; CropW = cropW; CropH = cropH; }

    /// <summary>The view for a display with these options in a viewW x viewH surface.</summary>
    public static OverlayView From(Display.DisplayOptions o, int viewW, int viewH)
    {
        var r = Display.DisplayGeometry.ComputeDestRect(o, viewW, viewH);
        return new OverlayView(viewW, viewH, r.X, r.Y, r.W, r.H, o.CropLeft, o.CropTop, o.CroppedWidth, o.CroppedHeight);
    }

    /// <summary>The picture pixel under a view pixel; false (and -1, -1) when it is not over the picture.</summary>
    public bool ToPicture(int vx, int vy, out int px, out int py)
    {
        px = py = -1;
        if (DestW <= 0 || DestH <= 0 || vx < DestX || vy < DestY || vx >= DestX + DestW || vy >= DestY + DestH) return false;
        px = CropLeft + (int)((vx - DestX) / ScaleX);
        py = CropTop + (int)((vy - DestY) / ScaleY);
        return true;
    }

    public float ScaleX => CropW > 0 ? DestW / (float)CropW : 1;
    public float ScaleY => CropH > 0 ? DestH / (float)CropH : 1;
}

/// <summary>Accumulates draw commands for one frame (used by the Lua host; also handy from C#).</summary>
public sealed class OverlayBuilder
{
    public const int MaxCommands = 40000;
    readonly List<OverlayCmd> _cmds = new();
    public int Count => _cmds.Count;
    public bool Overflowed { get; private set; }
    public void Clear() { _cmds.Clear(); Overflowed = false; }
    public void Add(in OverlayCmd c)
    {
        if (_cmds.Count >= MaxCommands) { Overflowed = true; return; }
        _cmds.Add(c);
    }
    public OverlayFrame Snapshot(long frame) => new(_cmds.ToArray(), frame);
    /// <summary>Removes the last <paramref name="n"/> commands.</summary>
    public void RemoveLast(int n) { if (n > 0) _cmds.RemoveRange(Math.Max(0, _cmds.Count - n), Math.Min(n, _cmds.Count)); }
}
