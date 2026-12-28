using NesCore;
using NesCore.Systems;

namespace AtariCore;

// The layer switches (ILayerControl on Atari2600): the playfield, the ball, each player and each missile left out of the picture,
// and one of them drawn in front of the others whatever CTRLPF's priority bit says. Applied to the pixel's colour after the
// collision latches take it, so the collisions stay the chip's.
public sealed partial class Tia
{
    internal static readonly string[] ViewLayerList = ["playfield", "ball", "player 0", "player 1", "missile 0", "missile 1"];

    [NonState] LayerView _view;
    [NonState] bool _viewEdit;

    internal LayerView View
    {
        get => _view;
        set { _view = value.Within(ViewLayerList.Length, 0, 0x3F); _viewEdit = !_view.IsDefault; }
    }

    byte ViewColour(int x, bool p0, bool p1, bool m0, bool m1, bool bl, bool pf)
    {
        var v = _view;
        pf &= !v.Hides(0); bl &= !v.Hides(1); p0 &= !v.Hides(2); p1 &= !v.Hides(3); m0 &= !v.Hides(4); m1 &= !v.Hides(5);
        bool priority = (Ctrlpf & 4) != 0;
        byte pfColour = (Ctrlpf & 2) != 0 && !priority ? (x < 80 ? Colup0 : Colup1) : Colupf;
        switch (v.OnTop)
        {
            case 0: if (pf) return pfColour; priority = true; break;
            case 1: if (bl) return Colupf; priority = true; break;
            case 2: if (p0) return Colup0; priority = false; break;
            case 3: if (p1) return Colup1; priority = false; break;
            case 4: if (m0) return Colup0; priority = false; break;
            case 5: if (m1) return Colup1; priority = false; break;
        }
        if (priority) return pf ? pfColour : bl ? Colupf : p0 || m0 ? Colup0 : p1 || m1 ? Colup1 : Colubk;
        return p0 || m0 ? Colup0 : p1 || m1 ? Colup1 : pf ? pfColour : bl ? Colupf : Colubk;
    }
}
