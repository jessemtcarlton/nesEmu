using System.Runtime.CompilerServices;

namespace NesEmu;

/// <summary>
/// The menus' separators follow the shared rule (NesEmu.MenuTidy, src/BeamRacer.Host): each time a drop-down opens, after its own
/// handlers have made its items again and the system rule has hidden other systems' items, the separators that would start or
/// end it or follow another separator are hidden. Hooked on the drop-down's Opening, which WinForms raises after the item's
/// DropDownOpening handlers; submenus made again on open are hooked when their parent opens.
/// </summary>
static class MenuTidyHook
{
    static readonly ConditionalWeakTable<ToolStripDropDown, object> _hooked = new();
    static readonly object Mark = new();

    /// <summary>Hooks every drop-down under <paramref name="roots"/>. <paramref name="wanted"/>: whether a separator would show by
    /// its own rule (a separator of some systems only); every other separator is wanted.</summary>
    public static void Hook(ToolStripItemCollection roots, Func<ToolStripItem, bool> wanted)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(wanted);
        foreach (ToolStripItem it in roots) if (it is ToolStripDropDownItem d) HookItem(d, wanted);
    }

    static void HookItem(ToolStripDropDownItem item, Func<ToolStripItem, bool> wanted)
    {
        var drop = item.DropDown;
        if (!_hooked.TryGetValue(drop, out _))
        {
            _hooked.Add(drop, Mark);
            drop.Opening += (_, _) =>
            {
                Apply(item.DropDownItems, wanted);
                foreach (ToolStripItem child in item.DropDownItems) if (child is ToolStripDropDownItem d) HookItem(d, wanted);
            };
        }
        foreach (ToolStripItem child in item.DropDownItems) if (child is ToolStripDropDownItem d) HookItem(d, wanted);
    }

    /// <summary>Shows or hides the separators of one drop-down by the rule (items are left as they are).</summary>
    public static void Apply(ToolStripItemCollection items, Func<ToolStripItem, bool> wanted)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(wanted);
        var list = items.Cast<ToolStripItem>().ToList();
        var kinds = list.Select(Kind).ToList();
        var visible = list.Select(i => i is ToolStripSeparator ? wanted(i) : i.Available).ToList();
        var shown = MenuTidy.Shown(kinds, visible);
        for (int i = 0; i < list.Count; i++)
            if (list[i] is ToolStripSeparator && list[i].Available != shown[i]) list[i].Available = shown[i];
    }

    /// <summary>What breaks the rule in a drop-down as it shows now (selftest).</summary>
    public static List<string> Problems(ToolStripItemCollection items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return MenuTidy.Problems([.. items.Cast<ToolStripItem>().Where(i => i.Available).Select(Kind)]);
    }

    static MenuEntryKind Kind(ToolStripItem it) => it is ToolStripSeparator ? MenuEntryKind.Separator : MenuEntryKind.Item;
}
