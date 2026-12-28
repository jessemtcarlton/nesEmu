using NesCore.Inspect;

namespace NesEmu;

/// <summary>The texts of the picture viewers (tiles and sprites, background layers) that both desktop apps show: the hover
/// lines, the sprite list's columns and their tips.</summary>
public static class ViewerTexts
{
    /// <summary>The sprite list's columns: header, width at 96 DPI, tip.</summary>
    public static readonly (string Header, int Width, string Tip)[] SpriteColumns =
    [
        ("#", 32, "The sprite's number in sprite memory (OAM)."), ("X", 30, "Its left edge on the screen, in pixels."),
        ("Y", 30, "Its top edge on the screen, in pixels."), ("Tile", 36, "The tile it is drawn with."), ("Pal", 56, "Its palette."),
        ("Pri", 44, "Its priority: in front of the background or behind it."), ("H", 30, "Flipped left to right."), ("V", 26, "Flipped upside down."),
    ];

    public const string NoSprite = "Hover or click a sprite.";

    /// <summary>The line about sprite <paramref name="index"/>.</summary>
    public static string SpriteLine(int index, in SpriteInfo v) =>
        $"Sprite {index}: X={v.RawX} Y={v.RawY} tile=${v.Tile:X2} pal={v.Palette} " +
        $"{(v.BehindBackground ? "behind BG" : "in front")}{(v.FlipX ? " flipH" : "")}{(v.FlipY ? " flipV" : "")}  {v.Width}x{v.Height}{(v.Note is { } note ? "  " + note : "")}";

    /// <summary>The line about the tile under the pointer at sheet pixel (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public static string TileLine(in TileSheetInfo info, int x, int y)
    {
        int tile = (y / 8) * info.Columns + x / 8;
        return $"{info.Name}  tile ${tile:X2}  address ${info.BaseAddress + tile * info.BytesPerTile:X4}";
    }

    /// <summary>The line about a palette entry under the pointer.</summary>
    public static string SwatchLine(string paletteName, int entry, int raw) => $"{paletteName} colour {entry}: ${raw:X2}";

    /// <summary>The sprite list's cells of sprite <paramref name="index"/>, in <see cref="SpriteColumns"/> order.</summary>
    public static string SpriteCell(int index, in SpriteInfo v, int column, string paletteName) => column switch
    {
        0 => index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture),
        1 => v.RawX.ToString("X2", System.Globalization.CultureInfo.InvariantCulture),
        2 => v.RawY.ToString("X2", System.Globalization.CultureInfo.InvariantCulture),
        3 => v.Tile.ToString("X2", System.Globalization.CultureInfo.InvariantCulture),
        4 => paletteName,
        5 => v.BehindBackground ? "back" : "front",
        6 => v.FlipX ? "H" : "",
        _ => v.FlipY ? "V" : "",
    };

    // the tips of the viewers' choices
    public const string ZoomTip = "Draw the map at its own size or twice it.";
    public const string LayerTip = "Which background layer the map shows, on systems with more than one.";
    public const string TileGridTip = "Lines between the tiles.";
    public const string AttributeGridTip = "Lines around each block that shares one palette.";
    public const string ViewportTip = "Outline the part of the map the screen shows at its scroll position.";
    public const string PaletteTip = "The palette the pattern tables are drawn with; clicking a row of the palette RAM picks it too.";
    public const string SheetTip = "The tile memory this pane shows.";
}
