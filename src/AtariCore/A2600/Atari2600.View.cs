using NesCore.Systems;

namespace AtariCore;

// The layer switches of the TIA (Tia.View.cs).
public sealed partial class Atari2600 : ILayerControl
{
    public IReadOnlyList<string> LayerSwitches => Tia.ViewLayerList;
    public uint OnTopLayers => 0x3F;
    public IReadOnlyList<string> PriorityOptions => Array.Empty<string>();

    public LayerView LayerView
    {
        get => Tia.View;
        set => Tia.View = value;
    }
}
