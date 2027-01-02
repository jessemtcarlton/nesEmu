using Android.Content;
using NesCore.Library;

namespace NesAndroid;

/// <summary>
/// The shelf's games with their versions, from the desktop's shared code (NesCore.Library.GameGroups): a folder's shelf shows one
/// card per game playing its preferred version, with a chip of its number of versions; a tap on the chip (or the details'
/// "Show the versions") lists every version under it, and a version's details can make it the game's default. Settings >
/// Library and folders turns grouping off and picks the preferred regions.
/// </summary>
public partial class LibraryActivity
{
    /// <summary>The settings' keys (in the app's own preferences, "nesemu") and the defaults' key (this screen's).</summary>
    public const string PrefGrouped = "library_grouped", PrefRegionOrder = "library_regions";
    const string PrefDefaults = "group_defaults";

    readonly GameGroups _grouper = new();
    readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    Dictionary<string, string> _defaults = new(StringComparer.Ordinal);
    bool _grouped = true;
    string _orderText = "\u0001";

    /// <summary>Reads the grouping settings (at each visit: the Settings screen may have changed them).</summary>
    void LoadGroupSettings()
    {
        var app = GetSharedPreferences("nesemu", FileCreationMode.Private)!;
        _grouped = app.GetBoolean(PrefGrouped, true);
        string order = app.GetString(PrefRegionOrder, "") ?? "";
        if (order != _orderText) { _orderText = order; _grouper.Order = RegionOrder.Parse(order); }
        _defaults = new(StringComparer.Ordinal);
        foreach (var line in GetSharedPreferences(PrefsName, FileCreationMode.Private)!.GetStringSet(PrefDefaults, null) ?? new List<string>())
            if (line.Split('\t', 2) is [var k, var v]) _defaults[k] = v;
        _grouper.Defaults = _defaults;
    }

    void SaveDefaults()
    {
        var set = _defaults.Select(kv => kv.Key + "\t" + kv.Value).ToList();
        GetSharedPreferences(PrefsName, FileCreationMode.Private)!.Edit()!.PutStringSet(PrefDefaults, set)!.Apply();
        _grouper.Defaults = _defaults;
    }

    /// <summary>A folder's shelf as rows: a card per game (its versions under it when open) while grouping is on, else a card per
    /// file; <paramref name="after"/> adds a game's patched copies after it.</summary>
    int AddShelf(List<LibEntry> shown, Action<LibEntry> after)
    {
        if (!_grouped)
        {
            foreach (var g in shown) { _rows.Add(new Row { Entry = g, Shelf = true }); after(g); }
            return shown.Count;
        }
        var groups = _grouper.Arrange(shown, e => e.Patch == null ? e.Rom : null);
        foreach (var grp in groups)
        {
            _rows.Add(new Row { Entry = grp.Preferred, Shelf = true, Group = grp });
            if (grp.Expandable && _expanded.Contains(grp.Key))
                foreach (var v in grp.Versions) _rows.Add(new Row { Entry = v, Group = grp, Version = true });
            foreach (var v in grp.Versions) after(v);
        }
        return groups.Count;
    }

    /// <summary>Opens or closes a game's versions (the count chip, the details' button).</summary>
    void ToggleVersions(GameGroup<LibEntry> g)
    {
        if (!g.Expandable) return;
        if (!_expanded.Remove(g.Key)) _expanded.Add(g.Key);
        Rebuild();
    }

    bool AnyFavourite(GameGroup<LibEntry> g) => g.Versions.Exists(IsFav);

    /// <summary>The count chip's text for a game's card ("3 ▸", "3 ▾"), or null for one file.</summary>
    string? CountChip(Row r) => r is { Version: false, Group: { Expandable: true } g }
        ? g.Releases.ToString(System.Globalization.CultureInfo.CurrentCulture) + (_expanded.Contains(g.Key) ? " ▾" : " ▸") : null;

    /// <summary>A version card's first line: what the version is and its file ("USA, Rev 1, verified · Game (USA) (Rev 1).zip").</summary>
    static string VersionLine(Row r) =>
        (r.Entry!.Rom is { } rom ? GameVersion.Of(rom).Describe() + " · " + rom.FileName : r.Entry.Name) + (r.Group is { HasDefault: true } g && g.Preferred == r.Entry ? " · default" : "");

    /// <summary>The details' buttons for a game's versions: show / hide them, make a version the default or clear it.</summary>
    void AddGroupActions(Row r, Func<string, Action, Android.Widget.Button> act)
    {
        if (r.Group is not { } g || g.Key.Length == 0) return;
        if (!r.Version && g.Expandable)
            act(_expanded.Contains(g.Key) ? "Hide the versions" : "Show the versions (" + g.Versions.Count + ")", () => ToggleVersions(g));
        bool isDefault = g.HasDefault && g.Preferred == r.Entry;
        if (r.Version && !isDefault && r.Entry?.Rom is { } rom)
            act("Set as this game's default", () => { _defaults[g.Key] = rom.PathKey; SaveDefaults(); Rebuild(); });
        else if (g.HasDefault && (isDefault || !r.Version))
            act("Clear this game's default", () => { _defaults.Remove(g.Key); SaveDefaults(); Rebuild(); });
    }

    // ------------------------------------------------------------ the test hook
    /// <summary>The extra of the test hook: <c>adb shell am start -S -n .../MainActivity --ez library_dump true</c> opens the library,
    /// logs its rows once every folder is read (tag BeamRacerLibrary), opens the first game of several versions, logs again and
    /// closes it. Changes no setting.</summary>
    public const string ExtraDump = "library_dump";
    bool _dumpDone;

    /// <summary>MainActivity's side of the hook: the library with the dump asked for, or null without the extra.</summary>
    public static Intent? DumpIntent(Context c, Intent? i)
    {
        if (i == null || !i.GetBooleanExtra(ExtraDump, false)) return null;
        i.PutExtra(ExtraDump, false); // once
        return new Intent(c, typeof(LibraryActivity)).PutExtra(ExtraDump, true);
    }

    /// <summary>After a rebuild: the dump, once every folder has been read.</summary>
    void DumpIfAsked()
    {
        if (_dumpDone || Intent?.GetBooleanExtra(ExtraDump, false) != true) return;
        if (_folders.Any(f => !_indexed.ContainsKey(f.uri) && !_scans.ContainsKey(f.uri)) || _scanStatus.Count > 0) return;
        _dumpDone = true;
        _list.Post(() =>
        {
            LogRows("grouped");
            var first = _rows.FirstOrDefault(r => r is { Version: false, Group.Expandable: true });
            if (first?.Group is { } g)
            {
                ToggleVersions(g);
                LogRows("opened");
                ToggleVersions(g);
            }
            Android.Util.Log.Info("BeamRacerLibrary", "(done)");
        });
    }

    void LogRows(string stage)
    {
        int games = 0, versions = 0;
        foreach (var r in _rows)
        {
            string kind = r.Header != null ? "header" : r.Version ? "version" : r.Group != null ? "game" : "card";
            if (kind == "game") games++;
            if (kind == "version") versions++;
            string text = r.Header ?? (r.Version ? VersionLine(r) : (r.Entry?.Title ?? "") + (CountChip(r) is { } c ? "\t[" + c + "]" : ""));
            Android.Util.Log.Info("BeamRacerLibrary", stage + "\t" + kind + "\t" + text);
        }
        Android.Util.Log.Info("BeamRacerLibrary", stage + "\t(end)\t" + games + " games, " + versions + " version rows, " + _rows.Count + " rows");
    }
}
