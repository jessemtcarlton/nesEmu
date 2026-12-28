using NesCore.Systems;

namespace NesCore;

// The layer switches of the PPU (Ppu.View.cs).
public sealed partial class Nes : ILayerControl
{
    public IReadOnlyList<string> LayerSwitches => Ppu.ViewLayerList;
    public uint OnTopLayers => 3;
    public IReadOnlyList<string> PriorityOptions => Array.Empty<string>();

    public LayerView LayerView
    {
        get => Ppu.View;
        set => Ppu.View = value;
    }
}
