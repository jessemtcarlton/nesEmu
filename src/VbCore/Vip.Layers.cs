using NesCore;
using NesCore.Systems;

namespace VbCore;

// The layer report (ILayerStats on Vb): the VIP paints worlds 31 down to 0 over each other, so per pixel of each group of 8 rows
// (both eyes) the report counts what each kind of world painted and which kind's pixel is left at the end. Worlds have no
// sprite priority of their own, so there are no holes; the mode log names the world kinds and the overplane character.
public sealed partial class Vip
{
    internal static readonly string[] LayerNameList = ["worlds (normal)", "worlds (H-bias)", "worlds (affine)", "objects"];

    /// <summary>The layer report being filled, or null (the default) for none; see <see cref="ILayerStats"/>.</summary>
    public LayerStats? Layers
    {
        get => _layers;
        set { _layers = value; _owner = value != null ? _ownerBuffer ??= new byte[Width * 8] : null; }
    }
    [NonState] LayerStats? _layers;
    /// <summary>While the report is on: per pixel of the strip, the kind of world that painted it last (+1; 0 = background colour).</summary>
    [NonState] byte[]? _owner, _ownerBuffer;
    [NonState] int _layerId, _layerOn, _overUsed;
    [NonState] readonly int[] _lDrawn = new int[4];

    void SetLayer(int id)
    {
        _layerId = id;
        _layerOn |= 1 << id;
        if (id < 3 && _overOn) _overUsed++;
    }

    void Own(int i)
    {
        _owner![i] = (byte)(_layerId + 1);
        _lDrawn[_layerId]++;
    }

    void LayerGroupStart()
    {
        if (_owner == null) return;
        Array.Clear(_owner);
        Array.Clear(_lDrawn);
        _layerOn = 0;
        _overUsed = 0;
    }

    void LayerGroupEnd(int y0)
    {
        var s = _layers!;
        var own = _owner!;
        int rows = Math.Min(8, Height - y0);
        for (int r = 0; r < rows; r++) s.Line(Width);
        Span<int> shown = stackalloc int[4];
        shown.Clear();
        for (int i = 0; i < rows * Width; i++) if (own[i] != 0) shown[own[i] - 1]++;
        for (int l = 0; l < 4; l++) if ((_layerOn >> l & 1) != 0) s.Add(l, _lDrawn[l], shown[l]);
        if ((_layerOn & 2) != 0) s.Mode("H-bias world", rows);
        if ((_layerOn & 4) != 0) s.Mode("affine world", rows);
        if (_overUsed > 0) s.Mode("overplane character", rows);
    }
}
