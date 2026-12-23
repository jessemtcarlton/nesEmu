using NesCore;
using NesCore.Systems;

namespace CommodoreCore;

// The layer report (ILayerStats on the C64): per pixel inside the border, the graphics' foreground pixels and the sprites, which
// the priority logic shows, per line the graphics mode and the sprite settings. The first sprite (by number) decides the
// priority, so a sprite in front of the graphics can be hidden by a lower-numbered sprite behind them where the graphics has a
// foreground pixel: the VIC-II's priority quirk, counted as a hole and named in the mode log.
public sealed partial class VicII
{
    internal static readonly string[] LayerNameList = ["graphics", "sprites", "sprites (behind graphics)"];

    [NonState] LayerStats? _layers;
    [NonState] int _lLine = -1, _lPixels, _lFg, _lFgShown, _lSpr, _lSprShown, _lBehind, _lBehindShown, _lQuirk, _lMode;

    /// <summary>The layer report being filled, or null (the default) for none; see <see cref="ILayerStats"/>. Setting it starts a
    /// new report: the counts of the line the last one ended on are not carried into it (the line is written when the next starts).</summary>
    public LayerStats? Layers
    {
        get => _layers;
        set { _layers = value; _lLine = -1; _lPixels = _lFg = _lFgShown = _lSpr = _lSprShown = _lBehind = _lBehindShown = _lQuirk = _lMode = 0; }
    }

    void LayerPixel(bool fg, int hits, bool firstBehind, int mode)
    {
        if (_mainBorder || _verticalBorder) return;
        if (_line != _lLine) { LayerLineEnd(); _lLine = _line; }
        var s = Layers!;
        _lPixels++;
        _lMode = mode;
        bool sprShown = hits != 0 && !(firstBehind && fg);
        if (fg) { _lFg++; if (!sprShown) _lFgShown++; }
        if (hits != 0)
        {
            if (firstBehind) { _lBehind++; if (sprShown) _lBehindShown++; }
            else { _lSpr++; _lSprShown++; }
            if ((hits & ~_spritePriority) != 0)
            {
                s.Front++;
                if (!sprShown) { s.Holes++; _lQuirk++; } // a front sprite under a lower-numbered sprite that is behind the graphics
            }
        }
    }

    void LayerLineEnd()
    {
        var s = Layers!;
        if (_lPixels > 0)
        {
            s.Line(_lPixels);
            s.Add(0, _lFg, _lFgShown);
            if (_spriteEnable != 0) { s.Add(1, _lSpr, _lSprShown); s.Add(2, _lBehind, _lBehindShown); }
            if (_lMode != 0) s.Mode(_lMode switch { 1 => "multicolour text", 2 => "bitmap", 3 => "multicolour bitmap", 4 => "extended colour text", _ => "invalid mode (black)" });
            if (_lBehind > 0) s.Mode("sprites behind the graphics");
            if (_lQuirk > 0) s.Mode("sprite priority quirk");
            if ((_spriteEnable & _spriteMulticolor) != 0) s.Mode("multicolour sprites");
            if ((_spriteEnable & (_spriteXExpand | _spriteYExpand)) != 0) s.Mode("expanded sprites");
        }
        _lPixels = _lFg = _lFgShown = _lSpr = _lSprShown = _lBehind = _lBehindShown = _lQuirk = 0;
    }
}
