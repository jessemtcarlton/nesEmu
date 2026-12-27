namespace NesCore.Inspect;

/// <summary>One sprite-table entry as a viewer shows it. Positions are the screen position the console draws it at (they can be
/// off the screen), before any cropping.</summary>
public struct SpriteInfo
{
    /// <summary>Left edge on screen.</summary>
    public int X;
    /// <summary>Top edge on screen.</summary>
    public int Y;
    /// <summary>The X byte as the entry stores it (the Game Boy stores X + 8; the NES stores X).</summary>
    public int RawX;
    /// <summary>The Y byte as the entry stores it (the Game Boy stores Y + 16; the NES stores its top line minus one).</summary>
    public int RawY;
    /// <summary>Image width in pixels.</summary>
    public int Width;
    /// <summary>Image height in pixels (8 or 16 on the Game Boy).</summary>
    public int Height;
    /// <summary>The tile number the entry names (before the console masks it for a tall sprite).</summary>
    public int Tile;
    /// <summary>The palette index the entry selects, in the palette list of <see cref="IPaletteInspector"/>; -1 when none.</summary>
    public int Palette;
    /// <summary>The video memory bank the tile is read from (Game Boy Color; 0 otherwise).</summary>
    public int Bank;
    /// <summary>True when background colours 1-3 cover the sprite (the console's priority bit).</summary>
    public bool BehindBackground;
    public bool FlipX;
    public bool FlipY;
    /// <summary>What else the entry says, in words, for the viewer (the Super NES's priority and size, the GBA's affine group,
    /// the Mega Drive's link); null when there is nothing more.</summary>
    public string? Note;
}
