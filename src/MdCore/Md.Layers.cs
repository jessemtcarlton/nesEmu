using NesCore;
using NesCore.Systems;

namespace MdCore;

// The layer report of the VDP (MdVdp.Layers.cs) and, on a 32X, of the 32X's picture over it.
public sealed partial class Md : ILayerStats
{
    [NonState] readonly byte[] _marsDots = new byte[320];

    public IReadOnlyList<string> LayerNames => MdVdp.LayerNameList;

    public LayerStats? Layers
    {
        get => Vdp.Layers;
        set
        {
            Vdp.Layers = value;
            if (Mars != null) Mars.LayerDots = value != null ? _marsDots : null;
        }
    }

    /// <summary>Reports the line just drawn, with the 32X's dots when its picture was put over it.</summary>
    void ReportLayers()
    {
        var mars = Mars;
        bool composed = mars != null && Vdp.H40 && mars.PictureMode != 0 && mars.LayerDots != null;
        if (composed)
        {
            Vdp.ReportLine(_marsDots, mars!.PictureInFront);
            var s = Vdp.Layers;
            if (s != null)
            {
                s.Mode(mars.PictureMode switch { 1 => "32X packed pixel", 2 => "32X direct colour", _ => "32X run length" });
                if (mars.PictureInFront) s.Mode("32X picture in front (PRI 1)");
            }
        }
        else Vdp.ReportLine(default, false);
    }
}
