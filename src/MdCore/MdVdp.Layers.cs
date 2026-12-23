using NesCore;
using NesCore.Systems;

namespace MdCore;

// The layer report (ILayerStats on Md): per line the opaque pixels of planes A and B by priority, the window, the sprites by
// priority and, on a 32X, the 32X's picture, and which reached the screen. With a 32X attached the line is reported after the
// 32X's picture is put over it (Md.PictureStart calls ReportLine with the 32X's dots). Sprite pixels of the shadow /
// highlight operator colours are not counted as sprite pixels: they change the planes' brightness, they are not drawn.
public sealed partial class MdVdp
{
    // "sprites (behind high planes)": a low-priority sprite losing to a high-priority plane is what the game asked for, so the
    // hidden-layer check does not look at it (its name is a part the hardware puts behind); the holes it can show are counted
    // on "sprites (high)" instead (ReportLine)
    internal static readonly string[] LayerNameList = ["plane A", "plane A (high)", "plane B", "plane B (high)", "window", "sprites (behind high planes)", "sprites (high)", "32X"];

    /// <summary>The layer report being filled, or null (the default) for none; see <see cref="ILayerStats"/>.</summary>
    [NonState] public LayerStats? Layers;
    /// <summary>A line waits for the 32X's dots before it is reported.</summary>
    public bool LayerPending => _layerPending;
    [NonState] bool _layerPending;
    [NonState] readonly byte[] _mdWin = new byte[320];
    [NonState] int _lw, _lwx0, _lwx1;

    void LayerLine(int width, int wx0, int wx1)
    {
        _lw = width; _lwx0 = wx0; _lwx1 = wx1;
        if (Backdrop == null) ReportLine(default, false);
        else _layerPending = true;
    }

    /// <summary>Reports the line drawn last. <paramref name="mars"/>: per dot, bit 0 the 32X drew an opaque dot, bit 1 it was shown
    /// over the Mega Drive's picture (empty when the 32X's picture is off); <paramref name="marsFront"/> the 32X is the front layer
    /// (PRI 1).</summary>
    public void ReportLine(ReadOnlySpan<byte> mars, bool marsFront)
    {
        _layerPending = false;
        var s = Layers;
        if (s == null) return;
        int width = _lw, wx0 = _lwx0, wx1 = _lwx1;
        s.Line(width);
        Span<int> drawn = stackalloc int[8], shown = stackalloc int[8];
        drawn.Clear(); shown.Clear();
        bool sh = ShadowHighlight, leftBlank = (Regs[0] & 0x20) != 0;
        int operators = 0;
        for (int x = 0; x < width; x++)
        {
            int a = _lineA[x], b = _lineB[x], sp = _lineS[x];
            bool inWin = x >= wx0 && x < wx1;
            int la = (a & 0x0F) == 0 ? -1 : inWin ? 4 : (a & 0x40) != 0 ? 1 : 0;
            int lb = (b & 0x0F) == 0 ? -1 : (b & 0x40) != 0 ? 3 : 2;
            bool op = sh && (sp & 0x3E) == 0x3E && (sp & 0x0F) != 0;
            int ls = (sp & 0x0F) == 0 || op ? -1 : (sp & 0x40) != 0 ? 6 : 5;
            if (op) operators++;
            if (ls == 6) s.Front++;
            bool marsShown = mars.Length > x && (mars[x] & 2) != 0;
            if (mars.Length > x && (mars[x] & 1) != 0) drawn[7]++;
            if (marsShown)
            {
                shown[7]++;
                if (ls == 6 && !marsFront) s.Holes++; // a front sprite covered by the 32X's picture although the Mega Drive is in front
                continue;
            }
            // the Mega Drive's pixels under the 32X's picture are left out: games cover them on purpose
            if (la >= 0) drawn[la]++;
            if (lb >= 0) drawn[lb]++;
            if (ls >= 0) drawn[ls]++;
            if (leftBlank && x < 8) continue;
            int w = _mdWin[x];
            if (w == 0 && op) w = la >= 0 && ((a & 0x40) != 0 || !(lb >= 0 && (b & 0x40) != 0)) ? 1 : lb >= 0 ? 2 : 3;
            int l = w switch { 0 => ls, 1 => la, 2 => lb, _ => -1 };
            if (l >= 0) shown[l]++;
            // a high-priority sprite pixel the picture does not show, with no 32X dot over it, is a hole: the mixer gives high sprites
            // their pixels, so this stays at zero unless a change to the mixer breaks that (a guard, not a count of a game's look)
            if (ls == 6 && l != ls && !(mars.Length > x && (mars[x] & 1) != 0)) s.Holes++;
        }
        s.Count(0, drawn[0], shown[0]); s.Count(1, drawn[1], shown[1]);
        s.Count(2, drawn[2], shown[2]); s.Count(3, drawn[3], shown[3]);
        s.Count(4, drawn[4], shown[4]); // a region of plane A, not a switch: games set it over blank tiles to mask lines
        s.Count(5, drawn[5], shown[5]); s.Count(6, drawn[6], shown[6]);
        if (mars.Length > 0) s.Add(7, drawn[7], shown[7]);

        if (sh) s.Mode("shadow / highlight");
        if (operators > 0) s.Mode("shadow / highlight operator sprites");
        if (wx1 > wx0) s.Mode(wx0 == 0 && wx1 == width ? "window plane, whole line" : "window plane, part of the line");
        if ((Regs[11] & 4) != 0) s.Mode("2-cell column vertical scroll");
        if (Interlace == 3) s.Mode("interlace double resolution");
        if (leftBlank) s.Mode("left column blanked");
        if (!H40) s.Mode("H32");
    }
}
