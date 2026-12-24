using System.Runtime.CompilerServices;

namespace NesEmu;

/// <summary>
/// Menu item descriptions without covering the menu: a tooltip under the pointer hides the items below it, so a menu item's
/// <see cref="ToolStripItem.ToolTipText"/> shows in the window's status line while the pointer is on it (the usual Windows menu
/// help), and beside the menu when the status line is hidden (full screen). Items added later (menus rebuilt as they open) are
/// picked up when their menu opens.
/// </summary>
static class MenuHints
{
    sealed class Hinter(Func<bool> statusShown, Func<string> getStatus, Action<string> setStatus) : IDisposable
    {
        public readonly Func<bool> StatusShown = statusShown;
        public readonly Func<string> GetStatus = getStatus;
        public readonly Action<string> SetStatus = setStatus;
        public readonly ToolTip Side = new() { UseAnimation = false, UseFading = false };
        public string? Saved, Shown;
        public ToolStripItem? Item;
        public void Dispose() => Side.Dispose();
    }

    static readonly ConditionalWeakTable<ToolStripItem, Hinter> Hooked = new();

    /// <summary>Moves the strip's item descriptions (and its submenus') to the status line.</summary>
    public static void Attach(ToolStrip strip, Func<bool> statusShown, Func<string> getStatus, Action<string> setStatus)
    {
        var h = new Hinter(statusShown, getStatus, setStatus);
        strip.ShowItemToolTips = false;
        strip.Disposed += (_, _) => h.Dispose();
        foreach (ToolStripItem it in strip.Items) Hook(it, h);
        strip.ItemAdded += (_, e) => Hook(e.Item!, h);
        if (strip is ToolStripDropDown dd) dd.Closed += (_, _) => Clear(h);
    }

    static void Hook(ToolStripItem it, Hinter h)
    {
        if (Hooked.TryGetValue(it, out _)) return;
        Hooked.Add(it, h);
        it.MouseEnter += (_, _) => Show(it, h);
        it.MouseLeave += (_, _) => { if (h.Item == it) Clear(h); };
        if (it is ToolStripDropDownItem d)
        {
            d.DropDown.ShowItemToolTips = false;
            d.DropDownOpened += (_, _) =>
            {
                d.DropDown.ShowItemToolTips = false;
                foreach (ToolStripItem c in d.DropDownItems) Hook(c, h);
            };
            d.DropDownClosed += (_, _) => Clear(h);
        }
    }

    static void Show(ToolStripItem it, Hinter h)
    {
        string text = it.ToolTipText ?? "";
        h.Item = it;
        if (text.Length == 0) { Clear(h); h.Item = it; return; }
        string line = text.Replace("\r", "", StringComparison.Ordinal).Replace('\n', ' ');
        if (h.StatusShown())
        {
            h.Side.Hide(it.Owner!);
            if (h.Shown == null) h.Saved = h.GetStatus();
            h.Shown = line;
            h.SetStatus(line);
        }
        else if (it.Owner is { } owner)
        {
            // beside the menu, level with the item, so it covers no other item
            h.Side.Show(text, owner, owner.Width + 4, it.Bounds.Top, 15000);
        }
    }

    static void Clear(Hinter h)
    {
        if (h.Item?.Owner is { } owner) h.Side.Hide(owner);
        h.Item = null;
        if (h.Shown != null && h.GetStatus() == h.Shown) h.SetStatus(h.Saved ?? "");
        h.Shown = null;
        h.Saved = null;
    }

    /// <summary>Hovers an item as the pointer would (selftest).</summary>
    internal static void TestHover(ToolStripItem it, bool leave)
    {
        if (!Hooked.TryGetValue(it, out var h)) return;
        if (leave) Clear(h); else Show(it, h);
    }

    /// <summary>The status line text a hovered item shows (selftest), or null for none.</summary>
    internal static string? HintOf(ToolStripItem it) => string.IsNullOrEmpty(it.ToolTipText) ? null : it.ToolTipText.Replace("\r", "", StringComparison.Ordinal).Replace('\n', ' ');
}
