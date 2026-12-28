using NesCore.Systems;

namespace SnesCore;

// The layer switches of the PPU (SnesPpu.View.cs).
public sealed partial class Snes : ILayerControl
{
    public IReadOnlyList<string> LayerSwitches => SnesPpu.ViewLayerList;
    public uint OnTopLayers => SnesPpu.ViewTopMask;
    public IReadOnlyList<string> PriorityOptions => SnesPpu.ViewOptionList;

    public LayerView LayerView
    {
        get => Ppu.View;
        set => Ppu.View = value;
    }
}
