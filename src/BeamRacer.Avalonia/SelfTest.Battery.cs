using NesEmu;

namespace BeamRacer.CrossPlatform;

// File > Battery Save (BatterySyncModel, shared with the Windows app): Export / Import greyed out with the reason for a game with
// no battery save, the saves folder, and the save sync folder (Settings > Saves and states): chosen through the folder dialog
// (BeamRacer's own save folder refused), synced at once, a saved state copied to it in the background, and Stop syncing.
static partial class SelfTest
{
    static void BatteryChecks(AppSession session, AppCommands commands, TestUi ui, List<MenuNode> menus, string rom)
    {
        var h = session.Host;
        var s = session.Settings;
        if (!commands.OpenGame(rom)) { Check(false, "battery: the NES test game opens"); return; }
        var battery = menus.First(m => m.Text == "_File").Items.First(n => n.Text == "_Battery Save");
        var export = battery.Items.First(n => n.Text == "_Export…");
        Check(!h.HasBattery && export.Enabled?.Invoke() == false && export.DisabledReason?.Invoke() == BatterySyncModel.NoBatteryReason,
            "battery: Export is greyed out with the reason for a game with no battery save");
        // the sync folder is set in Settings > Saves and states (File > Battery Save keeps an entry that opens the page)
        var model = new SettingsModel(s, h, new SettingsApp(commands), SettingApps.Avalonia);
        var syncRow = SettingsModel.Row("sync-folder");
        var entry = battery.Items.FirstOrDefault(n => n.Text == "_Sync folder (moved to Settings > Saves and states)…");
        ui.SettingsPages.Clear();
        entry?.Click?.Invoke();
        Check(ui.SettingsPages.SequenceEqual(["saves"]), "sync: File > Battery Save > Sync folder (moved) opens Settings > Saves and states");
        ui.Files.Enqueue(Settings.SaveDir);
        model.Press(syncRow);
        PumpUntil(() => ui.Warning == BatterySyncModel.OwnFolder, 2000);
        Check(ui.Warning == BatterySyncModel.OwnFolder && s.SyncFolder == null, "sync: BeamRacer's own save folder is refused as the sync folder");
        string folder = Path.Combine(Path.GetTempPath(), "BeamRacer-avalonia-test-" + Environment.ProcessId, "sync");
        Directory.CreateDirectory(folder);
        ui.Files.Enqueue(folder);
        model.Press(syncRow);
        PumpUntil(() => ui.Last?.StartsWith("Save sync: ", StringComparison.Ordinal) == true, 4000);
        Check(s.SyncFolder == folder && ui.Last?.StartsWith("Save sync: ", StringComparison.Ordinal) == true, $"sync: the folder is set and synced at once ({ui.Last})");
        int Files() => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Count();
        int before = Files();
        commands.SelectSlot(7);
        commands.SaveState();
        PumpUntil(() => Files() > before, 6000);
        int files = Files();
        Check(files > before, $"sync: a state saved in a new slot reaches the sync folder in the background ({before} -> {files} files)");
        model.Press(SettingsModel.Row("sync-stop"));
        Check(s.SyncFolder == null && ui.Last == BatterySyncModel.SyncOff, "sync: Settings > Saves and states > Stop syncing turns it off");
    }
}
