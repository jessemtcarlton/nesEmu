using NesCore.Systems;

namespace AtariCore;

// The layer report of MARIA (Maria.Layers.cs).
public sealed partial class Atari7800 : ILayerStats
{
    public IReadOnlyList<string> LayerNames => Maria.LayerNameList;

    public LayerStats? Layers
    {
        get => Maria.Layers;
        set => Maria.Layers = value;
    }
}
