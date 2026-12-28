using NesCore.Systems;

namespace GbCore;

// The layer switches of the PPU (GbPpu.View.cs).
public sealed partial class GameBoy : ILayerControl
{
    public IReadOnlyList<string> LayerSwitches => GbPpu.ViewLayerList;
    public uint OnTopLayers => 7;
    public IReadOnlyList<string> PriorityOptions => GbPpu.ViewOptionList;

    public LayerView LayerView
    {
        get => Ppu.View;
        set => Ppu.View = value;
    }
}
