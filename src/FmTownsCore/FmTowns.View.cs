using NesCore.Systems;

namespace FmTownsCore;

// The layer switches of the video output (Towns.View.cs).
public sealed partial class FmTowns : ILayerControl
{
    public IReadOnlyList<string> LayerSwitches => Towns.ViewLayerList;
    public uint OnTopLayers => 3;
    public IReadOnlyList<string> PriorityOptions => Array.Empty<string>();

    public LayerView LayerView
    {
        get => Machine.View;
        set => Machine.View = value;
    }
}
