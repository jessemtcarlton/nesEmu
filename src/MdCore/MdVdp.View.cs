using NesCore;
using NesCore.Systems;

namespace MdCore;

// The layer switches (ILayerControl on Md): plane A, plane B, the window and the sprites (all, or those of one priority) left out
// of the picture, shadow / highlight turned off, one layer forced in front, the priority bits ignored or plane B put in front of
// plane A. Applied to the line buffers after the planes and the sprites are drawn (they are not state), so the sprite limits, the
// overflow and collision flags and the timing stay as the console has them.
public sealed partial class MdVdp
{
    internal static readonly string[] ViewLayerList =
        ["plane A", "plane B", "window", "sprites", "sprites (low priority)", "sprites (high priority)", "shadow / highlight"];
    internal static readonly string[] ViewOptionList = ["ignore priority bits", "plane B in front of plane A"];
    /// <summary>The layers that can be put in front: plane A, plane B, the window, the sprites.</summary>
    internal const uint ViewTopMask = 0x0F;

    [NonState] LayerView _view;
    [NonState] bool _viewEdit;

    /// <summary>The view (the Mega Drive's part of <see cref="Md.LayerView"/>: layers 0-6, options 0-1).</summary>
    internal LayerView View
    {
        get => _view;
        set { _view = value.Within(ViewLayerList.Length, ViewOptionList.Length, ViewTopMask); _viewEdit = !_view.IsDefault; }
    }

    void ViewLine(int width, int wx0, int wx1, ref bool sh)
    {
        var v = _view;
        byte[] a = _lineA, b = _lineB, s = _lineS;
        bool hideA = v.Hides(0), hideW = v.Hides(2);
        if (hideA || hideW)
            for (int x = 0; x < width; x++)
                if (x >= wx0 && x < wx1 ? hideW : hideA) a[x] &= 0x40; // the priority bit stays: it still decides shadow / highlight
        if (v.Hides(1)) for (int x = 0; x < width; x++) b[x] &= 0x40;
        if (v.Hides(3)) Array.Clear(s, 0, width);
        else if (v.Hides(4) || v.Hides(5))
            for (int x = 0; x < width; x++)
                if (v.Hides((s[x] & 0x40) != 0 ? 5 : 4)) s[x] = 0;
        if (v.Hides(6)) sh = false;
        if (v.Has(0))
            for (int x = 0; x < width; x++) { a[x] &= 0xBF; b[x] &= 0xBF; s[x] &= 0xBF; }
        if (v.Has(1))
            for (int x = 0; x < width; x++) (a[x], b[x]) = (b[x], a[x]);
        int top = v.OnTop;
        if (top < 0) return;
        for (int x = 0; x < width; x++)
        {
            bool inWin = x >= wx0 && x < wx1;
            if (top == 3) { if ((s[x] & 0x0F) != 0) s[x] |= 0x40; continue; }
            s[x] &= 0xBF;
            bool aTop = top == 0 ? !inWin : top == 2 && inWin;
            a[x] = (byte)(aTop && (a[x] & 0x0F) != 0 ? a[x] | 0x40 : a[x] & 0xBF);
            b[x] = (byte)(top == 1 && (b[x] & 0x0F) != 0 ? b[x] | 0x40 : b[x] & 0xBF);
        }
    }
}
