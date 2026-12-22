using NesCore;
using NesCore.Systems;

namespace SmsCore;

// The layer report (ILayerStats on Sms): mode 4's background (tiles with and without the priority bit) and sprites, and which
// reached the screen; a sprite pixel under a priority tile's opaque pixel is not a hole (the hardware's "background in
// front of sprites", which games use on purpose; the mode log names it). The TMS9918A modes report their lines and mode only.
public sealed partial class SmsVdp
{
    /// <summary>The layers of the report: the background, its priority tiles, the sprites.</summary>
    public static readonly string[] LayerNameList = ["BG", "BG (priority tiles)", "sprites"];

    /// <summary>The layer report being filled, or null (the default) for none; see <see cref="ILayerStats"/>.</summary>
    [NonState] public LayerStats? Layers;
    [NonState] readonly byte[] _bgBefore = new byte[256];

    void Mode4LayerLine(int sprites)
    {
        var s = Layers!;
        s.Line(256);
        bool leftBlank = (Regs[0] & 0x20) != 0;
        int bg = 0, bgShown = 0, pri = 0, priShown = 0, spr = 0, sprShown = 0, holes = 0;
        for (int x = 0; x < 256; x++)
        {
            bool opaque = (_bgBefore[x] & 0x0F) != 0, high = _bgPriority[x];
            bool sprite = sprites > 0 && _spriteHere[x];
            bool visible = !(leftBlank && x < 8);
            bool sprWins = sprite && !high;
            if (opaque)
            {
                if (high) { pri++; if (visible) priShown++; }
                else { bg++; if (visible && !sprWins) bgShown++; }
            }
            if (sprite)
            {
                spr++;
                if (visible && sprWins) sprShown++;
                if (visible) s.Front++;
                if (visible && high) holes++; // under a priority tile: in front by design, so not a hole; the mode log names it
            }
        }
        s.Count(0, bg, bgShown);
        s.Count(1, pri, priShown);
        s.Count(2, spr, sprShown);
        if (holes > 0) s.Mode("BG priority tiles in front of sprites");
        if (leftBlank) s.Mode("left column blanked");
        if ((Regs[0] & 0x40) != 0) s.Mode("top rows not scrolled");
        if ((Regs[0] & 0x80) != 0) s.Mode("right columns not scrolled");
        if ((Regs[0] & 0x08) != 0) s.Mode("sprites shifted left 8");
        if ((Regs[1] & 0x01) != 0) s.Mode("zoomed sprites");
        if ((Regs[1] & 0x02) != 0) s.Mode("8x16 sprites");
        if (ActiveLines > 192) s.Mode(ActiveLines == 224 ? "224-line mode" : "240-line mode");
    }

    void TmsLayerLine(bool text)
    {
        var s = Layers!;
        s.Line(256);
        s.Mode(text ? "TMS text mode" : M2 ? "TMS graphics II" : M3 ? "TMS multicolour" : "TMS graphics I"); // MacDonald's M2 is the data sheet's M3
    }
}
