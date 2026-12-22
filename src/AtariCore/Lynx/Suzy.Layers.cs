using NesCore;
using NesCore.Systems;

namespace AtariCore;

// The layer report (ILayerStats on the Lynx): Suzy paints sprites into the frame buffer one over another, so per frame the
// report counts the pixels each kind of sprite painted (background types 0-1, the other types 2-5 and 7, XOR type 6) and which
// kind's pixels are left in the buffers drawn this frame. Painted pixels have no priority: there are no holes. The mode log
// names the sprite types, stretching and tilting.
public sealed partial class Suzy
{
    internal static readonly string[] LayerNameList = ["background (background-type sprites)", "sprites", "sprites (XOR)"];
    const int Width = 160, Lines = 102;

    [NonState] LayerStats? _layers;
    /// <summary>While the report is on: per pixel of the buffer being drawn, the kind of sprite that painted it last (+1).</summary>
    [NonState] byte[]? _owner, _ownerBuffer;
    [NonState] readonly int[] _lDrawn = new int[3];
    [NonState] int _lTypes, _lSprites, _lStretch;

    /// <summary>The layer report being filled, or null (the default) for none; see <see cref="ILayerStats"/>.</summary>
    public LayerStats? Layers
    {
        get => _layers;
        set
        {
            _layers = value;
            _owner = value != null ? _ownerBuffer ??= new byte[Width * Lines] : null;
            if (_owner != null) Array.Clear(_owner);
        }
    }

    static int KindOf(int type) => type is 0 or 1 ? 0 : type == 6 ? 2 : 1;

    void SpriteStarted(int type)
    {
        _lTypes |= 1 << type;
        _lSprites++;
        if (Stretch != 0 || Tilt != 0) _lStretch++;
    }

    void Own(int x, int y, int type)
    {
        int k = KindOf(type);
        _lDrawn[k]++;
        _owner![y * Width + x] = (byte)(k + 1);
    }

    /// <summary>The frame is over: what each kind of sprite left in the buffer.</summary>
    internal void LayerFrame()
    {
        var s = _layers!;
        var own = _owner!;
        if (_lSprites == 0) return; // nothing drawn this frame: a frame without a report
        for (int y = 0; y < Lines; y++) s.Line(Width);
        Span<int> shown = stackalloc int[3];
        shown.Clear();
        foreach (byte o in own) if (o != 0) shown[o - 1]++;
        bool bg = (_lTypes & 3) != 0, xor = (_lTypes & 0x40) != 0, other = (_lTypes & ~0x43) != 0;
        if (bg) s.Add(0, _lDrawn[0], shown[0]);
        if (other) s.Add(1, _lDrawn[1], shown[1]);
        if (xor) s.Add(2, _lDrawn[2], shown[2]);
        if ((_lTypes & 1) != 0) s.Mode("type 0 background shadow sprites", Lines);
        if ((_lTypes & 2) != 0) s.Mode("type 1 background non-collide sprites", Lines);
        if ((_lTypes & 4) != 0) s.Mode("type 2 boundary shadow sprites", Lines);
        if ((_lTypes & 8) != 0) s.Mode("type 3 boundary sprites", Lines);
        if ((_lTypes & 0x20) != 0) s.Mode("type 5 non-collide sprites", Lines);
        if (xor) s.Mode("type 6 XOR sprites", Lines);
        if ((_lTypes & 0x80) != 0) s.Mode("type 7 shadow sprites", Lines);
        if (_lStretch > 0) s.Mode("stretched / tilted sprites", Lines);
        Array.Clear(own);
        Array.Clear(_lDrawn);
        _lTypes = _lSprites = _lStretch = 0;
    }
}
