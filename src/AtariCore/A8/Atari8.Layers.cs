using NesCore.Systems;

namespace AtariCore;

// The layer report of the GTIA (Gtia.Layers.cs), as on the 5200.
public sealed partial class Atari8 : ILayerStats
{
    public IReadOnlyList<string> LayerNames => Gtia.LayerNameList;

    public LayerStats? Layers
    {
        get => Gtia.Layers;
        set => Gtia.Layers = value;
    }
}
