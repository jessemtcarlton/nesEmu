using NesCore.Systems;

namespace SmsCore;

// The layer switches of the VDP (SmsVdp.View.cs). The SG-1000's chip has no tile priority to ignore.
public sealed partial class Sms : ILayerControl
{
    public IReadOnlyList<string> LayerSwitches => SmsVdp.ViewLayerList;
    public uint OnTopLayers => 3;
    public IReadOnlyList<string> PriorityOptions => Vdp.Kind == SmsVdp.Chip.Tms9918 ? Array.Empty<string>() : SmsVdp.ViewOptionList;

    public LayerView LayerView
    {
        get => Vdp.View;
        set => Vdp.View = value.Within(2, PriorityOptions.Count, 3);
    }
}
