using NesCore.Systems;

namespace NesCore;

// The layer switches (ILayerControl on Nes): the background or the sprites left out of the picture, or one of them drawn in front
// of the other whatever the sprites' priority bit says. Applied after the sprite 0 hit test and the sprite evaluation, at the
// pixel's mix, so the game sees the real console; only the colour written changes.
public sealed partial class Ppu
{
    /// <summary>The layers of the switches: background, sprites.</summary>
    internal static readonly string[] ViewLayerList = ["BG", "sprites"];

    /// <summary>The view drawn with (<see cref="ILayerControl.LayerView"/>); the default is the console's picture.</summary>
    [NonState] LayerView _view;
    /// <summary>The view is not the default: <see cref="DrawPixel"/> calls <see cref="ViewPixel"/>.</summary>
    [NonState] bool _viewEdit;

    internal LayerView View
    {
        get => _view;
        set { _view = value.Within(2, 0, 3); _viewEdit = !_view.IsDefault; }
    }

    /// <summary>The pixel's background and sprite as the view mixes them: a hidden layer is transparent; a layer on top wins.</summary>
    void ViewPixel(ref int bgPix, ref int sprPix, ref int sprAttr)
    {
        var v = _view;
        if (v.Hides(0)) bgPix = 0;
        if (v.Hides(1)) sprPix = 0;
        if (v.OnTop == 0 && bgPix != 0) sprPix = 0;
        else if (v.OnTop == 1) sprAttr &= ~0x20;
    }
}
