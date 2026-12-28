using NesCore;
using NesCore.Systems;

namespace SnesCore;

// The layer switches (ILayerControl on Snes): BG1-BG4 and the sprites (all, or those of one priority) left out of the picture,
// colour math and the windows turned off, a background or the sprites forced in front, and the tile priority bits or mode 1's
// BG3 priority ignored. Applied to the line's mix only (after the layers and the sprites are drawn into the line
// buffers, which are not state): range over and time over, the registers and the timing stay as the console has them.
public sealed partial class SnesPpu
{
    internal static readonly string[] ViewLayerList =
        ["BG1", "BG2", "BG3", "BG4", "OBJ", "OBJ (priority 0)", "OBJ (priority 1)", "OBJ (priority 2)", "OBJ (priority 3)", "colour math", "windows"];
    internal static readonly string[] ViewOptionList = ["ignore BG tile priority", "ignore mode 1 BG3 priority"];
    /// <summary>The layers that can be put in front: BG1-BG4 and the sprites (all priorities).</summary>
    internal const uint ViewTopMask = 0x1F;

    [NonState] LayerView _view;
    [NonState] bool _viewEdit;
    /// <summary>The mode's z order with the view's background in front (<see cref="ViewLine"/>).</summary>
    [NonState] readonly byte[] _viewZ = new byte[8];

    internal LayerView View
    {
        get => _view;
        set { _view = value.Within(ViewLayerList.Length, ViewOptionList.Length, ViewTopMask); _viewEdit = !_view.IsDefault; }
    }

    /// <summary>The line's mix as the view has it: hidden backgrounds leave <paramref name="drawn"/>, hidden sprites leave the
    /// sprite line, and the registers the mix reads are changed in its locals only.</summary>
    void ViewLine(int bgWidth, ref int drawn, ref byte[] z, ref bool bg3Top, ref int tmw, ref int tsw, ref int adSub, ref int wSel)
    {
        var v = _view;
        drawn &= ~(int)(v.Hidden & 0x0F);
        uint objHidden = v.Hides(4) ? 0x0F : v.Hidden >> 5 & 0x0F;
        if (objHidden == 0x0F) drawn &= ~0x10;
        else if (objHidden != 0)
            for (int x = 0; x < 256; x++)
                if ((objHidden >> _objPrio[x] & 1) != 0) _objColor[x] = 0;
        if (v.OnTop == 4)
            for (int x = 0; x < 256; x++)
                if (_objColor[x] != 0) _objPrio[x] = 3;
        if (v.Has(0))
            for (int bg = 0; bg < 4; bg++)
                if ((drawn >> bg & 1) != 0) Array.Clear(_bgPrio[bg], 0, bgWidth);
        if (v.OnTop == 4 || v.Has(1)) bg3Top = false; // BG3's raised priority would stay in front of the sprites
        if (v.Hides(9)) adSub &= ~0x3F; // no layer takes part in colour math
        if (v.Hides(10))
        {
            tmw = tsw = 0;
            int black = wSel >> 6, region = wSel >> 4 & 3;
            if (black is 1 or 2) wSel &= ~0xC0; // clipping to black only inside / outside the colour window: never
            if (region is 1 or 2) wSel &= ~0x30; // colour math only inside / outside the colour window: everywhere
        }
        if (v.OnTop is >= 0 and < 4)
        {
            Array.Copy(z, _viewZ, 8);
            _viewZ[v.OnTop * 2] = 14;
            _viewZ[v.OnTop * 2 + 1] = 14; // above the sprites (12) and mode 1's BG3 on top (13)
            z = _viewZ;
            bg3Top = bg3Top && v.OnTop == 2;
        }
    }
}
