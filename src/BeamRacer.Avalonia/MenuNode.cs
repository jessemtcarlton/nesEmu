using NesCore.Systems;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// One menu item as data (no window types, so the selftest checks the menus headless): its text, what it does, whether it is
/// ticked, and the systems it belongs to. While a game runs only the running system's items show; with no game loaded all of
/// them do, so settings can be made in advance (<see cref="SystemScope.Shows"/>, the rule the Windows and Android apps use).
/// </summary>
sealed class MenuNode
{
    public string Text { get; init; } = "";
    /// <summary>The text as it is now, read when the menu opens (null = <see cref="Text"/>): items whose label follows the game.</summary>
    public Func<string>? Label { get; init; }
    /// <summary>Shown now (null = always, within <see cref="Systems"/>): the slots of a list that follows the game.</summary>
    public Func<bool>? Visible { get; init; }
    /// <summary>Text worked out when the menu opens instead of <see cref="Text"/> (a measurement such as the rewind memory), or null.</summary>
    public Func<string>? LiveText { get; init; }
    /// <summary>The key shown beside the item (the hotkey bound to the same action), or null.</summary>
    public Func<string?>? Shortcut { get; init; }
    public Action? Click { get; init; }
    /// <summary>A tick beside the item, or null for no tick box.</summary>
    public Func<bool>? Checked { get; init; }
    /// <summary>Enabled now (null = always).</summary>
    public Func<bool>? Enabled { get; init; }
    /// <summary>Why the item is disabled, added to its text after " - " while it is (STYLE.md), or null.</summary>
    public Func<string>? DisabledReason { get; init; }
    /// <summary>The systems this item belongs to; null = every system.</summary>
    public ConsoleSystem[]? Systems { get; init; }
    public bool IsSeparator { get; init; }
    /// <summary>What the item does, shown in the status line while the pointer is on it (at most 90 characters, one sentence).</summary>
    public string? Description { get; init; }
    /// <summary>Items made again each time the parent menu opens (the recent games), instead of <see cref="Items"/>.</summary>
    public Func<IEnumerable<MenuNode>>? Dynamic { get; init; }
    /// <summary>A top-level menu whose <see cref="Dynamic"/> list is made again each time it opens (no parent menu does it).</summary>
    public bool FillOnOpen { get; init; }
    public List<MenuNode> Items { get; } = [];
    /// <summary>A list you try one choice after another in (View &gt; Filter, Video signal...): a click on one of its choices, or
    /// on a choice of a list inside it, ticks it and leaves the menu open (Avalonia's MenuItem.StaysOpenOnClick).</summary>
    public bool StaysOpen { get; init; }
    /// <summary>An action inside a staying-open list that closes the menu all the same (an item opening a window ends in "…").</summary>
    public bool ClosesMenu { get; init; }

    /// <summary>A choice or a switch: in a staying-open list, a click on it leaves the menu open.</summary>
    public bool IsChoice => Click != null && Items.Count == 0 && Dynamic == null && !ClosesMenu && !Text.TrimEnd().EndsWith('…');

    /// <summary>A line between groups of items.</summary>
    public static MenuNode Separator() => new() { IsSeparator = true };

    /// <summary>The item shows while <paramref name="running"/> runs (null = no game loaded).</summary>
    public bool ShowsFor(ConsoleSystem? running) => Systems == null || SystemScope.Shows(Systems, running);

    /// <summary>This item and every item below it.</summary>
    public IEnumerable<MenuNode> All()
    {
        yield return this;
        foreach (var c in Items)
            foreach (var d in c.All()) yield return d;
    }
}
