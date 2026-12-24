namespace NesCore.Inspect;

/// <summary>
/// A console's tile data as tile sheets: every tile the video memory can hold, laid out in a grid for the tile viewer. Optional
/// and side-effect free, as <see cref="ISpriteInspector"/>.
/// </summary>
public interface ITileInspector
{
    /// <summary>Sheets the console has (one per separately addressed tile memory: the Game Boy Color's two VRAM banks, the
    /// NES's two pattern tables).</summary>
    int TileSheetCount { get; }

    /// <summary>Describes sheet <paramref name="sheet"/> (0 .. TileSheetCount - 1).</summary>
    void GetTileSheet(int sheet, out TileSheetInfo info);

    /// <summary>Renders sheet <paramref name="sheet"/> with palette <paramref name="palette"/> (an index into the palette list of
    /// <see cref="IPaletteInspector"/>) into <paramref name="dest"/>: <see cref="TileSheetInfo.Columns"/> x 8 pixels wide and
    /// <see cref="TileSheetInfo.Rows"/> x 8 high, 0xAARRGGBB, row-major. Colour 0 of a tile is drawn as the palette's colour 0.</summary>
    void RenderTileSheet(int sheet, int palette, Span<uint> dest);
}
