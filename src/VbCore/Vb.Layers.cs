using NesCore.Systems;

namespace VbCore;

// The layer report of the VIP (Vip.Layers.cs).
public sealed partial class Vb : ILayerStats
{
    public IReadOnlyList<string> LayerNames => Vip.LayerNameList;

    public LayerStats? Layers
    {
        get => Vip.Layers;
        set => Vip.Layers = value;
    }
}
