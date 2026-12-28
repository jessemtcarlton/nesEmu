using NesCore.Systems;

namespace AtariCore;

// The layer switches of MARIA (Maria.View.cs).
public sealed partial class Atari7800 : ILayerControl
{
    public IReadOnlyList<string> LayerSwitches => Maria.ViewLayerList;
    public uint OnTopLayers => 0;
    public IReadOnlyList<string> PriorityOptions => Array.Empty<string>();

    public LayerView LayerView
    {
        get => Maria.View;
        set => Maria.View = value;
    }
}
