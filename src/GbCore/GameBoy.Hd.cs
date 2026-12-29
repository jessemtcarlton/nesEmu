using NesCore.HdPacks;
using NesCore.Systems;

namespace GbCore;

/// <summary>HD packs: the PPU's tile capture (<see cref="GbPpu.HdTiles"/>).</summary>
public sealed partial class GameBoy : IHdTileCore
{
    /// <inheritdoc/>
    public HdTileCapture? HdTiles { get => Ppu.HdTiles; set => Ppu.HdTiles = value; }

    /// <inheritdoc/>
    public string HdPackSystem => "gb";
}
