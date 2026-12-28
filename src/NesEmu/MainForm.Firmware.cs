using NesCore.Firmware;

namespace NesEmu;

// The BIOS menus' "From library" choice (NesCore.Firmware): greyed out, with a tooltip saying why, while the library folders
// hold no usable copy of the platform's firmware (for the 32X: not all three files).
public sealed partial class MainForm
{
    /// <summary>Enables a "From library" item when the library holds the platform's firmware, else greys it out with the reason.</summary>
    static void MarkLibraryChoice(ToolStripMenuItem item, string platform)
    {
        var idx = FirmwareIndex.Current;
        bool usable = FirmwareReport.HasUsable(platform, idx);
        item.Enabled = usable || item.Checked; // a chosen source stays selectable, so the menu shows what is set
        var p = FirmwareCatalog.Platform(platform);
        // the reason is in the label: a disabled item shows no tooltip (MenuHints)
        // a chosen source that is not usable stays selectable, and its label says why it is not usable
        SetReason(item, usable ? null
            : p != null && idx.Missing(p) is { Count: > 0 } missing && idx.For(platform).Count > 0
                ? "incomplete set, missing " + string.Join(", ", missing.Select(m => m.Name))
                : "no copy in the library folders (File > Library scans them)");
        item.ToolTipText = "The copy from the library folders (File > Library).";
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ToolStripItem, string> LabelBases = new();

    /// <summary>Puts a reason after an item's label, or takes it off. The label the item had first is the base.</summary>
    static void SetReason(ToolStripItem item, string? reason)
    {
        string text = LabelBases.GetValue(item, i => i.Text ?? "");
        item.Text = reason == null ? text : text + " - " + reason;
    }

    /// <summary>Whether a platform's "From library" choice would be enabled now (selftest).</summary>
    internal static bool LibraryChoiceEnabled(string platform)
    {
        using var it = new ToolStripMenuItem();
        MarkLibraryChoice(it, platform);
        return it.Enabled;
    }

    /// <summary>The "From library" items in the menus (selftest: one per platform BIOS menu).</summary>
    internal int LibraryChoiceCount => CountItems(MainMenuStrip!.Items);

    static int CountItems(ToolStripItemCollection items)
    {
        int n = 0;
        foreach (var it in items.OfType<ToolStripMenuItem>())
            n += (it.Text?.StartsWith("From &library", StringComparison.Ordinal) == true ? 1 : 0) + CountItems(it.DropDownItems);
        return n;
    }
}
