using System.Numerics;
using NesCore;
using NesCore.Systems;

namespace CommodoreCore;

// The layer report (ILayerStats on the VIC-20): the 6560 / 6561 has one layer, the characters, drawn over the background with no
// priority to get wrong; the report counts their foreground pixels per line (for the layer-missing check) and names the
// character modes in use.
public sealed partial class Vic6560
{
    internal static readonly string[] LayerNameList = ["characters"];

    [NonState] LayerStats? _layers;
    [NonState] int _lLine = -1, _lPixels, _lFg, _lMulti;

    /// <summary>The layer report being filled, or null (the default) for none; see <see cref="ILayerStats"/>. Setting it starts a
    /// new report: the counts of the line the last one ended on are not carried into it (the line is written when the next starts).</summary>
    public LayerStats? Layers
    {
        get => _layers;
        set { _layers = value; _lLine = -1; _lPixels = _lFg = _lMulti = 0; }
    }

    void LayerCell(byte pattern)
    {
        if (Line != _lLine) { LayerLineEnd(); _lLine = Line; }
        _lPixels += 8;
        if ((_color & 8) == 0) _lFg += (Regs[15] & 8) != 0 ? BitOperations.PopCount(pattern) : 8 - BitOperations.PopCount(pattern);
        else
        {
            _lMulti++;
            for (int i = 0; i < 8; i += 2) if (((pattern << i) >> 6 & 3) != 0) _lFg += 2;
        }
    }

    void LayerLineEnd()
    {
        var s = Layers!;
        if (_lPixels > 0)
        {
            s.Line(_lPixels);
            s.Count(0, _lFg, _lFg);
            if (_lMulti > 0) s.Mode("multicolour characters");
            if ((Regs[3] & 1) != 0) s.Mode("8x16 characters");
            if ((Regs[15] & 8) == 0) s.Mode("inverted colours");
        }
        _lPixels = _lFg = _lMulti = 0;
    }
}
