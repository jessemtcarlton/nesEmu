using System.Globalization;

namespace NesCore.GameAndWatch;

/// <summary>
/// Which pictures of a game's .mgw package the LCD shows, and where: this project's own data (no picture is copied; the
/// pictures are read from the user's file at run time). Worked out black-box by running the game's program on the core and
/// watching which segment outputs light (docs/cleanroom/GWARTWORK.md). A map is a text file, one item a line, '#' starts a
/// comment:
/// <code>
/// title Mickey Mouse ~ Egg
/// rom 1F2D79B3                       the program ROM's CRC32 (one or more lines)
/// mgw Mickey Mouse (Nintendo, Wide Screen).mgw
/// background im_background.rle
/// seg 12 im_enemy_nw1.rle 180 120    lit while segment 12 is (several: "12,13", lit while any is)
/// digit 1,2,3,4,5,6,7 im_number_2_#.rle 300 40   a 7-segment digit: segments a..g; # = the digit shown
/// always im_frame.rle 0 0            always drawn
/// button Left btn_left_down.rle 10 300   drawn while the unit's button is held
/// none 1,34,36                       outputs with no picture (lit only by the lamp test, or always): mapped, never drawn;
///                                    an output on a none line may not be drawn by another item
/// </code>
/// Segment numbers are the core's (<c>Gw.SegmentLevels</c> order); x, y place the picture's top-left on the background.
/// </summary>
public sealed class GwArtMap
{
    /// <summary>Most items a map takes.</summary>
    public const int MaxItems = 2048;
    /// <summary>Segment numbers run below this (the SM510's 132 outputs).</summary>
    public const int SegmentCount = 132;

    /// <summary>The game's name.</summary>
    public string Title { get; private set; } = "";
    /// <summary>Where the map came from (the resource or file name).</summary>
    public string Source { get; private set; } = "";
    /// <summary>The program ROM CRC32s it is for.</summary>
    public IReadOnlyList<uint> Roms => _roms;
    /// <summary>The .mgw file name it reads.</summary>
    public string Mgw { get; private set; } = "";
    /// <summary>The background picture.</summary>
    public string Background { get; private set; } = "";
    /// <summary>The items, in drawing order.</summary>
    public IReadOnlyList<Item> Items => _items;

    readonly List<uint> _roms = [];
    readonly List<Item> _items = [];

    /// <summary>What lights an item.</summary>
    public enum ItemKind
    {
        /// <summary>Lit while any of its segments is.</summary>
        Segment,
        /// <summary>A 7-segment digit: its segments are a..g, its picture the glyph of the digit they show.</summary>
        Digit,
        /// <summary>Always drawn.</summary>
        Always,
        /// <summary>Drawn while a button is held (<see cref="Item.Button"/>: its bit in the unit's button mask).</summary>
        Button,
        /// <summary>Outputs the unit shows nothing for (lit only by the lamp test, or always): counted as mapped, never drawn.</summary>
        None,
    }

    /// <summary>One picture on the LCD (or the unit).</summary>
    /// <param name="Kind">What lights it.</param>
    /// <param name="Segments">Its segment numbers (seven for a digit, a..g).</param>
    /// <param name="Picture">The picture's file name in the package ('#' stands for the digit in a digit's).</param>
    /// <param name="X">Left edge on the background.</param>
    /// <param name="Y">Top edge on the background.</param>
    /// <param name="Button">The button's bit (<see cref="ItemKind.Button"/>).</param>
    public sealed record Item(ItemKind Kind, int[] Segments, string Picture, int X, int Y, int Button = 0);

    /// <summary>Every segment number some item uses.</summary>
    public IEnumerable<int> MappedSegments => _items.SelectMany(i => i.Segments).Distinct().Order();

