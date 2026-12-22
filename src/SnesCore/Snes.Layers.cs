using NesCore.Systems;

namespace SnesCore;

// The layer report of the PPU (SnesPpu.Layers.cs).
public sealed partial class Snes : ILayerStats
{
    public IReadOnlyList<string> LayerNames => SnesPpu.LayerNameList;

    public LayerStats? Layers
    {
        get => Ppu.Layers;
        set => Ppu.Layers = value;
    }
}
