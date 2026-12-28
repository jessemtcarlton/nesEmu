using NesCore.Systems;

namespace AtariCore;

// The layer report of Suzy (Suzy.Layers.cs).
public sealed partial class Lynx : ILayerStats
{
    public IReadOnlyList<string> LayerNames => Suzy.LayerNameList;

    public LayerStats? Layers
    {
        get => Suzy.Layers;
        set => Suzy.Layers = value;
    }
}
