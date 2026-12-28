using Android.Graphics;
using Android.Views;
using NesCore.Library;
using NesCore.Systems;

namespace NesAndroid;

// The library's Systems view, as in the desktop app (LibraryForm.Systems.cs): a tile per system with games in the library folders
// (plugin platforms included; NesCore.Library.LibrarySystems), each with its picture (NesCore.Systems.SystemIcons, no maker's
// logos) and the number of games. A tile filters the shelf to its system. It is where Close game lands (ExtraSystems) when the
// library holds more than one system: "pick a system". The library's filter is the row of system chips (LibraryActivity.cs), so
// there is no Systems button in the bar. On a TV every tile takes the focus ring; Back returns to the shelf.
public partial class LibraryActivity
{
    /// <summary>Intent extra: open on the Systems view when the library holds games of more than one system (Close game).</summary>
    public const string ExtraSystems = "systems";

    ScrollView _systemsView = null!;
    GridLayout _systemsGrid = null!;
    bool _systemsPending;
    readonly Dictionary<ConsoleSystem, Bitmap> _systemBitmaps = new();

    /// <summary>The Systems view's grid, in the shelf's place (built hidden in OnCreate).</summary>
    View CreateSystemsView()
    {
        _systemsGrid = new GridLayout(this) { ColumnCount = 2, UseDefaultMargins = false };
        _systemsView = new ScrollView(this) { Visibility = ViewStates.Gone, FillViewport = true };
        _systemsView.AddView(_systemsGrid, new ViewGroup.LayoutParams(-1, -2));
        _systemsPending = Intent?.GetBooleanExtra(ExtraSystems, false) == true;
        return _systemsView;
    }

    /// <summary>The tiles for the games found so far (the system row's chips come from the same entries: LibrarySystems.Chips).</summary>
    /// <summary>The tiles (and chips): a system with only its BIOS in the folders gets one with 0 games, so its section is reachable.</summary>
    List<SystemTile> SystemTiles() => LibrarySystems.WithFirmware(LibrarySystems.Tiles(SystemEntries()), LibrarySystems.FirmwareSystems(NesCore.Firmware.FirmwareIndex.Current));

    /// <summary>Every library file found so far, as the system views count it: its system, and whether it is firmware.</summary>
    List<SystemEntry> SystemEntries()
    {
        var all = new List<SystemEntry>();
        foreach (var f in _indexed.Values) foreach (var g in f.Games) AddEntries(all, g);
        foreach (var sc in _scans.Values) if (sc != null) foreach (var g in sc) AddEntries(all, g);
        return all;
    }

    /// <summary>The games the library holds, each once: a music rip counts under its console and under Music in the tiles, but it is one game.</summary>
    int GameCount()
    {
        int n = 0;
        foreach (var f in _indexed.Values) foreach (var g in f.Games) if (!IsFirmware(g)) n++;
        foreach (var sc in _scans.Values) if (sc != null) foreach (var g in sc) if (!IsFirmware(g)) n++;
        return n;
    }

    /// <summary>One entry per system the library file counts under (a music rip: its console and Music), firmware marked.</summary>
    void AddEntries(List<SystemEntry> all, LibEntry e)
    {
        bool firmware = IsFirmware(e);
        foreach (var s in SystemsOf(e)) all.Add(new SystemEntry(s, firmware));
    }

    /// <summary>After the folders' games changed: the view opened for Close game once two systems are known, or its tiles updated.</summary>
    void UpdateSystemsView()
    {
        var tiles = SystemTiles();
        if (_systemsPending && LibrarySystems.OpenSystemsAfterClose(tiles)) { _systemsPending = false; ShowSystems(); }
        else if (_systemsView.Visibility == ViewStates.Visible) BuildSystemTiles(tiles, false);
    }

    void ShowSystems()
    {
        BuildSystemTiles(SystemTiles(), true);
        _systemsView.Visibility = ViewStates.Visible;
        _shelf.Visibility = ViewStates.Gone;
        _firmwareView.Visibility = ViewStates.Gone;
        _empty.Visibility = ViewStates.Gone;
    }

    /// <summary>Back to the shelf (Back, or a tile chosen).</summary>
    bool HideSystems()
    {
        if (_systemsView.Visibility != ViewStates.Visible) return false;
        _systemsView.Visibility = ViewStates.Gone;
        _shelf.Visibility = ViewStates.Visible;
        Rebuild();
        _list.RequestFocus();
        return true;
    }

