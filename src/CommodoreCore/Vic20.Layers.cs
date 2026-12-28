using NesCore.Systems;

namespace CommodoreCore;

// The layer report of the video chip (Vic6560.Layers.cs).
public sealed partial class Vic20 : ILayerStats
{
    public IReadOnlyList<string> LayerNames => Vic6560.LayerNameList;

    public LayerStats? Layers
    {
        get => Vic.Layers;
        set => Vic.Layers = value;
    }
}
