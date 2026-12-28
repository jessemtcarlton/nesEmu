using NesCore.Systems;

namespace AtariCore;

// The layer report (ILayerStats on the 5200 and the 400/800/XL/XE): per colour clock of the picture, whether the playfield, a player or a missile is
// there and which the priority logic shows; per line the PRIOR settings in use. A player pixel with PRIOR bit 0 set (players
// over the whole playfield) that the picture shows as playfield is a hole.
public sealed partial class Gtia
{
    internal static readonly string[] LayerNameList = ["playfield", "players", "players (missiles)"];

    [NesCore.NonState] LayerStats? _layers;
    [NesCore.NonState] int _lPf, _lPfShown, _lPl, _lPlShown, _lMs, _lMsShown, _lClocks;

    /// <summary>The layer report being filled, or null (the default) for none; see <see cref="ILayerStats"/>.</summary>
    public LayerStats? Layers
    {
        get => _layers;
        set { _layers = value; _lPf = _lPfShown = _lPl = _lPlShown = _lMs = _lMsShown = _lClocks = 0; }
    }

    void LayerPixel(int pl, int ms, bool pf, int lShown, bool p5)
    {
        var s = _layers!;
        _lClocks++;
        bool pfShown = lShown < 0 ? pf : (lShown & 2) != 0;
        bool plShown = lShown > 0 && (lShown & 1) != 0;
        if (pf) { _lPf++; if (pfShown) _lPfShown++; }
        if (pl != 0)
        {
            _lPl++;
            if (plShown) _lPlShown++;
            if ((Prior & 1) != 0)
            {
                s.Front++;
                if (!plShown && pfShown) s.Holes++;
            }
        }
        if (ms != 0) { _lMs++; if (p5 ? pfShown : plShown) _lMsShown++; }
    }

    /// <summary>The line drawn last is done (called at the next line's start).</summary>
    void LayerLine()
    {
        var s = _layers!;
        if (_lClocks == 0) return;
        s.Line(_lClocks);
        s.Add(0, _lPf, _lPfShown);
        if ((Gractl & 2) != 0 || _lPl > 0) s.Add(1, _lPl, _lPlShown);
        if ((Gractl & 1) != 0 || _lMs > 0) s.Add(2, _lMs, _lMsShown);
        int pri = Prior & 0x0F;
        if (pri != 1) s.Mode(pri switch { 0 => "PRIOR 0 (conflicting priorities)", 2 => "PRIOR 2", 4 => "PRIOR 4 (playfield over players)", 8 => "PRIOR 8", _ => "PRIOR several bits (black where they conflict)" });
        if ((Prior & 0x10) != 0) s.Mode("fifth player");
        if ((Prior & 0x20) != 0) s.Mode("multicolour players");
        if ((Prior >> 6) != 0) s.Mode((Prior >> 6) switch { 1 => "GTIA mode 9", 2 => "GTIA mode 10", _ => "GTIA mode 11" });
        _lPf = _lPfShown = _lPl = _lPlShown = _lMs = _lMsShown = _lClocks = 0;
    }
}
