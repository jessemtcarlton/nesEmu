using NesCore.Systems;

namespace CommodoreCore;

// The layer switch of the video chip (Vic6560.View.cs).
public sealed partial class Vic20 : ILayerControl
{
    public IReadOnlyList<string> LayerSwitches => Vic6560.ViewLayerList;
    public uint OnTopLayers => 0;
    public IReadOnlyList<string> PriorityOptions => Array.Empty<string>();

    public LayerView LayerView
    {
        get => Vic.View;
        set => Vic.View = value;
    }
}
