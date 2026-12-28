using NesCore.Systems;

namespace GbaCore;

// The layer report of the PPU (GbaPpu.Layers.cs).
public sealed partial class Gba : ILayerStats
{
    public IReadOnlyList<string> LayerNames => GbaPpu.LayerNameList;

    public LayerStats? Layers
    {
        get => Ppu.Layers;
        set => Ppu.Layers = value;
    }
}
