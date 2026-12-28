using NesCore;
using NesCore.Systems;

namespace PceCore;

// The layer switches (ILayerControl on Pce): each VDC's background or sprites left out of the picture, one of them drawn in front
// whatever the sprites' priority bit says, and on the SuperGrafx one VDC drawn in front of the other whatever the HuC6202's
// priority setting says. Applied where each VDC picks its pixel and where the HuC6202 picks between them: the sprites are
// still fetched and still collide, and the flags, interrupts and timing stay the chips'.
public sealed partial class Pce : ILayerControl
{
    static readonly string[] PceLayerList = ["BG", "sprites"];
    static readonly string[] SgxLayerList = ["VDC 1 BG", "VDC 1 sprites", "VDC 2 BG", "VDC 2 sprites"];
    static readonly string[] SgxOptionList = ["VDC 2 in front of VDC 1"];

    [NonState] LayerView _view;
    /// <summary>The VDC the view puts in front on the SuperGrafx: 0 the HuC6202's choice, 1 VDC 1, 2 VDC 2.</summary>
    [NonState] int _viewVpc;

    public IReadOnlyList<string> LayerSwitches => SuperGrafx ? SgxLayerList : PceLayerList;
    public uint OnTopLayers => SuperGrafx ? 0x0Fu : 3u;
    public IReadOnlyList<string> PriorityOptions => SuperGrafx ? SgxOptionList : Array.Empty<string>();

    public LayerView LayerView
    {
        get => _view;
        set
        {
            var v = _view = value.Within(LayerSwitches.Count, PriorityOptions.Count, OnTopLayers);
            ViewVdc(Vdc1, v.Hides(0), v.Hides(1), v.OnTop is 0 or 1 ? v.OnTop : -1);
            ViewVdc(Vdc2, v.Hides(2), v.Hides(3), v.OnTop is 2 or 3 ? v.OnTop - 2 : -1);
            _viewVpc = v.OnTop is 0 or 1 ? 1 : v.OnTop is 2 or 3 || v.Has(0) ? 2 : 0;
        }
    }

    static void ViewVdc(Vdc vdc, bool hideBg, bool hideSprites, int top)
    {
        vdc.ViewHideBg = hideBg;
        vdc.ViewHideSprites = hideSprites;
        vdc.ViewOnTop = top;
        vdc.ViewEdit = hideBg || hideSprites || top >= 0;
    }

    /// <summary><see cref="MixVpc"/> with VDC <paramref name="front"/> (1 or 2) in front wherever it has an opaque pixel the
    /// window setting shows.</summary>
    static int ViewMixVpc(int c1, int c2, int setting, int front)
    {
        if (c1 == Vdc.Overscan && c2 == Vdc.Overscan) return 0x100;
        bool o1 = (setting & 1) != 0 && c1 != Vdc.Overscan && (c1 & 0xF) != 0;
        bool o2 = (setting & 2) != 0 && c2 != Vdc.Overscan && (c2 & 0xF) != 0;
        int pick = front == 2 ? (o2 ? 2 : o1 ? 1 : 0) : (o1 ? 1 : o2 ? 2 : 0);
        return pick == 1 ? c1 & 0x1FF : pick == 2 ? c2 & 0x1FF : 0;
    }
}
