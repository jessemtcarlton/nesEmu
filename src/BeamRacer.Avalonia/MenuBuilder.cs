using Avalonia.Controls;
using Avalonia.Input;
using NesCore.Systems;

namespace BeamRacer.CrossPlatform;

/// <summary>Avalonia menu items from <see cref="MenuNode"/>s. Ticks, enabled state, shortcut texts and the per-system
/// visibility are refreshed whenever a submenu opens and when the running system changes.</summary>
static class MenuBuilder
{
    public static Control Make(MenuNode node, Func<ConsoleSystem?> running)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(running);
        if (node.IsSeparator) return new Separator();
        var item = new MenuItem { Header = node.Text, Tag = node };
        if (node.Checked != null) item.ToggleType = MenuItemToggleType.CheckBox;
        if (node.Click != null) item.Click += (_, e) => { node.Click(); e.Handled = true; };
        // the description in the status line, never a tooltip over the menu (docs/STYLE.md)
        item.PointerEntered += (_, _) => Hint?.Invoke((item.Tag as MenuNode)?.Description);
        item.PointerExited += (_, _) => Hint?.Invoke(null);
        foreach (var child in node.Items) item.Items.Add(Make(child, running));
        if (node.Dynamic != null) Fill(item, node, running);
        if (node.Items.Count > 0) item.SubmenuOpened += (_, _) => { foreach (var c in item.Items.OfType<MenuItem>()) Refresh(c, running()); };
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
        foreach (var child in node.Dynamic!()) item.Items.Add(Make(child, running));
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