    /// <summary>Parses a map. <paramref name="buttons"/>: the unit's button names, bit 0 first (for "button" lines). Throws
    /// <see cref="FormatException"/> with the line number for a bad line.</summary>
    public static GwArtMap Parse(string text, string source, IReadOnlyList<string> buttons)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(buttons);
        var m = new GwArtMap { Source = source };
        int lineNo = 0;
        foreach (string raw in text.Split('\n'))
        {
            lineNo++;
            int hash = raw.IndexOf('#', StringComparison.Ordinal);
            // '#' in a digit's picture name is the digit, not a comment: a comment's '#' follows a space or starts the line
            while (hash > 0 && raw[hash - 1] != ' ' && raw[hash - 1] != '\t') hash = raw.IndexOf('#', hash + 1);
            string line = (hash >= 0 ? raw[..hash] : raw).Trim();
            if (line.Length == 0) continue;
            string[] f = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            string Rest() => line[f[0].Length..].Trim();
            FormatException Bad(string why) => new($"{source} line {lineNo}: {why}");
            switch (f[0])
            {
                case "title": m.Title = Rest(); break;
                case "mgw":
                    m.Mgw = Rest();
                    // the name is looked up in folders (beside the game, the artwork folder): a file name only, never a path
                    if (m.Mgw.IndexOfAny(['/', '\\', ':']) >= 0 || m.Mgw.Contains("..", StringComparison.Ordinal))
                        throw Bad("the mgw name must be a plain file name");
                    break;
                case "background": m.Background = f.Length == 2 ? f[1] : throw Bad("background takes one picture name"); break;
                case "rom":
                    for (int i = 1; i < f.Length; i++)
                        m._roms.Add(uint.TryParse(f[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint crc) ? crc : throw Bad("bad CRC " + f[i]));
                    break;
                case "seg":
                case "digit":
                {
                    if (f.Length != 5) throw Bad(f[0] + " takes segments, a picture, x and y");
                    var segs = f[1].Split(',').Select(s => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int v) && v < SegmentCount ? v : throw Bad("bad segment " + s)).ToArray();
                    bool digit = f[0] == "digit";
                    if (digit && segs.Length != 7) throw Bad("a digit has seven segments, a..g");
                    if (digit && !f[2].Contains('#', StringComparison.Ordinal)) throw Bad("a digit's picture name has # for the digit");
                    m.Add(new Item(digit ? ItemKind.Digit : ItemKind.Segment, segs, f[2], Coord(f[3], Bad), Coord(f[4], Bad)), Bad);
                    break;
                }
                case "none":
                {
                    if (f.Length != 2) throw Bad("none takes segments only");
                    var segs = f[1].Split(',').Select(s => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int v) && v < SegmentCount ? v : throw Bad("bad segment " + s)).ToArray();
                    m.Add(new Item(ItemKind.None, segs, "", 0, 0), Bad);
                    break;
                }
                case "always":
                    if (f.Length != 4) throw Bad("always takes a picture, x and y");
                    m.Add(new Item(ItemKind.Always, [], f[1], Coord(f[2], Bad), Coord(f[3], Bad)), Bad);
                    break;
                case "button":
                {
                    if (f.Length != 5) throw Bad("button takes a button name, a picture, x and y");
                    int bit = -1;
                    for (int i = 0; i < buttons.Count; i++)
                        if (string.Equals(buttons[i].Replace(" ", "", StringComparison.Ordinal), f[1], StringComparison.OrdinalIgnoreCase)) bit = i;
                    if (bit < 0) throw Bad("unknown button " + f[1]);
                    m.Add(new Item(ItemKind.Button, [], f[2], Coord(f[3], Bad), Coord(f[4], Bad), 1 << bit), Bad);
                    break;
                }
                default: throw Bad("unknown item " + f[0]);
            }
        }
        if (m.Mgw.Length == 0) throw new FormatException(source + ": no mgw line");
        if (m.Background.Length == 0) throw new FormatException(source + ": no background line");
        if (m._roms.Count == 0) throw new FormatException(source + ": no rom line");
        // a none output has no picture: one that another item draws would be both shown and not
        var drawn = m._items.Where(i => i.Kind != ItemKind.None).SelectMany(i => i.Segments).ToHashSet();
        foreach (int s in m._items.Where(i => i.Kind == ItemKind.None).SelectMany(i => i.Segments))
            if (drawn.Contains(s)) throw new FormatException($"{source}: segment {s} is on a none line and drawn by another item");
        return m;
    }

    void Add(Item item, Func<string, FormatException> bad)
    {
        if (_items.Count >= MaxItems) throw bad("too many items");
        _items.Add(item);
    }

    static int Coord(string s, Func<string, FormatException> bad) =>
        int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v) && v is >= -RlePicture.MaxSide and <= RlePicture.MaxSide ? v : throw bad("bad coordinate " + s);

    // ---------------------------------------------------------------- the maps that come with the app

    const string ResourcePrefix = "NesCore.GwArt.";
    sealed record BuiltInMaps(string[] Buttons, GwArtMap[] Maps);
    static BuiltInMaps? _builtIn;

    /// <summary>The maps built into the app (NesCore's Resources\GwArt), parsed once per list of button names.
    /// <paramref name="buttons"/> as in <see cref="Parse"/>.</summary>
    public static IReadOnlyList<GwArtMap> BuiltIn(IReadOnlyList<string> buttons)
    {
        ArgumentNullException.ThrowIfNull(buttons);
        if (_builtIn is { } cached && cached.Buttons.SequenceEqual(buttons, StringComparer.Ordinal)) return cached.Maps;
        var asm = typeof(GwArtMap).Assembly;
        var list = new List<GwArtMap>();
        foreach (string name in asm.GetManifestResourceNames().Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var s = asm.GetManifestResourceStream(name);
            if (s == null) continue;
            using var r = new StreamReader(s);
            list.Add(Parse(r.ReadToEnd(), name[ResourcePrefix.Length..], buttons));
        }
        var maps = new GwArtMap[list.Count];   // its own array, even when empty: the cache entry is this list's
        list.CopyTo(maps);
        _builtIn = new BuiltInMaps([.. buttons], maps);
        return maps;
    }

    /// <summary>The built-in maps for the program ROM with CRC32 <paramref name="crc"/>, in the order to try them.</summary>
    public static IEnumerable<GwArtMap> For(uint crc, IReadOnlyList<string> buttons) => BuiltIn(buttons).Where(m => m._roms.Contains(crc));
}
