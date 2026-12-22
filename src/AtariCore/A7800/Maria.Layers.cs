using NesCore;
using NesCore.Systems;

namespace AtariCore;

// The layer report (ILayerStats on the 7800): MARIA paints a line's display list objects over each other in the line buffer, so
// per line the report counts the opaque pixels each kind of object painted (direct graphics, character graphics) and which
// kind's pixels are left at the end. Objects have no priority of their own: there are no holes. The mode log names the
// graphics modes, kangaroo mode, holey DMA, wide characters and colour kill.
public sealed partial class Maria
{
    internal static readonly string[] LayerNameList = ["objects (direct)", "objects (characters)"];

    [NonState] LayerStats? _layers;
    /// <summary>While the report is on: per dot of the line buffer, the kind of object that painted it last (+1; 0 = background).</summary>
    [NonState] byte[]? _owner, _ownerBuffer;
    [NonState] int _lKind, _lDirect, _lChar;
    [NonState] bool _lHoley;

    /// <summary>The layer report being filled, or null (the default) for none; see <see cref="ILayerStats"/>.</summary>
    public LayerStats? Layers
    {
        get => _layers;
        set { _layers = value; _owner = value != null ? _ownerBuffer ??= new byte[Width] : null; }
    }

    void LayerLineStart()
    {
        Array.Clear(_owner!);
        _lDirect = _lChar = 0;
        _lHoley = ZoneH16 || ZoneH8;
    }

    void Own(int x, int n, byte v)
    {
        var own = _owner!;
        for (int i = 0; i < n; i++) own[x + i] = v == 0 ? (byte)0 : (byte)(_lKind + 1);
        if (v == 0) return;
        if (_lKind == 0) _lDirect += n; else _lChar += n;
    }

    void LayerLineEnd()
    {
        var s = _layers!;
        if (!DmaOn) return;
        s.Line(Width);
        int direct = 0, chars = 0;
        foreach (byte o in _owner!) { if (o == 1) direct++; else if (o == 2) chars++; }
        s.Count(0, _lDirect, direct);
        s.Count(1, _lChar, chars);
        s.Mode(ReadMode switch { 0 => "160A / 160B", 2 => "320B / 320D", 3 => "320A / 320C", _ => "read mode 1 (undefined)" });
        if (Kangaroo) s.Mode("kangaroo mode");
        if (_lHoley) s.Mode("holey DMA");
        if (WideChars) s.Mode("two-byte characters");
        if (ColourKill) s.Mode("colour kill");
    }
}
