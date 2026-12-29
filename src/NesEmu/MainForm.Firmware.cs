namespace NesEmu;

// The BIOS menus' "From library" choice is the shared SystemMenusModel's (LibraryChoice): greyed out, with the reason after the
// label, while the library folders hold no usable copy of the platform's firmware (for the 32X: not all three files).
public sealed partial class MainForm
{
    /// <summary>Whether a platform's "From library" choice would be enabled now (selftest).</summary>
    internal static bool LibraryChoiceEnabled(string platform) => SystemMenusModel.LibraryChoiceEnabled(platform);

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
