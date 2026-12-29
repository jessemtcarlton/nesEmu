using System.Runtime.CompilerServices;

namespace NesEmu;

/// <summary>
/// Lists you try one choice after another in (View &gt; Filter, Video signal, TV frame, Palette...): choosing an item there ticks
/// it and applies it while the submenu stays open, so the next choice is one click away. An action in the same list (an item
/// that opens a window, its text ending in "…", or one marked with <see cref="Closes"/>) still closes the menu, as do Esc and a
/// click outside. WinForms has no per-item setting for this: the submenu's <see cref="ToolStripDropDown.Closing"/> is
/// cancelled when its reason is <see cref="ToolStripDropDownCloseReason.ItemClicked"/> and the item clicked (seen first in
/// <see cref="ToolStrip.ItemClicked"/>, which WinForms raises before it starts closing) is a choice.
/// </summary>
static class MenuStaysOpen
{
    /// <summary>Items whose click closes the menu although their text has no "…" (<see cref="Closes"/>); an item's Tag stays its own.</summary>
    static readonly ConditionalWeakTable<ToolStripItem, object> _closing = new();
    static readonly ConditionalWeakTable<ToolStripDropDown, object> _hooked = new();
    static readonly object Mark = new();

    /// <summary>Marks a list (and every list inside it, also ones made again each time it opens) as staying open on a choice.
    /// <paramref name="refresh"/>, when the items do not tick themselves, brings the ticks up to date after each choice (run
    /// once the click is handled, for a choice in the list or in any list inside it).</summary>
    public static T Apply<T>(T list, Action? refresh = null) where T : ToolStripDropDownItem
    {
        ArgumentNullException.ThrowIfNull(list);
        Hook(list, refresh);
        return list;
    }

    /// <summary>Copies the texts, ticks and enabled states of <paramref name="fresh"/> (the list built again from the settings)
    /// onto <paramref name="shown"/>, item by item, so an open list follows a change without being rebuilt under the pointer.
    /// Returns false (nothing copied) when the two lists differ in shape.</summary>
    public static bool CopyState(ToolStripItemCollection shown, ToolStripItemCollection fresh)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(fresh);
        if (!SameShape(shown, fresh)) return false;
        for (int i = 0; i < shown.Count; i++)
        {
            if (shown[i] is not ToolStripMenuItem a || fresh[i] is not ToolStripMenuItem b) continue;
            a.Text = b.Text;
            a.Checked = b.Checked;
            a.Enabled = b.Enabled;
            CopyState(a.DropDownItems, b.DropDownItems);
        }
        return true;
    }

    static bool SameShape(ToolStripItemCollection a, ToolStripItemCollection b)
    {
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i].GetType() != b[i].GetType()) return false;
            if (a[i] is ToolStripDropDownItem x && b[i] is ToolStripDropDownItem y && !SameShape(x.DropDownItems, y.DropDownItems)) return false;
        }
        return true;
    }

    /// <summary>An item in a staying-open list whose click closes the menu all the same (an action without "…").</summary>
    public static T Closes<T>(T item) where T : ToolStripItem
    {
        ArgumentNullException.ThrowIfNull(item);
        _closing.AddOrUpdate(item, Mark);
        return item;
    }

    /// <summary>Whether a click on <paramref name="item"/> leaves its list open: a choice or a switch, not a submenu, not an action.</summary>
    public static bool KeepsOpen(ToolStripItem item) =>
        item is ToolStripMenuItem mi && !mi.HasDropDownItems && !_closing.TryGetValue(item, out _)
        && !(mi.Text ?? "").TrimEnd().EndsWith('…') && !(mi.Text ?? "").TrimEnd().EndsWith("...", StringComparison.Ordinal);

    /// <summary>Whether <paramref name="list"/> was marked to stay open (selftest).</summary>
    public static bool IsMarked(ToolStripDropDownItem list) => list != null && _hooked.TryGetValue(list.DropDown, out _);

    static void Hook(ToolStripDropDownItem list, Action? refresh)
    {
        var drop = list.DropDown;
        if (_hooked.TryGetValue(drop, out _)) { HookChildren(list, refresh); return; }
        _hooked.Add(drop, Mark);
        bool keep = false;
        drop.ItemClicked += (_, e) => keep = e.ClickedItem != null && KeepsOpen(e.ClickedItem);
        drop.Closing += (_, e) =>
        {
            if (keep && e.CloseReason == ToolStripDropDownCloseReason.ItemClicked)
            {
                e.Cancel = true;
                // after the item's own Click (WinForms raises it once the closing is settled)
                if (refresh != null && drop.IsHandleCreated) drop.BeginInvoke(refresh);
            }
            keep = false;
        };
        // lists made again each time they open (Layers, Autofire / autohold): their new submenus are hooked after the rebuild
        list.DropDownOpening += (_, _) => HookChildren(list, refresh);
        HookChildren(list, refresh);
    }

    static void HookChildren(ToolStripDropDownItem list, Action? refresh)
    {
        foreach (ToolStripItem child in list.DropDownItems)
            if (child is ToolStripDropDownItem sub && sub.HasDropDownItems) Hook(sub, refresh);
    }
}
