using NesCore;
using NesCore.Systems;

namespace CommodoreCore;

// The layer switches (ILayerControl on C64): the graphics (text or bitmap) or the sprites left out of the picture, or one of them
// drawn in front of the other whatever the sprite priority register says. Applied to the pixel's colour after the sprite-sprite
// and sprite-data collisions are taken, so the collision registers and interrupts stay the chip's.
public sealed partial class VicII
{
    internal static readonly string[] ViewLayerList = ["graphics", "sprites"];

    [NonState] LayerView _view;
    [NonState] bool _viewEdit;

    internal LayerView View
    {
        get => _view;
        set { _view = value.Within(ViewLayerList.Length, 0, 3); _viewEdit = !_view.IsDefault; }
    }

    /// <summary>The pixel's colour as the view mixes it: <paramref name="gColor"/> the graphics' colour, <paramref name="sColor"/>
    /// the front sprite's (-1 none), <paramref name="behind"/> its priority bit, <paramref name="fg"/> a foreground graphics pixel.</summary>
    int ViewPixel(int gColor, int sColor, bool behind, bool fg)
    {
        var v = _view;
        if (v.Hides(0)) { gColor = _colors[1]; fg = false; }
        if (sColor < 0 || v.Hides(1)) return gColor;
        if (v.OnTop == 0) behind = true;
        else if (v.OnTop == 1) behind = false;
        return behind && fg ? gColor : sColor;
    }
}
