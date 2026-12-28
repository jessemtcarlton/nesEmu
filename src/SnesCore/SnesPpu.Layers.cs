using NesCore;
using NesCore.Systems;

namespace SnesCore;

// The layer report (ILayerStats on Snes): per line, the opaque pixels of each background and of the sprites by priority, which
// of them won the main screen or reached the picture from the sub screen (colour math's operand, the hi-res even pixel), the
// priority-3 sprite pixels a background covers as holes (except mode 1's BG3 on top, which is in front by design; a window that
// masks the sprites hides them without a hole), and the modes in use.
public sealed partial class SnesPpu
{
    internal static readonly string[] LayerNameList = ["BG1", "BG2", "BG3", "BG4", "OBJ (priority 0)", "OBJ (priority 1)", "OBJ (priority 2)", "OBJ (priority 3)"];

    /// <summary>The layer report being filled, or null (the default) for none; see <see cref="ILayerStats"/>.</summary>
    [NonState] public LayerStats? Layers;
    /// <summary>Per pixel of the line being drawn while the report is on: the main screen's layer (0-3 BG, 4 OBJ, 5 backdrop, 6
    /// forced black) and the sub screen's layer when it reaches the picture (else 5).</summary>
    [NonState] readonly byte[] _mainWin = new byte[256], _subWin = new byte[256];

    void LayerLine(int bgWidth, int mode, bool hires)
    {
        var s = Layers!;
        s.Line(256);
        int on = Tm | Ts;
        Span<int> drawn = stackalloc int[8], shown = stackalloc int[8];
        drawn.Clear(); shown.Clear();
        int rendered = 0;
        for (int bg = 0; bg < 4; bg++)
        {
            if ((on >> bg & 1) == 0) continue;
            bool r = mode == 7 ? bg == 0 || (bg == 1 && (Setini & 0x40) != 0) : Bpp[mode][bg] != 0;
            if (r) rendered |= 1 << bg;
        }
        for (int x = 0; x < 256; x++)
        {
            int seen = 0;
            for (int bg = 0; bg < 4; bg++)
            {
                if ((rendered >> bg & 1) == 0) continue;
                int col = bgWidth == 512 ? ((Tm >> bg & 1) != 0 ? x * 2 + 1 : x * 2) : x;
                if (_bgColor[bg][col] != 0) drawn[bg]++;
            }
            bool obj = (on & 0x10) != 0 && _objColor[x] != 0;
            int objLayer = 4 + _objPrio[x];
            if (obj) drawn[objLayer]++;
            int m = _mainWin[x], sub = _subWin[x];
            if (m < 4) seen |= 1 << m;
            else if (m == 4) seen |= 1 << objLayer;
            if (sub < 4) seen |= 1 << sub;
            else if (sub == 4) seen |= 1 << objLayer;
            for (int l = 0; l < 8; l++) if ((seen >> l & 1) != 0) shown[l]++;
            if (obj && _objPrio[x] == 3 && (Tm & ~(Tmw & _window[x]) & 0x10) != 0)
            {
                s.Front++;
                // a priority-3 sprite pixel covered by a background: only mode 1's BG3 on top may do that (by design, not a hole);
                // sprites a window masks are hidden, not holes
                if (m < 4 && !(m == 2 && mode == 1 && (Bgmode & 0x08) != 0)) s.Holes++;
            }
        }
        for (int bg = 0; bg < 4; bg++) if ((rendered >> bg & 1) != 0) s.Add(bg, drawn[bg], shown[bg]);
        if ((on & 0x10) != 0) for (int p = 0; p < 4; p++) s.Add(4 + p, drawn[4 + p], shown[4 + p]);

        if (mode == 7) s.Mode((Setini & 0x40) != 0 ? "mode 7 EXTBG" : "mode 7");
        else if (mode is 5 or 6) s.Mode(mode == 5 ? "mode 5 hi-res" : "mode 6 hi-res");
        else if (mode is 2 or 4) s.Mode(mode == 2 ? "mode 2 offset-per-tile" : "mode 4 offset-per-tile");
        else if (mode == 0) s.Mode("mode 0");
        else if (mode == 3) s.Mode("mode 3");
        if (mode == 1 && (Bgmode & 0x08) != 0 && (on & 4) != 0) s.Mode("mode 1 BG3 on top");
        if (hires && mode is not (5 or 6)) s.Mode("pseudo hi-res");
        if ((Setini & 1) != 0) s.Mode("interlace");
        if ((Mosaic & 0x0F) != 0 && (Mosaic >> 4) != 0) s.Mode("mosaic");
        if ((CgWSel & 1) != 0 && mode is 3 or 4 or 7) s.Mode("direct colour");
        int mathLayers = CgAdSub & 0x3F;
        if (mathLayers != 0 && (CgWSel & 0x30) != 0x30)
        {
            bool sub = (CgWSel & 0x02) != 0;
            bool subtract = (CgAdSub & 0x80) != 0, half = (CgAdSub & 0x40) != 0;
            s.Mode(subtract ? (half ? (sub ? "colour math: subtract half, sub screen" : "colour math: subtract half, fixed colour") : (sub ? "colour math: subtract, sub screen" : "colour math: subtract, fixed colour"))
                : (half ? (sub ? "colour math: add half, sub screen" : "colour math: add half, fixed colour") : (sub ? "colour math: add, sub screen" : "colour math: add, fixed colour")));
            if ((mathLayers & 0x10) != 0) s.Mode("colour math on OBJ");
            if ((mathLayers & 0x20) != 0) s.Mode("colour math on backdrop");
            if ((CgWSel & 0x30) != 0) s.Mode("colour math inside / outside the colour window");
        }
        if ((CgWSel & 0xC0) != 0) s.Mode("colour window clips main screen to black");
        if ((Tmw & 0x1F) != 0 && (W12Sel | W34Sel | WObjSel) != 0) s.Mode((Tmw & 0x10) != 0 ? "window masks OBJ on the main screen" : "window masks a BG on the main screen");
        if ((Tsw & 0x1F) != 0 && (W12Sel | W34Sel | WObjSel) != 0) s.Mode("window masks the sub screen");
        if ((Ts & 0x1F) != 0 && (CgWSel & 0x02) != 0) s.Mode("sub screen layers");
        if (RangeOver || TimeOver) s.Mode("sprite range / time over");
    }
}
