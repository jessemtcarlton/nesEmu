using NesCore.Systems;

namespace NesEmu;

// Per-system menus: every menu item that belongs to some systems only (Emulation > Game Boy, View > Palette, Debug, the NES's
// Input ports...) is tagged with them when the menu is built. While a game is loaded only the running system's items show; with
// no game loaded every system's show, so they can be set up in advance. Tag a new system's menu with ForSystems (a family from
// NesCore.Systems.SystemScope or a list of its own) or, for a plugin platform, ForPlatform (docs/ARCHITECTURE.md, Front ends).
public sealed partial class MainForm
{
    /// <summary>The tagged items and the systems each belongs to (a predicate over the running system; null = no game loaded).</summary>
    readonly List<(ToolStripItem Item, Func<ConsoleSystem?, bool> Shows)> _systemItems = new();

    /// <summary>Tags a menu item as belonging to <paramref name="systems"/> (see <see cref="ApplySystemScope"/>) and returns it.</summary>
    T ForSystems<T>(T item, params ConsoleSystem[] systems) where T : ToolStripItem
    {
        _systemItems.Add((item, running => SystemScope.Shows(systems, running)));
        return item;
    }

    /// <summary>Tags a menu item as belonging to a plugin platform, by its registry id ("atari.2600").</summary>
    T ForPlatform<T>(T item, string platformId) where T : ToolStripItem
    {
        _systemItems.Add((item, running => running == null || Platforms.Find(platformId)?.System == running));
        return item;
    }

    /// <summary>Tags a menu item with a rule of its own over the running system (null = no game loaded).</summary>
    T ForSystemsWhere<T>(T item, Func<ConsoleSystem?, bool> shows) where T : ToolStripItem
    {
        _systemItems.Add((item, shows));
        return item;
    }

    /// <summary>A NES-only menu item (<see cref="ForSystems"/> with the NES).</summary>
    T NesOnly<T>(T item) where T : ToolStripItem => ForSystems(item, SystemScope.Nes);

    /// <summary>The running system, or null with no game loaded.</summary>
    ConsoleSystem? ScopeSystem => Host.IsLoaded ? Host.RunningSystem : null;

    /// <summary>Shows the tagged items of the running system (all of them with no game loaded) and hides the rest.</summary>
    /// <summary>The system rule and the marks as one apply (selftest: the state right after a load, before any refresh).</summary>
    internal void ApplySystemScopeForTest() => ApplySystemScope();

    void ApplySystemScope()
    {
        var running = ScopeSystem;
        foreach (var (it, shows) in _systemItems)
        {
            bool on = shows(running);
            it.Visible = on;
            // the hardcore marks are part of the same rule: a marked item is off while hardcore mode is on, and a hidden one is never enabled
            it.Enabled = on && !(it is ToolStripMenuItem mi && HardcoreMarkedOn(mi));
        }
    }

    /// <summary>Whether the system rule offers a tagged item (true for an item no rule tags). Visible does not reflect it for every
    /// item, so the rule is asked: the hardcore marks restore their state with it.</summary>
    internal bool SystemRuleShows(ToolStripItem it) => _systemItems.Where(t => t.Item == it).All(t => t.Shows(ScopeSystem));

    /// <summary>Selftest: the number of tagged items the system rule hides that are enabled (must be 0: a hidden item's shortcut still fires).</summary>
    internal int HiddenItemsEnabled => _systemItems.Count(t => !t.Shows(ScopeSystem) && t.Item.Enabled);

    /// <summary>The texts of those items (selftest messages).</summary>
    internal string HiddenEnabledNames => string.Join("; ", _systemItems.Where(t => !t.Shows(ScopeSystem) && t.Item.Enabled).Select(t => t.Item.Text));

    /// <summary>Selftest: whether a menu item whose caption starts with <paramref name="captionPrefix"/> (mnemonics included, as in the code)
    /// is offered for the running system.</summary>
    internal bool SystemItemOffered(string captionPrefix) =>
        _systemItems.Any(t => t.Item.Available && t.Item.Text != null && t.Item.Text.StartsWith(captionPrefix, StringComparison.Ordinal));

    /// <summary>Tagged menu items offered that belong to another system than the running one (selftest: always 0).</summary>
    internal int OtherSystemItemsAvailable => _systemItems.Count(t => t.Item.Available && !t.Shows(ScopeSystem));

    /// <summary>Tagged menu items of the running system (all of them with no game loaded) that are hidden (selftest: always 0).</summary>
    internal int OwnSystemItemsHidden => _systemItems.Count(t => !t.Item.Available && t.Shows(ScopeSystem));

    /// <summary>Tagged menu items currently offered (selftest).</summary>
    internal int SystemItemsAvailable => _systemItems.Count(t => t.Item.Available);

    /// <summary>The texts of the tagged items currently offered (selftest messages).</summary>
    internal string OtherSystemItemNames => string.Join(", ", _systemItems.Where(t => t.Item.Available && !t.Shows(ScopeSystem)).Select(t => t.Item.Text?.Replace("&", "", StringComparison.Ordinal)));
}
