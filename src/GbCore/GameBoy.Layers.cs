using NesCore.Systems;

namespace GbCore;

// The layer report of the PPU (GbPpu.Layers.cs).
public sealed partial class GameBoy : ILayerStats
{
    public IReadOnlyList<string> LayerNames => GbPpu.LayerNameList;

    public LayerStats? Layers
    {
        get => Ppu.Layers;
        set => Ppu.Layers = value;
    }
}
