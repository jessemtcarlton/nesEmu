namespace NesCore.Inspect;

/// <summary>
/// A console with sprites (objects): the entries of its sprite table as they are now, for the sprite viewer. Optional: a viewer
/// asks <c>core is ISpriteInspector</c> and leaves out the console when the core doesn't have it. Every member is side-effect
/// free: it reads the console's memory and never changes state, timing or open bus. Call under the host's emulation lock.
/// </summary>
public interface ISpriteInspector
{
    /// <summary>Entries in the sprite table (Game Boy 40, NES 64).</summary>
    int SpriteCount { get; }

    /// <summary>Describes entry <paramref name="index"/> (0 .. SpriteCount - 1) as its bytes say, with the size and palette the
    /// console draws it with.</summary>
    void GetSprite(int index, out SpriteInfo info);

    /// <summary>Renders entry <paramref name="index"/> into <paramref name="dest"/>: the <see cref="SpriteInfo.Width"/> x
    /// <see cref="SpriteInfo.Height"/> pixels of the sprite, rows top to bottom, 0xAARRGGBB, with flips and the palette applied.
    /// A transparent pixel is 0. <paramref name="dest"/> must hold at least that many pixels.</summary>
    void RenderSprite(int index, Span<uint> dest);
}
