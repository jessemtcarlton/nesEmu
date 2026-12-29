using NesCore.HdPacks;

namespace NesCore.Systems;

/// <summary>
/// A tile-based core that can report, per pixel, which tile it drew (HD packs and the HD pack recorder on the systems other
/// than the NES, <see cref="HdTileCapture"/>). Host state, not console state: not in save states.
/// </summary>
public interface IHdTileCore
{
    /// <summary>Set to capture every frame's tiles (emulation thread or under the emulation lock); null = off, no cost.</summary>
    HdTileCapture? HdTiles { get; set; }

    /// <summary>The pack's &lt;system&gt; name for this core's games ("snes", "gb").</summary>
    string HdPackSystem { get; }
}
