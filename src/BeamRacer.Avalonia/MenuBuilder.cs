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
        foreach (var child in node.Items) item.Items.Add(Make(child, running));
        if (node.Items.Count > 0) item.SubmenuOpened += (_, _) => { foreach (var c in item.Items.OfType<MenuItem>()) Refresh(c, running()); };
        Refresh(item, running());
        return item;
    }

    /// <summary>Brings an item (and its submenu) up to date for <paramref name="running"/> (null = no game).</summary>
    public static void Refresh(MenuItem item, ConsoleSystem? running)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Tag is not MenuNode node) return;
        item.IsVisible = node.ShowsFor(running) && (node.Visible?.Invoke() ?? true);
        if (node.Label != null) item.Header = node.Label();
        item.IsEnabled = node.Enabled?.Invoke() ?? true;
        if (node.LiveText != null) item.Header = node.LiveText();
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
