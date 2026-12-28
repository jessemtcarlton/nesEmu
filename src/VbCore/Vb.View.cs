using NesCore.Systems;

namespace VbCore;

// The layer switches of the VIP (Vip.View.cs).
public sealed partial class Vb : ILayerControl
{
    public IReadOnlyList<string> LayerSwitches => Vip.ViewLayerList;
    public uint OnTopLayers => 8;
    public IReadOnlyList<string> PriorityOptions => Vip.ViewOptionList;

    public LayerView LayerView
    {
        get => Vip.View;
        set => Vip.View = value;
    }
}
