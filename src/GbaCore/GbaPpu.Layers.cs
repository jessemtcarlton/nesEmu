using NesCore;
using NesCore.Systems;

namespace GbaCore;

// The layer report (ILayerStats on Gba): per line the opaque pixels of each background and of the sprites, which of them is the
// top layer of a pixel or is blended into it (alpha blending's second target, a semi-transparent sprite's), and the modes in
// use. A sprite pixel inside a window that shows sprites, whose top layer is a background of lower priority, would be a hole:
// Compose never makes one, so a hole here is a mixer bug. Sprites a window hides are counted as hidden, not as holes.
public sealed partial class GbaPpu
{
    internal static readonly string[] LayerNameList = ["BG0", "BG1", "BG2", "BG3", "OBJ"];

    /// <summary>The layer report being filled, or null (the default) for none; see <see cref="ILayerStats"/>.</summary>
    [NonState] public LayerStats? Layers;
    /// <summary>Per pixel of the line drawn while the report is on: the top layer (0-3 BG, 4 OBJ, 5 backdrop) and the layer
    /// blended into it (5 none).</summary>
    [NonState] readonly byte[] _gWin1 = new byte[240], _gWin2 = new byte[240];

    void LayerLine(int bgEnable, bool objOn)
    {
        var s = Layers!;
        s.Line(240);
        Span<int> drawn = stackalloc int[5], shown = stackalloc int[5];
        drawn.Clear(); shown.Clear();
        for (int x = 0; x < 240; x++)
        {
            for (int bg = 0; bg < 4; bg++)
                if ((bgEnable >> bg & 1) != 0 && _bgLine[bg][x] != Clear) drawn[bg]++;
            bool obj = objOn && _objColor[x] != Clear;
            if (obj) drawn[4]++;
            int l1 = _gWin1[x], l2 = _gWin2[x];
            if (l1 < 5) shown[l1]++;
            if (l2 < 5 && l2 != l1) shown[l2]++;
            if (obj && (_winMask[x] & 0x10) != 0)
            {
                s.Front++;
                if (l1 < 4 && (_bgcnt[l1] & 3) >= _objPrio[x]) s.Holes++; // a sprite is in front of backgrounds of its own priority or lower
            }
        }
        for (int bg = 0; bg < 4; bg++) if ((bgEnable >> bg & 1) != 0) s.Add(bg, drawn[bg], shown[bg]);
        if (objOn) s.Add(4, drawn[4], shown[4]);

        int mode = _dispcnt & 7;
        if (mode != 0) s.Mode(mode switch { 1 => "BG mode 1", 2 => "BG mode 2", 3 => "BG mode 3 bitmap", 4 => "BG mode 4 bitmap", 5 => "BG mode 5 bitmap", _ => "BG mode 6/7 (invalid)" });
        int effect = _bldcnt >> 6 & 3;
        if (effect == 1) s.Mode("alpha blending");
        else if (effect == 2) s.Mode("brightness up");
        else if (effect == 3) s.Mode("brightness down");
        if (objOn) for (int x = 0; x < 240; x++) if (_objSemi[x] && _objColor[x] != Clear) { s.Mode("semi-transparent OBJ"); break; }
        if ((_dispcnt & 0x2000) != 0) s.Mode("window 0");
        if ((_dispcnt & 0x4000) != 0) s.Mode("window 1");
        if ((_dispcnt & 0x8000) != 0) s.Mode("OBJ window");
        if ((_dispcnt & 0xE000) != 0 && objOn)
            for (int x = 0; x < 240; x++) if ((_winMask[x] & 0x10) == 0) { s.Mode("window hides OBJ"); break; }
        if (_mosaic != 0) s.Mode("mosaic");
    }
}
