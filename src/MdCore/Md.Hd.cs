using NesCore.HdPacks;
using NesCore.Systems;

namespace MdCore;

/// <summary>HD packs: the VDP's tile capture (<see cref="MdVdp.HdTiles"/>), on Mega Drive, Sega CD and 32X games.</summary>
public sealed partial class Md : IHdTileCore
{
    /// <inheritdoc/>
    public HdTileCapture? HdTiles
    {
        get => Vdp.HdTiles;
        set
        {
            if (value != null) MdVdp.HdShadeLevels(value); // shadow / highlight drawn on the replacements
            Vdp.HdTiles = value;
        }
    }

    /// <inheritdoc/>
    public string HdPackSystem => "md";
}
