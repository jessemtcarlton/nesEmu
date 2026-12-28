using NesCore.Systems;

namespace AtariCore;

// The layer switches of the GTIA (Gtia.View.cs).
public sealed partial class Atari5200 : ILayerControl
{
    public IReadOnlyList<string> LayerSwitches => Gtia.ViewLayerList;
    public uint OnTopLayers => 3;
    public IReadOnlyList<string> PriorityOptions => Array.Empty<string>();

    public LayerView LayerView
    {
        get => Gtia.View;
        set => Gtia.View = value;
    }
}
