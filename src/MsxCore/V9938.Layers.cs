using NesCore;
using NesCore.Systems;

namespace MsxCore;

// The layer report (ILayerStats on Msx with an MSX2): per line the background's pixels other than the backdrop, the sprite
// pixels, and how many of each reached the screen. Sprites are always in front of the background on this chip, so there are no
// holes to count; the report is there for the modes (screen modes, TP, alternate pages, interlace) and for a background or
// sprites that draw nothing.
public sealed partial class V9938
{
    /// <summary>The layers of <see cref="Layers"/>.</summary>
    public static readonly string[] LayerNameList = ["BG", "sprites"];

    /// <summary>The layer report being filled, or null (the default) for none; see <see cref="ILayerStats"/>.</summary>
    [NonState] public LayerStats? Layers;

    /// <summary>Line <paramref name="o"/> holds the background; <paramref name="sprites"/> says whether <see cref="_sprite"/>
    /// holds this line's sprites (drawn over it next).</summary>
    void LayerLine(ReadOnlySpan<uint> o, ScreenMode mode, bool sprites)
    {
        var s = Layers!;
        bool wide = mode is ScreenMode.Text2 or ScreenMode.Graphic5 or ScreenMode.Graphic6;
        int width = wide ? 512 : 256, step = wide ? 2 : 1;
        uint backdrop = Backdrop;
        int bg = 0, bgShown = 0, spr = 0;
        for (int x = 0; x < width; x++)
        {
            if (o[x] == backdrop) continue;
            bg++;
            if (!sprites || _sprite[x / step] < 0) bgShown++;
        }
        if (sprites) for (int x = 0; x < 256; x++) if (_sprite[x] >= 0) spr += step;
        s.Line(width);
        s.Add(0, bg, bgShown);
        if (!SpritesOff && mode is not (ScreenMode.Text1 or ScreenMode.Text2)) s.Add(1, spr, spr);
        s.Mode(mode switch
        {
            ScreenMode.Text1 => "text 1 (SCREEN 0, 40 columns)",
            ScreenMode.Text2 => "text 2 (SCREEN 0, 80 columns)",
            ScreenMode.Multicolour => "multicolour (SCREEN 3)",
            ScreenMode.Graphic1 => "graphic 1 (SCREEN 1)",
            ScreenMode.Graphic2 => "graphic 2 (SCREEN 2)",
            ScreenMode.Graphic3 => "graphic 3 (SCREEN 4)",
            ScreenMode.Graphic4 => "graphic 4 (SCREEN 5)",
            ScreenMode.Graphic5 => "graphic 5 (SCREEN 6)",
            ScreenMode.Graphic6 => "graphic 6 (SCREEN 7)",
            ScreenMode.Graphic7 => "graphic 7 (SCREEN 8)",
            _ => "undefined screen mode",
        });
        if (!Transparent0) s.Mode("colour 0 opaque (TP)");
        if ((Regs[9] & 0x04) != 0) s.Mode("alternate pages (EO)");
        if ((Regs[9] & 0x08) != 0) s.Mode("interlace");
        if (Regs[23] != 0) s.Mode("vertical scroll (R23)");
        if ((Regs[1] & 0x01) != 0) s.Mode("zoomed sprites");
    }
}