    void BuildSystemTiles(List<SystemTile> tiles, bool focus)
    {
        float d = Resources!.DisplayMetrics!.Density;
        int widthDp = (int)(Resources.DisplayMetrics.WidthPixels / d);
        _systemsGrid.RemoveAllViews();
        _systemsGrid.ColumnCount = Math.Clamp(widthDp / 150, 2, 8);
        int icon = (int)(SystemIcons.Size * 3 * d), cell = icon + (int)(32 * d);
        View? first = null;
        foreach (var t in tiles.Append(new SystemTile((ConsoleSystem)255, "All systems", GameCount())))
        {
            bool all = (byte)t.System == 255;
            var tile = new LinearLayout(this) { Orientation = Android.Widget.Orientation.Vertical, Focusable = true, Clickable = true };
            tile.SetGravity(GravityFlags.CenterHorizontal);
            tile.SetPadding((int)(8 * d), (int)(10 * d), (int)(8 * d), (int)(10 * d));
            tile.Background = UiUtil.Chip(this, UiUtil.Panel);
            if (!all)
            {
                var img = new ImageView(this);
                img.SetImageBitmap(SystemBitmap(t.System, icon));
                tile.AddView(img, new LinearLayout.LayoutParams(icon, icon));
            }
            var name = UiUtil.Label(this, 14);
            name.Typeface = UiUtil.Semi(this);
            name.Text = t.Name;
            name.Gravity = GravityFlags.CenterHorizontal;
            tile.AddView(name, new LinearLayout.LayoutParams(-2, -2) { TopMargin = (int)(6 * d) });
            var count = UiUtil.Label(this, 12);
            count.SetTextColor(UiUtil.Dim);
            count.Text = t.Games + (t.Games == 1 ? " game" : " games") + (all ? "" : FirmwareTileLine(t.System) is { Length: > 0 } fw ? "\n" + fw : "");
            tile.AddView(count, new LinearLayout.LayoutParams(-2, -2));
            var sys = t.System;
            tile.Click += (_, _) => { _system = all ? null : sys; BuildChips(); HideSystems(); };
            var lp = new GridLayout.LayoutParams { Width = cell, Height = ViewGroup.LayoutParams.WrapContent };
            lp.SetMargins((int)(6 * d), (int)(6 * d), (int)(6 * d), (int)(6 * d));
            _systemsGrid.AddView(tile, lp);
            if (first == null || (!all && _system == sys)) first = tile;
        }
        if (focus) first?.Post(() => first.RequestFocus()); // a remote starts on the filtered system (or the first tile)
    }

    /// <summary>A system's picture at <paramref name="size"/> pixels, nearest neighbour (made once per screen).</summary>
    Bitmap SystemBitmap(ConsoleSystem s, int size)
    {
        if (_systemBitmaps.TryGetValue(s, out var b)) return b;
        var px = SystemIcons.For(s);
        var argb = new int[px.Length];
        for (int i = 0; i < px.Length; i++) argb[i] = unchecked((int)px[i]);
        using var small = Bitmap.CreateBitmap(argb, SystemIcons.Size, SystemIcons.Size, Bitmap.Config.Argb8888!)!;
        b = Bitmap.CreateScaledBitmap(small, size, size, false)!; // false: sharp pixels
        _systemBitmaps[s] = b;
        return b;
    }

    void RecycleSystemBitmaps()
    {
        foreach (var b in _systemBitmaps.Values) b.Recycle();
        _systemBitmaps.Clear();
    }

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (e is { KeyCode: Keycode.Back, Action: KeyEventActions.Up } && _systemsView.Visibility == ViewStates.Visible) { HideSystems(); return true; }
        if (e is { KeyCode: Keycode.Back, Action: KeyEventActions.Down } && _systemsView.Visibility == ViewStates.Visible) return true;
        // a pad's Y or the Menu key on a game: its details (as a long press)
        if (e is { KeyCode: Keycode.ButtonY or Keycode.Menu, Action: KeyEventActions.Up } && _list.HasFocus && _list.SelectedItemPosition is int pos
            && pos >= 0 && pos < _rows.Count && _rows[pos].Entry != null) { OnLong(_rows[pos]); return true; }
        if (e is { KeyCode: Keycode.ButtonY or Keycode.Menu, Action: KeyEventActions.Down } && _list.HasFocus) return true;
        return base.DispatchKeyEvent(e);
    }
}
