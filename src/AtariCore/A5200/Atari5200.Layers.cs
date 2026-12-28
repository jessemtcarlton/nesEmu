using NesCore.Systems;

namespace AtariCore;

// The layer report of the GTIA (Gtia.Layers.cs).
public sealed partial class Atari5200 : ILayerStats
{
    public IReadOnlyList<string> LayerNames => Gtia.LayerNameList;

    public LayerStats? Layers
    {
        get => Gtia.Layers;
        set => Gtia.Layers = value;
    }
}
