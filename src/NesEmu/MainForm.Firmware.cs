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
        item.ToolTipText = usable ? "Found in the library folders (File > Library)."
            : p != null && idx.Missing(p) is { Count: > 0 } missing && idx.For(platform).Count > 0
                ? "The library holds an incomplete set: missing " + string.Join(", ", missing.Select(m => m.Name)) + "."
                : "No copy was found in the library folders: open File > Library to scan them.";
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
