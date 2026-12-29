namespace NesEmu;

/// <summary>What an entry of a menu (or of a panel of rows) is, for <see cref="MenuTidy"/>.</summary>
public enum MenuEntryKind
{
    /// <summary>Anything you can read or choose: an item, a submenu, a label, a row.</summary>
    Item,
    /// <summary>A separator line.</summary>
    Separator,
    /// <summary>An empty space (a blank row, a spacer, a section with nothing in it).</summary>
    Blank,
}

/// <summary>
/// The one rule for separators and blanks in every menu of the three apps: among the entries that show, no separator at the
/// start or the end, no two separators in a row, no separator next to a blank, and no blank at the start or the end (two blanks
/// in a row are one blank too many as well). Entries are hidden, never moved. Items are hidden per system and per state, so the
/// apps apply it each time a menu opens, after the system rule (the Windows app on its drop-downs' Opening, the cross-platform
/// app in MenuBuilder, the Android panel for its sections).
/// </summary>
public static class MenuTidy
{
    /// <summary>Which entries to show: <paramref name="visible"/> says which would show by their own rules; separators and blanks
    /// that break the rule are hidden (the first of a run stays, only when an item came before it and one follows).</summary>
    public static bool[] Shown(IReadOnlyList<MenuEntryKind> kinds, IReadOnlyList<bool> visible)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        ArgumentNullException.ThrowIfNull(visible);
        if (kinds.Count != visible.Count) throw new ArgumentException("one visibility per entry", nameof(visible));
        var shown = new bool[kinds.Count];
        int lastKept = -1; // the last entry kept, or -1
        for (int i = 0; i < kinds.Count; i++)
        {
            if (!visible[i]) continue;
            // a separator or blank is kept only right after an item: never first, never after another spacer
            if (kinds[i] != MenuEntryKind.Item && (lastKept < 0 || kinds[lastKept] != MenuEntryKind.Item)) continue;
            shown[i] = true;
            lastKept = i;
        }
        // nothing after the last spacer: hide it (a run was cut to one above, so one at most)
        if (lastKept >= 0 && kinds[lastKept] != MenuEntryKind.Item) shown[lastKept] = false;
        return shown;
    }

    /// <summary>What breaks the rule in a list of the entries that show, in words (empty: none). For the checks.</summary>
    public static List<string> Problems(IReadOnlyList<MenuEntryKind> shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        var list = new List<string>();
        for (int i = 0; i < shown.Count; i++)
        {
            if (shown[i] == MenuEntryKind.Item) continue;
            string what = shown[i] == MenuEntryKind.Separator ? "a separator" : "a blank";
            if (i == 0) list.Add(what + " at the start");
            else if (shown[i - 1] != MenuEntryKind.Item) list.Add(what + " after " + (shown[i - 1] == MenuEntryKind.Separator ? "a separator" : "a blank") + " (entry " + i + ")");
            if (i == shown.Count - 1) list.Add(what + " at the end");
        }
        return list;
    }

    /// <summary>The model's menu items as shown after the rule: hidden spacers left out (for apps that build from the model and
    /// for the checks).</summary>
    public static List<SettingsMenuItem> Tidy(IReadOnlyList<SettingsMenuItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var kinds = items.Select(i => i.IsSeparator ? MenuEntryKind.Separator : MenuEntryKind.Item).ToList();
        var shown = Shown(kinds, [.. items.Select(_ => true)]);
        return [.. items.Where((_, i) => shown[i])];
    }
}
