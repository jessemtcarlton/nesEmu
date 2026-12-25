using System.Runtime.CompilerServices;

namespace NesEmu;

/// <summary>
/// Menu item descriptions without covering the menu: a tooltip under the pointer hides the items below it, so a menu item's
/// <see cref="ToolStripItem.ToolTipText"/> shows in the window's status line while the pointer is on it (the usual Windows menu
/// help), and beside the menu when the status line is hidden (full screen) or too narrow for the text. Items added later (menus
/// rebuilt as they open) are picked up when their menu opens.
/// </summary>
static class MenuHints
{
    /// <summary>The status line a menu's descriptions are written into, and what else shares it.</summary>
    public sealed class StatusLine
    {
        /// <summary>True when the status line is on screen (not full screen).</summary>
        public required Func<bool> Shown { get; init; }
        public required Func<string> Get { get; init; }
        public required Action<string> Set { get; init; }
        /// <summary>The font the description is drawn in, to measure it.</summary>
        public required Func<Font> Font { get; init; }
        /// <summary>The width in pixels a description may take when it is the only text in the line.</summary>
        public required Func<int> Room { get; init; }
        /// <summary>Shows or hides the other fields of the status bar; a description in the line hides them while it shows.</summary>
        public Action<bool>? OtherFields { get; init; }
    }

    sealed class Hinter(StatusLine status) : IDisposable
    {
        public readonly StatusLine Status = status;
        public readonly ToolTip Side = new() { UseAnimation = false, UseFading = false };
        public string? Saved, Shown;
        public bool OthersHidden;
        public ToolStripItem? Item;
        public void Dispose() => Side.Dispose();
    }

    static readonly ConditionalWeakTable<ToolStripItem, Hinter> Hooked = new();

    /// <summary>Moves the strip's item descriptions (and its submenus') to the status line.</summary>
    public static void Attach(ToolStrip strip, StatusLine status)
    {
        var h = new Hinter(status);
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
        it.MouseEnter += (_, _) => { if (!TestDriving) Show(it, h); };
        it.MouseLeave += (_, _) => { if (h.Item == it && !TestDriving) Clear(h); };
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
        Restore(h);
        h.Item = it;
        if (text.Length == 0) return;
        string line = text.Replace("\r", "", StringComparison.Ordinal).Replace('\n', ' ');
        var s = h.Status;
        if (s.Shown() && TextRenderer.MeasureText(line, s.Font()).Width <= (RoomForTest ?? s.Room()))
        {
            h.Side.Hide(it.Owner!);
            h.Saved = s.Get();
            h.Shown = line;
            s.OtherFields?.Invoke(false);
            h.OthersHidden = true;
            s.Set(line);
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
        Restore(h);
    }

    /// <summary>Puts the status line back: its text, and the fields a description hid.</summary>
    static void Restore(Hinter h)
    {
        if (h.Shown != null && h.Status.Get() == h.Shown) h.Status.Set(h.Saved ?? "");
        h.Shown = null;
        h.Saved = null;
        if (h.OthersHidden) { h.OthersHidden = false; h.Status.OtherFields?.Invoke(true); }
    }

    /// <summary>True while the selftest opens menus and drives the hints itself: a real pointer over an open menu then shows none.</summary>
    internal static bool TestDriving;

    /// <summary>Forces the room the line has, so the selftest can take the line branch and the beside branch (null: the real room).</summary>
    internal static int? RoomForTest;

    /// <summary>Hovers an item as the pointer would (selftest).</summary>
    internal static void TestHover(ToolStripItem it, bool leave)
    {
        if (!Hooked.TryGetValue(it, out var h)) return;
        if (leave) Clear(h); else Show(it, h);
    }

    /// <summary>True when the item's description is in the status line now, false when it is beside the menu, null when it has none (selftest).</summary>
    internal static bool? ShownInLine(ToolStripItem it) => Hooked.TryGetValue(it, out var h) && HintOf(it) != null ? h.Shown != null : null;

    /// <summary>The status line text a hovered item shows (selftest), or null for none.</summary>
    internal static string? HintOf(ToolStripItem it) => string.IsNullOrEmpty(it.ToolTipText) ? null : it.ToolTipText.Replace("\r", "", StringComparison.Ordinal).Replace('\n', ' ');
}
