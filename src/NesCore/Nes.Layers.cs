using NesCore.Systems;

namespace NesCore;

// The layer report of the PPU (Ppu.Layers.cs).
public sealed partial class Nes : ILayerStats
{
    public IReadOnlyList<string> LayerNames => Ppu.LayerNameList;

    public LayerStats? Layers
    {
        get => Ppu.Layers;
        set => Ppu.Layers = value;
    }
}
