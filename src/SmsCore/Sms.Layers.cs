using NesCore.Systems;

namespace SmsCore;

// The layer report of the VDP (SmsVdp.Layers.cs).
public sealed partial class Sms : ILayerStats
{
    public IReadOnlyList<string> LayerNames => SmsVdp.LayerNameList;

    public LayerStats? Layers
    {
        get => Vdp.Layers;
        set => Vdp.Layers = value;
    }
}
