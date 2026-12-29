using NesCore.HdPacks;
using NesCore.Systems;

namespace SnesCore;

/// <summary>HD packs: the PPU's tile capture (<see cref="SnesPpu.HdTiles"/>).</summary>
public sealed partial class Snes : IHdTileCore
{
    /// <inheritdoc/>
    public HdTileCapture? HdTiles { get => Ppu.HdTiles; set => Ppu.HdTiles = value; }

    /// <inheritdoc/>
    public string HdPackSystem => "snes";
}
