using NesCore;
using NesCore.Systems;

namespace SmsCore;

// The layer switches (ILayerControl on Sms, and on the MSX with this chip): the background or the sprites left out of the
// picture, one of them drawn in front of the other, and mode 4's tile priority bit ignored. The sprites are still drawn into
// the line for their collision flag; a hidden layer's pixels are put back afterwards, so the flags and the timing stay the chip's.
public sealed partial class SmsVdp
{
    public static readonly string[] ViewLayerList = ["BG", "sprites"];
    public static readonly string[] ViewOptionList = ["ignore BG tile priority"];

    [NonState] LayerView _view;
    [NonState] bool _viewEdit;
    [NonState] readonly byte[] _viewBg = new byte[256];
    [NonState] readonly uint[] _viewLine = new uint[256];

    /// <summary>The view drawn with (<see cref="ILayerControl.LayerView"/>).</summary>
    public LayerView View
    {
        get => _view;
        set { _view = value.Within(ViewLayerList.Length, ViewOptionList.Length, 3); _viewEdit = !_view.IsDefault; }
    }

    /// <summary>Mode 4, between the background and the sprites: a hidden background shows the backdrop; the priority tiles as the
    /// view has them; the line kept for the sprites to be taken out again.</summary>
    void ViewMode4Before(int backdrop)
    {
        var v = _view;
        if (v.Hides(0)) { Array.Fill(_bg, (byte)backdrop); Array.Clear(_bgPriority); }
        if (v.OnTop == 1 || v.Has(0)) Array.Clear(_bgPriority);
        else if (v.OnTop == 0) for (int x = 0; x < 256; x++) _bgPriority[x] = (_bg[x] & 0x0F) != 0;
        if (v.Hides(1)) Array.Copy(_bg, _viewBg, 256);
    }

    void ViewMode4After()
    {
        if (_view.Hides(1)) Array.Copy(_viewBg, _bg, 256);
    }

    /// <summary>The TMS modes, between the background and the sprites (drawn straight into the picture).</summary>
    void ViewTmsBefore(Span<uint> dst, uint backdrop)
    {
        if (_view.Hides(0)) dst.Fill(backdrop);
        dst.CopyTo(_viewLine);
    }

    void ViewTmsAfter(Span<uint> dst, uint backdrop)
    {
        var v = _view;
        if (v.Hides(1)) { _viewLine.AsSpan(0, dst.Length).CopyTo(dst); return; }
        if (v.OnTop == 0)
            for (int x = 0; x < dst.Length; x++)
                if (_viewLine[x] != backdrop) dst[x] = _viewLine[x];
    }
}
