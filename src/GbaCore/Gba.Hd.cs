using NesCore.HdPacks;
using NesCore.Systems;

namespace GbaCore;

/// <summary>HD packs: the PPU's tile capture (<see cref="GbaPpu.HdTiles"/>), tile modes only.</summary>
public sealed partial class Gba : IHdTileCore
{
    /// <inheritdoc/>
    public HdTileCapture? HdTiles { get => Ppu.HdTiles; set => Ppu.HdTiles = value; }

    /// <inheritdoc/>
    public string HdPackSystem => "gba";
}
