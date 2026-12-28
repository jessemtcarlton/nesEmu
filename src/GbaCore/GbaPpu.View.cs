using NesCore;
using NesCore.Systems;

namespace GbaCore;

// The layer switches (ILayerControl on Gba): BG0-BG3 and the objects (all, or those of one priority) left out of the picture, the windows and
// blending turned off, a layer drawn in front of all others, and the backgrounds ordered by number instead of their priority.
// Applied to the line's mix only (the line buffers are not state): the object time limit, the OBJ window, the registers and the
// timing stay as the console has them.
public sealed partial class GbaPpu
{
    internal static readonly string[] ViewLayerList =
        ["BG0", "BG1", "BG2", "BG3", "OBJ", "OBJ (priority 0)", "OBJ (priority 1)", "OBJ (priority 2)", "OBJ (priority 3)", "windows", "blending"];
    internal static readonly string[] ViewOptionList = ["BG order by number (ignore BG priority)"];
    /// <summary>The layers that can be put in front: BG0-BG3 and the objects (all priorities).</summary>
    internal const uint ViewTopMask = 0x1F;

    [NonState] LayerView _view;
    [NonState] bool _viewEdit;
    /// <summary>Each background's priority as the line's mix uses it (BGxCNT bits 0-1, or the view's).</summary>
    [NonState] readonly int[] _bgP = new int[4];

    internal LayerView View
    {
        get => _view;
        set { _view = value.Within(ViewLayerList.Length, ViewOptionList.Length, ViewTopMask); _viewEdit = !_view.IsDefault; }
    }

    void ViewLine(ref int bgEnable, ref bool objOn)
    {
        var v = _view;
        bgEnable &= ~(int)(v.Hidden & 0x0F);
        uint objHidden = v.Hides(4) ? 0x0F : v.Hidden >> 5 & 0x0F;
        if (objHidden == 0x0F) objOn = false;
        else if (objHidden != 0)
            for (int x = 0; x < 240; x++)
                if (_objColor[x] != Clear && (objHidden >> _objPrio[x] & 1) != 0) _objColor[x] = Clear;
        if (v.Hides(9)) Array.Fill(_winMask, (byte)0x3F);
        if (v.Hides(10)) for (int x = 0; x < 240; x++) _winMask[x] &= 0x1F; // no colour effect anywhere
        if (v.Has(0)) Array.Clear(_bgP);
    }

    /// <summary>The view's layer on top: drawn over the mixed line wherever it has a pixel the window lets through.</summary>
    void ViewTop(Span<uint> dst, int bgEnable, bool objOn)
    {
        int top = _view.OnTop;
        var rgb = _rgb;
        if (top == 4)
        {
            if (!objOn) return;
            for (int x = 0; x < 240; x++)
                if ((_winMask[x] & 0x10) != 0 && _objColor[x] != Clear) dst[x] = rgb[_objColor[x] & 0x7FFF];
            return;
        }
        if ((bgEnable >> top & 1) == 0) return;
        var line = _bgLine[top];
        for (int x = 0; x < 240; x++)
            if ((_winMask[x] >> top & 1) != 0 && line[x] != Clear) dst[x] = rgb[line[x] & 0x7FFF];
    }
}
