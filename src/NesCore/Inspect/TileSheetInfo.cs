namespace NesCore.Inspect;

/// <summary>A tile sheet's shape: every tile is 8 x 8 pixels.</summary>
public struct TileSheetInfo
{
    /// <summary>Name for the viewer ("VRAM bank 0", "Pattern table $0000").</summary>
    public string Name;
    /// <summary>Tiles per row of the rendered sheet.</summary>
    public int Columns;
    /// <summary>Rows of tiles.</summary>
    public int Rows;
    /// <summary>Colour depth of the tiles (Game Boy 2; NES 2; Super NES 2, 4 or 8 by mode).</summary>
    public int BitsPerPixel;
    /// <summary>The console address of the sheet's first tile (the NES's $0000 or $1000; the Game Boy's $8000).</summary>
    public int BaseAddress;
    /// <summary>Bytes per tile in the console's memory (16 on the NES and the Game Boy).</summary>
    public int BytesPerTile;
}
