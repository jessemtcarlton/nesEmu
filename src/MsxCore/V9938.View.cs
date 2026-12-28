using NesCore;
using NesCore.Systems;

namespace MsxCore;

// The layer switches (ILayerControl on Msx with this chip): the background or the sprites left out of the picture, or the
// background drawn in front of the sprites. The sprites are still looked up for their collision and fifth / ninth sprite flags;
// only the line written changes.
public sealed partial class V9938
{
    public static readonly string[] ViewLayerList = ["BG", "sprites"];

    [NonState] LayerView _view;
    [NonState] bool _viewEdit;
    [NonState] readonly uint[] _viewLine = new uint[512];

    /// <summary>The view drawn with (<see cref="ILayerControl.LayerView"/>).</summary>
    public LayerView View
    {
        get => _view;
        set { _view = value.Within(ViewLayerList.Length, 0, 3); _viewEdit = !_view.IsDefault; }
    }

    void ViewText(Span<uint> o, bool wide)
    {
        if (_view.Hides(0)) o[..(wide ? 512 : 256)].Fill(Backdrop);
    }

    /// <summary>The line's sprites put over the background as the view has it (instead of <see cref="DrawSprites"/> alone).</summary>
    void ViewLine(Span<uint> o, bool wide, bool any, ScreenMode mode)
    {
        var v = _view;
        int n = wide ? 512 : 256;
        uint backdrop = Backdrop;
        if (v.Hides(0)) o[..n].Fill(backdrop);
        if (!any || v.Hides(1)) return;
        bool bgTop = v.OnTop == 0;
        if (bgTop) o[..n].CopyTo(_viewLine);
        DrawSprites(o, mode);
        if (bgTop)
            for (int x = 0; x < n; x++)
                if (_viewLine[x] != backdrop) o[x] = _viewLine[x];
    }
}
