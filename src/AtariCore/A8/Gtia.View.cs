using NesCore;
using NesCore.Systems;

namespace AtariCore;

// The layer switches (ILayerControl on Atari8 and Atari5200): the playfield, the players or the missiles left out of the picture,
// or the playfield or the players drawn in front whatever PRIOR says (as PRIOR 4 / PRIOR 1). Applied after the collision
// registers take the pixel, before the priority equations: the collisions stay the chip's.
public sealed partial class Gtia
{
    internal static readonly string[] ViewLayerList = ["playfield", "players", "missiles"];

    [NonState] LayerView _view;
    [NonState] bool _viewEdit;

    internal LayerView View
    {
        get => _view;
        set { _view = value.Within(ViewLayerList.Length, 0, 3); _viewEdit = !_view.IsDefault; }
    }

    void ViewBits(ref int pl, ref int ms, ref byte v, ref bool f0, ref bool f1, ref bool f2, ref bool f3, ref int nib)
    {
        var view = _view;
        if (view.Hides(0)) { v = 0; f0 = f1 = f2 = f3 = false; nib = -1; }
        if (view.Hides(1)) pl = 0;
        if (view.Hides(2)) ms = 0;
    }
}
