using NesCore.Systems;

namespace NesCore;

// The layer report (ILayerStats on Nes): per pixel what the background and the sprites drew and which reached the screen, per
// line the layers switched on and the modes. A front-priority sprite pixel the screen shows as background is the sprite
// priority quirk (a behind-background sprite earlier in OAM covers it, Super Mario Bros. 3's mushroom in the block): counted
// among the front pixels and logged as the mode "sprite priority quirk", not as a hole: it is the hardware's behaviour, as
// the SMS / Game Gear priority tiles and the Game Boy Color's are, and the mode log lists the games that rely on it.
public sealed partial class Ppu
{
    /// <summary>The layers of <see cref="Layers"/>: background, sprites in front of it, sprites behind it.</summary>
    internal static readonly string[] LayerNameList = ["BG", "sprites", "sprites (behind BG)"];

    /// <summary>The layer report being filled, or null (the default) for none; see <see cref="ILayerStats"/>.</summary>
    [NonState] public LayerStats? Layers;
    [NonState] int _lBg, _lBgShown, _lFront, _lFrontShown, _lBack, _lBackShown, _lQuirk;

    void LayerPixel(int bgPix, int sprPix, int sprAttr, bool frontUnder)
    {
        bool behind = (sprAttr & 0x20) != 0;
        bool sprShown = sprPix != 0 && (bgPix == 0 || !behind);
        if (bgPix != 0) { _lBg++; if (!sprShown) _lBgShown++; }
        if (sprPix != 0)
        {
            if (behind) { _lBack++; if (sprShown) _lBackShown++; }
            else { _lFront++; _lFrontShown++; }
        }
        var s = Layers!;
        if (sprPix != 0 && !behind) s.Front++;
        else if (frontUnder)
        {
            _lFront++;
            s.Front++;
            if (bgPix != 0) _lQuirk++;
        }
    }

    void LayerLine()
    {
        var s = Layers!;
        int mask = Mask;
        if (!_rend1 && (V & 0x3F00) == 0x3F00) { ResetLayerLine(); return; } // forced blanking showing a palette entry: no layers
        s.Line(Width);
        if ((mask & 8) != 0) s.Add(0, _lBg, _lBgShown);
        if ((mask & 0x10) != 0) { s.Add(1, _lFront, _lFrontShown); s.Add(2, _lBack, _lBackShown); }
        if (_lQuirk > 0) s.Mode("sprite priority quirk");
        if ((mask & 0x18) != 0)
        {
            if ((Ctrl & 0x20) != 0 && (mask & 0x10) != 0) s.Mode("8x16 sprites");
            if ((mask & 6) != 6) s.Mode("left 8 pixels hidden");
            if ((mask & 1) != 0) s.Mode("greyscale");
            if ((mask & 0xE0) != 0) s.Mode("colour emphasis");
            if ((mask & 0x18) == 0x10) s.Mode("sprites without BG");
        }
        ResetLayerLine();
    }

    void ResetLayerLine() => _lBg = _lBgShown = _lFront = _lFrontShown = _lBack = _lBackShown = _lQuirk = 0;
}
