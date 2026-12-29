using NesEmu;
using B = NesEmu.BatterySyncModel;

namespace BeamRacer.CrossPlatform;

// File > Battery Save, on the shared BatterySyncModel as the Windows app's: export and import the running game's battery save,
// the saves folder, and Sync now (the sync folder itself is set in Settings > Saves and states).
static partial class AppMenus
{
    static MenuNode BatteryMenu(AppCommands c)
    {
        var h = c.Session.Host;
        var s = c.Session.Settings;
        static string U(string t) => t.Replace("_", "__", StringComparison.Ordinal).Replace('&', '_');
        bool Battery() => h.IsLoaded && h.HasBattery;
        var m = new MenuNode { Text = U(B.MenuText), Description = "The running game's battery save, and a folder to sync saves with." };
        m.Items.Add(new MenuNode { Text = U(B.ExportText), Enabled = Battery, DisabledReason = () => B.NoBatteryReason, Click = () => _ = c.ExportBattery(),
            Description = "Save a copy of this game's battery save to a file." });
        m.Items.Add(new MenuNode { Text = U(B.ImportText), Enabled = Battery, DisabledReason = () => B.NoBatteryReason, Click = () => _ = c.ImportBattery(),
            Description = "Replace this game's battery save with a file (the game resets)." });
        m.Items.Add(MenuNode.Separator());
        m.Items.Add(new MenuNode { Text = U(B.FolderText), Click = () => { if (B.EnsureSaveFolder() is { } d) c.Ui.OpenFolder(d); }, Description = "Show the folder battery saves and states are kept in." });
        m.Items.Add(MenuNode.Separator());
        m.Items.Add(new MenuNode { Text = U(B.SyncNowText), Enabled = () => B.SyncFolder(s) != null, DisabledReason = () => " - no sync folder", Click = () => _ = c.SyncNow(),
            Description = "Sync the saves and states with the sync folder now." });
        // for one release: choosing the folder and stopping moved to Settings > Saves and states
        m.Items.Add(Moved(c, "_Sync folder", "saves"));
        m.Items.Add(Moved(c, MenuNames.Plain(B.SyncOffText), "saves"));
        return m;
    }
}
