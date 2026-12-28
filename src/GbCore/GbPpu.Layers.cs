using NesCore;
using NesCore.Systems;

namespace GbCore;

// The layer report (ILayerStats on GameBoy): per pixel as it reaches the LCD, the background or window colour and the object
// colour, and which the picture shows (Mix's rules). Colour 0 of the background counts as empty: it is what objects behind the
// background show through. An object without the behind-background bit that the picture does not show is not a hole: on the
// Color a background tile's priority attribute puts the tile in front by design (the mode log names it).
public sealed partial class GbPpu
{
    internal static readonly string[] LayerNameList = ["BG", "window", "OBJ", "OBJ (behind BG)"];

    /// <summary>The layer report being filled, or null (the default) for none; see <see cref="ILayerStats"/>.</summary>
    [NonState] public LayerStats? Layers;
    /// <summary>The screen x where the window started on this line (int.MaxValue: not on this line).</summary>
    [NonState] int _layerWinX = int.MaxValue;
    [NonState] int _lBg, _lBgShown, _lWin, _lWinShown, _lObj, _lObjShown, _lBehind, _lBehindShown, _lHoles;

    void LayerPixel(byte bg, byte ob, int x)
    {
        var s = Layers!;
        int bgColor = bg & 3, obColor = ob & 3;
        bool cgb = _gb.CgbMode;
        if (!cgb && (Lcdc & 1) == 0) bgColor = 0;
        bool objOn = obColor != 0 && (Lcdc & 2) != 0;
        bool behind = (ob & 0x80) != 0;
        bool objShown = cgb
            ? objOn && !((Lcdc & 1) != 0 && bgColor != 0 && ((bg & 0x80) != 0 || behind))
            : objOn && !(behind && bgColor != 0);
        bool win = x >= _layerWinX;
        if (bgColor != 0)
        {
            if (win) { _lWin++; if (!objShown) _lWinShown++; }
            else { _lBg++; if (!objShown) _lBgShown++; }
        }
        if (objOn)
        {
            if (behind) { _lBehind++; if (objShown) _lBehindShown++; }
            else
            {
                _lObj++;
                s.Front++;
                if (objShown) _lObjShown++;
                else _lHoles++; // under a Color BG-priority tile: in front by design, not a hole; the mode log names it
            }
        }
        if (x == Width - 1) LayerLine();
    }

    void LayerLine()
    {
        var s = Layers!;
        bool cgb = _gb.CgbMode;
        s.Line(Width);
        // a window from the left edge replaces the whole line's background: it is not on there, only counted
        if (cgb || (Lcdc & 1) != 0) { if (_layerWinX > 0) s.Add(0, _lBg, _lBgShown); else s.Count(0, _lBg, _lBgShown); }
        s.Count(1, _lWin, _lWinShown); // games cover lines with a window of colour 0 (a mask), so it is counted, never "on"
        if ((Lcdc & 2) != 0) { s.Add(2, _lObj, _lObjShown); s.Add(3, _lBehind, _lBehindShown); }
        if (_lHoles > 0) s.Mode("Color BG tiles in front of objects");
        if (_layerWinX < Width) s.Mode(_layerWinX > 0 ? "window from mid-line" : "window");
        if ((Lcdc & 4) != 0 && (Lcdc & 2) != 0) s.Mode("8x16 objects");
        if (cgb && (Lcdc & 1) == 0) s.Mode("Color BG priority off (LCDC bit 0)");
        if (!cgb && (Lcdc & 1) == 0) s.Mode("BG and window off (LCDC bit 0)");
        if (cgb && (Opri & 1) != 0) s.Mode("Color objects by X (OPRI)");
        _lBg = _lBgShown = _lWin = _lWinShown = _lObj = _lObjShown = _lBehind = _lBehindShown = _lHoles = 0;
    }
}
