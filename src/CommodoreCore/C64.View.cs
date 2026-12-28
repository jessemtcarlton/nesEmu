using NesCore.Systems;

namespace CommodoreCore;

// The layer switches of the video chip (VicII.View.cs).
public sealed partial class C64 : ILayerControl
{
    public IReadOnlyList<string> LayerSwitches => VicII.ViewLayerList;
    public uint OnTopLayers => 3;
    public IReadOnlyList<string> PriorityOptions => Array.Empty<string>();

    public LayerView LayerView
    {
        get => Vic.View;
        set => Vic.View = value;
    }
}
