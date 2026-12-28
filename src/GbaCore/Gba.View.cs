using NesCore.Systems;

namespace GbaCore;

// The layer switches of the PPU (GbaPpu.View.cs).
public sealed partial class Gba : ILayerControl
{
    public IReadOnlyList<string> LayerSwitches => GbaPpu.ViewLayerList;
    public uint OnTopLayers => GbaPpu.ViewTopMask;
    public IReadOnlyList<string> PriorityOptions => GbaPpu.ViewOptionList;

    public LayerView LayerView
    {
        get => Ppu.View;
        set => Ppu.View = value;
    }
}
