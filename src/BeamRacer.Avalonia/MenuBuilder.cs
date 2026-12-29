using Avalonia.Controls;
using Avalonia.Input;
using NesCore.Systems;

namespace BeamRacer.CrossPlatform;

/// <summary>Avalonia menu items from <see cref="MenuNode"/>s. Ticks, enabled state, shortcut texts and the per-system
/// visibility are refreshed whenever a submenu opens and when the running system changes, and after a choice in a list that
/// stays open (<see cref="MenuNode.StaysOpen"/>).</summary>
static class MenuBuilder
{
    // the submenus inside a staying-open list (their dynamic items are made again on open, and keep the menu open too)
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MenuItem, object> _openLists = new();

    public static Control Make(MenuNode node, Func<ConsoleSystem?> running) => Make(node, running, false);

    static Control Make(MenuNode node, Func<ConsoleSystem?> running, bool inOpenList)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(running);
        if (node.IsSeparator) return new Separator { Tag = node };
        var item = new MenuItem { Header = node.Text, Tag = node };
        bool open = inOpenList || node.StaysOpen;
        if (open) _openLists.AddOrUpdate(item, node);
        if (node.Checked != null) item.ToggleType = MenuItemToggleType.CheckBox;
        // a choice in a list you try choices in: the menu stays open and the list's ticks follow at once
        item.StaysOpenOnClick = inOpenList && node.IsChoice;
        if (node.Click != null) item.Click += (_, e) =>
        {
            node.Click();
            e.Handled = true;
            // after the click is handled: a list made again must not lose the item under the pointer while its click runs
            if (item.StaysOpenOnClick) Avalonia.Threading.Dispatcher.UIThread.Post(() => RefreshList(item, running()));
        };
        // the description in the status line, never a tooltip over the menu (docs/STYLE.md)
        item.PointerEntered += (_, _) => Hint?.Invoke((item.Tag as MenuNode)?.Description);
        item.PointerExited += (_, _) => Hint?.Invoke(null);
        foreach (var child in node.Items) item.Items.Add(Make(child, running, open));
        if (node.Dynamic != null) Fill(item, node, running);
        if (node.Items.Count > 0) item.SubmenuOpened += (_, _) => { foreach (var c in item.Items.OfType<MenuItem>()) Refresh(c, running()); Tidy(item, running()); };
        if (node.FillOnOpen) item.SubmenuOpened += (_, e) => { if (e.Source == item) Fill(item, node, running); };
        Refresh(item, running());
        return item;
    }

    /// <summary>Raised with a menu item's description while the pointer is on it, and with null when it leaves.</summary>
    public static event Action<string?>? Hint;

    /// <summary>Makes a dynamic item's submenu again (<see cref="MenuNode.Dynamic"/>); an empty list leaves the item disabled.</summary>
    static void Fill(MenuItem item, MenuNode node, Func<ConsoleSystem?> running)
    {
        item.Items.Clear();
        bool open = _openLists.TryGetValue(item, out _);
        foreach (var child in node.Dynamic!()) item.Items.Add(Make(child, running, open));
        Tidy(item, running()); // the model's lists may start or end with a separator for some systems
    }

    /// <summary>After a choice in a list that stays open: the list's header (a level in its label) and its items' ticks; a list
    /// made from a model's snapshot (<see cref="MenuNode.Dynamic"/>) is made again, its submenu staying open.</summary>
    static void RefreshList(MenuItem chosen, ConsoleSystem? running)
    {
        if (chosen.Parent is MenuItem list) Refresh(list, running);
    }

    /// <summary>Brings an item (and its submenu) up to date for <paramref name="running"/> (null = no game).</summary>
    public static void Refresh(MenuItem item, ConsoleSystem? running)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Tag is not MenuNode node) return;
        if (node.Dynamic != null) Fill(item, node, () => running);
        item.IsVisible = node.ShowsFor(running) && (node.Visible?.Invoke() ?? true);
        item.IsEnabled = (node.Enabled?.Invoke() ?? true) && (node.Dynamic == null || item.Items.Count > 0);
        // one header: the live text, else the label (or the text) with the reason a disabled item gives after it
        if (node.LiveText != null) item.Header = node.LiveText();
        else if (node.Label != null || node.DisabledReason != null)
            item.Header = (node.Label?.Invoke() ?? node.Text) + (item.IsEnabled || node.DisabledReason == null ? "" : node.DisabledReason());
        if (node.Checked != null) item.IsChecked = node.Checked();
        if (node.Shortcut?.Invoke() is { } key) item.InputGesture = Gesture(key);
        foreach (var c in item.Items.OfType<MenuItem>()) Refresh(c, running);
        Tidy(item, running);
    }

    /// <summary>The separators of <paramref name="item"/>'s submenu by the shared rule (NesEmu.MenuTidy): none at the start or the
    /// end, none after another, once the items are shown or hidden for <paramref name="running"/>.</summary>
    public static void Tidy(MenuItem item, ConsoleSystem? running)
    {
        ArgumentNullException.ThrowIfNull(item);
        var list = item.Items.OfType<Control>().ToList();
        var kinds = list.Select(c => c is Separator ? NesEmu.MenuEntryKind.Separator : NesEmu.MenuEntryKind.Item).ToList();
        var visible = list.Select(c => c is Separator ? c.Tag is not MenuNode n || (n.ShowsFor(running) && (n.Visible?.Invoke() ?? true)) : c.IsVisible).ToList();
        var shown = NesEmu.MenuTidy.Shown(kinds, visible);
        for (int i = 0; i < list.Count; i++) if (list[i] is Separator) list[i].IsVisible = shown[i];
    }

    /// <summary>What breaks the separator rule in <paramref name="item"/>'s submenu as it shows now (selftest).</summary>
    public static List<string> SeparatorProblems(MenuItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return NesEmu.MenuTidy.Problems([.. item.Items.OfType<Control>().Where(c => c.IsVisible).Select(c => c is Separator ? NesEmu.MenuEntryKind.Separator : NesEmu.MenuEntryKind.Item)]);
    }

    /// <summary>The binding's text as a key gesture to show beside the item (the first binding; none when Avalonia cannot name it).
    /// Shown only: the hotkey itself goes through the bindings, not the menu.</summary>
    static KeyGesture? Gesture(string text)
    {
        string first = text.Split(" / ")[0];
        try { return KeyGesture.Parse(first); }
        catch (ArgumentException) { return null; } // e.g. a controller button
    }
}
