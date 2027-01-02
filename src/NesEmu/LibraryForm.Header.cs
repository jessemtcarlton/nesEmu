namespace NesEmu;

// The library list's column headers: what each column is (a tooltip on hover; a list view's own tooltips cover only its rows),
// and a minimum width per column, so a header never shrinks to "…" (double-clicking a divider sizes a column to its cells,
// which for ★ and ✓ is narrower than the header). Columns hidden with their filter stay hidden.
public sealed partial class LibraryForm
{
    static readonly string[] HeaderTips =
    {
        "Favourite: ★ for a game you marked (Ctrl+D, or right-click > Add to favourites). ★ Favourites lists them.",
        "The game's title; ▸ opens its versions (Right), ▾ closes them (Left). Click to sort by title.",
        "Version, region and dump tags from the file name or the DAT, such as (USA) (Rev 1) [!]. Click to sort by title.",
        "The system the game runs on.",
        "The folder the game is in, under the library folder.",
        "The regions the game was released in; a game's row lists its versions' regions. Click to sort by region.",
        "Verified: ✓ when the file matches a known good dump in the DAT (a [!] dump).",
        "The NES cartridge board: its iNES mapper number and name. Click to sort by mapper.",
        "When you last played the game. Click to sort by last played.",
    };

    readonly ToolTip _headerTip = Tips.Track(new ToolTip { InitialDelay = 400, AutoPopDelay = 10000, ReshowDelay = 100 });
    bool _sizingColumns;

    /// <summary>A column's tooltip text (selftest).</summary>
    internal static string HeaderTip(int column) => HeaderTips[column];

    /// <summary>The narrowest a column may be: its header text (with the sort arrow) and the header's padding.</summary>
    internal int MinColumnWidth(int column)
    {
        if (column >= _list.Columns.Count) return 0; // while the list recreates its window
        string text = _list.Columns[column].Text;
        return TextRenderer.MeasureText(text, _list.Font).Width + _list.LogicalToDeviceUnits(18);
    }

    /// <summary>Sizes a column to its cells, as a double-click on its header divider does (selftest), and returns its width.</summary>
    internal int TestAutoSizeColumn(int column)
    {
        _list.AutoResizeColumn(column, ColumnHeaderAutoResizeStyle.ColumnContent);
        return _list.Columns[column].Width;
    }

    /// <summary>A column's width now (selftest).</summary>
    internal int ColumnWidth(int column) => _list.Columns[column].Width;

    /// <summary>Whether a column is hidden with its filter (it stays at width 0).</summary>
    internal bool ColumnHidden(int column) => (column == MapperColumn && !MapperShown) || (column == CategoryColumn && !CategoryShown);

    void InitHeader()
    {
        _list.ColumnWidthChanged += (_, e) =>
        {
            if (_sizingColumns || e.ColumnIndex >= _list.Columns.Count) return;
            int i = e.ColumnIndex, w = _list.Columns[i].Width, want = ColumnHidden(i) ? 0 : Math.Max(w, MinColumnWidth(i));
            if (want == w) return;
            _sizingColumns = true;
            try { _list.Columns[i].Width = want; }
            finally { _sizingColumns = false; }
        };
        Tips.Columns(_list, _headerTip, HeaderTips);
        Disposed += (_, _) => _headerTip.Dispose();
    }
}
