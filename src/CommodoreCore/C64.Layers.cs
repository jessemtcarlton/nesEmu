using NesCore.Systems;

namespace CommodoreCore;

// The layer report of the video chip (VicII.Layers.cs).
public sealed partial class C64 : ILayerStats
{
    public IReadOnlyList<string> LayerNames => VicII.LayerNameList;

    public LayerStats? Layers
    {
        get => Vic.Layers;
        set => Vic.Layers = value;
    }
}
